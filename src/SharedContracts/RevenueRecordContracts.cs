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

// Wzór ewidencji przychodów od daty obowiązywania; kolumny stawek — IncomeTaxRules.LumpSumRates (EvidenceColumn2026).
public static class RevenueRecordRules
{
    public const int FirstPeriod = 202601;
    public const string Source = "Dz.U. 2025 poz. 1294";
    public const int RevenueTotalColumn = 16;

    // Stawki z kolumną we wzorze ewidencji (bez 2 % — osobna ewidencja, art. 15 ust. 8 ustawy).
    public static readonly decimal[] Rates = [.. IncomeTaxRules.LumpSumRates.Where(x => x.EvidenceColumn2026 is not null).Select(x => x.Rate)];

    // Kolumny stawek w tabelach i formularzach programu, np. „Rate85” — 8,5%.
    public static readonly IReadOnlyDictionary<string, decimal> RateColumns = Rates.ToDictionary(x => "Rate" + (x * 10).ToString("0", System.Globalization.CultureInfo.InvariantCulture));

    public static bool IsRate(decimal rate) => Rates.Contains(rate);

    public static string RateText(decimal rate) => rate.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")) + "%";

    public static string RatesText(IEnumerable<decimal> rates) => string.Join(", ", rates.Distinct().OrderDescending().Select(RateText));

    // Forma, przy której firma prowadzi ewidencję przychodów.
    public static bool KeepsRecords(string? form) => form == IncomeTaxForms.LumpSum;
}

// Wiersz ewidencji: data wpisu (kolumna 2), data uzyskania przychodu (3), numer KSeF (4), numer dowodu (5), identyfikator
// kontrahenta (6), kwoty według stawek (7–15) i uwagi (17). Ogółem (16) liczy program.
public sealed record RevenueEntryDraft(int Period, DateOnly? RevenueDate, LumpSumAmount[]? Amounts, DateOnly? EntryDate = null,
    string? EntryKind = KpirEntryKinds.Regular, string? KsefNumber = null, string? ProofNumber = null, string? CounterpartyTaxId = null, string? Notes = null)
{
    public decimal Total => (Amounts ?? []).Sum(x => x.Amount);

    public decimal? Amount(decimal rate) => Amounts?.FirstOrDefault(x => x.Rate == rate)?.Amount;

    public RevenueEntryDraft WithAmount(decimal rate, decimal? value) => this with
    {
        Amounts = [.. (Amounts ?? []).Where(x => x.Rate != rate).Concat(value is { } v ? [new LumpSumAmount(rate, v)] : []).OrderByDescending(x => x.Rate)]
    };

    public Dictionary<string, string[]> Validate(string prefix = "")
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(Period)) errors[prefix + "Period"] = ["Miesiąc ewidencji, np. 01.2026."];
        else if (Period < RevenueRecordRules.FirstPeriod)
            errors[prefix + "Period"] = [$"Program prowadzi ewidencję przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)} (wzór {RevenueRecordRules.Source})."];
        if (RevenueDate is null) errors[prefix + "RevenueDate"] = ["Podaj datę uzyskania przychodu."];
        if (EntryKind is null || !KpirEntryKinds.All.Contains(EntryKind)) errors[prefix + "EntryKind"] = ["Rodzaj wpisu: zwykły, korekta albo ręczny."];
        foreach (var (name, value, max) in new[] { ("KsefNumber", KsefNumber, 64), ("ProofNumber", ProofNumber, 256), ("CounterpartyTaxId", CounterpartyTaxId, 100), ("Notes", Notes, 2000) })
            if (value?.Length > max) errors[prefix + name] = [$"Najwyżej {max} znaków."];
        if (string.IsNullOrWhiteSpace(ProofNumber)) errors[prefix + "ProofNumber"] = ["Podaj numer dowodu, z którego wynika przychód."];
        var amounts = Amounts ?? [];
        if (amounts.Any(x => x is null) || amounts.GroupBy(x => x.Rate).Any(g => g.Count() > 1) || amounts.Any(x => !RevenueRecordRules.IsRate(x.Rate)))
            errors[prefix + "Amounts"] = ["Kwoty według stawek: " + RevenueRecordRules.RatesText(RevenueRecordRules.Rates) + ", każda najwyżej raz."];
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
    string? CounterpartyName, decimal? NetAmount, decimal? GrossAmount, decimal[] Rates, bool DefaultRate, string? Problem);

public sealed record RevenueBatchRequest(int[] DocumentIds);

public sealed record RevenueBatchResponse(int Saved, int WithDefaultRate, KpirBatchSkipped[] Skipped);
