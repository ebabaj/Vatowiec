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
    string? IncomeTaxOfficeCode, string? IncomeTaxOfficeName, string? JpkVatForm, string RowVersion, bool CanEdit)
{
    // ADR-069 §7.6: łączenie części dokumentu w pliku JPK; §6.2: współczynniki z art. 90 (rok malejąco).
    public bool JpkMergeEntryParts { get; init; } = true;
    public VatDeductionProportionResponse[] Proportions { get; init; } = [];
    // ADR-081: forma opodatkowania od miesiąca roku (malejąco) i zamknięte okresy (malejąco).
    public TaxYearSettingResponse[] TaxYears { get; init; } = [];
    public ClosedPeriodResponse[] ClosedPeriods { get; init; } = [];
    // Stawki ryczałtu ze wszystkich zestawów reguł (ADR-086) — do wyboru stawki podstawowej.
    public decimal[] LumpSumRates { get; init; } = [];
}

// JpkMergeEntryParts null — bez zmiany (zgodność ze starszym klientem).
public sealed record CompanyTaxSettingsRequest(string? VatTaxOfficeCode, string? IncomeTaxOfficeCode, string? JpkVatForm,
    string RowVersion, bool AcceptWarning = false, bool? JpkMergeEntryParts = null);

// ADR-069 §6.2: współczynnik z art. 90 na rok — wstępny (w ciągu roku) i ostateczny (po roku), wpisywany ręcznie.
public sealed record VatDeductionProportionResponse(int Year, decimal? PreliminaryPercent, decimal? FinalPercent, string? Notes, string RowVersion);

// RowVersion null — nowy rok; inaczej wersja wiersza do kontroli konfliktu.
public sealed record VatDeductionProportionRequest(decimal? PreliminaryPercent, decimal? FinalPercent, string? Notes, string? RowVersion = null);
