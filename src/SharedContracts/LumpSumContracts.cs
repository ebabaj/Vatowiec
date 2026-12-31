namespace Vatowiec.SharedContracts;

// ADR-085 §4: rozliczenie ryczałtu od przychodów ewidencjonowanych jednego właściciela.

// Kwoty wpisywane ręcznie (core.LumpSumAdjustments): zawsze dodatnie, znak wynika z rodzaju.
public static class LumpSumAdjustmentKinds
{
    public const string OtherRevenue = "OtherRevenue";
    public const string OpeningRevenue = "OpeningRevenue";
    public const string OpeningRent = "OpeningRent";
    public const string OpeningSocial = "OpeningSocial";
    public const string OpeningHealth = "OpeningHealth";
    public const string OpeningDue = "OpeningDue";
    public const string OtherDeduction = "OtherDeduction";
    public const string UnpaidLiability = "UnpaidLiability";
    public const string LiabilityPaid = "LiabilityPaid";
    public const string UnpaidReceivable = "UnpaidReceivable";
    public const string ReceivablePaid = "ReceivablePaid";

    public static readonly string[] All =
    [
        OtherRevenue, OpeningRevenue, OpeningRent, OpeningSocial, OpeningHealth, OpeningDue, OtherDeduction,
        UnpaidLiability, LiabilityPaid, UnpaidReceivable, ReceivablePaid
    ];

    // Przychód bez stawki nie da się opodatkować.
    public static bool NeedsRate(string? kind) => kind is OtherRevenue or OpeningRevenue;

    public static string Label(string? kind) => kind switch
    {
        OtherRevenue => "Przychód spoza tej firmy",
        OpeningRevenue => "Dane otwarcia: przychody według stawki",
        OpeningRent => "Dane otwarcia: najem prywatny",
        OpeningSocial => "Dane otwarcia: składki społeczne",
        OpeningHealth => "Dane otwarcia: składka zdrowotna (zapłacona, 100%)",
        OpeningDue => "Dane otwarcia: ryczałt należny",
        OtherDeduction => "Inne odliczenie od przychodów",
        UnpaidLiability => "Niezapłacone zobowiązanie (zwiększa przychód)",
        LiabilityPaid => "Zapłacone zobowiązanie (cofa zwiększenie)",
        UnpaidReceivable => "Nieotrzymana należność (zmniejsza przychód)",
        ReceivablePaid => "Otrzymana należność (cofa zmniejszenie)",
        _ => kind ?? ""
    };
}

public static class LumpSumSources
{
    public const string Business = "Business";
    public const string Rent = "Rent";
    public static string Label(string? source) => source switch { Business => "Działalność", Rent => "Najem prywatny", _ => source ?? "" };
}

// ADR-086 §7: sposób liczenia roku — wybór właściciela. Zestawienie roczne liczy się zawsze od początku roku.
public static class LumpSumMethods
{
    public const string YearToDate = "YearToDate";
    public const string SeparateCarry = "SeparateCarry";
    public const string Separate = "Separate";
    public static readonly string[] All = [YearToDate, SeparateCarry, Separate];
    public static string Label(string? method) => method switch
    {
        YearToDate or null => "Od początku roku",
        SeparateCarry => "Każdy okres osobno, niewykorzystane odliczenia przechodzą dalej",
        Separate => "Każdy okres osobno, bez przenoszenia odliczeń od przychodu",
        _ => method
    };
}

public sealed record LumpSumMonth(int Period, LumpSumAmount[] Amounts, int ShareNumerator = 1, int ShareDenominator = 1);

// Przychód z najmu prywatnego w kolejności otrzymania.
public sealed record LumpSumRent(DateOnly ReceivedOn, decimal Amount, bool RelatedParty = false);

public sealed record LumpSumAdjustmentAmount(int Period, string Kind, decimal Amount, decimal? Rate = null);

// Komplet danych obliczenia — zapisywany z rozliczeniem (InputJson).
public sealed record LumpSumInput(int Year, string Mode, int FirstPeriod, int LastPeriod, LumpSumMonth[] Months, LumpSumRent[] Rents, bool JointRent,
    IncomeTaxContribution[] Contributions, LumpSumAdjustmentAmount[] Adjustments, IncomeTaxPaymentAmount[] Payments, decimal LossDeduction = 0,
    IncomeTaxProblem[]? Problems = null, string? Method = null, TaxOwnAmount[]? Own = null);

// Obliczenie jednej stawki od początku roku; Percent — udział w przychodach ogółem (tylko do pokazania, dwa miejsca jak w PIT-28).
public sealed record LumpSumRow(string Source, decimal Rate, decimal Revenue, decimal Percent, decimal Loss, decimal Social, decimal Other, decimal Health,
    decimal Unpaid, decimal TaxBase, decimal Tax);

// Obliczenie okresu — kwoty od początku roku (przy liczeniu osobno — samego okresu). Due i ToPay puste, gdy okres jest wstrzymany
// (Blocking). GrossTax — podatek według stawek przed odliczeniami od podatku (TaxDeduction).
public sealed record LumpSumPeriod(int Period, decimal BusinessRevenue, decimal RentRevenue, decimal LossDeduction, decimal SocialDeduction,
    decimal OtherDeduction, decimal HealthDeduction, decimal UnpaidIncrease, decimal UnpaidDecrease, decimal TaxBase, decimal Tax, decimal DueEarlier,
    decimal? Due, decimal PaidEarlier, decimal? ToPay, decimal Paid, DateOnly DueDate, LumpSumRow[] Rows, string[] Blocking, string[] Info,
    decimal GrossTax = 0, decimal TaxDeduction = 0, TaxStepResult[]? Steps = null)
{
    public decimal Revenue => BusinessRevenue + RentRevenue;
    public decimal? Remaining => ToPay is { } x ? Math.Max(0, x - Paid) : null;
}

// --- Dane wpisywane przez użytkownika ---

// Wybór właściciela na rok: sposób wpłat (puste — jak w ustawieniach), najem całego małżeństwa (art. 12 ust. 6, 8 i 13 ustawy) i sposób
// liczenia (puste — od początku roku).
public sealed record LumpSumYearDraft(int ContactId, int Year, string? Mode, bool JointRent, string? Notes = null, string? Method = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (Year is < 2000 or > 9998) errors["Year"] = ["Rok RRRR."];
        if (Mode is not (null or AdvancePaymentModes.Monthly or AdvancePaymentModes.Quarterly)) errors["Mode"] = ["Wpłaty ryczałtu: miesięcznie albo kwartalnie."];
        if (Method is not null && !LumpSumMethods.All.Contains(Method)) errors["Method"] = ["Wybierz sposób liczenia z listy."];
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

public sealed record PrivateRentDraft(int ContactId, DateOnly? ReceivedOn, decimal? Amount, string? Description = null, bool RelatedParty = false, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (ReceivedOn is not { } date || date.Year is < 2000 or > 9998) errors["ReceivedOn"] = ["Podaj datę otrzymania pieniędzy."];
        if (!IncomeTaxText.IsAmount(Amount)) errors["Amount"] = ["Kwota większa od zera, z dokładnością do grosza."];
        IncomeTaxText.Text(errors, "Description", Description, 500);
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

public sealed record LumpSumAdjustmentDraft(int ContactId, int Period, string? Kind, decimal? Amount, decimal? Rate = null, string? Description = null,
    int? DocumentId = null, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (!ClosedPeriodAreas.IsPeriod(Period)) errors["Period"] = ["Miesiąc, np. 01.2027."];
        if (Kind is null || !LumpSumAdjustmentKinds.All.Contains(Kind)) errors["Kind"] = ["Wybierz rodzaj kwoty."];
        if (!IncomeTaxText.IsAmount(Amount)) errors["Amount"] = ["Kwota większa od zera, z dokładnością do grosza (znak wynika z rodzaju)."];
        if (LumpSumAdjustmentKinds.NeedsRate(Kind))
        {
            if (Rate is not { } rate || !RevenueRecordRules.IsRate(rate)) errors["Rate"] = ["Wybierz stawkę ryczałtu tego przychodu."];
        }
        else if (Rate is not null) errors["Rate"] = ["Stawkę podaje się tylko przy przychodach."];
        if (Kind == LumpSumAdjustmentKinds.OtherDeduction && string.IsNullOrWhiteSpace(Description)) errors["Description"] = ["Opisz, jakie to odliczenie."];
        IncomeTaxText.Text(errors, "Description", Description, 500);
        IncomeTaxText.Text(errors, "Notes", Notes, 2000);
        return errors;
    }
}

public sealed record LumpSumYearItem(int Id, LumpSumYearDraft Value, string RowVersion);

public sealed record PrivateRentItem(int Id, PrivateRentDraft Value, string RowVersion);

public sealed record LumpSumAdjustmentItem(int Id, LumpSumAdjustmentDraft Value, string RowVersion, string? DocumentNumber = null);

// Ścieżki danych wpisywanych ręcznie: /lump-sum/<rodzaj>.
public static class LumpSumItems
{
    public const string Adjustments = "adjustments";
    public const string Payments = "payments";
    public const string Rents = "rents";
    public const string Years = "years";
    public const string Own = TaxOwnValueDraft.Path;
}

public sealed record LumpSumSaved(int Id, int Version, string Mode, string RulesVersion, LumpSumPeriod Values, string ActorName, DateTimeOffset SavedAtUtc,
    string? Method = null);

// Przychody samego okresu, bez wcześniejszych miesięcy i niezależnie od sposobu liczenia; Shares — udziały w firmie w miesiącach okresu, po kolei.
public sealed record LumpSumShare(int Numerator, int Denominator);

public sealed record LumpSumPeriodRevenue(decimal Business, decimal Rent, LumpSumShare[] Shares);

public sealed record LumpSumPeriodRow(LumpSumPeriod Values, string Token, LumpSumSaved? Saved, bool ChangedAfterSave, bool IsClosed)
{
    public LumpSumPeriodRevenue? PeriodRevenue { get; init; }
}

public sealed record LumpSumYearResponse(int Year, IncomeTaxOwner[] Owners, int? ContactId, string? Mode, string? RulesVersion, string? RulesSource,
    LumpSumPeriodRow[] Periods, string? Problem, LumpSumYearItem? Choice, LumpSumAdjustmentItem[] Adjustments, IncomeTaxPaymentItem[] Payments, PrivateRentItem[] Rents)
{
    // Reguły okresów roku (ADR-086): stawki, progi i wielkości do wpisania; lata, które mają reguły.
    public TaxRuleSet[] Rules { get; init; } = [];
    public int[] Years { get; init; } = [];
    public TaxOwnValueItem[] Own { get; init; } = [];
    public string? Method { get; init; }
    // Zestawienie roczne od początku roku — osobno, gdy okresy liczy się każdy z osobna.
    public LumpSumPeriod? Annual { get; init; }
}

public sealed record LumpSumSaveRequest(Guid OperationId, int ContactId, int Period, string Token);
