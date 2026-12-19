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
}

public sealed record PrintTemplateSummary(string Code, string Name, string Description, bool IsCustomized, DateTimeOffset? UpdatedAtUtc, string? UpdatedBy);

// Content — szablon obowiązujący (własny albo domyślny); DefaultContent — szablon wbudowany w program; RowVersion — tylko
// dla szablonu własnego (null: obowiązuje domyślny).
public sealed record PrintTemplateResponse(string Code, string Name, string Description, string Variables, string Content, string DefaultContent,
    bool IsCustomized, string? RowVersion, DateTimeOffset? UpdatedAtUtc, string? UpdatedBy);

public sealed record PrintTemplateWriteRequest(string? Content, string? RowVersion);

public sealed record PrintTemplatePreviewRequest(string? Content);
