namespace Vatowiec.SharedContracts;

// ADR-080 §4.6: księga, ewidencja przychodów i remanenty starego programu. Dokument ma najwyżej jeden wpis, więc wierszem tabeli jest dokument.
public static class LegacyLedgerStates
{
    public const string Moved = "Moved";
    public const string Ready = "Ready";
    public const string Waiting = "Waiting";
    public const string Changed = "Changed";    // zmieniony w starym programie i w Vatowcu — wybiera użytkownik
    public const string Withdrawn = "Withdrawn"; // przeniesiony, a potem wycofany w Vatowcu
    public const string Existing = "Existing";  // wpis dodano w Vatowcu poza importem — zostaje
    public const string Skipped = "Skipped";    // nie należy do księgi ani ewidencji przychodów
    public const string Outside = "Outside";    // sprzed roku, od którego przenosimy
    public const string Missing = "Missing";    // przeniesiony, a w starym programie już go nie ma
    public const string Omitted = "Omitted";    // dokument ma decyzję „nie przenoś”
    public static readonly string[] All = [Moved, Ready, Waiting, Changed, Withdrawn, Existing, Skipped, Omitted, Outside, Missing];
    public static string Label(string? x) => x switch
    {
        Moved => "przeniesiony",
        Ready => "gotowy",
        Waiting => "czeka",
        Changed => "zmieniony w obu programach",
        Withdrawn => "wycofany w Vatowcu",
        Existing => "wpisany w Vatowcu",
        Skipped => "poza księgą",
        Omitted => "pominięty",
        Outside => "poza zakresem lat",
        Missing => "usunięty w starym programie",
        _ => x ?? ""
    };
}

public static class LegacyLedgerTargets
{
    public const string Kpir = "Kpir";
    public const string Revenue = "Revenue";
    public const string Inventory = "Inventory";
    public static string Label(string? x) => x switch { Kpir => "księga", Revenue => "ewidencja przychodów", Inventory => "spis z natury", _ => "" };
}

// Number — Lp. ze starego programu (null — nie miał); Revenue i Cost — kwoty do przeniesienia; DocumentId — dokument w Vatowcu.
public sealed record LegacyLedgerRow(string Key, string State, string? Target, int Period, int? Number, DateOnly Date, string Kind, string ProofNumber, string Contractor,
    decimal Revenue, decimal Cost, string? Remark, int? DocumentId)
{
    public bool CanUseOld { get; init; } // da się przywrócić wersję ze starego programu
    public bool NeedsDecision => State is LegacyLedgerStates.Changed or LegacyLedgerStates.Withdrawn;
}

// Forma opodatkowania ze starego programu od podanego miesiąca. Form = null — kod, którego program nie tłumaczy. Current — forma ustalona w Vatowcu.
public sealed record LegacyTaxForm(int Period, string? Form, string Source, string? Current)
{
    public bool IsMissing => Form is not null && Current is null;
}

public sealed record LegacyLedgerView(LegacyLedgerRow[] Rows, LegacyTaxForm[] Forms, string PlanToken)
{
    public bool HasMissingForms => Forms.Any(x => x.IsMissing);
}

public sealed record LegacyLedgerMove(string? PlanToken);

// Porcja: Created — nowe wpisy, Replaced — odświeżone, Left — ile gotowych jeszcze zostało.
public sealed record LegacyLedgerMoved(int Created, int Replaced, int Left, LegacyLedgerView View);

// Wpis zmieniony w obu programach albo wycofany: UseOld — wraca wersja ze starego programu, inaczej zostaje stan z Vatowca.
public sealed record LegacyLedgerResolve(string? PlanToken, string Key, bool UseOld);

// ADR-080 §4.8: miesiąc podatku dochodowego. Old* — kwoty starego programu (KP) według zatwierdzonych kategorii, New* — wpisy w Vatowcu.
// Settlement* — dawne rozliczenie (PD) od początku roku, New*Year — wpisy Vatowca od początku roku.
public sealed record LegacyTaxCheckRow(int Period, string? Form, decimal OldRevenue, decimal NewRevenue, decimal OldCost, decimal NewCost, decimal NewRevenueYear, decimal NewCostYear,
    LegacyTaxSettlement? Settlement, string? Remark)
{
    public decimal RevenueDifference => NewRevenue - OldRevenue;
    public decimal CostDifference => NewCost - OldCost;
    public bool IsEqual => RevenueDifference == 0 && CostDifference == 0;
}

// Rozliczenie podatku dochodowego ze starego programu (PD) — tylko do wglądu; kwoty przychodu, kosztu i dochodu od początku roku.
public sealed record LegacyTaxSettlement(int Period, string FormText, decimal Revenue, decimal Cost, decimal Income, decimal EarlierLoss, decimal Contributions, decimal TaxBase, decimal Tax,
    decimal Advance, decimal Paid, DateOnly? PaidOn);

public sealed record LegacyTaxCheck(LegacyTaxCheckRow[] Rows);
