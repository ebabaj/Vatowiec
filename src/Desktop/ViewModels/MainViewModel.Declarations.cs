using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-072: nawigacja do ekranu RAPORTY → Deklaracje (logika w DeclarationsViewModel). Prawa jak dokumenty:
// odczyt ViewDocuments, dopisywanie i zmiany EditDocuments.
public sealed partial class MainViewModel
{
    private DeclarationsViewModel? declarations;
    public DeclarationsViewModel? Declarations => declarations;
    public bool IsDeclarationsScreen => IsWorkspace && declarations != null;
    public TableViewResponse DeclarationTable => View(DeclarationsViewModel.TableId);
    public TableColumn[] DeclarationColumns => Visible(DeclarationTable);
    public TableSort[] DeclarationSort => SortOf(DeclarationsViewModel.TableId);
    public TableFilter[] DeclarationFilters => FiltersOf(DeclarationsViewModel.TableId);

    public Task OpenDeclarations()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDeclarations(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        declarations = new DeclarationsViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report,
            () => DeclarationSort, () => DeclarationFilters);
        ChangedAll();
        return LoadDeclarations();
    }

    private async Task LoadDeclarations()
    {
        await ReadTableView(DeclarationsViewModel.TableId);
        ChangedAll();
        if (declarations != null) await declarations.Load();
    }
}
