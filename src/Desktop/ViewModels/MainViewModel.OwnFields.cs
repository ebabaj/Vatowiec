using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-089 §12: nawigacja i operacje ekranu Ustawienia instalacji → Pola własne (logika w OwnFieldsViewModel). Ekran działa także bez otwartej firmy.
public sealed partial class MainViewModel
{
    private OwnFieldsViewModel? ownFields;
    public OwnFieldsViewModel? OwnFields => ownFields;
    public bool IsOwnFieldsScreen => session != null && screen == ActiveScreen.OwnFields;
    public TableViewResponse OwnFieldsTableView => View(OwnFieldsViewModel.TableId);
    public TableColumn[] OwnFieldsTableColumns => Visible(OwnFieldsTableView);
    public TableSort[] OwnFieldsSort => SortOf(OwnFieldsViewModel.TableId);
    public TableFilter[] OwnFieldsFilters => FiltersOf(OwnFieldsViewModel.TableId);

    // ADR-089 §14 (polecenie właściciela 2027-01-01): z menu nagłówka tabeli wprost do pól jej kartoteki. „Zamknij” wraca do tej tabeli.
    public Task ManageOwnFields(string tableId) => ManageOwnFields(tableId, false);
    private Task ManageOwnFields(string tableId, bool discard)
    {
        if (!IsInstallationAdministrator || IsOwnPasswordChange || api == null || OwnColumns.PlaceOf(tableId) is not { } place) return Task.CompletedTask;
        if (busy) { Report("Trwa inna operacja — otwórz pola własne po jej zakończeniu."); return Task.CompletedTask; }
        if (!discard && HasUnsavedChanges) { RequestDiscard(() => { documents?.DropPending(); _ = ManageOwnFields(tableId, true); }); return Task.CompletedTask; }
        CancelContractorLoading();
        // Otwarty formularz zamykamy: po powrocie ma się otworzyć z nowymi polami, a lista zostaje na swoim miejscu.
        if (Current()?.Key == "Documents") { documents!.Close(); keptDocuments = documents; keptPeriod = workingPeriod; }
        if (documentDictionaries is { } dictionary) { dictionary.Cancel(); keptDictionaries = dictionary; }
        if (screen == ActiveScreen.Contractors && DocumentsOwner is { } owner) { var fromCard = card is not null; contractorReturn = () => ReturnToContractor(owner.Id, fromCard); }
        try { ClearNavigationDrafts(); }
        finally { keptDocuments = null; keptDictionaries = null; contractorReturn = null; }
        return OpenOwnFields(place);
    }

    public Task OpenOwnFields() => OpenOwnFields(null);
    private async Task OpenOwnFields(string? place)
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange || api == null) return;
        Show(ActiveScreen.OwnFields);
        var opened = ownFields = new OwnFieldsViewModel(api, Run, Report, () => SortOf(OwnFieldsViewModel.TableId), () => FiltersOf(OwnFieldsViewModel.TableId)) { FieldsChanged = RefreshOwnColumns, Place = place, IsFromTable = place is not null };
        WatchScreen(opened, () => ownFields == opened, nameof(OwnFieldOperations));
        ChangedAll();
        await Run(() => ReadTableView(OwnFieldsViewModel.TableId));
        if (ownFields == opened) await opened.Load();
    }

    public void CloseOwnFields()
    {
        if (busy) return;
        var toTable = ownFields?.IsFromTable == true;
        ownFields = null;
        if (toTable) { Leave(ActiveScreen.OwnFields); ChangedAll(); _ = GoBack(null); return; }
        Show(ActiveScreen.InstallationSettings); ChangedAll();
    }

    // Nowe, przemianowane albo ukryte pole od razu zmienia kolumny tabel otwartej firmy (kolumny własne dokłada serwer).
    private async Task RefreshOwnColumns(string place)
    {
        foreach (var id in confirmedTableViews.Keys.Where(x => OwnColumns.PlaceOf(x) == place).ToArray()) await ReadTableView(id);
    }

    public WorkspaceOperation[] OwnFieldOperations => ownFields is not { } t ? [] : t.IsForm ? [
        DocumentOperation("Zapisz pole", "OwnFieldsSave", () => Fire(t.SaveNew), () => true),
        CloseOperation("OwnFieldsCancel", t.Cancel, "Wróć do listy bez zapisywania")
    ] : [
        DocumentOperation("Dodaj pole…", "OwnFieldsAdd", t.Start, () => true, hint: "Nowe pole w wybranej kartotece, dokumencie, ewidencji albo pliku JPK."),
        DocumentOperation(t.ToggleLabel, "OwnFieldsToggle", () => Fire(t.Toggle), () => t.CanToggle, hint: "Ukryte pole znika z formularzy i tabel. Wpisane wartości zostają."),
        DocumentOperation("Odśwież", "OwnFieldsRefresh", () => Fire(t.Load), () => true, gap: true),
        CloseOperation("OwnFieldsClose", CloseOwnFields)
    ];
}
