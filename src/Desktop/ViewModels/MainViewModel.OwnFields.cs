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

    public async Task OpenOwnFields()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange || api == null) return;
        Show(ActiveScreen.OwnFields);
        var opened = ownFields = new OwnFieldsViewModel(api, Run, Report, () => SortOf(OwnFieldsViewModel.TableId), () => FiltersOf(OwnFieldsViewModel.TableId)) { FieldsChanged = RefreshOwnColumns };
        WatchScreen(opened, () => ownFields == opened, nameof(OwnFieldOperations));
        ChangedAll();
        await Run(() => ReadTableView(OwnFieldsViewModel.TableId));
        if (ownFields == opened) await opened.Load();
    }

    public void CloseOwnFields()
    {
        if (busy) return;
        ownFields = null; Show(ActiveScreen.InstallationSettings); ChangedAll();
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
