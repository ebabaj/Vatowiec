using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-086 §5: nawigacja i operacje ekranu Ustawienia instalacji → Reguły podatkowe (logika w TaxRulesViewModel). Jedna tabela, której
// układ zależy od części zestawu; ekran działa także bez otwartej firmy.
public sealed partial class MainViewModel
{
    private TaxRulesViewModel? taxRules;
    public TaxRulesViewModel? TaxRules => taxRules;
    public bool IsTaxRulesScreen => session != null && screen == ActiveScreen.TaxRules;
    public string TaxRuleTableId => taxRules?.TableId ?? TaxRulesViewModel.Tables[0];
    public TableViewResponse TaxRuleTableView => View(TaxRuleTableId);
    public TableColumn[] TaxRuleTableColumns => Visible(TaxRuleTableView);
    public TableSort[] TaxRuleSort => SortOf(TaxRuleTableId);
    public TableFilter[] TaxRuleFilters => FiltersOf(TaxRuleTableId);
    private static bool IsTaxRuleTable(string tableId) => TaxRulesViewModel.Tables.Contains(tableId);

    public async Task OpenTaxRules()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange || api == null) return;
        Show(ActiveScreen.TaxRules);
        var opened = taxRules = new TaxRulesViewModel(api, Run, Report, Companies, SortOf, FiltersOf);
        var table = opened.TableId;
        opened.PropertyChanged += (_, _) =>
        {
            if (taxRules != opened || opened.TableId == table) return;
            table = opened.TableId;
            foreach (var name in new[] { nameof(TaxRuleTableId), nameof(TaxRuleTableView), nameof(TaxRuleTableColumns), nameof(TaxRuleSort), nameof(TaxRuleFilters) }) Changed(name);
        };
        WatchScreen(opened, () => taxRules == opened, nameof(TaxRuleOperations));
        ChangedAll();
        await Run(async () => { foreach (var id in TaxRulesViewModel.Tables) await ReadTableView(id); });
        if (taxRules == opened) await opened.Load();
    }

    public void CloseTaxRules()
    {
        if (busy) return;
        taxRules = null; Show(ActiveScreen.InstallationSettings); ChangedAll();
    }

    public WorkspaceOperation[] TaxRuleOperations => taxRules is not { } t ? [] : t.IsList ? [
        DocumentOperation("Pokaż zestaw (Enter)", "TaxRulesOpen", () => Fire(t.Open), () => t.HasChosen),
        .. TaxRuleCopies(t),
        DocumentOperation(t.DeleteLabel, "TaxRulesDelete", () => Fire(() => ConfirmTaxRules(t.DeleteQuestion, t.Delete)), () => t.CanDelete && AdministrationPrompts != null, gap: true,
            hint: "Usuwa własny zestaw. Reguł programu nie da się usunąć."),
        DocumentOperation("Odśwież", "TaxRulesRefresh", () => Fire(t.Refresh), () => true, gap: true),
        ColumnsOperation(t.TableId, "TaxRulesColumnsOperation", () => true),
        CloseOperation("TaxRulesClose", CloseTaxRules)
    ] : [
        .. t.IsDraft ? new[] {
            DocumentOperation("Zatwierdź…", "TaxRulesApprove", () => Fire(() => ConfirmTaxRules(t.ApproveQuestion, t.Approve)), () => t.CanApprove && AdministrationPrompts != null, hint: t.ApproveHint),
            DocumentOperation("Dodaj wiersz", "TaxRulesAddRow", () => Fire(t.AddRow), () => t.CanEditRows, gap: true,
                hint: "Nowy wiersz na końcu listy. Wartości zmienia się w komórkach (F2), każda zapisuje się od razu."),
            DocumentOperation("Usuń wiersz", "TaxRulesDeleteRow", () => Fire(t.DeleteRow), () => t.CanEditRow),
            DocumentOperation("Wyżej", "TaxRulesUp", () => Fire(() => t.Move(-1)), () => t.CanMoveUp, hint: "Kolejność kroków jest kolejnością liczenia."),
            DocumentOperation("Niżej", "TaxRulesDown", () => Fire(() => t.Move(1)), () => t.CanMoveDown, hint: "Kolejność kroków jest kolejnością liczenia.") }
        : TaxRuleCopies(t),
        DocumentOperation("Nazwy i funkcje", "TaxRulesHelp", t.ToggleHelp, () => true, gap: true, hint: "Dane i funkcje, których można użyć w formułach."),
        DocumentOperation("Próbne przeliczenie", "TaxRulesTrial", () => t.SelectedSection = TaxRulesViewModel.Sections[^1], () => !t.IsTrial, hint: t.TrialHint),
        .. t.IsOwn ? new[] { DocumentOperation(t.DeleteLabel, "TaxRulesDelete", () => Fire(() => ConfirmTaxRules(t.DeleteQuestion, t.Delete)), () => t.CanDelete && AdministrationPrompts != null, gap: true) } : [],
        DocumentOperation("Odśwież", "TaxRulesRefresh", () => Fire(t.Refresh), () => true, gap: true),
        ColumnsOperation(t.TableId, "TaxRulesColumnsOperation", () => true),
        CloseOperation("TaxRulesBack", () => Fire(t.Back), "Wróć do listy zestawów")
    ];

    private WorkspaceOperation[] TaxRuleCopies(TaxRulesViewModel t) => [
        DocumentOperation("Popraw", "TaxRulesEdit", () => Fire(() => t.Copy(false)), () => t.HasChosen, gap: true,
            hint: "Tworzy szkic z tego zestawu. Po zatwierdzeniu zastępuje go dla jego okresów; do tego czasu nic się nie zmienia."),
        DocumentOperation("Skopiuj na następny rok", "TaxRulesNextYear", () => Fire(() => t.Copy(true)), () => t.HasChosen,
            hint: "Tworzy szkic na cały rok po ostatnim okresie tego zestawu — zmieniasz stawki, progi i źródło prawne.")
    ];

    private async Task ConfirmTaxRules(string question, Func<Task> action)
    {
        if (AdministrationPrompts is { } prompts && question.Length > 0 && await prompts.Confirm(question)) await action();
    }
}
