namespace Vatowiec.SharedContracts;

// ADR-067: słownik urzędów skarbowych MF (baza systemowa) i parametry podatkowe firmy.
public sealed record TaxOfficeResponse(string Code, string Name, bool IsActive)
{
    public static readonly TaxOfficeResponse None = new("", "(nie wybrano)", true);
    public override string ToString() => Code.Length == 0 ? Name : $"{Code} — {Name}" + (IsActive ? "" : " (nieaktualny)");
}

public static class JpkVatForms
{
    public const string NotApplicable = "NotApplicable";
    public const string Monthly = "Monthly";
    public const string Quarterly = "Quarterly";
    public static readonly string[] All = [NotApplicable, Monthly, Quarterly];

    public static string Label(string? form) => form switch
    {
        Monthly => "JPK_V7M (miesięcznie)",
        Quarterly => "JPK_V7K (kwartalnie)",
        NotApplicable => "nie dotyczy",
        _ => "(nie ustawiono)"
    };
}

// RowVersion — wersja parametrów firmy (core.CompanyProfile); CanEdit — prawo ManageCompanyTaxSettings
// albo rola administratora instalacji (z dostępem do firmy).
public sealed record CompanyTaxSettingsResponse(Guid CompanyId, string? VatTaxOfficeCode, string? VatTaxOfficeName,
    string? IncomeTaxOfficeCode, string? IncomeTaxOfficeName, string? JpkVatForm, string RowVersion, bool CanEdit);

public sealed record CompanyTaxSettingsRequest(string? VatTaxOfficeCode, string? IncomeTaxOfficeCode, string? JpkVatForm,
    string RowVersion, bool AcceptWarning = false);
