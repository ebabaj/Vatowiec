using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080: nawigacja i operacje ekranu IMPORTY → „Import ze starego VATowca” (logika w LegacyImportViewModel).
public sealed partial class MainViewModel
{
    private LegacyImportViewModel? legacyImport;
    private LegacyImportViewModel? lastLegacyImport; // powrót z karty kontrahenta albo dokumentu — ta sama paczka i zakładka
    public LegacyImportViewModel? LegacyImport => legacyImport;
    public bool IsLegacyImportScreen => IsWorkspace && legacyImport != null;
    public bool CanImportLegacy => CanViewDocuments && CanEditDocuments && CanEditContractors;
    public string LegacyImportTableId => legacyImport?.TableId ?? LegacyImportViewModel.FindingsTable;
    public TableViewResponse LegacyImportTableView => View(LegacyImportTableId);
    public TableColumn[] LegacyImportColumns => Visible(LegacyImportTableView);
    public TableSort[] LegacyImportSort => SortOf(LegacyImportTableId);
    public TableFilter[] LegacyImportFilters => FiltersOf(LegacyImportTableId);
    private static bool IsLegacyImportTable(string tableId) => LegacyImportViewModel.Tables.Contains(tableId);

    // Wybór katalogu z dysku — podaje okno. null — użytkownik zrezygnował.
    public Func<string, Task<string?>>? FolderPicker { get; set; }

    public Task OpenLegacyImport() => OpenLegacyImport(null);
    private Task ReopenLegacyImport() => OpenLegacyImport(lastLegacyImport);

    private async Task OpenLegacyImport(LegacyImportViewModel? last)
    {
        if (!CanImportLegacy || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenLegacyImport(last); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = legacyImport = last?.BelongsTo(api, selectedCompany.CompanyId) == true ? last : NewLegacyImport(api, selectedCompany.CompanyId);
        ChangedAll();
        foreach (var id in LegacyImportViewModel.Tables) await ReadTableView(id);
        ChangedAll();
        if (legacyImport == opened) await opened.Load();
    }

    private LegacyImportViewModel NewLegacyImport(IVatowiecApiClient client, Guid companyId)
    {
        var created = new LegacyImportViewModel(client, companyId, CanImportLegacy, Run, Report, SortOf, FiltersOf);
        var table = created.TableId;
        created.PropertyChanged += (_, _) =>
        {
            if (legacyImport != created || created.TableId == table) return;
            table = created.TableId;
            foreach (var name in new[] { nameof(LegacyImportTableId), nameof(LegacyImportTableView), nameof(LegacyImportColumns), nameof(LegacyImportSort), nameof(LegacyImportFilters) }) Changed(name);
        };
        WatchScreen(created, () => legacyImport == created, nameof(LegacyImportOperations));
        return created;
    }

    private void CloseLegacyImport()
    {
        if (legacyImport is { } open) lastLegacyImport = open;
        legacyImport = null;
    }

    public WorkspaceOperation[] LegacyImportOperations => legacyImport is not { } t ? [] : [
        DocumentOperation("Wskaż katalog…", "LegacyImportChoose", () => Fire(() => ChooseLegacyFolder(t)), () => t.CanImport && FolderPicker != null,
            hint: "Katalog jednej firmy starego VATowca. Program czyta tylko dane księgowe — plików kadrowo-płacowych nie wysyła."),
        DocumentOperation("Przyjmij dane", "LegacyImportAccept", () => Fire(t.AcceptPackage), () => t.CanAccept,
            hint: t.AcceptHint ?? "Zapisuje kopię danych w bazie plików firmy. Dokumentów ani kontrahentów jeszcze nie przenosi."),
        ColumnsOperation(t.TableId, "LegacyImportColumnsOperation", () => true),
        CloseOperation("LegacyImportClose", CloseDocumentArea)
    ];

    private async Task ChooseLegacyFolder(LegacyImportViewModel screen)
    {
        if (FolderPicker is { } pick && await pick("Katalog firmy starego VATowca") is { } directory) await screen.Choose(directory);
    }
}
