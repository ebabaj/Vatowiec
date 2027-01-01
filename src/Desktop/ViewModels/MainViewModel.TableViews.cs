using System.ComponentModel;
using System.Windows.Input;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Gap — odstęp przed operacją (nowa grupa w kolumnie operacji po prawej).
public sealed record LabeledValue(string Label, string Value);
// ADR-079: Hint — dymek (także na nieaktywnym przycisku), IsClose — zamknięcie ekranu, zawsze ostatnie w kolumnie.
public sealed record WorkspaceOperation(string Label, ICommand Command, string AutomationId, bool Gap = false, string? Hint = null, bool IsClose = false);
public sealed class WorkspaceCommand(Action execute, Func<bool> enabled) : ICommand
{
    public bool CanExecute(object? parameter) => enabled();
    public void Execute(object? parameter) { if (enabled()) execute(); }
    public event EventHandler? CanExecuteChanged { add { } remove { } }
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
    // ADR-089 §12: kolumny pól własnych w widoku tabeli.
    private TableColumn[] OwnColumnsOf(string tableId) => OwnFieldTable.ColumnsOf(View(tableId));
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
        foreach (var table in new[] { TableCatalog.Contractors, TableCatalog.Currencies, TableCatalog.CurrencyRates, TableCatalog.Documents, TableCatalog.KsefInvoices, TableCatalog.VatImports, TableCatalog.DocumentLines, TableCatalog.DocumentVatSummaries, TableCatalog.DocumentAdvances, TableCatalog.VatSuppliers })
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
    private void ResetTableViews() { DiscardPendingTableLayouts(); tableViews.Clear(); confirmedTableViews.Clear(); }
    // ADR-079 §9 (uwaga właściciela 2026-12-12: „oddzielne okno kolumn nie jest potrzebne”): kolumny wybiera się ptaszkami
    // w menu nagłówka tabeli (ChangeColumnVisibility — zapis od razu). Osobnej operacji „Kolumny…” nie ma
    // (ADR-092 §3.3, uwaga właściciela 2026-12-23).

    // „Przywróć domyślny układ” (mój układ) oraz — administrator instalacji — układ domyślny dla wszystkich.
    public async Task SaveTableLayoutAs(string tableId, bool installation, bool reset)
    {
        string? reloadTable = null;
        await Run(async () =>
        {
            if (api == null || profile == null || TableCatalog.Find(tableId) is not { } table || !CanReadTable(table) ||
                installation && !IsInstallationAdministrator) return;
            await RequireSavedTableLayouts();
            var view = View(tableId);
            var response = await api.SaveTableView(profile.CompanyId, tableId,
                new(reset ? null : view.VisibleColumns, RowVersion: installation ? view.InstallationVersion : view.UserVersion, Reset: reset,
                    ColumnOrder: reset ? null : view.ColumnOrder ?? view.Columns.OrderBy(c => c.Order).Select(c => c.Id).ToArray(),
                    ColumnWidths: reset ? null : view.ColumnWidths), installation);
            // Zapis układu instalacji nie zmienia mojego widoku — po nim czytamy widok, który obowiązuje mnie.
            var mine = installation ? await api.TableView(profile.CompanyId, tableId) : response;
            tableViews[tableId] = mine; confirmedTableViews[tableId] = mine;
            NotifyTableLayout(tableId);
            var columnsChanged = !view.VisibleColumns.ToHashSet(StringComparer.Ordinal).SetEquals(mine.VisibleColumns);
            if (tableId == "Contractors" && columnsChanged) await LoadPage(0);
            // Dokumenty i KSeF: filtr ukrytej (albo znów widocznej) kolumny zmienia wynik — wczytujemy po zapisie.
            else if (columnsChanged && tableFilters.ContainsKey(tableId)) reloadTable = tableId;
            ConfirmTableLayout(installation
                ? reset ? "Usunięto domyślny układ instalacji." : "Zapisano układ jako domyślny dla wszystkich."
                : "Przywrócono domyślny układ tabeli.");
        });
        if (reloadTable != null) { NotifyTableState(); await ReloadTable(reloadTable); }
    }

    // ADR-079 §9: autofiltr (lejki w nagłówku) włączany i wyłączany z menu nagłówka, osobno dla każdej tabeli, zapamiętany
    // lokalnie dla API/loginu. Wyłączenie usuwa filtry tej tabeli — niewidoczny filtr myliłby wynik.
    private string[] autoFilterOff = [];
    public string[] AutoFilterOffTables => autoFilterOff;
    public async Task SetAutoFilter(string tableId, bool on)
    {
        if (on != autoFilterOff.Contains(tableId, StringComparer.Ordinal)) return;
        autoFilterOff = on ? autoFilterOff.Where(id => id != tableId).ToArray() : [.. autoFilterOff, tableId];
        Changed(nameof(AutoFilterOffTables));
        if (signedInLoginTarget is { } target && session != null)
            try { SaveLoginProfile(ProfileFor(target) with { AutoFilterOff = autoFilterOff.Length == 0 ? null : autoFilterOff }); }
            catch (LocalLoginStorageException) { /* Wybór działa do końca sesji okna. */ }
        if (!on && FiltersOf(tableId).Length > 0) await ClearFilters(tableId);
    }
    private void ApplyAutoFilterPreference(LoginTarget target)
    {
        autoFilterOff = loginPreferences.Find(target)?.AutoFilterOff?.Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray() ?? [];
        Changed(nameof(AutoFilterOffTables));
    }
    // ADR-079: operacje ekranu w kolumnie po prawej — „Zamknij” zawsze ostatnie i wraca tam, skąd użytkownik przyszedł.
    public WorkspaceOperation[] WorkspaceOperations => IsBrowsingWorkspace ? [
        Operation("Nowy", NewContractor, () => CanEditContractors),
        Operation("Pokaż", () => _ = ShowContractor(), () => CanShowSelectedContractor),
        Operation("Edytuj", () => _ = EditContractor(), () => CanEditSelectedContractor),
        .. ContractorDocumentsOperation(true),
        Operation("Odśwież", () => _ = LoadContractors(), () => CanBrowse),
        CloseOperation("CloseContractors", CloseContractors)] : card is { } open ? ContractorCardOperations(open) : IsCurrencyScreen && currencies is { } c ? (c.IsCurrencySettings ? (WorkspaceOperation[])[
        Operation("Odśwież", () => _ = c.RefreshCurrencies(), () => !c.CurrencyActivityPrompt),
        Operation("Aktywuj", () => c.BeginCurrencyActivity(true), () => c.CanStartCurrencyActivity),
        Operation("Dezaktywuj", () => c.BeginCurrencyActivity(false), () => c.CanStartCurrencyActivity),
        .. IsCompanyCurrencies ? [] : new[] { new WorkspaceOperation("Kursy walut NBP", new WorkspaceCommand(() => c.ShowCurrencySettings(false), () => CanInteract && CanViewRates && !c.CurrencyActivityPrompt), "RatesTab", Gap: true) },
        CloseOperation("CloseCurrencies", CloseCurrencies)
        ] : new[] {
        Operation("Odśwież", () => _ = c.LoadRates(), () => CanViewRates),
        new WorkspaceOperation("Waluty firmy…", new WorkspaceCommand(() => c.ShowCurrencySettings(true), () => CanInteract && CanViewRates), "CurrencySettingsTab",
            Hint: "Aktywne waluty firmy (listy wyboru) i historia zmian"),
        CloseOperation("CloseCurrencies", CloseCurrencies)
        }) : [];

    // ADR-079 §10: liczba kontrahentów na pasku stanu.
    private TableCountResponse? contractorCount;
    private CountView ContractorCount => new(TableCounts.Text("Kontrahenci", contractorCount, contractors.Count, hasNextPage),
        TableCounts.Hint("Kontrahenci", ShowOutsideContractors ? "w bazie firmy" : "w kartotece", ShowInactiveContractors ? "szukanie, autofiltr" : "tylko aktywni, szukanie, autofiltr", contractorCount, hasNextPage));
    private WorkspaceOperation CloseOperation(string automationId, Action close, string label = "Zamknij") =>
        new(label, new WorkspaceCommand(close, () => CanInteract), automationId, Gap: true, IsClose: true);

    // ADR-079: zamknięcie kartoteki kontrahentów — powrót tam, skąd użytkownik przyszedł (bez historii — pulpit).
    public void CloseContractors()
    {
        if (busy || !IsBrowsingWorkspace) return;
        var closing = ClosingKey();
        void Close() { CancelContractorLoading(); DiscardPendingTableLayouts(); Leave(ActiveScreen.Contractors); ChangedAll(); _ = GoBack(closing); }
        if (HasUnsavedChanges) RequestDiscard(Close); else Close();
    }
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
        // ADR-112: błędnie zapisany numer kontrahenta z dokumentami — podgląd skutków i zapis na osobnej zakładce.
        if (card.IsNumberRepairTab && card.NumberRepair is { } repair)
        {
            list.Add(Op("Pokaż skutki", "NumberRepairPreview", () => _ = repair.Preview(), () => true, gap: list.Count > 0));
            list.Add(Op("Zapisz naprawę (Ctrl+S)", "NumberRepairSave", () => _ = repair.Save(), () => repair.CanSave));
            list.Add(Op("Sprawdź w VIES", "NumberRepairVies", () => _ = repair.CheckVies(), () => card.CanVerify));
            list.Add(Op("Anuluj naprawę", "NumberRepairCancel", () => card.SelectedTab = card.IsContractorReadOnly ? ContractorCardViewModel.AddressesTab : ContractorCardViewModel.MainTab, () => true));
        }
        else if (card.CanRepairNumber) list.Add(Op("Napraw numer…", "NumberRepair", () => card.SelectedTab = ContractorCardViewModel.NumberRepairTab, () => true));
        // ADR-060: pozycje (adresy, kontakty, rachunki) — dodanie (w podglądzie przechodzi w edycję),
        // szczegóły zaznaczonej, odświeżenie listy.
        if (card.IsDetailTab && card.HasSavedContractor)
        {
            var first = list.Count > 0;
            var canAdd = card.CanEditDetails || card.CanStartContractorEdit;
            if (canAdd) list.Add(Op(card.Tab switch { ContractorCardViewModel.AddressesTab => "Dodaj adres (Ctrl+N)", ContractorCardViewModel.ContactsTab => "Dodaj kontakt (Ctrl+N)", _ => "Dodaj rachunek (Ctrl+N)" },
                "NewDetail", () => _ = card.AddDetail(), () => true, gap: first));
            list.Add(Op("Szczegóły (Ctrl+O)", "EditDetail", () => _ = card.EditDetail(), () => card.SelectedDetail is not null, gap: first && !canAdd));
            list.Add(Op("Odśwież", "RefreshDetails", () => _ = card.LoadDetails(), () => true));
            if (card.IsBankTab) list.Add(Op("Rachunek w wykazie VAT (MF)", "VerifyMfAccount", () => _ = card.VerifyRegistry("MfAccount"),
                () => card.CanVerify && card.SelectedDetail is not null));
        }
        // ADR-092 §11.9: historia nazwy — nowy wpis i poprawka w kolumnie, formularz pod tabelą.
        if (card.IsNameHistoryTab && card.NameHistory is { } names)
        {
            var gap = list.Count > 0;
            if (names.IsEditing)
            {
                list.Add(Op("Zapisz nazwę (Ctrl+S)", "NameHistorySave", () => _ = names.Save(), () => names.CanEdit));
                list.Add(Op("Anuluj", "NameHistoryCancel", card.CancelName, () => true));
            }
            else
            {
                if (CanEditContractors)
                {
                    list.Add(Op("Nowa nazwa od daty (Ctrl+N)", "NameHistoryNew", () => _ = card.AddName(), () => true, gap: gap));
                    list.Add(Op("Popraw wpis (F2)", "NameHistoryEdit", () => _ = card.CorrectName(), () => names.Selected is not null));
                }
                list.Add(Op("Odśwież", "NameHistoryRefresh", () => _ = names.Load(), () => true, gap: gap && !CanEditContractors));
            }
        }
        if (card.IsChangesTab && card.HasSavedContractor) list.Add(Op("Odśwież", "RefreshContractorChanges", () => _ = card.LoadChanges(), () => true, gap: list.Count > 0));
        if (card is { HasSavedContractor: true, IsCardFromDocument: false }) list.AddRange(ContractorDocumentsOperation(list.Count > 0));
        if (!card.IsNumberRepairTab)
        {
            list.Add(Op("Sprawdź w GUS", "VerifyGus", () => _ = card.VerifyRegistry("Gus"), () => card.CanVerify, gap: true));
            list.Add(Op("Sprawdź na białej liście MF", "VerifyMfTaxpayer", () => _ = card.VerifyRegistry("MfTaxpayer"), () => card.CanVerify));
            list.Add(Op("Sprawdź w VIES", "VerifyVies", () => _ = card.VerifyRegistry("Vies"), () => card.CanVerify));
            if (card.IsVerificationsTab) list.Add(Op("Sam status VAT (MF)", "VerifyMfStatus", () => _ = card.VerifyRegistry("MfStatus"), () => card.CanVerify));
            list.Add(Op("Sprawdź w DataPort", "VerifyDataPort", () => _ = card.VerifyRegistry("DataPort"), () => card.CanVerify));
        }
        list.Add(new(card.IsCardFromDocument ? "Wróć do dokumentu (Esc)" : "Zamknij (Esc)", new WorkspaceCommand(CancelEditor, () => CanInteract), "CancelContractor", true, IsClose: true));
        return [.. list];
    }
    private WorkspaceOperation Operation(string label, Action action, Func<bool> enabled) => new(label,
        new WorkspaceCommand(action, () => CanInteract && enabled()), label switch
        {
            "Nowy" => "NewContractor",
            "Pokaż" => "ShowContractor",
            "Edytuj" => "EditContractor",
            "Odśwież" when IsBrowsingWorkspace => "ShowContractors",
            "Odśwież" when IsCurrencyScreen => "RefreshCurrencies",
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
        RememberReturn(); // ADR-079: „Zamknij” na następnym ekranie wraca tutaj
        DiscardPendingTableLayouts();
        Show(ActiveScreen.Dashboard);
        CloseCard(); ResetCurrencyState(); ResetDataPortSettings();
        ResetGusSettings(); ResetUsersSettings(); ResetPasswordPolicy(); ResetDocumentArea();
    }
}
