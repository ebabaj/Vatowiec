using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-084 §6: dane przesyłane między serwerem a klientem — zaliczki na podatek dochodowy.

// Podatnik: kontakt „Właściciel” własnej firmy z udziałem i opodatkowaniem od miesiąca.
public sealed record IncomeTaxOwner(int ContactId, string Name, OwnerTaxTerms[] Terms, string? TaxOfficeCode = null, string? TaxId = null);

internal static class IncomeTaxText
{
    public static bool IsAmount(decimal? value, bool zero = false) =>
        value is { } x && (zero ? x >= 0 : x > 0) && decimal.Round(x, 2) == x && x < 10_000_000_000_000m;

    public static void Text(Dictionary<string, string[]> errors, string name, string? value, int max)
    {
        if (value?.Length > max) errors[name] = [$"Najwyżej {max} znaków."];
    }
}

public sealed record TaxAdjustmentDraft(int ContactId, int Period, string? Kind, decimal? Amount, string? Description = null, int? DocumentId = null, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(Period)) errors["Period"] = ["Miesiąc korekty, np. 01.2027."];
        if (Kind is null || !TaxAdjustmentKinds.All.Contains(Kind)) errors["Kind"] = ["Wybierz rodzaj kwoty."];
        if (!IncomeTaxText.IsAmount(Amount)) errors["Amount"] = ["Kwota większa od zera, z dokładnością do grosza (znak wynika z rodzaju)."];
        if (Kind == TaxAdjustmentKinds.OtherDeduction && string.IsNullOrWhiteSpace(Description)) errors["Description"] = ["Opisz, jakie to odliczenie."];
        IncomeTaxText.Text(errors, "Description", Description, 500);
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

public sealed record IncomeTaxPaymentDraft(int ContactId, int Period, DateOnly? PaidOn, decimal? Amount, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(Period)) errors["Period"] = ["Okres zaliczki, np. 01.2027."];
        if (PaidOn is not { } date || date.Year is < 2000 or > 9998) errors["PaidOn"] = ["Podaj datę wpłaty."];
        if (!IncomeTaxText.IsAmount(Amount)) errors["Amount"] = ["Kwota wpłaty większa od zera, z dokładnością do grosza."];
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

// Zeznanie złożone w roku poprzednim (za rok −2) albo rok wcześniej (za rok −3) — art. 44 ust. 6b.
public sealed record TaxSimplifiedBaseDraft(int ContactId, int FromPeriod, int ReturnYear, decimal? Income, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(FromPeriod)) errors["FromPeriod"] = ["Od miesiąca, np. 01.2027."];
        else if (ReturnYear != FromPeriod / 100 - 2 && ReturnYear != FromPeriod / 100 - 3)
            errors["ReturnYear"] = [$"Zaliczki uproszczone {FromPeriod / 100} r. liczy się od zeznania za {FromPeriod / 100 - 2} r. albo, gdy dochód był za niski, za {FromPeriod / 100 - 3} r."];
        if (!IncomeTaxText.IsAmount(Income, true)) errors["Income"] = ["Dochód z działalności z zeznania — kwota nieujemna (przy stracie wpisz 0)."];
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

public sealed record TaxLossDraft(int ContactId, int Year, decimal? Amount, decimal DeductedBefore = 0, bool OneTimeUsed = false,
    TaxLossDeductionItem[]? Deductions = null, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (Year is < 2000 or > 9990) errors["Year"] = ["Rok poniesienia straty RRRR."];
        if (!IncomeTaxText.IsAmount(Amount)) errors["Amount"] = ["Kwota straty większa od zera, z dokładnością do grosza."];
        else if (!IncomeTaxText.IsAmount(DeductedBefore, true) || DeductedBefore > Amount) errors["DeductedBefore"] = ["Odliczono wcześniej: od zera do kwoty straty."];
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        if (errors.Count > 0) return errors;
        var items = Deductions ?? [];
        if (items.Any(x => x is null) || items.Length > TaxLossRules.Years || items.GroupBy(x => x.Year).Any(g => g.Count() > 1))
        {
            errors["Deductions"] = ["Odliczenia: najwyżej jedno na rok, w pięciu latach po roku straty."];
            return errors;
        }
        foreach (var item in items)
        {
            if (!TaxLossDeductionKinds.All.Contains(item.Kind) || !IncomeTaxText.IsAmount(item.Amount))
                errors["Deductions"] = [$"Odliczenie w {item.Year} r.: wybierz sposób i wpisz kwotę większą od zera."];
            else if (!TaxLossRules.CanDeductIn(Year, item.Year))
                errors["Deductions"] = [$"Stratę z {Year} r. odlicza się tylko w latach {Year + 1}–{Year + TaxLossRules.Years} (art. 9 ust. 3)."];
            else if (TaxLossRules.Limit(Year, Amount!.Value, DeductedBefore, OneTimeUsed, items, item.Year, item.Kind) is var limit && item.Amount > limit)
                errors["Deductions"] = [string.Create(CultureInfo.GetCultureInfo("pl-PL"), $"Odliczenie w {item.Year} r. może wynieść najwyżej {limit:0.00} zł (art. 9 ust. 3).")];
        }
        return errors;
    }
}

public sealed record TaxAdjustmentItem(int Id, TaxAdjustmentDraft Value, string RowVersion, string? DocumentNumber = null);

public sealed record IncomeTaxPaymentItem(int Id, IncomeTaxPaymentDraft Value, string RowVersion);

public sealed record TaxSimplifiedBaseItem(int Id, TaxSimplifiedBaseDraft Value, string RowVersion);

public sealed record TaxLossItem(int Id, TaxLossDraft Value, string RowVersion);

// §9 krok 5: faktura z terminem płatności, którego 90. dzień przypada w roku (korekta dochodu — art. 44 ust. 17 ustawy o PIT). O zapłacie
// program nie wie — niezapłacone zaznacza użytkownik. LedgerAmount — przychód albo koszt z księgi, Amount — udział podatnika (puste:
// kwotę wpisuje użytkownik), Exclusion — dlaczego przepis jej nie obejmuje, Note — uwaga bez wstrzymania.
public sealed record IncomeTaxUnpaidCandidate(int DocumentId, string Kind, string? KindSymbol, string? Number, DateOnly? IssueDate, string? CounterpartyName,
    decimal? TotalAmount, string? CurrencyCode, DateOnly DueDate, DateOnly Day90, int Period, decimal LedgerAmount, decimal? Amount, string? Exclusion, string? Note);

// Dodanie — OperationId bez RowVersion; zmiana — RowVersion bez OperationId.
public sealed record IncomeTaxWriteRequest<T>(T? Value, string? RowVersion = null, Guid? OperationId = null) where T : class;

public sealed record IncomeTaxDeleted(int Deleted);

// Ścieżki danych wpisywanych ręcznie: /income-tax/<rodzaj>.
public static class IncomeTaxItems
{
    public const string Adjustments = "adjustments";
    public const string Payments = "payments";
    public const string SimplifiedBases = "simplified-bases";
    public const string Losses = "losses";
    public const string Own = TaxOwnValueDraft.Path;
}

// ADR-086 §6: wielkość z reguł podatkowych wpisana przez użytkownika dla podatnika i roku; Month puste — na cały rok.
public sealed record TaxOwnValueDraft(int ContactId, int Year, int? Month, string? Name, decimal? Amount, string? Notes = null)
{
    public const string Path = "own-values";

    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (Year is < 2000 or > 9998) errors["Year"] = ["Rok RRRR."];
        if (Month is < 1 or > 12) errors["Month"] = ["Miesiąc od 1 do 12 albo puste — cały rok."];
        if (!TaxFormula.IsName(Name)) errors["Name"] = ["Nazwa z reguł podatkowych."];
        if (Amount is not { } amount || decimal.Round(amount, 4) != amount || Math.Abs(amount) >= 10_000_000_000_000m)
            errors["Amount"] = ["Wpisz wartość, najwyżej cztery miejsca po przecinku. Gdy nic nie przysługuje, wpisz 0."];
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

public sealed record TaxOwnValueItem(int Id, TaxOwnValueDraft Value, string RowVersion);

// Zapisana wersja rozliczenia: kwoty z chwili zapisu i kto zapisał.
public sealed record IncomeTaxSaved(int Id, int Version, string Form, string Mode, string RulesVersion, IncomeTaxPeriod Values, string ActorName, DateTimeOffset SavedAtUtc);

// Okres na ekranie: bieżące obliczenie, obowiązująca wersja zapisana i czy wynik zmienił się po zapisie. Token wiąże zapis
// z pokazanym wynikiem (serwer liczy od nowa — inny wynik to 409).
public sealed record IncomeTaxRow(IncomeTaxPeriod Values, string Token, IncomeTaxSaved? Saved, bool ChangedAfterSave, bool IsClosed);

public sealed record IncomeTaxYearResponse(int Year, IncomeTaxOwner[] Owners, int? ContactId, string? Form, string? Mode, string? RulesVersion, string? RulesSource,
    IncomeTaxRow[] Periods, string? Problem, TaxAdjustmentItem[] Adjustments, IncomeTaxPaymentItem[] Payments, TaxSimplifiedBaseItem[] SimplifiedBases,
    TaxLossItem[] Losses, bool CanEditLosses = false)
{
    // Wszystkie miesiące roku (§11.7) — także przy zaliczkach kwartalnych i wtedy, gdy Problem wstrzymuje zaliczki.
    public IncomeTaxMonthSummary[] Months { get; init; } = [];
    // Reguły okresów roku (ADR-086), lata z regułami i wielkości wpisane przez użytkownika.
    public TaxRuleSet[] Rules { get; init; } = [];
    public int[] Years { get; init; } = [];
    public TaxOwnValueItem[] Own { get; init; } = [];
}

public sealed record IncomeTaxSaveRequest(Guid OperationId, int ContactId, int Period, string Token, bool YearEndInventory = false);
