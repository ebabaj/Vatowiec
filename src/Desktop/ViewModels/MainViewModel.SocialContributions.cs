using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-081 §2.3: nawigacja do ekranu DOKUMENTY → Składki ZUS (logika w SocialContributionsViewModel). Prawa jak dokumenty:
// odczyt ViewDocuments, dodawanie i zmiany EditDocuments.
public sealed partial class MainViewModel
{
    private SocialContributionsViewModel? socialContributions;
    public SocialContributionsViewModel? SocialContributions => socialContributions;
    public bool IsSocialContributionsScreen => IsWorkspace && socialContributions != null;
    public TableViewResponse SocialContributionTable => View(SocialContributionsViewModel.TableId);
    public TableColumn[] SocialContributionColumns => Visible(SocialContributionTable);
    public TableSort[] SocialContributionSort => SortOf(SocialContributionsViewModel.TableId);
    public TableFilter[] SocialContributionFilters => FiltersOf(SocialContributionsViewModel.TableId);

    public Task OpenSocialContributions()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenSocialContributions(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        socialContributions = new SocialContributionsViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report,
            () => SocialContributionSort, () => SocialContributionFilters);
        var opened = socialContributions;
        WatchScreen(opened, () => socialContributions == opened, nameof(SocialContributionOperations));
        ChangedAll();
        return LoadSocialContributions();
    }

    private async Task LoadSocialContributions()
    {
        await ReadTableView(SocialContributionsViewModel.TableId);
        ChangedAll();
        if (socialContributions != null) await socialContributions.Load();
    }

    // ADR-079 §10: operacje ekranu w kolumnie po prawej; panel dodawania pod tabelą ma własne przyciski (jeden element).
    public WorkspaceOperation[] SocialContributionOperations => socialContributions is not { } s ? [] : [
        DocumentOperation("Dodaj składkę", "SocialContributionAdd", s.StartAdding, () => s.CanEdit && !s.IsAdding,
            hint: s.CanEdit ? "Zapłacona składka na ubezpieczenia społeczne albo zdrowotna właściciela" : "Dodawanie i zmiany wymagają prawa do edycji dokumentów."),
        DocumentOperation("Powiel", "SocialContributionDuplicate", () => Fire(s.Duplicate), () => s.CanDuplicate,
            hint: "Dodaje zaznaczone składki za następny miesiąc. Nowe wiersze są zaznaczone, więc kolejne kliknięcie dodaje dalszy miesiąc."),
        DocumentOperation("Usuń", "SocialContributionDelete", () => Fire(s.Delete), () => s.CanDelete),
        DocumentOperation("Odśwież", "SocialContributionRefresh", () => Fire(s.Refresh), () => true, gap: true),
        CloseOperation("SocialContributionsClose", CloseDocumentArea)
    ];
}
