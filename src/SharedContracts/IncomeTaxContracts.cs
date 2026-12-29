namespace Vatowiec.SharedContracts;

// ADR-084 §5.3: kwoty wpisywane ręcznie do zaliczki na podatek dochodowy (core.TaxAdjustments). Kwota jest zawsze dodatnia,
// znak wynika z rodzaju; dotyczy okresu RRRRMM i od niego wchodzi do sumy od początku roku.
public static class TaxAdjustmentKinds
{
    public const string OtherRevenue = "OtherRevenue";
    public const string OtherCosts = "OtherCosts";
    public const string OpeningRevenue = "OpeningRevenue";
    public const string OpeningCosts = "OpeningCosts";
    public const string OpeningSocial = "OpeningSocial";
    public const string OpeningHealth = "OpeningHealth";
    public const string OpeningAdvance = "OpeningAdvance";
    public const string UnpaidLiability = "UnpaidLiability";
    public const string LiabilityPaid = "LiabilityPaid";
    public const string UnpaidReceivable = "UnpaidReceivable";
    public const string ReceivablePaid = "ReceivablePaid";
    public const string OtherDeduction = "OtherDeduction";

    public static readonly string[] All =
    [
        OtherRevenue, OtherCosts, OpeningRevenue, OpeningCosts, OpeningSocial, OpeningHealth, OpeningAdvance,
        UnpaidLiability, LiabilityPaid, UnpaidReceivable, ReceivablePaid, OtherDeduction
    ];

    public static string Label(string? kind) => kind switch
    {
        OtherRevenue => "Przychód spoza tej firmy",
        OtherCosts => "Koszt spoza tej firmy",
        OpeningRevenue => "Dane otwarcia: przychody",
        OpeningCosts => "Dane otwarcia: koszty",
        OpeningSocial => "Dane otwarcia: składki społeczne",
        OpeningHealth => "Dane otwarcia: składka zdrowotna",
        OpeningAdvance => "Dane otwarcia: zaliczki należne",
        UnpaidLiability => "Niezapłacone zobowiązanie (zwiększa dochód)",
        LiabilityPaid => "Zapłacone zobowiązanie (cofa zwiększenie)",
        UnpaidReceivable => "Nieotrzymana należność (zmniejsza dochód)",
        ReceivablePaid => "Otrzymana należność (cofa zmniejszenie)",
        OtherDeduction => "Inne odliczenie od dochodu",
        _ => kind ?? ""
    };
}

public static class TaxLossDeductionKinds
{
    public const string Half = "Half";
    public const string OneTime = "OneTime";
    public static readonly string[] All = [Half, OneTime];
    public static string Label(string? kind) => kind switch { Half => "Do 50% straty", OneTime => "Jednorazowo", _ => kind ?? "" };
}

// Strata z lat ubiegłych i jej odliczenia w kolejnych latach (ADR-084 §5.2, art. 9 ust. 3 ustawy o PIT).
public sealed record TaxLossDeductionItem(int Year, decimal Amount, string Kind);

public static class TaxLossRules
{
    public const int Years = 5;
    public const decimal OneTimeLimit = 5_000_000;

    public static bool CanDeductIn(int lossYear, int year) => year > lossYear && year <= lossYear + Years;

    // Najwyższe dozwolone odliczenie w roku; others — odliczenia tej straty w pozostałych latach.
    public static decimal Limit(int lossYear, decimal amount, decimal deductedBefore, bool oneTimeUsed, IEnumerable<TaxLossDeductionItem> others, int year, string kind)
    {
        if (!CanDeductIn(lossYear, year)) return 0;
        var list = others.Where(x => x.Year != year).ToList();
        var left = Math.Max(0, amount - deductedBefore - list.Sum(x => x.Amount));
        return kind switch
        {
            TaxLossDeductionKinds.Half => Math.Min(left, decimal.Round(amount / 2, 2, MidpointRounding.ToZero)),
            TaxLossDeductionKinds.OneTime => oneTimeUsed || list.Any(x => x.Kind == TaxLossDeductionKinds.OneTime) ? 0 : Math.Min(left, OneTimeLimit),
            _ => 0
        };
    }
}

// Dane wejściowe obliczenia jednego podatnika i roku. Komplet zapisuje się z rozliczeniem (InputJson), żeby dało się je
// odtworzyć. Kwoty księgi są całej firmy, udział — z miesiąca wpisu.
public sealed record IncomeTaxMonth(int Period, decimal Revenue, decimal Costs, int ShareNumerator = 1, int ShareDenominator = 1);

public sealed record IncomeTaxContribution(DateOnly PaidOn, string Kind, decimal Amount, string Treatment = SocialContributionTreatments.Deduct);

public sealed record IncomeTaxAdjustmentAmount(int Period, string Kind, decimal Amount);

// Spis z natury sporządzony na ostatni dzień miesiąca (wartość całej firmy).
public sealed record IncomeTaxInventory(int Period, string Reason, decimal Value);

public sealed record IncomeTaxPaymentAmount(int Period, decimal Amount);

// Dochód z działalności z zeznania za ReturnYear, obowiązuje od miesiąca (styczeń albo miesiąc po korekcie).
public sealed record IncomeTaxSimplifiedBase(int FromPeriod, int ReturnYear, decimal Income);

// Przeszkoda od miesiąca: rozliczenia tego i późniejszych okresów nie można zatwierdzić. Blocking = false — sama uwaga
// do okresu zawierającego ten miesiąc.
public sealed record IncomeTaxProblem(int FromPeriod, string Text, bool Blocking = true);

public sealed record IncomeTaxInput(int Year, string Form, string Mode, int FirstPeriod, int LastPeriod,
    IncomeTaxMonth[] Months, IncomeTaxContribution[] Contributions, IncomeTaxAdjustmentAmount[] Adjustments,
    IncomeTaxPaymentAmount[] Payments, decimal LossDeduction = 0, decimal? OpeningInventory = null, IncomeTaxInventory[]? Inventories = null,
    bool YearEndInventory = false, IncomeTaxSimplifiedBase[]? SimplifiedBases = null, IncomeTaxProblem[]? Problems = null,
    TaxOwnAmount[]? Own = null);

// Drugi wariant ostatniego okresu roku: ze spisem na 31 grudnia albo bez niego (ADR-084 §4, decyzja właściciela 2026-12-19).
public sealed record IncomeTaxVariant(bool YearEndInventory, decimal Income, decimal TaxBase, decimal Tax, decimal Due, decimal ToPay);

// Miesiąc roku w zestawieniu: liczony, bez obrotów, jeszcze nierozliczany, w innej formie opodatkowania albo bez formy, bez udziału podatnika.
public static class IncomeTaxMonthStates
{
    public const string Counted = "Counted";
    public const string NoTurnover = "NoTurnover";
    public const string Later = "Later";
    public const string OtherForm = "OtherForm";
    public const string NoForm = "NoForm";
    public const string NoShare = "NoShare";
}

// Kwoty w udziale podatnika. InventoryDifference — różnica spisów z natury, tylko w kwotach od początku roku.
public sealed record IncomeTaxMonthAmounts(decimal Revenue, decimal Costs, decimal OtherRevenue, decimal OtherCosts, decimal InventoryDifference, decimal Income);

// ADR-084 §11.7: miesiąc roku niezależnie od sposobu wpłacania zaliczek — kwoty za miesiąc (Values) i od początku roku (ToDate); puste,
// gdy miesiąc nie wchodzi do zaliczek (State mówi dlaczego).
public sealed record IncomeTaxMonthSummary(int Period, string State, string? Form = null, IncomeTaxMonthAmounts? Values = null, IncomeTaxMonthAmounts? ToDate = null,
    int ShareNumerator = 0, int ShareDenominator = 1);

// Obliczenie okresu — kwoty od początku roku. Due i ToPay puste, gdy okres jest wstrzymany (Blocking).
public sealed record IncomeTaxPeriod(int Period, decimal Revenue, decimal Costs, decimal OtherRevenue, decimal OtherCosts,
    decimal InventoryDifference, bool YearEndInventory, decimal Income, decimal LossDeduction, decimal SocialDeduction, decimal HealthDeduction,
    decimal OtherDeduction, decimal UnpaidIncrease, decimal UnpaidDecrease, decimal TaxBase, decimal Tax, decimal DueEarlier, decimal? Due,
    decimal PaidEarlier, decimal? ToPay, bool MaySkipPayment, decimal Paid, DateOnly DueDate, string[] Blocking, string[] Info,
    IncomeTaxVariant? Variant = null, decimal? SimplifiedIncome = null, int? SimplifiedReturnYear = null, decimal TaxDeduction = 0,
    TaxStepResult[]? Steps = null)
{
    // Ile brakuje do zapłacenia po wpłatach wpisanych za ten okres.
    public decimal? Remaining => ToPay is { } x ? Math.Max(0, x - Paid) : null;
}
