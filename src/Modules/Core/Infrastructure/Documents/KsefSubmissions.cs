using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-099 §4: zlecenia wysyłki faktur do KSeF. API sprawdza dokument i zapisuje gotowy plik; z KSeF łączy się wyłącznie usługa Operations, która zmienia
// stan wysyłki przez Update. Wynik nieustalony nigdy nie prowadzi do ponownego wysłania bez decyzji użytkownika.
public sealed class KsefSubmissions(CompanyDbContext db, TimeProvider clock)
{
    public const string AuditRecord = "KsefSubmission";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Treść dokumentu jest w KSeF albo właśnie tam trafia: czynna wysyłka i faktura przyjęta na produkcji, zanim dokument dostanie jej numer.
    private static readonly Expression<Func<KsefSubmission, bool>> Locking = x => x.Status == KsefSubmissionStatus.Ready || x.Status == KsefSubmissionStatus.Sending ||
        x.Status == KsefSubmissionStatus.Sent || x.Status == KsefSubmissionStatus.Accepted && x.Environment == KsefEnvironments.Production;

    public static async Task<HashSet<int>> Locked(CompanyDbContext db, IReadOnlyCollection<int> documents, CancellationToken ct) =>
        [.. await db.KsefSubmissions.AsNoTracking().Where(Locking).Where(x => x.DocumentId != null && documents.Contains(x.DocumentId.Value)).Select(x => x.DocumentId!.Value).Distinct().ToListAsync(ct)];

    public static async Task<bool> IsLocked(CompanyDbContext db, int documentId, CancellationToken ct) => (await Locked(db, [documentId], ct)).Count > 0;

    // NIP, na który program loguje się do KSeF: z profilu firmy, a bez niego z karty własnej firmy.
    public static async Task<string?> CompanyNip(CompanyDbContext db, CancellationToken ct) =>
        KsefSync.Nip(await db.CompanyProfiles.AsNoTracking().Select(x => x.Nip).SingleOrDefaultAsync(ct)) ??
        KsefSync.Nip(await db.Contractors.AsNoTracking().Where(x => x.Id == Contractor.OwnCompanyId).Select(x => x.TaxId).SingleOrDefaultAsync(ct));

    public static KsefSubmissionItem Item(KsefSubmission x, DateTimeOffset now) => new(x.Id, x.DocumentId, x.Environment, x.Status, x.InvoiceNumber, x.StatusCode, x.StatusText,
        x.KsefNumber, x.CreatedAtUtc, x.FinishedAtUtc, x.UpoSha256 is not null, CanClose(x, now));

    private static bool CanClose(KsefSubmission x, DateTimeOffset now) => x.Status == KsefSubmissionStatus.Ready ||
        x.Status is KsefSubmissionStatus.Sending or KsefSubmissionStatus.Sent && now - (x.StartedAtUtc ?? x.CreatedAtUtc) >= KsefSending.CloseAfter;

    // Najnowsza wysyłka każdego dokumentu.
    public async Task<KsefSubmissionItem[]> Latest(int[] documents, CancellationToken ct)
    {
        var ids = await db.KsefSubmissions.AsNoTracking().Where(x => x.DocumentId != null && documents.Contains(x.DocumentId.Value)).GroupBy(x => x.DocumentId).Select(x => x.Max(s => s.Id)).ToListAsync(ct);
        // Plik zostaje w bazie — do stanu wysyłki nie jest potrzebny.
        var rows = await db.KsefSubmissions.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new
        {
            x.Id,
            x.DocumentId,
            x.Environment,
            x.Status,
            x.InvoiceNumber,
            x.StatusCode,
            x.StatusText,
            x.KsefNumber,
            x.CreatedAtUtc,
            x.StartedAtUtc,
            x.FinishedAtUtc,
            HasUpo = x.UpoSha256 != null
        }).ToListAsync(ct);
        var now = clock.GetUtcNow();
        return [.. rows.Select(x => new KsefSubmissionItem(x.Id, x.DocumentId, x.Environment, x.Status, x.InvoiceNumber, x.StatusCode, x.StatusText, x.KsefNumber, x.CreatedAtUtc, x.FinishedAtUtc, x.HasUpo,
            CanClose(new KsefSubmission { Status = x.Status, StartedAtUtc = x.StartedAtUtc, CreatedAtUtc = x.CreatedAtUtc }, now)))];
    }

    public sealed record UpoFile(string? KsefNumber, short Year, byte[] Sha256);

    public Task<UpoFile?> Upo(int id, CancellationToken ct) => db.KsefSubmissions.AsNoTracking().Where(x => x.Id == id && x.UpoYear != null && x.UpoSha256 != null)
        .Select(x => new UpoFile(x.KsefNumber, x.UpoYear!.Value, x.UpoSha256!)).SingleOrDefaultAsync(ct);

    private sealed record Checked(KsefSendRow Row, byte[]? Xml);

    public async Task<KsefSendPreview> Preview(int[] documents, CancellationToken ct)
    {
        var config = await db.KsefConfigurations.AsNoTracking().SingleOrDefaultAsync(ct);
        var environment = config?.Environment ?? KsefEnvironments.Production;
        var problem = Problem(config);
        return new(environment, problem, Notes(environment), problem is not null ? [] : [.. (await Check(documents, ct)).Select(x => x.Row)]);
    }

    private static string? Problem(KsefConfiguration? config) => config is not { SendingEnabled: true }
        ? "Wysyłka faktur do KSeF jest w tej firmie wyłączona. Włącz ją w Ustawieniach firmy → Integracje zewnętrzne → KSeF."
        : !config.CanLogIn ? "Firma nie ma certyfikatu ani tokenu KSeF. Dodaj go w Ustawieniach firmy → Integracje zewnętrzne → KSeF." : null;

    private static string[] Notes(string environment) => environment == KsefEnvironments.Production ? []
        : [$"Środowisko {KsefText.Environment(environment)} służy tylko do prób: faktura nie ma skutków prawnych, a dokument nie dostanie numeru KSeF. " +
            "Dane z faktury mogą tam zobaczyć inne osoby — nie wysyłaj prawdziwych danych kontrahentów."];

    // Zapisuje wysyłki dokumentów bez przeszkód; pozostałe wracają z powodem.
    public async Task<KsefSendPreview> Create(KsefSendRequest request, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        var config = await db.KsefConfigurations.AsNoTracking().SingleOrDefaultAsync(ct);
        if (Problem(config) is { } problem) throw new VatEntryException(409, "ksef_sending_unavailable", problem);
        if (config!.Environment != request.Environment)
            throw new VatEntryException(409, "ksef_environment_changed", "Środowisko KSeF zmieniło się od sprawdzenia — sprawdź dokumenty ponownie.");
        var now = clock.GetUtcNow();
        var rows = new List<KsefSendRow>();
        var created = new List<(int Index, KsefSubmission Submission)>();
        var versions = request.Items.ToDictionary(x => x.DocumentId, x => x.RowVersion);
        foreach (var x in await Check([.. versions.Keys], ct))
        {
            var row = x.Row;
            if (row.Problem is null && row.RowVersion != versions[row.DocumentId]) row = row with { Problem = "Dokument zmienił się od sprawdzenia — sprawdź go ponownie." };
            rows.Add(row);
            if (row.Problem is not null) continue;
            var submission = new KsefSubmission
            {
                DocumentId = row.DocumentId,
                Environment = config.Environment,
                InvoiceNumber = row.Number,
                Content = x.Xml!,
                ContentHash = KsefSending.Hash(x.Xml!),
                CreatedAtUtc = now,
                ActorId = actor.Id,
                ActorIssuerId = actor.Issuer,
                ActorName = actor.Name
            };
            db.KsefSubmissions.Add(submission);
            created.Add((rows.Count - 1, submission));
        }
        await db.SaveChangesAsync(ct);
        foreach (var (index, submission) in created)
        {
            Audit(submission, null, actor);
            rows[index] = rows[index] with { Submission = Item(submission, now) };
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(config.Environment, null, Notes(config.Environment), [.. rows]);
    }

    private async Task<List<Checked>> Check(int[] documents, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = PolishTime.Date(now);
        var nip = await CompanyNip(db, ct);
        var validNip = nip is not null && new PolishNipChecksum().IsValid(nip);
        var latest = (await Latest(documents, ct)).ToDictionary(x => x.DocumentId!.Value);
        var locked = await Locked(db, documents, ct);
        var rows = await db.Documents.AsNoTracking().Where(x => documents.Contains(x.Id)).Select(x => new
        {
            x.Id,
            x.Number,
            x.NumberNormalized,
            x.KsefNumber,
            x.Attention,
            x.AuthorContractorId,
            x.IssueDate,
            x.TotalAmount,
            x.RowVersion,
            Kind = db.DocumentKinds.Where(k => k.Id == x.DocumentKindId).Select(k => new { k.Direction, k.InvoiceKind }).First(),
            Buyer = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == VatRegisterImporter.BuyerRole).OrderBy(p => p.Id)
                .Select(p => CompanyDbContext.ContractorNameOn(p.ContractorId, x.IssueDate)).FirstOrDefault(),
            Seller = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == VatRegisterImporter.SellerRole).Select(p => (int?)p.ContractorId).FirstOrDefault(),
            Footer = db.DocumentVatSummaries.Any(s => s.DocumentId == x.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == x.Id).Sum(s => (s.NetAmount ?? 0) + (s.VatAmount ?? 0)) : (decimal?)null
        }).ToDictionaryAsync(x => x.Id, ct);
        var repeated = rows.Values.Where(x => x.NumberNormalized is not null).GroupBy(x => x.NumberNormalized).Where(x => x.Count() > 1).SelectMany(x => x.Select(d => d.Id)).ToHashSet();
        var result = new List<Checked>();
        foreach (var id in documents)
        {
            if (!rows.TryGetValue(id, out var d))
            {
                result.Add(new(new(id, null, null, "", "Nie znaleziono dokumentu w tej firmie.", [], null), null));
                continue;
            }
            var submission = latest.GetValueOrDefault(id);
            Checked Refuse(string problem) => new(new(id, d.Number, d.Buyer, Convert.ToBase64String(d.RowVersion), problem, [], submission), null);
            if (d.Kind.Direction != DocumentDirection.Sale) { result.Add(Refuse("Do KSeF wysyła się tylko własne faktury sprzedaży.")); continue; }
            if (!string.IsNullOrWhiteSpace(d.KsefNumber)) { result.Add(Refuse("Faktura ma już numer KSeF.")); continue; }
            if (locked.Contains(id))
            {
                result.Add(Refuse(submission is { Status: KsefSubmissionStatus.Accepted } ? "Faktura jest już w KSeF — powiąż ją z dokumentem na ekranie „Faktury z KSeF”." : "Faktura jest już wysyłana."));
                continue;
            }
            if (d.AuthorContractorId is not (null or Contractor.OwnCompanyId) || d.Seller is not (null or Contractor.OwnCompanyId)) { result.Add(Refuse("Tę fakturę wystawiła inna firma — wysyła ją jej wystawca.")); continue; }
            if (d.Attention is not null) { result.Add(Refuse("Dokument ma oznaczenie „Wymaga uwagi” — najpierw popraw go i usuń oznaczenie.")); continue; }
            if (d.IssueDate > today) { result.Add(Refuse("Data wystawienia jest późniejsza niż dzisiejsza — KSeF takiej faktury nie przyjmie.")); continue; }
            if (!validNip) { result.Add(Refuse("Firma nie ma poprawnego numeru NIP — uzupełnij go na karcie swojej firmy.")); continue; }
            if (repeated.Contains(id)) { result.Add(Refuse("Zaznaczono kilka faktur o tym samym numerze.")); continue; }
            if ((await KsefDocumentLinks.Find(db, ct, id)).FirstOrDefault() is { } known) { result.Add(Refuse($"Faktura o tym numerze jest już w KSeF ({known.KsefNumber}) — powiąż ją z dokumentem na ekranie „Faktury z KSeF”.")); continue; }
            var built = await DocumentFaSource.Build(db, id, now, ct);
            if (built?.Xml is not { } xml)
            {
                var problems = built?.Problems ?? [];
                result.Add(Refuse("Brakuje danych: " + string.Join("; ", problems.Take(5)) + (problems.Count > 5 ? $" (i {problems.Count - 5} więcej)" : "")));
                continue;
            }
            if (xml.Length > KsefSending.MaxInvoiceBytes) { result.Add(Refuse("Plik faktury jest większy niż 1 MB — KSeF takiej faktury nie przyjmie.")); continue; }
            if (KsefSending.Read(xml)?.Seller.TaxId != nip) { result.Add(Refuse("NIP sprzedawcy na fakturze jest inny niż NIP firmy w ustawieniach.")); continue; }
            var warnings = new List<string>();
            if (d.IssueDate < today)
                warnings.Add($"Data wystawienia ({d.IssueDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}) jest wcześniejsza niż dzisiejsza — KSeF oznaczy fakturę jako wystawioną poza systemem (offline). " +
                    "Taką fakturę przesyła się najpóźniej następnego dnia roboczego po wystawieniu.");
            if (d.Kind.InvoiceKind is "VAT" or "UPR" && d.Footer is { } footer && footer != d.TotalAmount)
                warnings.Add($"Wartość brutto ({Amount(d.TotalAmount)}) różni się od sumy podsumowania VAT ({Amount(footer)}).");
            if (await Corrected(id, warnings, ct) is { } pending) { result.Add(Refuse(pending)); continue; }
            result.Add(new(new(id, d.Number, d.Buyer, Convert.ToBase64String(d.RowVersion), null, [.. warnings], submission), xml));
        }
        return result;
    }

    // Faktura korygująca wskazuje pierwotną numerem KSeF — wysłana przed nią straciłaby to wskazanie.
    private async Task<string?> Corrected(int documentId, List<string> warnings, CancellationToken ct)
    {
        var originals = await (from r in db.DocumentRelations.AsNoTracking()
                               join k in db.DocumentRelationKinds on r.RelationKindId equals k.Id
                               where r.DocumentId == documentId && k.Code == "COR"
                               select new
                               {
                                   r.RelatedDocumentId,
                                   Number = r.RelatedNumber ?? db.Documents.Where(d => d.Id == r.RelatedDocumentId).Select(d => d.Number).FirstOrDefault(),
                                   KsefNumber = r.RelatedKsefNumber ?? db.Documents.Where(d => d.Id == r.RelatedDocumentId).Select(d => d.KsefNumber).FirstOrDefault()
                               }).ToListAsync(ct);
        var sending = await Locked(db, [.. originals.Where(x => x.KsefNumber is null).Select(x => x.RelatedDocumentId).OfType<int>()], ct);
        foreach (var x in originals.Where(x => string.IsNullOrWhiteSpace(x.KsefNumber)))
        {
            if (x.RelatedDocumentId is { } id && sending.Contains(id)) return $"Faktura korygowana {x.Number} jest właśnie wysyłana do KSeF — poczekaj, aż dostanie numer.";
            warnings.Add($"Faktura korygowana {x.Number} nie ma numeru KSeF — korekta wskaże ją jako wystawioną poza KSeF.");
        }
        return null;
    }

    private static string Amount(decimal? value) => value?.ToString("N2", CultureInfo.GetCultureInfo("pl-PL")) ?? "brak";

    // Anulowanie wysyłki, która jeszcze nie ruszyła, albo zakończenie takiej, której wyniku nie da się ustalić — z opisem użytkownika.
    public async Task<KsefSubmissionItem> Close(int id, string? reason, VatEntryActor actor, CancellationToken ct)
    {
        var row = await db.KsefSubmissions.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new VatEntryException(404, "ksef_submission_missing", "Nie znaleziono tej wysyłki.");
        var now = clock.GetUtcNow();
        if (!KsefSubmissionStatus.Active.Contains(row.Status)) throw new VatEntryException(409, "ksef_submission_finished", "Ta wysyłka jest już zakończona. Odśwież stan.");
        if (!CanClose(row, now)) throw new VatEntryException(409, "ksef_submission_running", "Faktura jest w trakcie wysyłania. Program sam ustali wynik — zwykle w kilka minut.");
        var text = reason?.Trim();
        if (row.Status != KsefSubmissionStatus.Ready && text is not { Length: >= 5 and <= 900 })
            throw new VatEntryException(400, "ksef_submission_reason", "Opisz, jak ustalono, że faktury nie ma w KSeF (od 5 do 900 znaków).");
        var before = Snapshot(row);
        (row.Status, row.FinishedAtUtc, row.NextAttemptAtUtc) = (KsefSubmissionStatus.Cancelled, now, null);
        row.StatusText = text is { Length: > 0 } ? text.Length > 900 ? text[..900] : text : "Anulowano przed wysłaniem.";
        Audit(row, before, actor);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new VatEntryException(409, "ksef_submission_running", "Wysyłka właśnie się zmieniła. Odśwież stan."); }
        return Item(row, now);
    }

    // Zmiana stanu przez usługę Operations — tylko gdy wysyłka jest nadal w oczekiwanym stanie (użytkownik mógł ją zakończyć). false — nie zmieniono.
    public async Task<bool> Update(int id, string expected, Action<KsefSubmission, DateTimeOffset> change, Guid issuer, CancellationToken ct, bool addToInbox = false)
    {
        db.ChangeTracker.Clear();
        var row = await db.KsefSubmissions.SingleOrDefaultAsync(x => x.Id == id && x.Status == expected, ct);
        if (row is null) return false;
        var before = Snapshot(row);
        var now = clock.GetUtcNow();
        change(row, now);
        if (row.StatusText?.Length > 1000) row.StatusText = row.StatusText[..1000];
        if (row.Status != expected && !KsefSubmissionStatus.Active.Contains(row.Status))
        {
            row.FinishedAtUtc = now;
            Audit(row, before, new(ServiceActorId, issuer, ServiceActorName, $"ksef-send-{id}"));
        }
        if (addToInbox && row is { Status: KsefSubmissionStatus.Accepted, KsefNumber: { } number } && !await db.KsefInvoices.AnyAsync(x => x.KsefNumber == number && x.Role == KsefRoles.Seller, ct))
            db.KsefInvoices.Add(KsefSync.ToInvoice(KsefSending.Metadata(row.Content, number, row.AcquiredAtUtc), KsefRoles.Seller, row.Content, null));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return false; }
        return true;
    }

    public static readonly Guid ServiceActorId = new("0b8a3a52-5f0e-4a0e-9b0b-6a5e4b9d0f99");
    public const string ServiceActorName = "VATowiec — wysyłka do KSeF";

    private static string Snapshot(KsefSubmission x) => JsonSerializer.Serialize(new { x.DocumentId, x.Environment, x.Status, x.InvoiceNumber, x.ContentHash, x.SessionReference, x.InvoiceReference, x.StatusCode, x.StatusText, x.KsefNumber }, Json);

    private void Audit(KsefSubmission row, string? before, VatEntryActor actor) =>
        db.DocumentChanges.Add(new DocumentChange(AuditRecord, row.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, Snapshot(row)));
}
