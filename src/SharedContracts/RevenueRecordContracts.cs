using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-085 §3: ewidencja przychodów podatnika na ryczałcie (doc.RevenueEntries).

// Kwota przychodu według stawki ryczałtu; przy korektach może być ujemna.
public sealed record LumpSumAmount(decimal Rate, decimal Amount)
{
    // Sumy według stawek, od najwyższej (kolejność kolumn wzoru ewidencji).
    public static LumpSumAmount[] Sum(IEnumerable<LumpSumAmount> amounts) =>
        [.. amounts.GroupBy(x => x.Rate).OrderByDescending(x => x.Key).Select(g => new LumpSumAmount(g.Key, g.Sum(x => x.Amount)))];

    public static LumpSumAmount[] Subtract(IEnumerable<LumpSumAmount> from, IEnumerable<LumpSumAmount> amounts) =>
        Sum(from.Concat(amounts.Select(x => x with { Amount = -x.Amount })));
}

// Wzór ewidencji przychodów: numery kolumn od pierwszego roku obowiązywania. OutsideTotal — stawki, których wzór nie wlicza do „Ogółem”
// (do 2020 r. odpłatne zbycie składników majątku, 10%).
public sealed record RevenueLayout(int FromYear, string Source, IReadOnlyDictionary<decimal, int> Rates, int? KsefNumberColumn, int ProofNumberColumn,
    int? CounterpartyIdColumn, int TotalColumn, int NotesColumn, params decimal[] OutsideTotal);

// Stawki obowiązujące w okresie podają zestawy reguł (ADR-086, TaxRuleBook); tu są wzory ewidencji i kolumny programu.
public static class RevenueRecordRules
{
    // Program zna reguły i wzory od 2018 r.
    public const int FirstPeriod = 201801;

    public static readonly RevenueLayout[] Layouts =
    [
        // Rozporządzenie MF z 17.12.2002 r. (Dz.U. 2002 nr 219 poz. 1836, t.j. Dz.U. 2014 poz. 701).
        new(2003, "Dz.U. 2014 poz. 701", new Dictionary<decimal, int> { [20] = 5, [17] = 6, [8.5m] = 7, [5.5m] = 8, [3] = 9, [10] = 11 }, null, 4, null, 10, 12, 10),
        new(2021, "Dz.U. 2020 poz. 2389", new Dictionary<decimal, int> { [17] = 5, [15] = 6, [12.5m] = 7, [10] = 8, [8.5m] = 9, [5.5m] = 10, [3] = 11 }, null, 4, null, 12, 13),
        new(2022, "Dz.U. 2021 poz. 2414", new Dictionary<decimal, int> { [17] = 5, [15] = 6, [14] = 7, [12.5m] = 8, [12] = 9, [10] = 10, [8.5m] = 11, [5.5m] = 12, [3] = 13 }, null, 4, null, 14, 15),
        new(2026, "Dz.U. 2025 poz. 1294", new Dictionary<decimal, int> { [17] = 7, [15] = 8, [14] = 9, [12.5m] = 10, [12] = 11, [10] = 12, [8.5m] = 13, [5.5m] = 14, [3] = 15 }, 4, 5, 6, 16, 17)
    ];

    public static RevenueLayout LayoutFor(int year) => Layouts.Last(x => x.FromYear <= year || x == Layouts[0]);

    // Stawki z własną kolumną w tabelach i formularzach programu; pozostałe (np. wprowadzone później przepisami) są w kolumnie „Inne stawki”.
    public static readonly decimal[] Rates = [20, 17, 15, 14, 12.5m, 12, 10, 8.5m, 5.5m, 3];

    // Kolumny stawek w tabelach i formularzach programu, np. „Rate85” — 8,5%.
    public static readonly IReadOnlyDictionary<string, decimal> RateColumns = Rates.ToDictionary(x => "Rate" + (x * 10).ToString("0", CultureInfo.InvariantCulture));

    public const string OtherRates = "OtherRates";

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    // Postać stawki; czy obowiązuje w okresie — sprawdza serwer w regułach okresu.
    public static bool IsRate(decimal rate) => rate is > 0 and < 100 && decimal.Round(rate, 2) == rate;

    public static string RateText(decimal rate) => rate.ToString("0.##", Polish) + "%";

    public static string RatesText(IEnumerable<decimal> rates) => string.Join(", ", rates.Distinct().OrderDescending().Select(RateText));

    // Stawka wpisana przez użytkownika: „4”, „4%”, „8,5 %”.
    public static decimal? ParseRate(string? text) =>
        decimal.TryParse((text ?? "").Replace("%", "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) && IsRate(rate) ? rate : null;

    // Kolumna „Inne stawki”: „4%: 1 200,00; 2,5%: 300,00”.
    public static string? OtherRatesText(IEnumerable<LumpSumAmount>? amounts) =>
        (amounts ?? []).Where(x => !Rates.Contains(x.Rate) && x.Amount != 0).OrderByDescending(x => x.Rate).Select(x => $"{RateText(x.Rate)}: {x.Amount.ToString("#,##0.00", Polish)}").ToArray()
            is { Length: > 0 } list ? string.Join("; ", list) : null;

    public static LumpSumAmount[] ParseOtherRates(string? text)
    {
        var result = new List<LumpSumAmount>();
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split(':', StringSplitOptions.TrimEntries) is not [var name, var value] || ParseRate(name) is not { } rate
                || !decimal.TryParse(string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount))
                throw new ArgumentException("Inne stawki: wpisz stawkę i kwotę, np. 4%: 1 200,00; kolejne rozdziel średnikiem.");
            if (Rates.Contains(rate)) throw new ArgumentException($"Inne stawki: stawka {RateText(rate)} ma własną kolumnę.");
            if (result.Any(x => x.Rate == rate)) throw new ArgumentException($"Inne stawki: stawka {RateText(rate)} jest wpisana dwa razy.");
            result.Add(new(rate, amount));
        }
        return [.. result];
    }

    // Stawki wpisu, których nie ma w regułach okresu — treść błędu albo null.
    public static string? Problem(TaxRuleBook book, int period, IEnumerable<LumpSumAmount>? amounts)
    {
        var used = (amounts ?? []).Where(x => x.Amount != 0).Select(x => x.Rate).Distinct().ToArray();
        if (used.Length == 0) return null;
        if (book.For(IncomeTaxForms.LumpSum, period) is not { } rules)
            return $"Nie ma reguł ryczałtu na {ClosedPeriodAreas.Month(period)} — zestaw dodaje administrator (Ustawienia instalacji → Reguły podatkowe).";
        if (used.Where(x => rules.Rates.Any(r => r.Rate == x && !r.Evidence)).ToArray() is { Length: > 0 } separate)
            return $"Przychody ze stawką {RatesText(separate)} mają osobną ewidencję sprzedaży (art. 15 ust. 8 ustawy o ryczałcie), której program nie prowadzi.";
        return used.Where(x => rules.Rates.All(r => r.Rate != x)).ToArray() is { Length: > 0 } unknown
            ? $"Stawki {RatesText(unknown)} nie ma w regułach na {ClosedPeriodAreas.Month(period)}. Obowiązują: {RatesText(rules.Rates.Where(x => x.Evidence).Select(x => x.Rate))}." : null;
    }

    // Forma, przy której firma prowadzi ewidencję przychodów.
    public static bool KeepsRecords(string? form) => form == IncomeTaxForms.LumpSum;
}

// Wiersz ewidencji: data wpisu (kolumna 2), data uzyskania przychodu (3), numer KSeF (4), numer dowodu (5), identyfikator
// kontrahenta (6), kwoty według stawek (7–15) i uwagi (17); ogółem (16) liczy program. Numery kolumn — wzór od 2026 r.
public sealed record RevenueEntryDraft(int Period, DateOnly? RevenueDate, LumpSumAmount[]? Amounts, DateOnly? EntryDate = null,
    string? EntryKind = KpirEntryKinds.Regular, string? KsefNumber = null, string? ProofNumber = null, string? CounterpartyTaxId = null, string? Notes = null,
    string? CounterpartyCountryCode = null)
{
    public decimal Total => (Amounts ?? []).Sum(x => x.Amount);

    public decimal? Amount(decimal rate) => Amounts?.FirstOrDefault(x => x.Rate == rate)?.Amount;

    public RevenueEntryDraft WithAmount(decimal rate, decimal? value) => this with
    {
        Amounts = [.. (Amounts ?? []).Where(x => x.Rate != rate).Concat(value is { } v ? [new LumpSumAmount(rate, v)] : []).OrderByDescending(x => x.Rate)]
    };

    // Zastępuje kwoty w stawkach bez własnej kolumny.
    public RevenueEntryDraft WithOtherRates(string? text) => this with
    {
        Amounts = [.. (Amounts ?? []).Where(x => RevenueRecordRules.Rates.Contains(x.Rate)).Concat(RevenueRecordRules.ParseOtherRates(text)).OrderByDescending(x => x.Rate)]
    };

    public Dictionary<string, string[]> Validate(string prefix = "")
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(Period)) errors[prefix + "Period"] = ["Miesiąc ewidencji, np. 01.2026."];
        else if (Period < RevenueRecordRules.FirstPeriod)
            errors[prefix + "Period"] = [$"Program prowadzi ewidencję przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}."];
        if (RevenueDate is null) errors[prefix + "RevenueDate"] = ["Podaj datę uzyskania przychodu."];
        if (EntryKind is null || !KpirEntryKinds.All.Contains(EntryKind)) errors[prefix + "EntryKind"] = ["Rodzaj wpisu: zwykły, korekta albo ręczny."];
        foreach (var (name, value, max) in new[] { ("KsefNumber", KsefNumber, 64), ("ProofNumber", ProofNumber, 256), ("CounterpartyTaxId", CounterpartyTaxId, 100), ("Notes", Notes, 2000) })
            if (value?.Length > max) errors[prefix + name] = [$"Najwyżej {max} znaków."];
        if (!CounterpartyCountries.IsValid(CounterpartyCountryCode)) errors[prefix + "CounterpartyCountryCode"] = [CounterpartyCountries.Error];
        if (string.IsNullOrWhiteSpace(ProofNumber)) errors[prefix + "ProofNumber"] = ["Podaj numer dowodu, z którego wynika przychód."];
        var amounts = Amounts ?? [];
        if (amounts.Any(x => x is null) || amounts.GroupBy(x => x.Rate).Any(g => g.Count() > 1) || amounts.Any(x => !RevenueRecordRules.IsRate(x.Rate)))
            errors[prefix + "Amounts"] = ["Kwoty według stawek ryczałtu (od 0 do 100%), każda stawka najwyżej raz."];
        else if (amounts.Any(x => decimal.Round(x.Amount, 2) != x.Amount || Math.Abs(x.Amount) >= 10_000_000_000_000m))
            errors[prefix + "Amounts"] = ["Kwota z dokładnością do grosza."];
        else if (amounts.All(x => x.Amount == 0)) errors[prefix + "Amounts"] = ["Wpis bez żadnej kwoty."];
        return errors;
    }
}

public sealed record RevenueEntryItem(int Id, int? DocumentId, RevenueEntryDraft Entry, string RowVersion, int Lp = 0, string? DocumentKind = null);

// Propozycja „Do ewidencji” (nic nie zapisuje). Blocking — uwagi wstrzymujące zapis propozycji, Info — przypomnienia,
// DefaultRate — stawka podstawowa firmy, gdy użyto jej dla którejś pozycji.
public sealed record RevenueProposal(int DocumentId, string DocumentRowVersion, RevenueEntryDraft[] Entries, string[] Blocking, string[] Info, decimal? DefaultRate = null);

public sealed record RevenueSaveRequest(Guid OperationId, string DocumentRowVersion, RevenueEntryDraft[] Entries);

// Wpis bez dokumentu: raport kasy, dowód wewnętrzny.
public sealed record RevenueCreateRequest(Guid OperationId, RevenueEntryDraft Entry);

public sealed record RevenueUpdateRequest(string RowVersion, RevenueEntryDraft Entry);

// Wpisy dokumentu i czy firma w jego miesiącu prowadzi ewidencję przychodów (forma „ryczałt”).
public sealed record RevenueDocumentEntries(int DocumentId, RevenueEntryItem[] Entries, bool KeepsRecords = false);

public sealed record RevenueMonthResponse(int Period, RevenueEntryItem[] Entries, LumpSumAmount[] Month, LumpSumAmount[] YearToDate, string? IncomeTaxForm,
    string? Notice, int To, decimal? DefaultRate);

// Rates — stawki, które program zaproponuje; DefaultRate — pozycje bez stawki dostaną stawkę podstawową; Problem — co wstrzyma wpis zbiorczy.
public sealed record RevenuePendingDocument(int DocumentId, string? KindSymbol, string? Number, DateOnly? IssueDate, DateOnly? Date,
    string? CounterpartyName, decimal? NetAmount, decimal? GrossAmount, decimal[] Rates, bool DefaultRate, string? Problem, string? RowVersion = null);

public sealed record RevenueBatchRequest(int[] DocumentIds, PendingDocumentSeen[]? Seen = null);

public sealed record RevenueBatchResponse(int Saved, int WithDefaultRate, KpirBatchSkipped[] Skipped);
