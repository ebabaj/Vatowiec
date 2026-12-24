namespace Vatowiec.SharedContracts;

// ADR-082 §3: wpis podatkowej księgi przychodów i rozchodów (doc.KpirEntries).
public static class KpirEntryKinds
{
    public const string Regular = "Regular";
    public const string Correction = "Correction";
    public const string Manual = "Manual";
    public static readonly string[] All = [Regular, Correction, Manual];
    public static string Label(string? kind) => kind switch { Regular => "Zwykły", Correction => "Korekta", Manual => "Ręczny", _ => kind ?? "" };
}

// ADR-088 §4.2: kraj kontrahenta we wpisie — kod z wykazu MF. Grecja to GR, choć jej numer VAT zaczyna się od EL.
public static class CounterpartyCountries
{
    public const string Error = "Kod kraju to dwie litery, np. PL, DE, GR (Grecja).";
    public static string? Normalize(string? code) => code?.Trim().ToUpperInvariant() switch { null or "" => null, "EL" => "GR", var x => x };
    public static bool IsValid(string? code) => Normalize(code) is not { } x || x.Length == 2 && x.All(char.IsAsciiLetterUpper);
}

// Dane wpisu: miesiąc księgi, data zdarzenia (kolumna 2), kopia kolumn opisowych z chwili wpisu i kwoty kolumn.
// Kwoty mogą być ujemne (korekty). Sumy „razem” liczy program, nie zapisuje.
public sealed record KpirEntryDraft(int Period, DateOnly? EventDate, string? EntryKind = KpirEntryKinds.Regular,
    string? KsefNumber = null, string? ProofNumber = null, string? CounterpartyTaxId = null, string? CounterpartyName = null,
    string? CounterpartyAddress = null, string? Description = null,
    decimal? SalesRevenue = null, decimal? OtherRevenue = null, decimal? PurchaseGoods = null, decimal? IncidentalCosts = null,
    decimal? Salaries = null, decimal? OtherExpenses = null, decimal? FreeAmount = null, string? FreeText = null,
    decimal? ResearchAmount = null, string? ResearchDescription = null, string? Notes = null, string? CounterpartyCountryCode = null)
{
    public decimal TotalRevenue => (SalesRevenue ?? 0) + (OtherRevenue ?? 0);
    public decimal TotalExpenses => (Salaries ?? 0) + (OtherExpenses ?? 0);
    public bool HasAmount => new[] { SalesRevenue, OtherRevenue, PurchaseGoods, IncidentalCosts, Salaries, OtherExpenses, FreeAmount, ResearchAmount }
        .Any(x => x is { } v && v != 0);

    public decimal? Amount(string field) => field switch
    {
        IncomeTaxRules.SalesRevenue => SalesRevenue,
        IncomeTaxRules.OtherRevenue => OtherRevenue,
        IncomeTaxRules.PurchaseGoods => PurchaseGoods,
        IncomeTaxRules.IncidentalCosts => IncidentalCosts,
        IncomeTaxRules.Salaries => Salaries,
        IncomeTaxRules.OtherExpenses => OtherExpenses,
        IncomeTaxRules.FreeColumn => FreeAmount,
        IncomeTaxRules.Research => ResearchAmount,
        _ => null
    };

    public KpirEntryDraft WithAmount(string field, decimal? value) => field switch
    {
        IncomeTaxRules.SalesRevenue => this with { SalesRevenue = value },
        IncomeTaxRules.OtherRevenue => this with { OtherRevenue = value },
        IncomeTaxRules.PurchaseGoods => this with { PurchaseGoods = value },
        IncomeTaxRules.IncidentalCosts => this with { IncidentalCosts = value },
        IncomeTaxRules.Salaries => this with { Salaries = value },
        IncomeTaxRules.OtherExpenses => this with { OtherExpenses = value },
        IncomeTaxRules.FreeColumn => this with { FreeAmount = value },
        IncomeTaxRules.Research => this with { ResearchAmount = value },
        _ => throw new ArgumentException("Nieznane pole księgi.", nameof(field))
    };

    public Dictionary<string, string[]> Validate(string prefix = "")
    {
        var errors = new Dictionary<string, string[]>();
        if (Period / 100 is < 2000 or > 9999 || Period % 100 is < 1 or > 12) errors[prefix + "Period"] = ["Miesiąc księgi RRRRMM."];
        if (EventDate is null) errors[prefix + "EventDate"] = ["Podaj datę zdarzenia gospodarczego."];
        if (EntryKind is null || !KpirEntryKinds.All.Contains(EntryKind)) errors[prefix + "EntryKind"] = ["Rodzaj wpisu: zwykły, korekta albo ręczny."];
        foreach (var (name, value, max) in new[] { ("KsefNumber", KsefNumber, 64), ("ProofNumber", ProofNumber, 256), ("CounterpartyTaxId", CounterpartyTaxId, 100),
                     ("CounterpartyName", CounterpartyName, 512), ("CounterpartyAddress", CounterpartyAddress, 512), ("Description", Description, 1000),
                     ("FreeText", FreeText, 500), ("ResearchDescription", ResearchDescription, 500), ("Notes", Notes, 2000) })
            if (value?.Length > max) errors[prefix + name] = [$"Najwyżej {max} znaków."];
        if (!CounterpartyCountries.IsValid(CounterpartyCountryCode)) errors[prefix + "CounterpartyCountryCode"] = [CounterpartyCountries.Error];
        foreach (var field in IncomeTaxRules.KpirFields.Append(IncomeTaxRules.Research))
            if (Amount(field) is { } amount && (decimal.Round(amount, 2) != amount || Math.Abs(amount) >= 10_000_000_000_000m))
                errors[prefix + field] = ["Kwota z dokładnością do grosza."];
        if (!HasAmount) errors[prefix + "Amounts"] = ["Wpis bez żadnej kwoty."];
        return errors;
    }
}

public sealed record KpirEntryItem(int Id, int DocumentId, KpirEntryDraft Entry, string RowVersion, int Lp = 0, string? DocumentKind = null);

// Propozycja „Do księgi” (nic nie zapisuje). Blocking — uwagi wstrzymujące zapis propozycji; Info — przypomnienia.
// VatState — odliczenie VAT, z którego policzono koszt; zapis podaje je z powrotem, a zmienione w tym czasie wstrzymuje wpis.
public sealed record KpirProposal(int DocumentId, string DocumentRowVersion, KpirEntryDraft[] Entries, string[] Blocking, string[] Info, string? VatState = null);

// Zapis propozycji (także poprawionej przez użytkownika) wymaga VatState z tej propozycji; bez niego przyjmowany jest tylko wpis ręczny (KpirEntryKinds.Manual).
public sealed record KpirSaveRequest(Guid OperationId, string DocumentRowVersion, KpirEntryDraft[] Entries, string? VatState = null);

public sealed record KpirUpdateRequest(string RowVersion, KpirEntryDraft Entry);

public sealed record KpirDocumentEntries(int DocumentId, KpirEntryItem[] Entries);

// Sumy kolumn: miesiąca i od początku roku (ADR-082 §5).
public sealed record KpirTotals(decimal SalesRevenue, decimal OtherRevenue, decimal TotalRevenue, decimal PurchaseGoods, decimal IncidentalCosts,
    decimal Salaries, decimal OtherExpenses, decimal TotalExpenses, decimal FreeAmount, decimal ResearchAmount)
{
    public static KpirTotals Of(IEnumerable<KpirEntryDraft> entries)
    {
        var list = entries.ToList();
        decimal Sum(Func<KpirEntryDraft, decimal?> pick) => list.Sum(x => pick(x) ?? 0);
        return new(Sum(x => x.SalesRevenue), Sum(x => x.OtherRevenue), Sum(x => x.TotalRevenue), Sum(x => x.PurchaseGoods), Sum(x => x.IncidentalCosts),
            Sum(x => x.Salaries), Sum(x => x.OtherExpenses), Sum(x => x.TotalExpenses), Sum(x => x.FreeAmount), Sum(x => x.ResearchAmount));
    }
}

// Księga miesiąca albo zakresu (Period–To): wpisy z Lp. roku, sumy zakresu i od początku roku ostatniego miesiąca, forma
// opodatkowania w ostatnim miesiącu i uwaga o miesiącach bez formy albo z formą bez księgi.
public sealed record KpirMonthResponse(int Period, KpirEntryItem[] Entries, KpirTotals Month, KpirTotals YearToDate, string? IncomeTaxForm, string? Notice,
    int? To = null);

// „Dokumenty do ujęcia” w miesiącu (sprzedaż — data sprzedaży albo wystawienia, zakup — data wpływu albo wystawienia).
public sealed record KpirPendingDocument(int DocumentId, string? KindSymbol, string? Number, DateOnly? IssueDate, DateOnly? Date, string Direction,
    string? CounterpartyName, decimal? NetAmount, decimal? GrossAmount, string? RowVersion = null);

// Dokument w postaci, w jakiej użytkownik widział go na liście „do ujęcia” (Rates — tylko ewidencja przychodów): zmieniony później
// jest we wpisie zbiorczym pomijany z opisem. Każdy dokument wpisu zbiorczego musi mieć dokładnie jedną taką pozycję.
public sealed record PendingDocumentSeen(int DocumentId, string RowVersion, decimal[]? Rates = null)
{
    public const string ChangedText = "Dokument zmienił się po wczytaniu listy — sprawdź go i zaznacz ponownie.";
    public const string MissingText = "Nie wiadomo, którą wersję dokumentu zatwierdzono na liście — wczytaj listę ponownie i zaznacz dokument.";

    public static PendingDocumentSeen? Of(PendingDocumentSeen[]? seen, int documentId) =>
        seen?.Where(x => x?.DocumentId == documentId).ToArray() is [{ RowVersion.Length: > 0 } only] ? only : null;
}

public sealed record KpirBatchRequest(int[] DocumentIds, PendingDocumentSeen[]? Seen = null);

public sealed record KpirBatchSkipped(int DocumentId, string? Number, string Reason);

public sealed record KpirBatchResponse(int Saved, KpirBatchSkipped[] Skipped);
