using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.20: pierwsze kroki firmy na pulpicie. Odczyt po otwarciu firmy i po każdym powrocie na pulpit, w tle i bez komunikatów błędu.
public sealed partial class MainViewModel
{
    private CompanyStartViewModel? companyStart;
    private bool dashboardShown;
    public CompanyStartViewModel? CompanyStart => companyStart;

    // Wywoływane przy każdej zmianie stanu okna; czyta tylko wtedy, gdy pulpit właśnie się pokazał.
    private void FollowDashboard()
    {
        if (profile is null || companyStart is { } old && old.CompanyId != profile.CompanyId) companyStart = null;
        if (profile is null || dashboardDeadlines is { } shownDeadlines && shownDeadlines.CompanyId != profile.CompanyId) dashboardDeadlines = null;
        var shown = IsDashboard && !busy && !disposed;
        if (shown == dashboardShown && (!shown || companyStart != null)) return;
        dashboardShown = shown;
        if (!shown || api is not { } client || profile is not { } company) return;
        companyStart ??= new(client, company.CompanyId, CanViewDocuments, StartNavigation(), () => PolishTime.Today(clock));
        _ = companyStart.Load();
        if (!CanViewDocuments) return;
        dashboardDeadlines ??= new(client, company.CompanyId, () => PolishTime.Today(clock));
        _ = dashboardDeadlines.Load();
    }

    private CompanyStartNavigation StartNavigation() => new()
    {
        OwnCompany = CanEditContractors ? OpenOwnCompany : null,
        TaxOffices = OpenDataPortSettings,
        TaxForm = () => OpenCompanySettingsAt("AddTaxYear"),
        Integrations = () => OpenCompanySettingsAt("KsefToken"),
        AddDocument = CanEditDocuments ? AddFirstDocument : null,
        Ksef = CanViewDocuments ? OpenKsef : null,
        JpkImport = CanEditDocuments && CanEditContractors ? OpenVatImport : null,
        FakturaXl = CanEditDocuments ? OpenFakturaXl : null,
        LegacyImport = CanImportLegacy ? OpenLegacyImport : null
    };

    private async Task AddFirstDocument()
    {
        await OpenDocuments();
        if (documents is { } list) await list.AddRow();
    }

    // Miejsce długiego ekranu ustawień, które okno ma pokazać po otwarciu (AutomationId pola).
    public event Action<string>? SettingsPlaceRequested;
    private async Task OpenCompanySettingsAt(string place)
    {
        await OpenDataPortSettings();
        if (IsDataPortSettings) SettingsPlaceRequested?.Invoke(place);
    }

    // Karta własnej firmy (kontrahent 0) do edycji; zamknięcie wraca na pulpit, bo to on jest pod kartą.
    public async Task OpenOwnCompany()
    {
        await Run(OpenOwnCompanyCore);
        // Brakuje już tylko adresu (NIP i nazwę podaje się przy zakładaniu firmy) — od razu nowy adres rejestrowy.
        if (card is not { IsContractorReadOnly: false, Editor: { Id: OwnCompanyData.ContractorId } own } open || own.TaxId.Trim().Length == 0 || own.Name.Trim().Length == 0) return;
        await open.EnterTab(ContractorCardViewModel.AddressesTab);
        if (card == open && open.DetailRows.Length == 0) await open.AddDetail();
    }

    private async Task OpenOwnCompanyCore()
    {
        if (!CanEditContractors || api is null || profile is null || IsEditing) return;
        var row = await api.Contractor(profile.CompanyId, OwnCompanyData.ContractorId);
        CheckContractorCompany(row);
        CancelContractorLoading();
        card = NewCard();
        selectedContractor = row;
        await card.Open(row, false);
        message = "Uzupełnij dane swojej firmy i zapisz (Ctrl+S). Adres dodasz na zakładce „Adresy”.";
    }
}
