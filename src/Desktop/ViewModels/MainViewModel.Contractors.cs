using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Kartoteka kontrahentów: lista (ADR-057/058) oraz otwieranie i zamykanie karty. Sama karta — ContractorCardViewModel
// (Stabilizacja 3, §12 krok 10): powstaje przy otwarciu, przejście z podglądu do edycji i otwarcie podmiotu grupy
// dzieją się w tym samym modelu, zamknięcie karty (także zmiana firmy, nawigacja, koniec sesji) go usuwa.
public sealed partial class MainViewModel
{
    private ContractorResponse? selectedContractor;
    private ContractorCardViewModel? card;
    // Data stanu wykazu MF, wpisane nazwy nowej formy i stanowiska i ostatnie słowniki — jak dotąd pamiętane między
    // kartami; zmiana firmy zaczyna od nowa.
    private ContractorCardMemory cardMemory = new();
    private bool hasNextPage;
    private (string, string, bool, string) loadedFilter;

    private string searchText = "";
    public string SearchText { get => searchText; set { if (searchText == value) return; searchText = value; Changed(); if (CanBrowse && !busy) _ = LoadContractors(); } }
    public string FilterCountry { get; set; } = "";
    // ADR-092 §11.25: lista pokazuje kontrahentów aktywnych, pozostałych — na życzenie albo z autofiltru kolumny „Status”.
    private bool showInactiveContractors;
    public bool ShowInactiveContractors { get => showInactiveContractors; set { if (showInactiveContractors == value) return; showInactiveContractors = value; Changed(); if (CanBrowse && !busy) _ = LoadContractors(); } }
    // ADR-058: kartoteka to kontrahenci z kodem; na żądanie także pozostali z bazy (np. z importu dokumentów).
    private bool showOutsideContractors;
    public bool ShowOutsideContractors { get => showOutsideContractors; set { if (showOutsideContractors == value) return; showOutsideContractors = value; Changed(); if (CanBrowse && !busy) _ = LoadContractors(); } }
    public ContractorCardViewModel? Card => card;
    public bool IsContractorReadOnly => card?.IsContractorReadOnly == true;
    public bool CanShowSelectedContractor => CanBrowse && selectedContractor != null;
    public bool CanEditSelectedContractor => CanShowSelectedContractor && CanEditContractors;
    public bool CanEditContractors => CanViewContractors && selectedCompany?.CanEditContractors == true;
    public bool CanManagePesel => HasCompanyPermission("ManageContractorPesel");
    public bool CanBrowse => CanViewContractors && screen == ActiveScreen.Contractors && !IsEditing && !IsOwnPasswordChange;
    public bool IsBrowsingWorkspace => IsWorkspace && screen == ActiveScreen.Contractors && !IsEditing && !IsOwnPasswordChange;
    public bool IsEditing => card is not null;
    public bool HasMoreContractors => hasNextPage;
    public ContractorResponse? SelectedContractor
    {
        get => selectedContractor;
        set { selectedContractor = value; ChangedAll(); }
    }


    // ADR-058: „Nowy” zaczyna się od NIP (MainViewModel.NewContractor.cs); formularz ręczny — „Bez NIP”.
    private bool CanStartNewContractor => !busy && CanEditContractors && !IsEditing && !IsOwnPasswordChange &&
        screen is ActiveScreen.Dashboard or ActiveScreen.Contractors;
    public void NewContractor()
    {
        if (!CanStartNewContractor) return;
        CancelContractorLoading();
        newContractorStart = true; NewContractorNumber = ""; message = "";
        ChangedAll();
    }

    public void NewContractorManually() { if (CanStartNewContractor) OpenNewContractorForm(null); }

    private bool HasCompanyPermission(string permission) => selectedCompany?.Permissions.Contains(permission, StringComparer.Ordinal) == true;

    private ContractorCardViewModel NewCard(bool fromDocument = false, bool codeRequired = false)
    {
        card?.Detach();
        return new(api!, profile!.CompanyId, Host, cardMemory, new ContractorCardAccess(
            () => CanEditContractors,
            HasCompanyPermission,
            new TableAccess(() => DetailSort, () => DetailFilters),
            new TableAccess(() => CardHistorySort, () => CardHistoryFilters),
            id => tableViews.ContainsKey(id) ? Task.CompletedTask : ReadTableView(id),
            StartContractorEdit,
            row => { selectedContractor = row; contractorsLoaded = false; },
            () => contractorsLoaded = false,
            () => { Changed(nameof(WorkspaceOperations)); Changed(nameof(WindowOperations)); },
            ResetSession,
            () => discardAction = null), fromDocument, codeRequired);
    }

    private void OpenNewContractorForm(Action<ContractorEditor>? fill)
    {
        if (busy || !CanEditContractors || IsEditing || api is null || profile is null) return;
        newContractorStart = false;
        card = NewCard();
        card.OpenNew(fill);
        message = "";
        ChangedAll();
    }

    public Task ShowContractor() => OpenContractor(true);
    public Task EditContractor() => OpenContractor(false);
    // ADR-062: z podglądu do edycji — na zakładkę wybraną w podglądzie przez użytkownika (albo przy „Dodaj…”),
    // inaczej na dane główne (domyślna zakładka podglądu Adresy nie przenosi się do edycji).
    public async Task StartContractorEdit() => await StartContractorEdit(false);
    private async Task StartContractorEdit(bool keepTab)
    {
        if (card is not { CanStartContractorEdit: true } preview) return;
        var keep = keepTab || preview.PreviewTabChosen ? preview.Tab : 0;
        // Kontrahent z otwartej karty, nie z listy: karta z dokumentu albo z pulpitu pokazuje kontrahenta, którego lista
        // może nie mieć, a wtedy sama czyści swoje zaznaczenie.
        await Run(() => OpenContractorCore(false, preview.Editor?.Id));
        if (keep != 0 && card is { IsContractorReadOnly: false } open) await open.EnterTab(keep);
    }
    private Task OpenContractor(bool readOnly) => Run(() => OpenContractorCore(readOnly));
    private async Task OpenContractorCore(bool readOnly, int? contractorId = null)
    {
        if (!CanViewContractors || api is null || profile is null || (contractorId ?? selectedContractor?.Id) is not { } id)
            throw new ArgumentException("Zaznacz kontrahenta do otwarcia.");
        if (!readOnly && !CanEditContractors) return;
        CancelContractorLoading();
        var row = await api.Contractor(profile.CompanyId, id);
        CheckContractorCompany(row);
        card ??= NewCard();
        await card.Open(row, readOnly);
    }

    public void CancelEditor()
    {
        if (busy || card is null) return;
        if (card.IsCardFromDocument ? card.HasCardChanges : HasUnsavedChanges) { RequestDiscard(CloseEditor); return; }
        CloseEditor();
    }
    // ADR-059: po zamknięciu karty lista wraca na ten sam wiersz (ergonomia klawiatury).
    private int? reselectContractorId;
    private void CloseEditor()
    {
        if (card is { IsCardFromDocument: true }) { ReturnToDocument(); return; }
        reselectContractorId = card?.Editor is { IsNew: false } closed ? closed.Id : null;
        CloseCard();
        message = "Zamknięto kartotekę.";
        // ADR-105: karta otwarta z SMS-a o podatkach — pod nią jest panel, który czyta kontakt właściciela od nowa.
        _ = taxCalendar is { ShowsSms: true } calendar ? calendar.Sms.Check() : LoadContractors();
        ChangedAll();
    }
    private void CloseCard()
    {
        card?.Detach();
        card = null;
        discardAction = null;
    }

    private void CheckContractorCompany(ContractorResponse row)
    {
        if (profile is null || row.CompanyId != profile.CompanyId)
            throw new ApiException(502, "API zwróciło dane innej firmy. Odmowa wyświetlenia danych.");
    }
    private void ClearContractorState()
    {
        CloseCard();
        cardMemory = new();
        selectedContractor = null;
        hasNextPage = false;
        searchText = "";
        FilterCountry = "";
        showInactiveContractors = false;
        loadedFilter = default;
    }
}
