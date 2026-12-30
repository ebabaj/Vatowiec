using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-104 §4.1, ADR-105 §3.3: dostawca wysyłki SMS. Decyzje (kto, co i czy w ogóle wysłać) są poza nim.
public interface ISmsProvider
{
    string Name { get; }
    Task<SmsAvailability> CheckAsync(CancellationToken ct);
    Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken ct);
}

// Dostawca internetowy: rozpoznaje powtórzone zapytanie po jego treści i wie, czy SMS doręczono.
public interface ISmsGatewayProvider : ISmsProvider
{
    // SHA-256 dokładnie tego zapytania, które wyśle SendAsync.
    byte[] RequestHash(SmsMessage message);
    Task<SmsDeliveryResult> GetStatusAsync(string providerMessageId, CancellationToken ct);
}

// PhoneNumberE164 — z „+”. Treść nie trafia do logów (ToString bez danych).
// StartAt — chwila, w której dostawca ma wysłać SMS; puste — od razu.
public sealed record SmsMessage(string PhoneNumberE164, string Text, DateTimeOffset? StartAt = null) { public override string ToString() => nameof(SmsMessage); }

public enum SmsReadiness { Ready, Unreachable, NotPermitted }
public sealed record SmsAvailability(SmsReadiness Readiness, string? Problem, decimal? Balance = null, string[]? Senders = null, decimal? PartPrice = null);

// Rejected — dostawca odmówił, nic nie wysłano. NotSent — zapytanie nie opuściło komputera. Failed — nie doręczono. Unknown — SMS mógł wyjść.
public enum SmsSendState { Rejected, NotSent, Accepted, Sent, Delivered, Failed, Unknown }
public sealed record SmsSendResult(SmsSendState State, string? ProviderMessageId, string? ErrorCode, decimal? Cost = null);

// State null — stanu nie odczytano (ErrorCode mówi dlaczego). At — chwila podana przez dostawcę.
public sealed record SmsDeliveryResult(SmsSendState? State, string? Code, DateTimeOffset? At, string? ErrorCode = null);

public static class SmsSending
{
    // Serwis pamięta odpowiedź 5 minut, ale nie mówi, od kiedy je liczy — stąd zapas (ADR-105 §3.1 pkt 2).
    public static readonly TimeSpan RepeatFor = TimeSpan.FromMinutes(3), RepeatDelay = TimeSpan.FromSeconds(30), RemoteMemory = TimeSpan.FromMinutes(5);
    // Zlecenie, którego usługa nie zaczęła wysyłać (np. była wyłączona), nie może wyjść niespodziewanie po wielu godzinach.
    public static readonly TimeSpan QueueFor = TimeSpan.FromHours(1), OfflineDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan ConfirmFor = TimeSpan.FromHours(48);

    // Przed zaplanowaną chwilą pytamy rzadko — tylko po to, żeby zauważyć zatrzymanie w koncie serwisu.
    public static readonly TimeSpan PlannedCheck = TimeSpan.FromHours(6);

    // Pytania o stan: po 30 s, 2 min i 10 min od przyjęcia albo od zaplanowanej chwili, potem co 30 min; null — koniec pytania.
    public static DateTimeOffset? NextCheck(DateTimeOffset accepted, DateTimeOffset now, DateTimeOffset? scheduled = null)
    {
        if (scheduled is { } start && start > accepted)
        {
            accepted = start;
            if (now + PlannedCheck < start) return now + PlannedCheck;
        }
        if (now - accepted >= ConfirmFor) return null;
        foreach (var after in new[] { TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10) })
            if (accepted + after > now) return accepted + after;
        return now + TimeSpan.FromMinutes(30);
    }
}

// ADR-104 §5: które terminy można zgłosić właścicielowi i jaką treścią. Kwoty i dni pochodzą wyłącznie z kalendarza terminów.
public static class TaxSmsComposer
{
    public static bool IsOwnTax(string? kind) => kind is TaxDeadlineKinds.IncomeTax or TaxDeadlineKinds.LumpSum;

    // Dlaczego o tym terminie nie da się wysłać SMS-a; null — można.
    public static string? Problem(TaxDeadline x)
    {
        var reason = !IsOwnTax(x.Kind) && x.Kind != TaxDeadlineKinds.VatPayment ? "SMS dotyczy tylko zaliczki na podatek dochodowy, ryczałtu i wpłaty VAT."
            : !x.IsPending ? "Termin jest już zrobiony."
            : x.Amount is null ? x.Note ?? "Kwoty jeszcze nie wiadomo."
            : x.Amount <= 0 ? "Nie ma nic do zapłaty."
            : null;
        return reason is null ? null : $"{x.Title}, {x.PeriodName} — {reason}";
    }

    // Dane szablonu: teksty już w zapisie wybranym przez firmę. Kwot się tu nie liczy ani nie zaokrągla. null — nie ma o czym pisać.
    public static SmsTemplateData? Data(string company, string recipient, IReadOnlyCollection<TaxDeadline> deadlines, IReadOnlyCollection<SmsItem> items, string? dateFormat, IReadOnlyCollection<TaxSmsValue> values)
    {
        if (deadlines.Count == 0) return null;
        var rows = deadlines.OrderBy(x => x.Date).ThenBy(x => x.Kind == TaxDeadlineKinds.VatPayment).Select(x => (Code: SmsItems.CodeOf(x.Kind),
            Due: new SmsTemplateDue(Item(items, x.Kind).Name, SmsItems.Amount(Item(items, x.Kind), x.Amount!.Value), Period(x), SmsDates.Format(x.Date, dateFormat)))).ToArray();
        var periods = rows.Select(x => x.Due.Period).Distinct().ToArray();
        // Skrót „vat” wskazuje jedną należność; przy dwóch okresach nie wiadomo którą, więc szablon musi użyć listy „naleznosci”.
        return new(company, recipient, periods.Length == 1 ? periods[0] : null, SmsDates.Format(deadlines.Min(x => x.Date), dateFormat), [.. rows.Select(x => x.Due)],
            [.. SmsItems.BuiltIn.Select(x => new SmsTemplateVariable(x.Code, items.FirstOrDefault(i => i.Code == x.Code)?.Name ?? x.Name, rows.Where(r => r.Code == x.Code).ToArray() is [var only] ? only.Due : null, null)),
             .. items.Where(x => !SmsItems.IsBuiltIn(x.Code)).Select(x => new SmsTemplateVariable(x.Code, x.Name, null, Value(x, values.FirstOrDefault(v => v.Code == x.Code), dateFormat)))]);
    }

    public static SmsItem Item(IReadOnlyCollection<SmsItem> items, string kind) => items.FirstOrDefault(x => x.Code == SmsItems.CodeOf(kind)) ?? SmsItems.BuiltIn.Single(x => x.Code == SmsItems.CodeOf(kind));

    // Wartość wpisana przez operatora, w zapisie tej zmiennej; null — nie podano.
    private static string? Value(SmsItem x, TaxSmsValue? value, string? dateFormat) => value is null ? null : x.Type switch
    {
        SmsItemTypes.Text => string.IsNullOrWhiteSpace(value.Text) ? null : value.Text.Trim(),
        SmsItemTypes.Date => value.Date is { } date ? SmsDates.Format(date, dateFormat) : null,
        _ => value.Amount is { } amount ? SmsItems.Amount(x, amount) : null
    };

    private static string Period(TaxDeadline x) => x.PeriodName.Contains("kwartał", StringComparison.Ordinal) ? $"{(x.Period % 100 + 2) / 3} kw. {x.Period / 100}" : $"{x.Period % 100:00}.{x.Period / 100}";
}

// ADR-105 §10: dane szablonu SMS. Nazwy zmiennych w szablonie (firma, wlasciciel, okres, termin, naleznosci, pit, ryczalt, vat; pola nazwa, kwota, okres, termin)
// są kontraktem z szablonami firm: dodawaj nowe, istniejących nie zmieniaj.
public sealed record SmsTemplateDue(string Name, string Amount, string Period, string Date);

// Due — należność programu, Value — własna zmienna. Oba puste — w tym SMS-ie nie ma tej wartości.
public sealed record SmsTemplateVariable(string Code, string Name, SmsTemplateDue? Due, string? Value);

public sealed record SmsTemplateData(string Company, string Recipient, string? Period, string Date, SmsTemplateDue[] Dues, SmsTemplateVariable[] Variables);
