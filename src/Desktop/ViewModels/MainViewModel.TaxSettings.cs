using System.Globalization;
using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record JpkVatFormChoice(string? Code)
{
    public override string ToString() => JpkVatForms.Label(Code);
}

// ADR-069 §6.2: wiersz tabeli współczynników z art. 90 — rok, wstępny, ostateczny, uwagi. Nowy rok ma pustą wersję.
public sealed class VatDeductionProportionRow : EditorRow
{
    private string year = "", preliminary = "", final = "", notes = "";
    public VatDeductionProportionRow(VatDeductionProportionResponse? value)
    {
        if (value is null) return;
        year = value.Year.ToString(CultureInfo.InvariantCulture);
        preliminary = DocumentText.Format(value.PreliminaryPercent);
        final = DocumentText.Format(value.FinalPercent);
        notes = value.Notes ?? "";
        RowVersion = value.RowVersion;
    }
    public string? RowVersion { get; }
    public bool IsNew => RowVersion is null;
    public string Year { get => year; set => Set(ref year, value ?? ""); }
    public string Preliminary { get => preliminary; set => Set(ref preliminary, value ?? ""); }
    public string Final { get => final; set => Set(ref final, value ?? ""); }
    public string Notes { get => notes; set => Set(ref notes, value ?? ""); }
}

// ADR-067 §3.3: Ustawienia firmy → Podatki. Urzędy skarbowe (VAT, PIT/CIT) wybierane ze słownika MF po nazwie
// albo kodzie, rodzaj pliku JPK_VAT. Zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator
// instalacji; historia zmian tylko w audycie (bez okresów obowiązywania).
public sealed partial class MainViewModel
{
    private const int TaxOfficeChoicesLimit = 60;
    public static readonly JpkVatFormChoice[] JpkVatFormChoices = [new(null), .. JpkVatForms.All.Select(x => new JpkVatFormChoice(x))];
    private TaxOfficeResponse[] taxOffices = [];
    private CompanyTaxSettingsResponse? taxSettings;
    private TaxOfficeResponse? vatTaxOffice, incomeTaxOffice;
    private JpkVatFormChoice jpkVatForm = JpkVatFormChoices[0];
    private string vatTaxOfficeSearch = "", incomeTaxOfficeSearch = "";
    private bool confirmInactiveTaxOffice;
    private bool jpkMergeEntryParts = true;

    // ADR-069 §7.6: łączenie zwykłych wierszy ewidencji jednego dokumentu w miesiącu w jeden wiersz pliku JPK.
    public bool JpkMergeEntryParts
    {
        get => jpkMergeEntryParts;
        set { jpkMergeEntryParts = value; Changed(); }
    }

    // ADR-069 §6.2: współczynniki z art. 90 — wpis ręczny, każdy rok zapisywany osobno (wersja wiersza, historia zmian).
    public System.Collections.ObjectModel.ObservableCollection<VatDeductionProportionRow> VatDeductionProportions { get; } = [];

    public void AddVatDeductionProportionYear()
    {
        if (!CanEditTaxSettings) return;
        var next = VatDeductionProportions.Select(x => int.TryParse(x.Year, out var y) ? y : 0).DefaultIfEmpty(DateTime.Today.Year - 1).Max() + 1;
        VatDeductionProportions.Insert(0, new VatDeductionProportionRow(null) { Year = next.ToString(CultureInfo.InvariantCulture) });
    }

    public Task SaveVatDeductionProportion(VatDeductionProportionRow row)
    {
        if (!CanEditTaxSettings) return Task.CompletedTask;
        return Run(async () =>
        {
            if (!int.TryParse(row.Year.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 2000 or > 9999)
                throw new ArgumentException("Rok: wpisz rok, np. 2026.");
            var request = new VatDeductionProportionRequest(DocumentText.Decimal(row.Preliminary, "Współczynnik wstępny"),
                DocumentText.Decimal(row.Final, "Współczynnik ostateczny"), DocumentText.Text(row.Notes), row.RowVersion);
            AcceptTaxSettings(await api!.SaveVatDeductionProportion(profile!.CompanyId, year, request));
            message = $"Zapisano współczynnik z art. 90 na rok {year}.";
        });
    }

    public bool HasTaxSettings => IsDataPortSettings && taxSettings is not null;
    public bool CanEditTaxSettings => HasTaxSettings && !busy && taxSettings!.CanEdit;
    public bool ConfirmInactiveTaxOffice => confirmInactiveTaxOffice;
    public string TaxSettingsPermission => taxSettings is null ? "Parametrów nie pobrano." : taxSettings.CanEdit
        ? "Możesz zmienić urzędy i rodzaj pliku JPK tej firmy. Każda zmiana trafia do historii zmian."
        : "Zmiana wymaga prawa „Parametry podatkowe firmy” albo roli administratora instalacji.";

    public string VatTaxOfficeSearch
    {
        get => vatTaxOfficeSearch;
        set { vatTaxOfficeSearch = value ?? ""; Changed(); Changed(nameof(VatTaxOfficeChoices)); }
    }
    public string IncomeTaxOfficeSearch
    {
        get => incomeTaxOfficeSearch;
        set { incomeTaxOfficeSearch = value ?? ""; Changed(); Changed(nameof(IncomeTaxOfficeChoices)); }
    }
    public TaxOfficeResponse[] VatTaxOfficeChoices => TaxOfficeChoices(vatTaxOfficeSearch, vatTaxOffice);
    public TaxOfficeResponse[] IncomeTaxOfficeChoices => TaxOfficeChoices(incomeTaxOfficeSearch, incomeTaxOffice);
    public TaxOfficeResponse? VatTaxOffice
    {
        get => vatTaxOffice;
        set { if (value is not null) { vatTaxOffice = value; confirmInactiveTaxOffice = false; Changed(); Changed(nameof(ConfirmInactiveTaxOffice)); } }
    }
    public TaxOfficeResponse? IncomeTaxOffice
    {
        get => incomeTaxOffice;
        set { if (value is not null) { incomeTaxOffice = value; confirmInactiveTaxOffice = false; Changed(); Changed(nameof(ConfirmInactiveTaxOffice)); } }
    }
    public JpkVatFormChoice JpkVatForm
    {
        get => jpkVatForm;
        set { if (value is not null) { jpkVatForm = value; Changed(); } }
    }

    private TaxOfficeResponse[] TaxOfficeChoices(string search, TaxOfficeResponse? selected)
    {
        var key = TaxOfficeSearchKey(search);
        var found = taxOffices.Where(x => (x.IsActive || x.Code == selected?.Code)
                && (key.Length == 0 || x.Code.StartsWith(search.Trim(), StringComparison.Ordinal) || TaxOfficeSearchKey(x.Name).Contains(key, StringComparison.Ordinal)))
            .Take(TaxOfficeChoicesLimit);
        // Wybrana pozycja zawsze na liście, żeby ComboBox jej nie zgubił przy zawężaniu wyszukiwania.
        return [TaxOfficeResponse.None, .. selected is { Code.Length: > 0 } s ? [s] : Array.Empty<TaxOfficeResponse>(),
            .. found.Where(x => x.Code != selected?.Code)];
    }

    // Wyszukiwanie bez polskich znaków i wielkości liter („podgorze” znajduje „KRAKÓW-PODGÓRZE”).
    public static string TaxOfficeSearchKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Trim().Replace('ł', 'l').Replace('Ł', 'L').Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) result.Append(char.ToUpperInvariant(c));
        return result.ToString();
    }

    private async Task ReadTaxSettings()
    {
        if (api == null || profile == null || !IsDataPortSettings) return;
        taxSettings = null; confirmInactiveTaxOffice = false;
        try
        {
            if (taxOffices.Length == 0) taxOffices = await api.TaxOffices();
            AcceptTaxSettings(await api.TaxSettings(profile.CompanyId));
        }
        catch (NotSupportedException) { }
        catch (ApiException ex) when (ex.StatusCode == 403) { taxSettings = null; }
    }

    private void AcceptTaxSettings(CompanyTaxSettingsResponse value)
    {
        if (profile == null || value.CompanyId != profile.CompanyId) throw new ApiException(502, "API zwróciło parametry innej firmy. Odmowa wyświetlenia.");
        taxSettings = value; confirmInactiveTaxOffice = false;
        TaxOfficeResponse Office(string? code, string? name) => code is null ? TaxOfficeResponse.None
            : taxOffices.FirstOrDefault(x => x.Code == code) ?? new TaxOfficeResponse(code, name ?? "(spoza słownika)", false);
        vatTaxOffice = Office(value.VatTaxOfficeCode, value.VatTaxOfficeName);
        incomeTaxOffice = Office(value.IncomeTaxOfficeCode, value.IncomeTaxOfficeName);
        jpkVatForm = JpkVatFormChoices.FirstOrDefault(x => x.Code == value.JpkVatForm) ?? JpkVatFormChoices[0];
        jpkMergeEntryParts = value.JpkMergeEntryParts;
        VatDeductionProportions.Clear();
        foreach (var row in value.Proportions) VatDeductionProportions.Add(new VatDeductionProportionRow(row));
        vatTaxOfficeSearch = incomeTaxOfficeSearch = "";
    }

    public Task SaveTaxSettings() => SaveTaxSettings(false);
    public Task ConfirmTaxSettings() => SaveTaxSettings(true);

    private Task SaveTaxSettings(bool acceptWarning)
    {
        if (!CanEditTaxSettings) return Task.CompletedTask;
        return Run(async () =>
        {
            var request = new CompanyTaxSettingsRequest(Blank(vatTaxOffice?.Code), Blank(incomeTaxOffice?.Code), jpkVatForm.Code,
                taxSettings!.RowVersion, acceptWarning, jpkMergeEntryParts);
            try
            {
                AcceptTaxSettings(await api!.SaveTaxSettings(profile!.CompanyId, request));
                message = "Zapisano parametry podatkowe firmy.";
            }
            catch (ApiException ex) when (ex.Code == "tax_office_inactive")
            {
                confirmInactiveTaxOffice = true;
                message = ex.Message;
            }
        });
        static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public void CancelInactiveTaxOffice() { confirmInactiveTaxOffice = false; ChangedAll(); }

    private void ResetTaxSettings()
    {
        taxSettings = null; confirmInactiveTaxOffice = false; vatTaxOfficeSearch = incomeTaxOfficeSearch = "";
        jpkMergeEntryParts = true; VatDeductionProportions.Clear();
    }
}
