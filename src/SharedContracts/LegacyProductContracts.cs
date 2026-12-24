namespace Vatowiec.SharedContracts;

// ADR-080 §10.12: towary i usługi starego programu (KTLG) → kartoteka towarów i usług. Przenosi się tylko to, co zaznaczy użytkownik.
public static class LegacyProductStates
{
    public const string Moved = "Moved";
    public const string Ready = "Ready";
    public const string Decision = "Decision";
    public static readonly string[] All = [Moved, Ready, Decision];
    public static string Label(string? x) => x switch { Moved => "przeniesiony", Ready => "gotowy", Decision => "do decyzji", _ => x ?? "" };
}

// Pola pozycji, o które program może zapytać (Question.Field).
public static class LegacyProductFields
{
    public const string Name = "Name", Type = "ProductType", VatRate = "VatRateId", VatCategory = "VatCategoryId", SaleCategory = "SaleAccountingCategoryId",
        PurchaseCategory = "PurchaseAccountingCategoryId", Gtu = "GtuCodeId";
}

// Pozycja kartoteki, która powstanie: pola jak w słowniku „Towary i usługi” (DocumentDictionaries, Products). Type — Goods albo Service.
public sealed record LegacyProductTarget(string Name, string? Code = null, string? Type = null, string? Unit = null, int? VatRateId = null, int? VatCategoryId = null,
    int? SaleCategoryId = null, int? PurchaseCategoryId = null, int? GtuCodeId = null, string? Pkwiu = null, string? Gtin = null, string? Pkob = null, string? Cn = null,
    bool IsActive = true);

// Pytanie programu: czego nie da się przenieść bez decyzji użytkownika (np. stawka bez odpowiednika, ta sama nazwa w kartotece).
public sealed record LegacyProductQuestion(string Field, string Text);

// Key — identyfikator pozycji w starym programie (KOD_TU). Old* — wartości ze starego programu, Proposal — co proponuje program, ProductId — przeniesiona pozycja.
public sealed record LegacyProductRow(string Key, string Name, string? Code, string? OldType, string? Unit, string? OldRate, string? OldGtu, bool IsActive, string State,
    LegacyProductTarget Proposal, LegacyProductQuestion[] Questions, string? Remark, int? ProductId);

public sealed record LegacyProductView(LegacyProductRow[] Rows, string PlanToken, LegacyOption[] VatRates, LegacyOption[] VatCategories, LegacyOption[] Categories, LegacyOption[] GtuCodes);

// Target = null — propozycja programu (tylko pozycja bez pytań); inaczej treść zatwierdzona przez użytkownika, która odpowiada na pytania.
public sealed record LegacyProductMoveItem(string Key, LegacyProductTarget? Target = null);

public sealed record LegacyProductMove(string? PlanToken, LegacyProductMoveItem[] Items);

public sealed record LegacyProductMoved(int Created, LegacyProductView View);
