using System.ComponentModel;
using System.Windows.Input;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Gap — odstęp przed operacją (nowa grupa w kolumnie operacji po prawej).
public sealed record LabeledValue(string Label, string Value);
public sealed record WorkspaceOperation(string Label, ICommand Command, string AutomationId, bool Gap = false);
public sealed class WorkspaceCommand(Action execute, Func<bool> enabled) : ICommand
{
    public bool CanExecute(object? parameter) => enabled();
    public void Execute(object? parameter) { if (enabled()) execute(); }
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}
public sealed class ColumnChoice(TableColumn column, bool visible) : INotifyPropertyChanged
{
    public TableColumn Column { get; } = column;
    public string Label => Column.Label;
    public double Width { get; set; } = column.Width ?? TableLayouts.DefaultWidth(column.Id);
    private bool selected = visible;
    public bool IsSelected { get => selected; set { selected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed partial class MainViewModel
{
    private readonly Dictionary<string, TableViewResponse> tableViews = new(StringComparer.Ordinal);
    private bool connectionSettingsExpanded;
    public bool IsConnectionSettingsExpanded { get => connectionSettingsExpanded; set { connectionSettingsExpanded = value; Changed(); } }
    public bool IsAuthenticated => session != null;
    public bool CanUseCompanyMenu => IsWorkspace && !IsOwnPasswordChange;
    public string StatusBarText => session == null ? "" : $"Użytkownik: {CurrentUser} | Firma: {CurrentCompany} | {SessionExpiry}";
    private TableViewResponse View(string tableId) => tableViews.GetValueOrDefault(tableId) ??
        TableCatalog.Factory(tableId, selectedCompany?.Permissions ?? []);
    public TableViewResponse ContractorTable => View("Contractors");
    public TableViewResponse CurrencyTable => View("Currencies");
    public TableViewResponse RateTable => View("CurrencyRates");
    public TableColumn[] ContractorColumns => Visible(ContractorTable);
    public TableColumn[] CurrencyColumns => Visible(CurrencyTable);
    public TableColumn[] RateColumns => Visible(RateTable);
    // ADR-057 krok 5: DOKUMENTY i Faktury z KSeF.
    public TableViewResponse DocumentTable => View("Documents");
    public TableViewResponse KsefTable => View("KsefInvoices");
    public TableColumn[] DocumentColumns => Visible(DocumentTable);
    public TableColumn[] KsefColumns => Visible(KsefTable);
    // ADR-057 krok 6: tabela słownika wybranego na ekranie SŁOWNIKI / Towary i usługi.
    public string DictionaryTableId => documentDictionaries?.TableId ?? TableCatalog.DictionaryId(SharedContracts.DocumentDictionaries.All[0].Name);
    public TableViewResponse DictionaryTable => View(DictionaryTableId);
    public TableColumn[] DictionaryColumns => Visible(DictionaryTable);
    // ADR-057 krok 6b: importy JPK (lista użytkowników — w MainViewModel.Users.cs).
    public TableViewResponse VatImportTable => View("VatImports");
    public TableColumn[] VatImportColumns => Visible(VatImportTable);
    // Prawo odczytu tabeli: lista użytkowników wymaga roli administratora instalacji, pozostałe — prawa firmy.
    private bool CanReadTable(TableDefinition table) => table.ReadPermission == TableCatalog.InstallationAdministrator
        ? IsInstallationAdministrator : selectedCompany?.Permissions.Contains(table.ReadPermission, StringComparer.Ordinal) == true;
    private bool IsDictionaryTable(string tableId) => tableId.StartsWith(TableCatalog.DictionaryPrefix, StringComparison.Ordinal);
    private static TableColumn[] Visible(TableViewResponse view) => TableLayouts.Visible(view);
    private async Task ReadTableViews()
    {
        if (api == null || profile == null) return;
        foreach (var table in new[] { TableCatalog.Contractors, TableCatalog.Currencies, TableCatalog.CurrencyRates, TableCatalog.Documents, TableCatalog.KsefInvoices, TableCatalog.VatImports })
            await ReadTableView(table.Id);
    }
    // Widok jednej tabeli (także słownika wybranego na ekranie — ADR-057 krok 6).
    private async Task ReadTableView(string tableId)
    {
        if (api == null || profile == null || TableCatalog.Find(tableId) is not { } table) return;
        if (!CanReadTable(table)) return;
        {
            try
            {
                var view = await api.TableView(profile.CompanyId, table.Id);
                confirmedTableViews[table.Id] = view;
                if (!pendingTableLayouts.ContainsKey(table.Id)) tableViews[table.Id] = view;
            }
            catch (ApiException ex) when (ex.StatusCode == 503)
            {
                // A controlled rollout may run the new client before the System migration.
                // Factory browsing remains possible; never silently persist local replacement settings.
                tableViews[table.Id] = TableCatalog.Factory(table.Id, selectedCompany?.Permissions ?? []);
                message = "Widoki tabel wymagają aktualizacji bazy System przez administratora po backupie. Wyświetlono kolumny fabryczne.";
            }
        }
    }
    private void ResetTableViews() { DiscardPendingTableLayouts(); tableViews.Clear(); confirmedTableViews.Clear(); columnSettingsTable = null; ColumnChoices = []; }
    private string? columnSettingsTable;
    public bool IsColumnSettingsOpen => columnSettingsTable != null;
    public ColumnChoice[] ColumnChoices { get; private set; } = [];
    public string ColumnSettingsTitle => "Kolumny tabeli: " + TableDisplayNames.For(columnSettingsTable);
    public string ColumnSettingsSource => columnSettingsTable == null ? "" : View(columnSettingsTable).Source switch
    { "User" => "Obowiązuje mój widok", "Installation" => "Obowiązuje domyślny widok instalacji", _ => "Obowiązuje widok fabryczny" };
    public Task OpenColumnSettings(string tableId) => Run(async () =>
    {
        if (api == null || profile == null || TableCatalog.Find(tableId) is not { } table || !CanReadTable(table)) return;
        await RequireSavedTableLayouts();
        tableViews[tableId] = await api.TableView(profile.CompanyId, tableId);
        confirmedTableViews[tableId] = tableViews[tableId];
        columnSettingsTable = tableId; SetColumnChoices();
    });
    private void SetColumnChoices()
    {
        if (columnSettingsTable == null) return;
        var view = View(columnSettingsTable);
        var order = view.ColumnOrder ?? view.Columns.OrderBy(c => c.Order).Select(c => c.Id).ToArray();
        ColumnChoices = order.Where(id => view.Columns.Any(c => c.Id == id)).Select(id => new ColumnChoice(view.Columns.Single(c => c.Id == id), view.VisibleColumns.Contains(id, StringComparer.Ordinal))
        { Width = view.ColumnWidths?.GetValueOrDefault(id, TableLayouts.DefaultWidth(view.Columns.Single(c => c.Id == id))) ?? TableLayouts.DefaultWidth(view.Columns.Single(c => c.Id == id)) }).ToArray();
    }
    public void MoveColumnChoice(ColumnChoice choice, int direction)
    {
        if (busy) return;
        var index = Array.IndexOf(ColumnChoices, choice); var target = index + direction;
        if (index < 0 || target < 0 || target >= ColumnChoices.Length) return;
        var items = ColumnChoices.ToArray(); (items[index], items[target]) = (items[target], items[index]);
        ColumnChoices = items; Changed(nameof(ColumnChoices));
    }
    public void CloseColumnSettings() { if (!busy) { columnSettingsTable = null; ColumnChoices = []; ChangedAll(); } }
    public async Task SaveColumns(bool installation = false, bool reset = false)
    {
        string? reloadTable = null;
        await Run(async () =>
    {
        if (columnSettingsTable == null || api == null || profile == null || installation && !IsInstallationAdministrator) return;
        await RequireSavedTableLayouts();
        var tableId = columnSettingsTable; var view = View(tableId);
        var selected = ColumnChoices.Where(c => c.IsSelected).Select(c => c.Column.Id).ToArray();
        if (!reset && selected.Length == 0) { message = "Wybierz co najmniej jedną kolumnę."; return; }
        var response = await api.SaveTableView(profile.CompanyId, tableId,
            new(reset ? null : selected, RowVersion: installation ? view.InstallationVersion : view.UserVersion, Reset: reset,
                ColumnOrder: reset ? null : ColumnChoices.Select(c => c.Column.Id).ToArray(),
                ColumnWidths: reset ? null : ColumnChoices.ToDictionary(c => c.Column.Id, c => c.Width)), installation);
        tableViews[tableId] = response; confirmedTableViews[tableId] = response;
        SetColumnChoices();
        var columnsChanged = !view.VisibleColumns.ToHashSet(StringComparer.Ordinal).SetEquals(response.VisibleColumns);
        if (tableId == "Contractors" && columnsChanged) await LoadPage(0);
        // Dokumenty i KSeF: filtr ukrytej (albo znów widocznej) kolumny zmienia wynik — wczytujemy po zapisie.
        else if (columnsChanged && tableFilters.ContainsKey(tableId)) reloadTable = tableId;
        message = reset ? "Zresetowano wybrany zakres widoku." : "Zapisano widok tabeli.";
    });
        if (reloadTable != null) { NotifyTableState(); await ReloadTable(reloadTable); }
    }
    public WorkspaceOperation[] WorkspaceOperations => IsBrowsingWorkspace ? [
        Operation("Nowy", NewContractor, () => CanEditContractors),
        Operation("Pokaż", () => _ = ShowContractor(), () => CanShowSelectedContractor),
        Operation("Edytuj", () => _ = EditContractor(), () => CanEditSelectedContractor),
        Operation("Odśwież", () => _ = LoadContractors(), () => CanBrowse)] : card is { } open ? ContractorCardOperations(open) : IsCurrencyScreen && currencies is { } c ? (c.IsCurrencySettings ? new[] {
        Operation("Odśwież", () => _ = c.RefreshCurrencies(), () => !c.CurrencyActivityPrompt),
        Operation("Aktywuj", () => c.BeginCurrencyActivity(true), () => c.CanStartCurrencyActivity),
        Operation("Dezaktywuj", () => c.BeginCurrencyActivity(false), () => c.CanStartCurrencyActivity)
        } : new[] {
        Operation("Odśwież", () => _ = c.LoadRates(), () => CanViewRates),
        Operation("Ustawienia pobierania", () => c.ShowCurrencySettings(true), () => CanViewRates)
        }) : [];
    // ADR-059: wszystkie działania karty kontrahenta w kolumnie po prawej — w podglądzie i w edycji.
    // Sprawdzenie w rejestrach jest dostępne zawsze (także w podglądzie i dla niezapisanych numerów).
    private WorkspaceOperation[] ContractorCardOperations(ContractorCardViewModel card)
    {
        List<WorkspaceOperation> list = [];
        WorkspaceOperation Op(string label, string id, Action action, Func<bool> enabled, bool gap = false) =>
            new(label, new WorkspaceCommand(action, () => CanInteract && enabled()), id, gap);
        if (card.IsContractorReadOnly) list.Add(Op("Edytuj", "EditContractor", () => _ = StartContractorEdit(), () => card.CanStartContractorEdit));
        else
        {
            if (card.IsMainTab) list.Add(Op("Zapisz (Ctrl+S)", "SaveContractor", () => _ = card.SaveContractor(), () => card.CanSaveContractor));
            if (card.IsDetailTab && card.IsDetailEditing)
            {
                list.Add(Op("Zapisz pozycję", "SaveDetail", () => _ = card.SaveDetail(), () => card.CanSaveDetail));
                list.Add(Op("Anuluj pozycję", "CancelDetail", card.CancelDetail, () => true));
            }
            if (card.IsMainTab) list.Add(Op("Sprawdź numery", "ValidateIdentifiers", () => _ = card.CheckIdentifiers(), () => card.CanModifyContractor));
        }
        // ADR-060: pozycje (adresy, kontakty, rachunki) — dodanie (w podglądzie przechodzi w edycję),
        // szczegóły zaznaczonej, odświeżenie listy.
        if (card.IsDetailTab && card.HasSavedContractor)
        {
            var first = list.Count > 0;
            var canAdd = card.CanEditDetails || card.CanStartContractorEdit;
            if (canAdd) list.Add(Op(card.Tab switch { 1 => "Dodaj adres (Ctrl+N)", 2 => "Dodaj kontakt (Ctrl+N)", _ => "Dodaj rachunek (Ctrl+N)" },
                "NewDetail", () => _ = card.AddDetail(), () => true, gap: first));
            list.Add(Op("Szczegóły (Enter)", "EditDetail", () => _ = card.EditDetail(), () => card.SelectedDetail is not null, gap: first && !canAdd));
            list.Add(Op("Odśwież", "RefreshDetails", () => _ = card.LoadDetails(), () => true));
            if (card.IsBankTab) list.Add(Op("Rachunek w wykazie VAT (MF)", "VerifyMfAccount", () => _ = card.VerifyRegistry("MfAccount"),
                () => card.CanVerify && card.SelectedDetail is not null));
        }
        list.Add(Op("Pobierz z GUS", "VerifyGus", () => _ = card.VerifyRegistry("Gus"), () => card.CanVerify, gap: true));
        list.Add(Op("Sprawdź VAT UE", "VerifyVies", () => _ = card.VerifyRegistry("Vies"), () => card.CanVerify));
        list.Add(Op("Podatnik VAT (MF)", "VerifyMfTaxpayer", () => _ = card.VerifyRegistry("MfTaxpayer"), () => card.CanVerify));
        list.Add(Op("Status VAT (WL2)", "VerifyMfStatus", () => _ = card.VerifyRegistry("MfStatus"), () => card.CanVerify));
        list.Add(Op("DataPort (GUS)", "VerifyDataPort", () => _ = card.VerifyRegistry("DataPort"), () => card.CanVerify));
        list.Add(Op(card.IsCardFromDocument ? "Wróć do dokumentu (Esc)" : "Zamknij (Esc)", "CancelContractor", CancelEditor, () => true, gap: true));
        return [.. list];
    }
    private WorkspaceOperation Operation(string label, Action action, Func<bool> enabled) => new(label,
        new WorkspaceCommand(action, () => CanInteract && enabled()), label switch
        {
            "Nowy" => "NewContractor",
            "Pokaż" => "ShowContractor",
            "Edytuj" => "EditContractor",
            "Odśwież" when IsBrowsingWorkspace => "ShowContractors",
            _ => "Workspace" + label
        });

    public Task NavigateContractors() => Run(async () =>
    {
        if (!CanViewContractors) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = NavigateContractors(); }); return; }
        ClearNavigationDrafts();
        Show(ActiveScreen.Contractors);
        await ReadTableViews(); await LoadPage(0);
    });
    private void ClearNavigationDrafts()
    {
        DiscardPendingTableLayouts();
        Show(ActiveScreen.Dashboard);
        CloseCard(); ResetCurrencyState(); ResetDataPortSettings();
        ResetGusSettings(); ResetUsersSettings(); ResetPasswordPolicy(); ResetDocumentArea();
    }
}
