using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-105: SMS-y o podatkach do właścicieli firmy (tax.TaxNotifications). API sprawdza terminy, odbiorcę i treść i zapisuje zlecenie; z SMS-fly łączy się
// wyłącznie usługa Operations, która zmienia stan przez Update. Kwoty i dni bierze się tylko z kalendarza terminów.
public sealed class TaxNotificationService(CompanyDbContext db, SystemDbContext system, TaxCalendarService calendar, TimeProvider clock)
{
    public const string AuditRecord = "TaxNotification";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    // --- Podgląd ---

    // Szablon i wartości własnych zmiennych wybiera operator; treść może potem poprawić ręcznie.
    public async Task<TaxSmsPreview> Preview(TaxSmsPreviewRequest? request, CancellationToken ct)
    {
        var selected = request?.Deadlines;
        if (selected is not { Length: > 0 and <= TaxSmsRequest.MaxDeadlines } || selected.Any(x => x is null) || request!.Values?.Any(x => x is null) == true)
            throw Error(400, "tax_sms_invalid", $"Zaznacz od 1 do {TaxSmsRequest.MaxDeadlines} terminów.");
        var settings = await new SmsSettingsStore(db).Read(ct);
        var (problem, sender) = await Setup(settings, ct);
        if (problem is not null) return new(problem, [], null, null, []);
        var deadlines = await Current(selected, ct);
        var notes = deadlines.Select(TaxSmsComposer.Problem).OfType<string>().ToList();
        if (SmsSender.Warning(sender) is { } general) notes.Add(general);
        var usable = deadlines.Where(x => TaxSmsComposer.Problem(x) is null).ToArray();
        var owners = await Owners(ct);
        var vat = usable.Where(x => !TaxSmsComposer.IsOwnTax(x.Kind)).ToArray();
        if (usable.Length == 0) return new("Żaden z zaznaczonych terminów nie nadaje się do SMS-a.", [.. notes], sender, null, []);
        if (owners.Length == 0) return new("Firma nie ma kontaktu „Właściciel”. Dodaj go na karcie swojej firmy, w zakładce „Kontakty”, razem z numerem telefonu.", [.. notes], sender, null, []);
        var template = settings.Template(request.TemplateId);
        if (template is null) { notes.Add("Wybranego szablonu już nie ma — użyto domyślnego."); template = settings.Template(null)!; }
        var values = request.Values ?? [];
        var name = await CompanyName(ct);
        var previous = await Related(usable.Select(x => x.Period), ct);
        List<TaxSmsDraft> drafts = [];
        foreach (var owner in owners)
        {
            var own = usable.Where(x => TaxSmsComposer.IsOwnTax(x.Kind) && x.ContactId == owner.Id).ToArray();
            if (own.Length == 0 && vat.Length == 0) continue;
            var keys = own.Concat(vat).Select(x => (x.Kind, x.Period, x.ContactId)).ToHashSet();
            async Task<string?> Text(params TaxDeadline[] rows)
            {
                if (TaxSmsComposer.Data(name, owner.Name, rows, settings.Items, settings.DateFormat, values) is not { } data) return null;
                var result = await SmsTemplateEngine.Render(template.Content, data);
                if (result.Problem is { } broken && $"{template.Name}: {broken}" is var note && !notes.Contains(note)) notes.Add(note);
                return result.Text ?? "";
            }
            TaxSmsDeadline Row(TaxDeadline x) => TaxSmsDeadline.Of(x) with { AmountText = SmsItems.Amount(TaxSmsComposer.Item(settings.Items, x.Kind), x.Amount!.Value) };
            drafts.Add(new(owner.Id, owner.Name, owner.Phone, owner.Problem, [.. own.Select(Row)], await Text(own), [.. vat.Select(Row)], vat.Length == 0 ? null : await Text([.. own, .. vat]),
                [.. previous.Where(x => x.Message.ContactId == owner.Id && keys.Contains((x.Kind, x.Period, x.TaxpayerId))).Select(x => x.Message).DistinctBy(x => x.Id).OrderByDescending(x => x.Id)]));
        }
        var price = await system.SmsGatewayStates.AsNoTracking().Select(x => x.PartPrice).SingleOrDefaultAsync(ct);
        return new(null, [.. notes], sender, price, [.. drafts])
        {
            Templates = [.. settings.Choices.Select(x => x with { Content = "" })],
            TemplateId = template.Id,
            Fields = [.. settings.Items.Where(x => !SmsItems.IsBuiltIn(x.Code) && SmsTemplateEngine.Uses(template.Content, x.Code))],
            DaysBefore = settings.DaysBefore,
            SendTime = settings.SendTime
        };
    }

    // Czego brakuje do wysyłki; nadawca firmy ma pierwszeństwo przed domyślnym.
    private async Task<(string? Problem, string? Sender)> Setup(SmsSettingsStore.State settings, CancellationToken ct)
    {
        if (!settings.IsEnabled)
            return ("Wysyłka SMS-ów jest w tej firmie wyłączona. Włącz ją w Ustawieniach firmy → Integracje zewnętrzne → SMS.", null);
        var installation = await system.SmsConfigurations.AsNoTracking().Select(x => new { HasKey = x.ProtectedApiKey != null, x.SenderName }).SingleOrDefaultAsync(ct);
        if (installation is not { HasKey: true })
            return ("Administrator nie podał jeszcze klucza SMS-fly. Wpisuje się go w Ustawieniach instalacji → Integracje zewnętrzne → SMS.", null);
        return (settings.SenderName ?? installation.SenderName) is { } sender ? (null, sender)
            : ("Nie ustalono nazwy nadawcy SMS-ów. Podaj ją w ustawieniach firmy albo instalacji — tak, jak jest zapisana w koncie SMS-fly.", null);
    }

    // Terminy z kalendarza, zgodne z tym, co widział użytkownik.
    private async Task<TaxDeadline[]> Current(TaxSmsDeadline[] selected, CancellationToken ct)
    {
        var distinct = selected.DistinctBy(x => (x.Kind, x.Period, x.ContactId)).ToArray();
        var (from, to) = (distinct.Min(x => x.Date), distinct.Max(x => x.Date));
        var all = (await calendar.Read(from, to, ct)).Deadlines.ToDictionary(x => (x.Kind, x.Period, x.ContactId));
        return [.. distinct.Select(x => all.GetValueOrDefault((x.Kind ?? "", x.Period, x.ContactId)) is { } found && found.Date == x.Date && found.Amount == x.Amount ? found
            : throw Error(409, "tax_sms_stale", "Kwota albo termin zmieniły się od odczytu. Odśwież ekran i wybierz terminy jeszcze raz."))];
    }

    private sealed record Owner(int Id, string Name, string? Phone, string? Problem);

    private async Task<Owner[]> Owners(CancellationToken ct) =>
        [.. (await db.ContractorContacts.AsNoTracking().Where(x => x.ContractorId == Contractor.OwnCompanyId && x.PositionId == ContactPosition.OwnerId).OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.FirstName, x.Name, x.Phone }).ToListAsync(ct)).Select(x =>
        {
            var name = string.Join(" ", new[] { x.FirstName, x.Name }.Where(p => !string.IsNullOrWhiteSpace(p)));
            var phone = PhoneNumberService.Validate(x.Phone);
            return phone is { Status: PhoneNumberStatus.Valid, E164: { } number } ? new Owner(x.Id, name, number, null)
                : new(x.Id, name, null, $"{name}: {(phone.Status == PhoneNumberStatus.Empty ? "brak numeru telefonu" : "numer telefonu jest niepoprawny")} w kontakcie „Właściciel”.");
        })];

    private async Task<string> CompanyName(CancellationToken ct) => await system.Companies.AsNoTracking().Where(x => x.Id == db.CurrentCompanyId).Select(x => x.Name).SingleAsync(ct);

    // --- Zlecenie ---

    public async Task<TaxSmsItem[]> Create(TaxSmsRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty || request.Messages is not { Length: > 0 and <= TaxSmsRequest.MaxMessages } messages ||
            messages.Any(x => x?.Deadlines is not { Length: > 0 and <= TaxSmsRequest.MaxDeadlines } rows || rows.Any(d => d is null)) || messages.DistinctBy(x => x.ContactId).Count() != messages.Length)
            throw Error(400, "tax_sms_invalid", "Wybierz odbiorców i terminy.");
        var texts = messages.Select(x => SmsText.Clean(x.Text)).ToArray();
        if (texts.Any(x => x.Length is 0 or > SmsText.MaxLength)) throw Error(400, "tax_sms_text", $"Treść SMS-a ma od 1 do {SmsText.MaxLength} znaków.");
        if (texts.FirstOrDefault(SmsTemplates.HasGap) is not null) throw Error(400, "tax_sms_text", "W treści SMS-a brakuje wartości — uzupełnij pola oznaczone „brak” albo usuń je z treści.");
        var store = new TaxItemStore(db, clock);
        var hash = TaxItemStore.Hash(messages);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, AuditRecord, ct);
        if (await store.Replay<int[]>(AuditRecord, request.OperationId, hash, actor, ct) is { } saved) return await States(db, saved, clock.GetUtcNow(), ct);
        var (problem, sender) = await Setup(await new SmsSettingsStore(db).Read(ct), ct);
        if (problem is not null) throw Error(409, "tax_sms_unavailable", problem);

        var deadlines = (await Current([.. messages.SelectMany(x => x.Deadlines!)], ct)).ToDictionary(x => (x.Kind, x.Period, x.ContactId));
        if (deadlines.Values.Select(TaxSmsComposer.Problem).OfType<string>().FirstOrDefault() is { } refused) throw Error(409, "tax_sms_deadline", refused);
        var owners = (await Owners(ct)).ToDictionary(x => x.Id);
        var related = await Related(deadlines.Values.Select(x => x.Period), ct);
        var now = clock.GetUtcNow();
        if (messages.Select(x => x.SendAt is { } at ? SmsSchedule.Problem(at, now, SmsSchedule.MinAheadOnServer) : null).FirstOrDefault(x => x is not null) is { } late) throw Error(409, "tax_sms_time", late);
        List<TaxNotification> created = [];
        foreach (var (message, text) in messages.Zip(texts))
        {
            if (!owners.TryGetValue(message.ContactId, out var owner)) throw Error(409, "tax_sms_recipient", "Nie ma już tego kontaktu „Właściciel”. Odśwież ekran.");
            if (owner.Problem is { } missing) throw Error(409, "tax_sms_recipient", missing);
            if (owner.Phone != message.Phone) throw Error(409, "tax_sms_recipient", $"Numer telefonu osoby {owner.Name} zmienił się od podglądu. Otwórz podgląd ponownie.");
            var rows = message.Deadlines!.Select(x => deadlines[(x.Kind!, x.Period, x.ContactId)]).DistinctBy(x => x.Key).ToArray();
            // Wspólnik nie może dostać kwoty podatku drugiego wspólnika.
            if (rows.Any(x => TaxSmsComposer.IsOwnTax(x.Kind) && x.ContactId != owner.Id)) throw Error(409, "tax_sms_other_owner", $"Zaznaczono podatek innego wspólnika. {owner.Name} może dostać tylko swój podatek i VAT firmy.");
            var earlier = related.Where(x => x.Message.ContactId == owner.Id && rows.Any(r => (r.Kind, r.Period, r.ContactId) == (x.Kind, x.Period, x.TaxpayerId))).Select(x => x.Message).ToArray();
            if (earlier.Any(x => SmsStatuses.IsQueued(x.Status))) throw Error(409, "tax_sms_pending", $"SMS o tym terminie do osoby {owner.Name} czeka jeszcze na wysłanie.");
            if (!message.Repeat && earlier.Any(x => x.Status != SmsStatuses.NotSent)) throw Error(409, "tax_sms_repeat", earlier.FirstOrDefault(x => x.IsPlanned) is { } planned
                ? $"SMS o tym terminie do osoby {owner.Name} jest już zaplanowany na {PolishTime.Local(planned.ScheduledAt!.Value):dd.MM.yyyy HH:mm}. Potwierdź wysłanie kolejnego."
                : $"SMS o tym terminie do osoby {owner.Name} już wysłano. Potwierdź ponowną wysyłkę.");
            if (created.Any(x => x.PhoneNumber == owner.Phone && x.Text == text)) throw Error(409, "tax_sms_same", "Dwie wiadomości mają ten sam numer i tę samą treść. Zostaw jedną.");
            await RefuseSame(owner.Phone!, text, message.SendAt, now, ct);
            var row = new TaxNotification
            {
                ContactId = owner.Id,
                Recipient = owner.Name.Length > 512 ? owner.Name[..512] : owner.Name,
                PhoneNumber = owner.Phone!,
                Text = text,
                Parts = (byte)SmsText.Measure(text).Parts,
                Provider = SmsFlyProvider.ProviderName,
                SenderName = sender!,
                CreatedAtUtc = now,
                StatusAtUtc = now,
                ActorId = actor.Id,
                ActorIssuerId = actor.Issuer,
                ActorName = actor.Name,
                ScheduledAtUtc = message.SendAt?.ToUniversalTime()
            };
            row.Deadlines.AddRange(rows.Select(x => new TaxNotificationDeadline { Kind = x.Kind, Period = x.Period, TaxpayerId = x.ContactId, Date = x.Date, Amount = x.Amount!.Value }));
            created.Add(row);
        }
        db.TaxNotifications.AddRange(created);
        await db.SaveChangesAsync(ct);
        int[] ids = [.. created.Select(x => x.Id)];
        foreach (var row in created) store.Audit(AuditRecord, row.Id, actor, null, Snapshot(row));
        store.Remember(AuditRecord, request.OperationId, hash, actor, ids);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [.. created.Select(x => Item(x, now))];
    }

    // Serwis pamięta odpowiedź 5 minut: takie samo zlecenie dostałoby starą odpowiedź zamiast wysyłki (ADR-105 §3.1 pkt 4 i 5).
    // Inna zaplanowana chwila to inne zapytanie, więc serwis go nie pomyli.
    private async Task RefuseSame(string phone, string text, DateTimeOffset? sendAt, DateTimeOffset now, CancellationToken ct)
    {
        var since = now - SmsSending.RemoteMemory;
        var recent = await db.TaxNotifications.AsNoTracking().Where(x => x.PhoneNumber == phone && (x.Status == SmsStatuses.Queued || x.Status == SmsStatuses.Sending || x.LastAttemptAtUtc > since))
            .Select(x => new { x.Text, x.LastAttemptAtUtc, x.ScheduledAtUtc }).ToListAsync(ct);
        var same = recent.Where(x => x.Text == text && x.ScheduledAtUtc == sendAt).ToArray();
        if (same.Length == 0) return;
        throw Error(409, "tax_sms_same", same.Max(x => x.LastAttemptAtUtc) is { } last
            ? $"Taką samą wiadomość na ten numer wysyłano przed chwilą. SMS-fly przyjmie ją ponownie dopiero po 5 minutach — spróbuj po {PolishTime.Local(last + SmsSending.RemoteMemory).AddMinutes(1):HH:mm}."
            : "Taka sama wiadomość na ten numer czeka już na wysłanie.");
    }

    // Odwołanie jest możliwe tylko, dopóki usługa nie zaczęła przekazywać wiadomości; potem SMS da się zatrzymać wyłącznie w koncie serwisu.
    public async Task<TaxSmsItem[]> Cancel(int id, VatEntryActor actor, CancellationToken ct)
    {
        var row = await db.TaxNotifications.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Error(404, "tax_sms_missing", "Nie ma takiego SMS-a.");
        const string late = "Tego SMS-a nie da się już odwołać w programie, bo został przekazany do SMS-fly. Zaplanowany możesz zatrzymać w koncie SMS-fly.";
        if (row.Status != SmsStatuses.Queued) throw Error(409, "tax_sms_not_queued", late);
        var (before, now) = (Snapshot(row), clock.GetUtcNow());
        (row.Status, row.StatusText, row.StatusAtUtc, row.NextAttemptAtUtc) = (SmsStatuses.NotSent, "Odwołano przed przekazaniem do SMS-fly.", now, null);
        new TaxItemStore(db, clock).Audit(AuditRecord, id, actor, before, Snapshot(row));
        // Wersja wiersza rozstrzyga, kto był pierwszy: odwołanie czy usługa Operations.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw Error(409, "tax_sms_not_queued", late); }
        return [Item(row, now)];
    }

    // --- Stany ---

    public static async Task<TaxSmsItem[]> States(CompanyDbContext db, int[] ids, DateTimeOffset now, CancellationToken ct) =>
        [.. (await db.TaxNotifications.AsNoTracking().Where(x => ids.Contains(x.Id)).OrderBy(x => x.Id).ToListAsync(ct)).Select(x => Item(x, now))];

    private static TaxSmsItem Item(TaxNotification x, DateTimeOffset now) => new(x.Id, x.ContactId, x.Recipient, x.Status, x.StatusText, x.CreatedAtUtc, x.StatusAtUtc, x.Parts, x.Cost, x.ActorName)
    { ScheduledAt = x.ScheduledAtUtc, IsPlanned = x.Status == SmsStatuses.Accepted && x.ScheduledAtUtc > now };

    private Task<List<RelatedSms>> Related(IEnumerable<int> periods, CancellationToken ct) => Related(db, periods, clock.GetUtcNow(), ct);

    private sealed record RelatedSms(string Kind, int Period, int? TaxpayerId, decimal Amount, TaxSmsItem Message);

    private static async Task<List<RelatedSms>> Related(CompanyDbContext db, IEnumerable<int> periods, DateTimeOffset now, CancellationToken ct)
    {
        var wanted = periods.Distinct().ToArray();
        return [.. (await (from d in db.TaxNotificationDeadlines.AsNoTracking()
                           join n in db.TaxNotifications.AsNoTracking() on d.NotificationId equals n.Id
                           where wanted.Contains(d.Period)
                           orderby n.Id
                           select new { Deadline = d, Message = n }).ToListAsync(ct)).Select(x => new RelatedSms(x.Deadline.Kind, x.Deadline.Period, x.Deadline.TaxpayerId, x.Deadline.Amount, Item(x.Message, now)))];
    }

    // Przy terminie: najnowszy SMS do każdego odbiorcy.
    internal static async Task<TaxDeadline[]> Attach(CompanyDbContext db, TaxDeadline[] deadlines, DateTimeOffset now, CancellationToken ct)
    {
        var sent = (await Related(db, deadlines.Select(x => x.Period), now, ct)).ToLookup(x => (x.Kind, x.Period, x.TaxpayerId));
        return sent.Count == 0 ? deadlines : [.. deadlines.Select(x => sent[(x.Kind, x.Period, x.ContactId)].ToArray() is { Length: > 0 } rows
            ? x with { Sms = [.. rows.GroupBy(r => r.Message.ContactId).Select(g => g.MaxBy(r => r.Message.Id)!).OrderBy(r => r.Message.ContactId).Select(r => new TaxDeadlineSms(r.Message, r.Amount))] } : x)];
    }

    // --- Usługa Operations ---

    public static readonly Guid ServiceActorId = new("0b8a3a52-5f0e-4a0e-9b0b-6a5e4b9d0f9a");
    public const string ServiceActorName = "VATowiec — wysyłka SMS";

    // Zmiana przebiegu wysyłki — tylko gdy wiadomość jest nadal w oczekiwanym stanie. false — nie zmieniono.
    public static async Task<bool> Update(CompanyDbContext db, TimeProvider clock, int id, string expected, Action<TaxNotification, DateTimeOffset> change, Guid issuer, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var row = await db.TaxNotifications.SingleOrDefaultAsync(x => x.Id == id && x.Status == expected, ct);
        if (row is null) return false;
        var before = Snapshot(row);
        var now = clock.GetUtcNow();
        change(row, now);
        // „W kolejce” obejmuje oba stany przed odpowiedzią, więc przejście między nimi nie jest dla użytkownika zmianą.
        if (row.Status != expected && !SmsStatuses.IsQueued(row.Status))
            db.DocumentChanges.Add(new DocumentChange(AuditRecord, id, ServiceActorId, issuer, ServiceActorName, now, $"sms-{id}", before, Snapshot(row)));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return false; }
        return true;
    }

    // Po odtworzeniu starszej kopii nie wiadomo, czy czekające wtedy wiadomości wyszły — nigdy nie wysyła się ich sama z siebie.
    public static async Task AfterRestore(CompanyDbContext db, TimeProvider clock, Guid issuer, CancellationToken ct)
    {
        foreach (var x in await db.TaxNotifications.AsNoTracking().Where(x => x.Status == SmsStatuses.Queued || x.Status == SmsStatuses.Sending).Select(x => new { x.Id, x.Status }).ToListAsync(ct))
            await Update(db, clock, x.Id, x.Status, (row, now) => (row.Status, row.StatusText, row.StatusAtUtc, row.NextAttemptAtUtc) =
                (SmsStatuses.Unknown, "Odtworzono kopię firmy — nie wiadomo, czy ten SMS wyszedł.", now, null), issuer, ct);
    }

    // Bez numeru telefonu i treści: są w samej wiadomości, a historia zmian ma szerszy odczyt.
    private static string Snapshot(TaxNotification x) => JsonSerializer.Serialize(new
    {
        x.ContactId,
        x.Recipient,
        x.Status,
        x.StatusCode,
        x.StatusText,
        x.Cost,
        x.ScheduledAtUtc,
        Deadlines = x.Deadlines.Count == 0 ? null : x.Deadlines.Select(d => new { d.Kind, d.Period, d.TaxpayerId, d.Date, d.Amount })
    }, Json);
}
