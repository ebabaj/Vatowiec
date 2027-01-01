namespace Vatowiec.SharedContracts;

// ADR-083: szablony wydruków (Liquid) edytowane przez administratora instalacji.
public static class PrintKindCodes
{
    public const string Kpir = "kpir";
    public const string KpirInventory = "kpir-inventory";
    public const string VatRegister = "vat-register";
    public const string VatRecords = "vat-records";
    public const string IncomeTax = "income-tax";
    public const string RevenueRecords = "revenue-records";
    public const string LumpSum = "lump-sum";
    public const string JpkLedger = "jpk-ledger"; // ADR-088
    // ADR-087: środki trwałe i wyposażenie.
    public const string AssetRegister = "asset-register";
    public const string AssetEquipment = "asset-equipment";
    public const string AssetYear = "asset-year";
    public const string AssetPlan = "asset-plan";
    public const string AssetStatement = "asset-statement";
    public const string AssetAcceptance = "asset-acceptance";
    public const string AssetDisposal = "asset-disposal";
}

public sealed record PrintTemplateSummary(string Code, string Name, string Description, bool IsCustomized, DateTimeOffset? UpdatedAtUtc, string? UpdatedBy);

// Content — szablon obowiązujący (własny albo domyślny); DefaultContent — szablon wbudowany w program; RowVersion — tylko
// dla szablonu własnego (null: obowiązuje domyślny).
public sealed record PrintTemplateResponse(string Code, string Name, string Description, string Variables, string Content, string DefaultContent,
    bool IsCustomized, string? RowVersion, DateTimeOffset? UpdatedAtUtc, string? UpdatedBy);

public sealed record PrintTemplateWriteRequest(string? Content, string? RowVersion);

public sealed record PrintTemplatePreviewRequest(string? Content);

// ADR-111 §9: stopka wydruków instalacji — osobno nazwa programu oraz data i godzina. Odczyt podaje oba pola; w zapisie null znaczy „bez zmian”.
// Show — jedno pole z wersji 0.2.7: w odczycie „cokolwiek jest w stopce”, a w zapisie bez Program i Date dotyczy obu.
public sealed record PrintFooterSetting(bool Show, bool? Program = null, bool? Date = null);
