namespace Vatowiec.SharedContracts;

// ADR-080 §4.6: środki trwałe i wyposażenie ze starego programu. Stany jak przy księdze, tylko „wycofany” to usunięta karta.
public static class LegacyAssetStates
{
    public static string Label(string? x) => x switch
    {
        LegacyLedgerStates.Withdrawn => "usunięty w Vatowcu",
        LegacyLedgerStates.Existing => "jest w Vatowcu",
        _ => LegacyLedgerStates.Label(x)
    };
}

// WriteOffs i Written — odpisy wykonane w starym programie (z dokumentem kosztu), WrittenCost — z tego koszt podatkowy; LastPeriod — ostatni wykonany.
// EndedOn i EndReason — wykreślenie w starym programie; NeedsEndKind — jego rodzaj musi wybrać użytkownik.
public sealed record LegacyAssetRow(string Key, string State, string Status, string InventoryNumber, string Name, string? Symbol, DateOnly? EnteredOn, decimal Value, decimal? Rate,
    int WriteOffs, decimal Written, decimal WrittenCost, int? LastPeriod, DateOnly? EndedOn, string? EndReason, string? Remark, int? AssetId)
{
    public bool NeedsEndKind { get; init; }
    public bool CanUseOld { get; init; } // da się przenieść albo przywrócić treść ze starego programu
    public decimal ValueChange { get; init; } // zmiany wartości początkowej (STZ)
    public decimal Net => Value + ValueChange - Written;
    public bool NeedsDecision => State is LegacyLedgerStates.Changed or LegacyLedgerStates.Withdrawn || (State == LegacyLedgerStates.Waiting && NeedsEndKind && CanUseOld);
}

public sealed record LegacyAssetView(LegacyAssetRow[] Rows, string PlanToken);

public sealed record LegacyAssetMove(string? PlanToken);

// Created — nowe karty, Replaced — odświeżone.
public sealed record LegacyAssetMoved(int Created, int Replaced, LegacyAssetView View);

// UseOld — karta ze starego programu (EndKind — rodzaj wykreślenia, gdy jest potrzebny), inaczej zostaje stan z Vatowca.
public sealed record LegacyAssetResolve(string? PlanToken, string Key, bool UseOld, string? EndKind = null);
