using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

public partial class MainWindow : Window, IProgramWindow
{
    private readonly MainViewModel model;
    private readonly DispatcherTimer expiryTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    // ADR-068: Latarnia KSeF — przeliczenie co 15 s, odczyt z API co 5 minut (żądanie nie przedłuża sesji).
    private readonly DispatcherTimer lighthouseTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    public MainWindow() : this(new MainViewModel(preferencesStore: new FileLoginPreferencesStore(), credentialStore: new WindowsLoginCredentialStore(),
        trustStore: new FileServerTrustStore())
    { KsefNoticeStore = new FileKsefNoticeStore() })
    { }

    // ADR-090 §18.3: przycisk trafia do drogi użytkownika, zanim wykona swoją operację. Napis powiązany z danymi (Binding) pomijamy.
    static MainWindow() => Button.ClickEvent.AddClassHandler<Button>((button, e) =>
    {
        if (!ReferenceEquals(e.Source, button) || GetTopLevel(button)?.DataContext is not MainViewModel model || AutomationProperties.GetAutomationId(button) == "ReportShownError") return;
        var label = button.DataContext is WorkspaceOperation operation && operation.Command == button.Command ? operation.Label
            : button is TableFiltersButton ? TableFiltersButton.Label
            : button.Content is string text && BindingOperations.GetBindingExpressionBase(button, ContentProperty) is null ? text : null;
        if (ReportTrail.Button(label, (button.DataContext as DocumentPartyBox)?.Title) is { } step) model.Trail.Action(step);
    });

    public MainWindow(MainViewModel model)
    {
        this.model = model;
        InitializeComponent();
        // ADR-093: kolejne okna z innymi firmami; w instalacji na jednym komputerze tworzy je PersonalSetupWindow.
        model.Windows.Register(model, this);
        model.Windows.Show ??= (next, from) => new MainWindow(next).ShowBeside(from);
        DataContext = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.ApiAddress) or nameof(MainViewModel.UserName)) PasswordInput.Text = "";
            if (!model.IsOwnPasswordChange) ClearOwnPasswords();
        };
        Activated += (_, _) => model.RefreshSavedPasswordState();
        // ADR-057 krok 4: zatwierdzona komórka kartoteki — zapis pola w tle.
        AddHandler(TableCells.CellCommittedEvent, (_, e) =>
        {
            model.Trail.Action(ReportTrail.Cell(e.Column.Id, e.Column.Label));
            if (e.Row is ContractorResponse row) Run(() => model.WriteContractorCell(row, e.Column.Id, e.Text));
            else if (e.Row is DetailTableRow detail) Run(() => model.Card?.WriteDetailCell(detail, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-060
            else if (e.Row is VatEntryTableRowView entry) Run(() => model.VatRegisters?.WriteCell(entry, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-069
            else if (e.Row is DeclarationRow declaration) Run(() => model.Declarations?.WriteCell(declaration, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-072
            else if (e.Row is EuSummaryDocumentRow euDocument) Run(() => model.EuSummary?.WriteCell(euDocument, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-096
            else if (e.Row is TaxReturnTableRow taxReturn) Run(() => model.TaxReturn?.WriteCell(taxReturn, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-103
            else if (e.Row is SocialContributionRow contribution) Run(() => model.SocialContributions?.WriteCell(contribution, e.Column.Id, e.Text, e.ToMarked) ?? Task.CompletedTask); // ADR-081
            else if (e.Row is IncomeTaxTableRow lumpSum && model.LumpSum is { } lumpSumScreen) Run(() => lumpSumScreen.WriteCell(lumpSum, e.Column.Id, e.Text)); // ADR-085
            else if (e.Row is RevenueEntryRow revenue) Run(() => model.Revenue?.WriteCell(revenue, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-085
            else if (e.Row is IncomeTaxTableRow incomeTax) Run(() => model.IncomeTax?.WriteCell(incomeTax, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-084
            else if (e.Row is AssetRow asset) Run(() => model.Assets?.WriteCell(asset, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-087
            else if (e.Row is TaxRuleRow taxRule) Run(() => model.TaxRules?.WriteCell(taxRule, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-086
            else if (e.Row is OwnFieldRow ownField) Run(() => model.OwnFields?.WriteCell(ownField, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-089 §12
            else if (e.Row is JpkDefinitionRow jpkDefinition) Run(() => model.JpkDefinitions?.WriteCell(jpkDefinition, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-089
            else if (e.Row is KpirEntryRow kpirEntry) Run(() => model.Kpir?.WriteCell(kpirEntry, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-082
            else if (e.Row is KpirInventoryRow kpirInventory) Run(() => model.Kpir?.WriteInventoryCell(kpirInventory, e.Column.Id, e.Text) ?? Task.CompletedTask); // ADR-089 §12
            else if (e.Row is KpirInventoryItemRow inventoryItem) model.Kpir?.Inventory?.SetCell(inventoryItem, e.Column.Id, e.Text); // ADR-082 §8: pozycja spisu — szkic, zapis „Zapisz spis”
            else if (e.Row is DocumentListItem document) Run(() => model.Documents?.WriteCell(document, e.Column.Id, e.Text, e.Choice, e.ToMarked) ?? Task.CompletedTask); // ADR-079
            else if (e.Row is DocumentDetailRow detailRow) Run(() => model.ActiveDetails?.Write(detailRow, e.Column.Id, e.Text, e.Choice, e.ToMarked) ?? Task.CompletedTask); // ADR-092
            else if (e.Row is DictionaryTableRow dictionaryRow) Run(() => model.DocumentDictionaries?.WriteCell(dictionaryRow, e.Column.Id, e.Text, e.Choice, e.ToMarked) ?? Task.CompletedTask); // ADR-092 §4.7 B
            else if (e.Row is LineRow line) model.Documents?.Editor?.SetLineCell(line, e.Column.Id, e.Text, e.Choice); // ADR-079 §13: pozycja dokumentu — zmiana w szkicu, zapis przyciskiem „Zapisz”
        });
        // ADR-062: próba edycji zablokowanej komórki (np. NIP kontrahenta z dokumentami) — komunikat, co zrobić.
        AddHandler(TableCells.CellLockedEvent, (_, e) => model.ReportLockedCell(e.Message));
        // ADR-079 §13: ID zaznaczonego rekordu dowolnej tabeli na pasku stanu — zaznaczenie albo wejście do tabeli.
        AddHandler(Avalonia.Controls.Primitives.SelectingItemsControl.SelectionChangedEvent, (s, e) => ShowRecordOf(e.Source), RoutingStrategies.Bubble, true);
        AddHandler(GotFocusEvent, (_, e) => ShowRecordOf(e.Source), RoutingStrategies.Bubble, true);
        // ADR-057 krok 5: tabele ekranów DOKUMENTY i Faktury z KSeF — te same obsługi nagłówka co tabele okna.
        WireTable(DocumentsScreen.DocumentTable); WireTable(KsefScreen.InvoiceTable); WireTable(DictionariesScreen.DictionaryTable);
        WireTable(VatImportScreen.ImportTable); WireTable(UsersScreen.UserTable);
        WireTable(VatRegistersScreen.EntryTable); WireTable(VatRegistersScreen.PendingTable); WireTable(VatRegistersScreen.BadDebtTable);
        WireTable(DeclarationsScreen.DeclarationTable); // ADR-072
        foreach (var details in new[] { DocumentsScreen.DocumentDetails, KsefScreen.KsefDetails, VatRegistersScreen.VatRegisterDetails, KpirScreen.KpirDetails, RevenueScreen.RevenueDetails, LedgerVatScreen.LedgerVatDetails })
        { WireTable(details.DetailLineTable); WireTable(details.DetailSummaryTable); WireTable(details.DetailAdvanceTable); } // ADR-092 §3.2: szczegóły pod listą
        WireTable(DocumentsScreen.LineTable); // ADR-079 §13: tabela pozycji formularza dokumentu
        WireTable(JpkVatScreen.SupplierTable); // status VAT dostawców (RAPORTY → Plik JPK_VAT)
        WireTable(SocialContributionsScreen.SocialContributionTable); // ADR-081
        WireTable(IncomeTaxScreen.IncomeTaxTable); // ADR-084
        WireTable(RevenueScreen.RevenueTable); WireTable(RevenueScreen.RevenuePendingTable); WireTable(LumpSumScreen.LumpSumTable); // ADR-085
        WireTable(TaxRulesScreen.TaxRuleTable); // ADR-086
        WireTable(JpkDefinitionsScreen.JpkDefinitionTable); // ADR-089
        WireTable(OwnFieldsScreen.OwnFieldTable); // ADR-089 §12
        WireTable(AssetsScreen.AssetTable); // ADR-087
        WireTable(JpkLedgerScreen.JpkLedgerTable); // ADR-088
        WireTable(TaxCalendarScreen.TaxCalendarTable); // ADR-100
        WireTable(LedgerVatScreen.LedgerVatTable); // ADR-102
        WireTable(VatYearScreen.VatYearTable); // ADR-108
        WireTable(TaxReturnScreen.TaxReturnTable); // ADR-103
        WireTable(EuSummaryScreen.EuSummaryTable); WireTable(EuSummaryScreen.EuSummaryDocumentTable); // ADR-096
        WireTable(LegacyImportScreen.LegacyImportTable); // ADR-080
        WireTable(KpirScreen.KpirTable); WireTable(KpirScreen.KpirPendingTable); // ADR-082
        WireTable(KpirScreen.KpirInventoryTable); WireTable(KpirScreen.KpirInventoryItemTable); // ADR-082 §8: spisy z natury
        // ADR-079: wizualizacja PDF z kolumny operacji — plik otwiera domyślny program systemu.
        model.FileOpener = OpenInDefaultProgram;
        model.CopyText = text => ClipboardText.Write(this, text); // ADR-101: rachunek i tytuł przelewu do schowka
        model.FilePicker = PickFile; // ADR-079 §10: „Dodaj z pliku…” i podobne operacje z kolumny po prawej
        model.FolderPicker = PickFolder; // ADR-080: katalog firmy starego programu
        model.AdministrationPrompts = new WindowAdministrationPrompts(this);
        // ADR-079 §9: menu nagłówka tabel (ptaszki kolumn, autofiltr, układ domyślny) — jedna obsługa dla wszystkich tabel.
        AddHandler(ConfigurableTable.TableMenuEvent, (_, e) => Run(() => e.Action switch
        {
            TableMenuAction.Column when e.ColumnId != null => model.ChangeColumnVisibility(e.TableId, e.ColumnId, e.On),
            TableMenuAction.AutoFilter => model.SetAutoFilter(e.TableId, e.On),
            TableMenuAction.SortOnDoubleClick => model.SetSortOnDoubleClick(e.On),
            TableMenuAction.ResetMine => model.SaveTableLayoutAs(e.TableId, installation: false, reset: true),
            TableMenuAction.SaveInstallation => model.SaveTableLayoutAs(e.TableId, installation: true, reset: false),
            TableMenuAction.ResetInstallation => model.SaveTableLayoutAs(e.TableId, installation: true, reset: true),
            TableMenuAction.SaveSheet when e.Source is ConfigurableTable table => model.SaveTableToSheet(e.TableId, table.Columns ?? [], () => TableRows(table)),
            _ => Task.CompletedTask
        }));
        AddHandler(ConfigurableTable.CellCopiedEvent, (_, e) => model.ReportCopiedCell(e.Column.Label, e.Copied, e.WasEmpty)); // ADR-079 §16
        // ADR-079: zmiana firmy — lokalne stany walidacji komórek dotyczą wierszy poprzedniej bazy.
        model.CompanyDataCleared += (_, _) => { foreach (var table in this.GetVisualDescendants().OfType<ConfigurableTable>()) table.ClearLocalCellStates(); };
        // ADR-058: panel „Nowy” (także z panelu operacji) — kursor od razu w polu NIP.
        NewContractorStartPanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && e.NewValue is true) Avalonia.Threading.Dispatcher.UIThread.Post(() => NewContractorNumberInput.Focus());
        };
        model.PropertyChanged += (_, _) => { if (!model.IsDataPortSettings) { DataPortKeyInput.Text = ""; FakturaXlTokenInput.Text = ""; KsefTokenInput.Text = ""; KsefCertificatePassword.Text = ""; } };
        model.PropertyChanged += (_, _) => { if (!model.IsGusSettings || model.InstallationSettings?.IsGusServiceSelected != true || model.IsBusy) GusKeyInput.Text = ""; };
        // ADR-059: klawiatura — po zmianie ekranu (lista, karta) albo zamknięciu menu kursor trafia do treści:
        // na zaznaczony wiersz tabeli albo do karty. Strzałki chodzą po wierszach, a nie otwierają menu.
        model.PropertyChanged += (_, _) => ScheduleContentFocus(false);
        model.SettingsPlaceRequested += ShowSettingsPlace;
        ApplicationMenu.Closed += (_, _) => ScheduleContentFocus(true);
        AddHandler(GotFocusEvent, (_, e) => focusedRows = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(true) is { } row
            && row.FindAncestorOfType<ConfigurableTable>() is not null ? row.FindAncestorOfType<ListBox>() : null, RoutingStrategies.Bubble, true);
        model.PropertyChanged += (_, _) => ReturnToRow();
        expiryTimer.Tick += (_, _) => model.CheckExpiry();
        expiryTimer.Start();
        lighthouseTimer.Tick += (_, _) => Run(async () => { await model.KsefLighthouseTick(); await model.KsefPendingTick(); });
        lighthouseTimer.Start();
        // Siatka bezpieczeństwa dla wyjątków spoza UiActions (np. obsługi w kontrolkach): komunikat
        // w oknie zamiast zamknięcia programu z utratą niezapisanego szkicu (ADR-046).
        Dispatcher.UIThread.UnhandledException += UnhandledUiException;
        Closed += (_, _) => { Dispatcher.UIThread.UnhandledException -= UnhandledUiException; expiryTimer.Stop(); lighthouseTimer.Stop(); model.Windows.Unregister(model); model.Dispose(); };
        Opened += (_, _) => Run(async () =>
        {
            var screen = Screens.ScreenFromWindow(this);
            if (screen is not null)
            {
                MaxHeight = screen.WorkingArea.Height / screen.Scaling;
                MaxWidth = screen.WorkingArea.Width / screen.Scaling;
            }
            // Zgłoszenie #4: okno razem z paskiem tytułu na ekranie (wspólne dla wszystkich okien, WindowPlacement.KeepAllOnScreen).
            WindowPlacement.KeepOnScreen(this);
            await model.InitializeLogin();
            if (model.IsLogin) LoginInput.Focus();
        });
        var confirmedClose = false;
        Closing += (_, e) =>
        {
            if (confirmedClose) return;
            // Stabilizacja 2 (przegląd §2.1 A2): zamknięcie w trakcie zapisu wstrzymane z komunikatem, nie po cichu.
            if (model.IsBusy || model.IsTableLayoutSaving) { e.Cancel = true; model.ReportCloseDeferred(); return; }
            if (!model.HasUnsavedChanges) return;
            e.Cancel = true;
            model.RequestDiscard(() => { confirmedClose = true; Close(); });
        };
    }

    private string? contentKey;
    private bool contentFocusPending, contentFocusForced;
    private void ScheduleContentFocus(bool force)
    {
        contentFocusForced |= force;
        if (contentFocusPending) return;
        contentFocusPending = true;
        Dispatcher.UIThread.Post(FocusContent, DispatcherPriority.Background);
    }
    private void FocusContent()
    {
        contentFocusPending = false;
        var force = contentFocusForced; contentFocusForced = false;
        if (ApplicationMenu.IsOpen || model.DiscardPrompt) return;
        var lists = this.GetVisualDescendants().OfType<ConfigurableTable>().Where(t => t.IsEffectivelyVisible && !t.IsDetails)
            .Select(t => t.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.IsEffectivelyVisible)).OfType<ListBox>().ToList();
        var draft = model.Card?.DetailEditor is { } open ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(open) : 0;
        var key = $"{model.IsEditing}|{model.IsContractorReadOnly}|{model.Card?.Editor?.Id}|{model.Card?.SelectedTab}|{draft}|{model.Card?.IsNameEditing}|{string.Join(",", lists.Select(l => l.Name ?? l.GetHashCode().ToString()))}|{lists.FirstOrDefault()?.ItemCount > 0}";
        if (!force && key == contentKey) return;
        contentKey = key;
        // Nie zabieramy kursora z pola, w którym użytkownik pisze (wyszukiwanie, edycja komórki, filtr w okienku).
        var focused = FocusManager?.GetFocusedElement() as Avalonia.Visual;
        if (!force && focused is not null && (focused is TextBox && focused.IsEffectivelyVisible || !this.IsVisualAncestorOf(focused))) return;
        if (model.Card is { } card)
        {
            if (card.CanModifyContractor && card.IsMainTab) ContractorCodeInput.Focus(NavigationMethod.Tab);
            // ADR-060: otwarta pozycja — pierwsze pole formularza; bez niej — wiersz tabeli pozycji.
            else if (card.IsDetailTab && card.IsDetailEditing && card.CanEditDetails)
                (card.IsBankTab ? DetailAccountNumberInput : card.IsContactsTab ? DetailNameInput : (Control)DetailStreetInput).Focus(NavigationMethod.Tab);
            else if (card.IsDetailTab && DetailRowsList.IsEffectivelyVisible && DetailRowsList.ItemCount > 0) FocusRow(DetailRowsList);
            else if (card.IsNameEditing) NameHistoryNameInput.Focus(NavigationMethod.Tab);
            else if (card.IsHistoryTab && CardHistoryList.IsEffectivelyVisible && CardHistoryList.ItemCount > 0) FocusRow(CardHistoryList);
            else ContractorTabs.Focus(NavigationMethod.Tab);
            return;
        }
        if (model.IsNewContractorStart) { NewContractorNumberInput.Focus(); return; }
        if (lists.FirstOrDefault() is not { } list) return;
        FocusRow(list);
    }
    // Na czas zapisu ekran jest nieczynny i traci kursor — po zapisie komórki wraca on na wiersz tabeli, w którym był (ADR-092 §3.5).
    private ListBox? focusedRows;
    private bool returnPending;
    private void ReturnToRow()
    {
        if (returnPending || focusedRows is null || !model.CanUseForm || FocusManager?.GetFocusedElement() is not null) return;
        returnPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            returnPending = false;
            if (model.CanUseForm && FocusManager?.GetFocusedElement() is null && focusedRows is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true, SelectedIndex: >= 0 } list) FocusRow(list);
        }, DispatcherPriority.Loaded);
    }
    private static void FocusRow(ListBox list)
    {
        if (list.SelectedIndex < 0 && list.ItemCount > 0) list.SelectedIndex = 0;
        if (list.SelectedIndex >= 0) list.ScrollIntoView(list.SelectedIndex);
        if (list.SelectedIndex >= 0 && list.ContainerFromIndex(list.SelectedIndex) is { } row) row.Focus(NavigationMethod.Directional);
        else list.Focus(NavigationMethod.Directional);
    }

    private void Run(Func<Task> action) => UiActions.Run(action, model.ReportUnexpectedError);

    private void UnhandledUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Handled || !model.Windows.ReportsErrors(model)) return; // przy kilku oknach komunikat pokazuje jedno
        System.Diagnostics.Trace.TraceError("VATowiec unhandled UI exception: {0}", e.Exception.GetType().FullName);
        model.ReportUnexpectedError(e.Exception);
        e.Handled = true;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // Nowe okno — tej samej wielkości, trochę niżej i w prawo, żeby nie zakryło w całości okna, z którego je otwarto.
    public void ShowBeside(MainViewModel from)
    {
        if (from.Windows.WindowOf(from) is MainWindow { WindowState: var state } source)
        {
            if (state == WindowState.Maximized) WindowState = WindowState.Maximized;
            else
            {
                Width = source.Width; Height = source.Height;
                var step = (int)(32 * source.RenderScaling);
                WindowStartupLocation = WindowStartupLocation.Manual; Position = source.Position + new Avalonia.PixelVector(step, step);
            }
        }
        Show(); Activate();
    }

    private void CompaniesDoubleTapped(object? sender, TappedEventArgs e) => Run(async () =>
    {
        if (sender is not ListBox list || e.Source is not Avalonia.Visual source) return;
        var item = source.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        if (item == null || list.ItemFromContainer(item) is not CompanyResponse company) return;
        e.Handled = true;
        await model.OpenClickedCompany(company);
    });

    private void SelectVisibleCurrenciesClick(object? sender, RoutedEventArgs e) => model.Currencies?.SelectCurrencies(false);
    private void SelectAllCurrenciesClick(object? sender, RoutedEventArgs e) => model.Currencies?.SelectCurrencies(true);
    private void ClearCurrencySelectionClick(object? sender, RoutedEventArgs e) => model.Currencies?.ClearCurrencySelection();
    private void ActivateCurrenciesClick(object? sender, RoutedEventArgs e) => model.Currencies?.BeginCurrencyActivity(true);
    private void DeactivateCurrenciesClick(object? sender, RoutedEventArgs e) => model.Currencies?.BeginCurrencyActivity(false);
    private void ActivateAllCurrenciesClick(object? sender, RoutedEventArgs e) => model.Currencies?.BeginCurrencyActivity(true, true);
    private void DeactivateAllCurrenciesClick(object? sender, RoutedEventArgs e) => model.Currencies?.BeginCurrencyActivity(false, true);
    private void ConfirmCurrencyActivityClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.ConfirmCurrencyActivity() ?? Task.CompletedTask);
    private void CancelCurrencyActivityClick(object? sender, RoutedEventArgs e) => model.Currencies?.CancelCurrencyActivity();

    private async Task Login()
    {
        var password = PasswordInput.Text ?? "";
        PasswordInput.Text = "";
        await model.Login(password);
    }

    private void LoginClick(object? sender, RoutedEventArgs e) => Run(() => Login());
    private void UsersSettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenUsersSettings());
    private void CompanyOperationsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenCompanyOperations());
    private void ProvisionCompanyClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.ProvisionCompany() ?? Task.CompletedTask);
    private void RefreshCompanyOperationsClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.RefreshCompanyOperations() ?? Task.CompletedTask);
    private void RetryCompanyOperationClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.RetryCompanyOperation() ?? Task.CompletedTask);
    private void CompanyOperationsPreviousClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.RefreshCompanyOperations(-1) ?? Task.CompletedTask);
    private void CompanyOperationsNextClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.RefreshCompanyOperations(1) ?? Task.CompletedTask);
    private void CloseCompanyOperationsClick(object? sender, RoutedEventArgs e) => Run(() => model.CloseCompanyOperations());
    private void SaveBackupPolicyClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.SaveBackupPolicy() ?? Task.CompletedTask);
    private void RequestCompanyDeleteClick(object? sender, RoutedEventArgs e) => model.CompanyOperationsScreen?.RequestCompanyDelete();
    private void OpenRestoreClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenRestore());
    private void OpenBackupFolderClick(object? sender, RoutedEventArgs e) => model.CompanyBackups?.OpenFolder();
    private void OpenImportFolderClick(object? sender, RoutedEventArgs e) => model.CompanyOperationsScreen?.OpenImportFolder();
    private void RefreshRestoreSourcesClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.RefreshRestoreSources() ?? Task.CompletedTask);
    private void RequestRestoreClick(object? sender, RoutedEventArgs e) => model.CompanyOperationsScreen?.RequestRestore();
    private void ConfirmRestoreClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.ConfirmRestore() ?? Task.CompletedTask);
    private void CancelRestoreConfirmationClick(object? sender, RoutedEventArgs e) => model.CompanyOperationsScreen?.CancelRestoreConfirmation();
    private void ConfirmCompanyDeleteClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.ConfirmCompanyDelete() ?? Task.CompletedTask);
    private void CancelCompanyDeleteConfirmationClick(object? sender, RoutedEventArgs e) => model.CompanyOperationsScreen?.CancelCompanyDeleteConfirmation();
    private void CancelCompanyOperationClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyOperationsScreen?.CancelCompanyOperation() ?? Task.CompletedTask);
    private void CompanyBackupsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenCompanyBackups());
    private void RequestCompanyBackupClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyBackups?.RequestCompanyBackup() ?? Task.CompletedTask);
    private void RefreshCompanyBackupsClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyBackups?.RefreshCompanyBackups() ?? Task.CompletedTask);
    private void SaveBackupScheduleClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyBackups?.SaveBackupSchedule() ?? Task.CompletedTask);
    private void CloseCompanyBackupsClick(object? sender, RoutedEventArgs e) => model.CloseCompanyBackups();
    // ADR-092 §11.20: przyciski pierwszych kroków prowadzą do właściwych ekranów.
    private void CompanyStartClick(object? sender, RoutedEventArgs e) => Run(() => (sender as Control)?.DataContext is CompanyStartAction action ? action.Run() : Task.CompletedTask);
    private void ShowSettingsPlace(string place) => Dispatcher.UIThread.Post(() =>
    {
        if (this.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetAutomationId(x) == place) is not { } target) return;
        target.BringIntoView(new Avalonia.Rect(0, 0, target.Bounds.Width, target.Bounds.Height + 120)); target.Focus(); // razem z przyciskiem zapisu pod polem
    }, DispatcherPriority.Background);
    private void BackupFromReminderClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyBackups?.BackupFromReminder() ?? Task.CompletedTask);
    private void SnoozeBackupReminderClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyBackups?.SnoozeBackupReminder() ?? Task.CompletedTask);
    private void PasswordPolicyClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenPasswordPolicy());
    // ADR-047: certyfikat serwera i parowanie stacji.
    private void ServerCertificateClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenServerCertificate());
    private void ExchangeRateAdministrationClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenExchangeRateAdministration());
    private void PrintTemplatesClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenPrintTemplates()); // ADR-083
    private void OwnFieldsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenOwnFields()); // ADR-089 §12
    private void JpkDefinitionsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenJpkDefinitions()); // ADR-089
    private void TaxRulesClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenTaxRules()); // ADR-086
    private void ApplyConnectionCodeClick(object? sender, RoutedEventArgs e) => model.ApplyConnectionCode();
    private void ForgetServerTrustClick(object? sender, RoutedEventArgs e) => model.ForgetServerTrust();
    private void OpenConnectionFileClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Otwórz plik połączenia VATowiec",
            AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Plik połączenia VATowiec")
                { Patterns = ["*" + SharedContracts.ServerTls.ConnectionFile.Extension] }]
        });
        if (files.Count != 1) return;
        await using var stream = await files[0].OpenReadAsync();
        var buffer = new byte[SharedContracts.ServerTls.ConnectionFile.MaxBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length))) > 0) length += read;
        model.ImportConnectionFile(length > SharedContracts.ServerTls.ConnectionFile.MaxBytes ? "" : System.Text.Encoding.UTF8.GetString(buffer, 0, length));
    });
    private async Task SavePasswordPolicy()
    {
        if (model.PasswordPolicyScreen is not { PasswordPolicyEditor: { } editor } screen) return;
        var confirm = editor.IsEnabled || await AdministrationDialogs.Confirm(this,
            "Wyłączyć wymagania złożoności haseł w całej instalacji? Nie będzie ograniczeń długości ani klas znaków. Historia i ważność hasła pozostają niezależne.");
        if (confirm) await screen.SavePasswordPolicy(!editor.IsEnabled);
    }
    private void SavePasswordPolicyClick(object? sender, RoutedEventArgs e) => Run(() => SavePasswordPolicy());
    private void RefreshPasswordPolicyClick(object? sender, RoutedEventArgs e) => Run(() => model.PasswordPolicyScreen?.RefreshPasswordPolicy() ?? Task.CompletedTask);
    private void ClosePasswordPolicyClick(object? sender, RoutedEventArgs e) => model.ClosePasswordPolicy();
    private void PolicyHistoryPreviousClick(object? sender, RoutedEventArgs e) => Run(() => model.PasswordPolicyScreen?.LoadPolicyHistory(-1) ?? Task.CompletedTask);
    private void PolicyHistoryRefreshClick(object? sender, RoutedEventArgs e) => Run(() => model.PasswordPolicyScreen?.LoadPolicyHistory(0) ?? Task.CompletedTask);
    private void PolicyHistoryNextClick(object? sender, RoutedEventArgs e) => Run(() => model.PasswordPolicyScreen?.LoadPolicyHistory(1) ?? Task.CompletedTask);
    private void OwnPasswordClick(object? sender, RoutedEventArgs e) => model.OpenOwnPasswordChange();
    private void ClearOwnPasswords() { OwnCurrentPassword.Text = ""; OwnNewPassword.Text = ""; OwnRepeatPassword.Text = ""; }
    private void CancelOwnPasswordClick(object? sender, RoutedEventArgs e) { ClearOwnPasswords(); model.CancelOwnPasswordChange(); }
    private async Task ChangeOwnPassword()
    {
        if (OwnNewPassword.Text != OwnRepeatPassword.Text) { model.ReportOwnPasswordMismatch(); return; }
        var current = OwnCurrentPassword.Text ?? ""; var replacement = OwnNewPassword.Text ?? "";
        ClearOwnPasswords(); await model.ChangeOwnPassword(current, replacement);
    }
    private void ChangeOwnPasswordClick(object? sender, RoutedEventArgs e) => Run(() => ChangeOwnPassword());
    private void OwnPasswordKeyDown(object? sender, KeyEventArgs e) => Run(async () => { if (e.Key == Key.Enter) { e.Handled = true; await ChangeOwnPassword(); } });
    private void ForgetLoginClick(object? sender, RoutedEventArgs e) => Run(async () => { PasswordInput.Text = ""; await model.ForgetLoginCredentials(); });
    private void SetDefaultCompanyClick(object? sender, RoutedEventArgs e) => Run(() => model.SetDefaultCompany());
    private void ClearDefaultCompanyClick(object? sender, RoutedEventArgs e) => Run(() => model.ClearDefaultCompany());
    private void FinanceDirectionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox box || !(box.IsDropDownOpen || box.IsKeyboardFocusWithin)) return;
        if (model.Card?.Finance is not { } finance) return;
        finance.FinanceDirectionIndex = box.SelectedIndex;
        // A guarded/rejected switch must also restore the control's visual value.
        if (box.SelectedIndex != finance.FinanceDirectionIndex)
            box.SetCurrentValue(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedIndexProperty, finance.FinanceDirectionIndex);
    }
    // A rebinding ComboBox may temporarily select its placeholder. Only an
    // interactive choice edits the code; the server snapshot drives presentation.
    private void TradePaymentSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: Vatowiec.SharedContracts.PaymentMethodResponse item } box &&
            (box.IsDropDownOpen || box.IsKeyboardFocusWithin) && model.Card?.Finance is { } finance) finance.SelectedTradePayment = item;
    }
    private void TradeCurrencySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: Vatowiec.SharedContracts.FinanceCurrency item } box &&
            (box.IsDropDownOpen || box.IsKeyboardFocusWithin) && model.Card?.Finance is { } finance) finance.SelectedTradeCurrency = item;
    }
    private void LimitCurrencySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: FinanceCurrency item } box &&
            (box.IsDropDownOpen || box.IsKeyboardFocusWithin) && model.Card?.Finance is { } finance) finance.SelectedLimitCurrency = item;
    }
    private void RateCurrencySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: FinanceCurrency item } box &&
            (box.IsDropDownOpen || box.IsKeyboardFocusWithin) && model.Currencies is { } currencies) currencies.SelectedRateCurrency = item;
    }
    private void ShowInactiveRateCurrenciesClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        if (sender is CheckBox box && model.Currencies is { } currencies) await currencies.ShowInactiveCurrencies(box.IsChecked == true);
    });
    private void PasswordKeyDown(object? sender, KeyEventArgs e) => Run(async () =>
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Login();
    });
    private void OpenCompanyClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenCompany());
    private void RefreshCompaniesClick(object? sender, RoutedEventArgs e) => Run(() => model.RefreshCompanies());
    private void ContractorsClick(object? sender, RoutedEventArgs e) => Run(() => model.LoadContractors());
    private void NavigateContractorsClick(object? sender, RoutedEventArgs e) => Run(() => model.NavigateContractors());
    private void DocumentsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenDocuments());
    private void DocumentDictionariesClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenDocumentDictionaries());
    private void VatImportClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenVatImport());
    private void DeclarationsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenDeclarations()); // ADR-072
    private void SocialContributionsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenSocialContributions()); // ADR-081
    private void IncomeTaxClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenIncomeTax()); // ADR-084
    private void RevenueClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenRevenue()); // ADR-085
    private void LumpSumClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenLumpSum());
    private void AssetsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenAssets()); // ADR-087
    private void KpirClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenKpir()); // ADR-082
    private void JpkVatClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenJpkVat()); // ADR-075
    private void JpkLedgerClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenJpkLedger()); // ADR-088
    private void TaxCalendarClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenTaxCalendar()); // ADR-100
    private void DashboardDeadlineClick(object? sender, RoutedEventArgs e) => Run(() => (sender as Control)?.DataContext is DashboardDeadline item ? model.OpenTaxDeadline(item.Item) : Task.CompletedTask);
    private void VatYearClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenVatYear()); // ADR-108
    private void LedgerVatClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenLedgerVat()); // ADR-102
    private void TaxReturnsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenTaxReturns()); // ADR-103
    private void EuSummaryClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenEuSummary()); // ADR-096
    private void LegacyImportClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenLegacyImport()); // ADR-080
    private void LegacyContractorsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenLegacyContractors()); // ADR-080 §10.12
    private void LegacyProductsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenLegacyProducts());
    private void ProductsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenDocumentDictionaries("Products"));
    private void TableLayoutPreview(object? sender, ColumnLayoutEventArgs e)
    {
        if (sender is ConfigurableTable table && e.Width.HasValue) model.PreviewColumnWidth(table.TableId, e.ColumnId, e.Width.Value);
    }
    private void TableLayoutCommitted(object? sender, ColumnLayoutEventArgs e) => Run(async () =>
    {
        if (sender is ConfigurableTable table) await model.ChangeTableLayout(table.TableId, e.ColumnId, e.BeforeColumnId, e.Width);
    });
    // ADR-057 krok 3: lejek w nagłówku otwiera autofiltr kolumny; menu nagłówka czyści wszystkie filtry.
    public TableFilterFlyout? OpenedFilter { get; private set; }
    private void TableFilterRequested(object? sender, ColumnFilterEventArgs e)
    {
        if (sender is not ConfigurableTable table) return;
        var id = table.TableId;
        OpenedFilter = new TableFilterFlyout(e.Column, model.FiltersOf(id).FirstOrDefault(f => f.Column == e.Column.Id),
            search => model.ColumnValues(id, e.Column.Id, search),
            filter => model.ApplyFilter(id, e.Column.Id, filter), model.ReportUnexpectedError);
        OpenedFilter.ShowAt(e.Anchor);
    }
    private void TableClearFiltersRequested(object? sender, EventArgs e) => Run(() => model.ClearFilters((sender as ConfigurableTable)?.TableId ?? ""));
    // ADR-057 krok 2: kliknięcie nagłówka sortuje (Shift — kolejny poziom), przewinięcie do końca doczytuje.
    private void TableSortRequested(object? sender, ColumnSortEventArgs e) => Run(async () =>
    {
        if (sender is ConfigurableTable table) await model.ChangeSort(table.TableId, e.ColumnId, e.Add);
    });
    private void TableMoreRowsRequested(object? sender, EventArgs e) => Run(() => model.LoadMoreRows((sender as ConfigurableTable)?.TableId));
    private static IEnumerable<object> TableRows(ConfigurableTable table) =>
        ((table.Rows as ItemsControl ?? table.Rows?.GetVisualDescendants().OfType<ListBox>().FirstOrDefault())?.ItemsView ?? Enumerable.Empty<object?>()).OfType<object>();
    private async Task<string?> PickFolder(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
    }

    private async Task<FilePickResult> PickFile(FilePickRequest request)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = request.Title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(request.TypeName) { Patterns = request.Patterns }, FilePickerFileTypes.All]
        });
        if (files.Count != 1) return FilePickResult.Cancelled;
        await using var stream = await files[0].OpenReadAsync();
        if (stream.CanSeek && stream.Length > request.MaxBytes) return new(null, request.TooLarge);
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        if (memory.Length > request.MaxBytes) return new(null, request.TooLarge);
        return new(new PickedFile(files[0].Name, memory.ToArray(), files[0].TryGetLocalPath()), null);
    }

    private async Task OpenInDefaultProgram(string path)
    {
        if (Launcher is not { } launcher || !await launcher.LaunchFileInfoAsync(new FileInfo(path)))
            model.ReportNotice($"Nie udało się otworzyć pliku w domyślnym programie (czy jest zainstalowany program do {(Path.GetExtension(path).ToLowerInvariant() switch { ".pdf" => "plików PDF", ".xlsx" => "arkuszy, np. LibreOffice", _ => "takich plików" })}?). Plik zapisano: {path}");
    }
    // Zaznaczony wiersz najbliższej listy (tabeli) — źródłem jest sama lista albo kontrolka w jej wierszu; inne pola nie zmieniają ID.
    private void ShowRecordOf(object? source)
    {
        var list = source as ListBox ?? (source as Avalonia.Visual)?.FindAncestorOfType<ListBox>();
        if (list?.SelectedItem is { } row) model.ShowRecord(row);
    }
    private void WireTable(ConfigurableTable table)
    {
        table.FilterRequested += TableFilterRequested;
        table.ClearFiltersRequested += TableClearFiltersRequested;
        table.SortRequested += TableSortRequested;
        table.MoreRowsRequested += TableMoreRowsRequested;
        table.LayoutPreview += TableLayoutPreview;
        table.LayoutCommitted += TableLayoutCommitted;
    }
    private void RetryTableLayoutClick(object? sender, RoutedEventArgs e) => Run(() => model.RetryTableLayoutSave());
    private void AcceptTableLayoutConflictClick(object? sender, RoutedEventArgs e) => Run(() => model.RetryTableLayoutSave(true));
    private void ReloadTableLayoutClick(object? sender, RoutedEventArgs e) => Run(() => model.ReloadSavedTableLayouts());
    // ADR-092 §11.9: firma u góry menu — lista firm rozwijana na miejscu; wybór od razu przełącza firmę (pyta o niezapisane zmiany).
    private void MenuCompaniesOpening(object? sender, EventArgs e) => Run(model.LoadMenuCompanies);
    private void MenuCompanyChosen(object? sender, CompanyResponse company) => Run(() => model.SwitchCompany(company.CompanyId));
    private void MenuCompanyWindowChosen(object? sender, CompanyResponse company) => Run(() => model.OpenInNewWindow(company));
    private void AddCompanyClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        await model.AddCompany();
        if (model.IsNewCompanyVisible) Dispatcher.UIThread.Post(() => NewCompanyPanel.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus());
    });
    private void CancelNewCompanyClick(object? sender, RoutedEventArgs e) => model.CancelNewCompany();
    private void OpenCompanyWindowClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenSelectedInNewWindow());
    private void ChangeCompanyClick(object? sender, RoutedEventArgs e) => Run(() => model.ChangeCompany());
    private void LogoutClick(object? sender, RoutedEventArgs e) => Run(() => model.Logout());
    // ADR-090: zakładka do opisu miejsca w zgłoszeniu. Zdarzenie dochodzi też z list wewnątrz zakładki — liczą się tylko same zakładki.
    private void ContractorTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && sender is TabControl { SelectedItem: TabItem tab }) model?.RememberReportTab(ReportPlaces.ContractorCard, tab.Header as string);
    }
    private void ReportBugClick(object? sender, RoutedEventArgs e) => Run(() => new BugReportWindow(model.CreateBugReport(fromMessage: false)).ShowDialog(this));
    private void ReportShownErrorClick(object? sender, RoutedEventArgs e) => Run(() => new BugReportWindow(model.CreateBugReport(fromMessage: true)).ShowDialog(this));
    private void AboutClick(object? sender, RoutedEventArgs e) => Run(async () => await HelpDialogs.About(this, await model.ReadAbout()));
    private void LicensesClick(object? sender, RoutedEventArgs e) => Run(() => HelpDialogs.Licenses(this, ViewModels.HelpInfo.Licenses()));
    private void NewContractorClick(object? sender, RoutedEventArgs e) { model.NewContractor(); NewContractorNumberInput.Focus(); }
    // ADR-058: start „Nowy” od NIP.
    private void StartNewContractorClick(object? sender, RoutedEventArgs e) => Run(async () => { await model.StartNewContractor(); if (model.IsEditing) ContractorCodeInput.Focus(); });
    private void NewContractorNumberKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; StartNewContractorClick(sender, e); }
        else if (e.Key == Key.Escape) { e.Handled = true; model.CancelNewContractor(); }
    }
    private void NewContractorManuallyClick(object? sender, RoutedEventArgs e) { model.NewContractorManually(); ContractorCodeInput.Focus(); }
    private void CancelNewContractorClick(object? sender, RoutedEventArgs e) => model.CancelNewContractor();
    private void EditContractorClick(object? sender, RoutedEventArgs e) => Run(async () => { await model.EditContractor(); ContractorCodeInput.Focus(); });
    private void ContractorDoubleTapped(object? sender, TappedEventArgs e) => Run(async () =>
    {
        if (sender is not ListBox list || e.Source is not Avalonia.Visual source) return;
        var item = source.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        if (item == null || list.ItemFromContainer(item) is not ContractorResponse row) return;
        e.Handled = true; model.SelectedContractor = row;
        await model.ShowContractor();
    });
    private void KeepMineFieldClick(object? sender, RoutedEventArgs e) => Run(() => model.KeepMineFieldValue());
    private void KeepServerFieldClick(object? sender, RoutedEventArgs e) => model.KeepServerFieldValue();
    private void ValidateBankAccountClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.ValidateBankAccount() ?? Task.CompletedTask);
    private void ApplyBankNameClick(object? sender, RoutedEventArgs e) => model.Card?.ApplyBankNameProposal();
    private void ApplyBankBicClick(object? sender, RoutedEventArgs e) => model.Card?.ApplyBankBicProposal();
    private void AcceptIdentifiersClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.AcceptIdentifierWarning() ?? Task.CompletedTask);
    // ADR-050: historia nazwy kontrahenta.
    private void DataPortSettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenDataPortSettings());
    private void GusSettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenGusSettings());
    private void SaveRegistrySettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.InstallationSettings?.SaveRegistryConfiguration() ?? Task.CompletedTask);
    private void RefreshRegistrySettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.InstallationSettings?.RefreshRegistryConfigurations() ?? Task.CompletedTask);
    private void SaveGusKeyClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        var key = GusKeyInput.Text ?? ""; GusKeyInput.Text = "";
        if (model.InstallationSettings is { } settings) await settings.SaveGusKey(key);
    });
    private void RefreshGusStatusClick(object? sender, RoutedEventArgs e) => Run(async () => { GusKeyInput.Text = ""; if (model.InstallationSettings is { } settings) await settings.RefreshGusStatus(); });
    private void SaveGusNameMatchClick(object? sender, RoutedEventArgs e) => Run(() => model.InstallationSettings?.SaveGusNameMatch() ?? Task.CompletedTask);
    private void RequestGusDeleteClick(object? sender, RoutedEventArgs e) { GusKeyInput.Text = ""; model.InstallationSettings?.RequestGusDelete(); }
    private void DeleteGusKeyClick(object? sender, RoutedEventArgs e) => Run(() => model.InstallationSettings?.DeleteGusKey() ?? Task.CompletedTask);
    private void CancelGusDeleteClick(object? sender, RoutedEventArgs e) => model.InstallationSettings?.CancelGusDelete();
    private void CloseGusSettingsClick(object? sender, RoutedEventArgs e) => model.CloseGusSettings();
    private void GusWebsiteClick(object? sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://api.stat.gov.pl/Home/RegonApi") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
    private void CurrenciesClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenCurrencies());
    private void CurrencySettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenCurrencies(true));
    private void CurrencyRatesTabClick(object? sender, RoutedEventArgs e) => model.Currencies?.ShowCurrencySettings(false);
    private void CurrencySettingsTabClick(object? sender, RoutedEventArgs e) => model.Currencies?.ShowCurrencySettings(true);
    private void CloseCurrenciesClick(object? sender, RoutedEventArgs e) => model.CloseCurrencies();
    private void SaveCurrencyClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.SaveCurrencySettings() ?? Task.CompletedTask);
    private void RefreshCurrenciesClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.RefreshCurrencies() ?? Task.CompletedTask);
    private void CancelCurrencyClick(object? sender, RoutedEventArgs e) => model.Currencies?.CancelCurrencyChanges();
    private void FilterRatesClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.LoadRates() ?? Task.CompletedTask);
    private void ClearRateFiltersClick(object? sender, RoutedEventArgs e) => Run(async () => { if (model.Currencies is { } currencies) { currencies.ClearRateFilters(); await currencies.LoadRates(); } });
    private void CurrencyHistoryClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.LoadCurrencyHistory() ?? Task.CompletedTask);
    private void PreviousCurrencyHistoryClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.PreviousCurrencyHistory() ?? Task.CompletedTask);
    private void NextCurrencyHistoryClick(object? sender, RoutedEventArgs e) => Run(() => model.Currencies?.NextCurrencyHistory() ?? Task.CompletedTask);
    private void SaveDataPortKeyClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        var key = DataPortKeyInput.Text ?? "";
        DataPortKeyInput.Text = "";
        if (model.CompanyIntegrations is { } integrations) await integrations.SaveDataPortKey(key);
    });
    private void RefreshDataPortStatusClick(object? sender, RoutedEventArgs e) => Run(async () => { DataPortKeyInput.Text = ""; await model.RefreshDataPortStatus(); });
    private void RequestDataPortDeleteClick(object? sender, RoutedEventArgs e) { DataPortKeyInput.Text = ""; model.CompanyIntegrations?.RequestDataPortDelete(); }
    private void DeleteDataPortKeyClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyIntegrations?.DeleteDataPortKey() ?? Task.CompletedTask);
    private void CancelDataPortDeleteClick(object? sender, RoutedEventArgs e) => model.CompanyIntegrations?.CancelDataPortDelete();
    // ADR-053: token FakturaXL — pole czyszczone po zapisie, token nigdy nie wraca do okna.
    private void SaveFakturaXlTokenClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        var token = FakturaXlTokenInput.Text ?? "";
        FakturaXlTokenInput.Text = "";
        if (model.CompanyIntegrations is { } integrations) await integrations.SaveFakturaXlToken(token);
    });
    private void RequestFakturaXlDeleteClick(object? sender, RoutedEventArgs e) { FakturaXlTokenInput.Text = ""; model.CompanyIntegrations?.RequestFakturaXlDelete(); }
    private void DeleteFakturaXlTokenClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyIntegrations?.DeleteFakturaXlToken() ?? Task.CompletedTask);
    private void CancelFakturaXlDeleteClick(object? sender, RoutedEventArgs e) => model.CompanyIntegrations?.CancelFakturaXlDelete();
    private void FakturaXlClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenFakturaXl());
    // ADR-055: KSeF — ustawienia firmy i skrzynka faktur.
    private void SaveKsefSettingsClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        var token = KsefTokenInput.Text;
        KsefTokenInput.Text = "";
        if (model.CompanyIntegrations is { } integrations) await integrations.SaveKsefSettings(token);
    });
    private void RequestKsefDeleteClick(object? sender, RoutedEventArgs e) { KsefTokenInput.Text = ""; model.CompanyIntegrations?.RequestKsefDelete(); }
    private void DeleteKsefTokenClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyIntegrations?.DeleteKsefToken() ?? Task.CompletedTask);
    private void CancelKsefDeleteClick(object? sender, RoutedEventArgs e) => model.CompanyIntegrations?.CancelKsefDelete();
    // ADR-099: hasło pliku certyfikatu służy tylko do jednego odczytu; pole czyścimy od razu.
    private void SaveKsefCertificateClick(object? sender, RoutedEventArgs e) => Run(async () =>
    {
        var password = KsefCertificatePassword.Text;
        KsefCertificatePassword.Text = "";
        if (model.CompanyIntegrations is { } integrations) await integrations.SaveKsefCertificate(password);
    });
    private void RequestKsefCertificateDeleteClick(object? sender, RoutedEventArgs e) => model.CompanyIntegrations?.RequestKsefCertificateDelete();
    private void DeleteKsefCertificateClick(object? sender, RoutedEventArgs e) => Run(() => model.CompanyIntegrations?.DeleteKsefCertificate() ?? Task.CompletedTask);
    private void CancelKsefCertificateDeleteClick(object? sender, RoutedEventArgs e) => model.CompanyIntegrations?.CancelKsefCertificateDelete();
    private void KsefClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenKsef());
    private void VatRegistersClick(object? sender, RoutedEventArgs e) => Run(() => model.OpenVatRegisters());
    // RAPORTY: katalog „Dokumenty\[Firma]\Raporty” na tym komputerze (decyzja właściciela 2026-12-11).
    private void OpenReportsFolderClick(object? sender, RoutedEventArgs e) => Run(() =>
    {
        var folder = Services.ReportFolders.EnsureReports(model.CurrentCompany);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        return Task.CompletedTask;
    });
    private void CloseDataPortSettingsClick(object? sender, RoutedEventArgs e) => model.CloseDataPortSettings();
    private void SaveTaxSettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.TaxSettings.Save());
    private void SaveDocumentSettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.DocumentSettings.Save());
    private void ConfirmTaxSettingsClick(object? sender, RoutedEventArgs e) => Run(() => model.TaxSettings.Confirm());
    private void AddVatDeductionProportionClick(object? sender, RoutedEventArgs e) => model.TaxSettings.AddVatDeductionProportionYear();
    private void AddTaxYearClick(object? sender, RoutedEventArgs e) => model.TaxSettings.AddTaxYear();
    private void SaveTaxYearClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ViewModels.TaxYearRow row) Run(() => model.TaxSettings.SaveTaxYear(row));
    }
    private void DeleteTaxYearClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ViewModels.TaxYearRow row) Run(() => model.TaxSettings.DeleteTaxYear(row));
    }
    private void ClosePeriodsClick(object? sender, RoutedEventArgs e) => Run(() => model.TaxSettings.ClosePeriods());
    private void OpenPeriodClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ViewModels.ClosedPeriodRow row) Run(() => model.TaxSettings.OpenPeriod(row));
    }
    private void SaveVatDeductionProportionClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ViewModels.VatDeductionProportionRow row) Run(() => model.TaxSettings.SaveVatDeductionProportion(row));
    }
    private void CancelInactiveTaxOfficeClick(object? sender, RoutedEventArgs e) => model.TaxSettings.CancelInactiveTaxOffice();
    private void DataPortWebsiteClick(object? sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://dataport.pl/api") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { /* URL remains visible for manual navigation. */ }
    }
    private void VerificationsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.LoadVerifications() ?? Task.CompletedTask);
    private void PreviousVerificationsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.PreviousVerifications() ?? Task.CompletedTask);
    private void NextVerificationsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.NextVerifications() ?? Task.CompletedTask);
    private void ApplyGusClick(object? sender, RoutedEventArgs e) => model.Card?.ApplyGusSelection();
    private void DiscardRegistryAddressClick(object? sender, RoutedEventArgs e) => model.Card?.DiscardRegistryAddress();
    private void SaveTermsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.Finance?.SaveTradeTerms() ?? Task.CompletedTask);
    private void CancelTermsClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.CancelTradeTerms();
    private void RefreshFinanceClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.RefreshFinance();
    private void NewLimitClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.NewCreditLimit();
    private void EditLimitClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.EditCreditLimit();
    private void SaveLimitClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.Finance?.SaveCreditLimit() ?? Task.CompletedTask);
    private void CancelLimitClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.CancelCreditLimit();
    private void NextLimitsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.Finance?.NextCreditLimits() ?? Task.CompletedTask);
    private void PreviousLimitsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.Finance?.PreviousCreditLimits() ?? Task.CompletedTask);
    private void NewPaymentMethodClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.NewPaymentMethod();
    private void EditPaymentMethodClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.EditPaymentMethod();
    private void SavePaymentMethodClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.Finance?.SavePaymentMethod() ?? Task.CompletedTask);
    private void CancelPaymentMethodClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.CancelPaymentMethod();
    private void ReloadFinanceConflictClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.ResolveFinanceConflict(false);
    private void KeepFinanceConflictClick(object? sender, RoutedEventArgs e) => model.Card?.Finance?.ResolveFinanceConflict(true);
    private void ReloadConflictClick(object? sender, RoutedEventArgs e) => model.Card?.ResolveConflict(false);
    private void KeepConflictClick(object? sender, RoutedEventArgs e) => model.Card?.ResolveConflict(true);
    private void SearchParentsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.SearchParents() ?? Task.CompletedTask);
    private void NextParentsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.NextParents() ?? Task.CompletedTask);
    private void PreviousParentsClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.PreviousParents() ?? Task.CompletedTask);
    private void ChooseParentClick(object? sender, RoutedEventArgs e) => model.Card?.ChooseParent();
    private void ClearParentClick(object? sender, RoutedEventArgs e) => model.Card?.ClearParent();
    private void OpenChildClick(object? sender, RoutedEventArgs e) => model.OpenSelectedChild();
    private void ChildDoubleTapped(object? sender, TappedEventArgs e) => model.OpenSelectedChild();
    private void NextChildrenClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.NextChildren() ?? Task.CompletedTask);
    private void PreviousChildrenClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.PreviousChildren() ?? Task.CompletedTask);
    private void DetailDoubleTapped(object? sender, TappedEventArgs e) => Run(() => model.Card?.EditDetail() ?? Task.CompletedTask);
    // ADR-060, ADR-092: Ctrl+O na wierszu pozycji otwiera jej szczegóły (edycja komórki obsługuje Enter sama).
    private void DetailRowsKeyDown(object? sender, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e)) return;
        e.Handled = true; Run(() => model.Card?.EditDetail() ?? Task.CompletedTask);
    }
    // Historia nazwy: podwójne kliknięcie albo Ctrl+O otwiera poprawkę wpisu; historia zmian jest tylko do odczytu.
    private void CardHistoryDoubleTapped(object? sender, TappedEventArgs e) { if (model.Card is { IsNameHistoryTab: true } card) Run(card.CorrectName); }
    private void CardHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || model.Card is not { IsNameHistoryTab: true } card) return;
        e.Handled = true; Run(card.CorrectName);
    }
    private void AddAddressTypeClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.AddAddressType() ?? Task.CompletedTask);
    private void AddContactPositionClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.AddContactPosition() ?? Task.CompletedTask);
    private void AddOwnerTermClick(object? sender, RoutedEventArgs e) => model.Card?.AddOwnerTerm();
    private void RemoveOwnerTermClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ViewModels.OwnerTermRow row) model.Card?.RemoveOwnerTerm(row);
    }
    private void AddLegalFormClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.AddLegalForm() ?? Task.CompletedTask);
    private void AcceptBankWarningClick(object? sender, RoutedEventArgs e) => Run(() => model.Card?.SaveDetail(true) ?? Task.CompletedTask);
    private void CancelBankWarningClick(object? sender, RoutedEventArgs e) => model.Card?.CancelBankWarning();
    private void ReloadDetailConflictClick(object? sender, RoutedEventArgs e) => model.Card?.ResolveDetailConflict(false);
    private void KeepDetailConflictClick(object? sender, RoutedEventArgs e) => model.Card?.ResolveDetailConflict(true);
    private void DiscardClick(object? sender, RoutedEventArgs e) => model.ConfirmDiscard();
    private void KeepEditingClick(object? sender, RoutedEventArgs e) => model.KeepEditing();
    private void SearchKeyDown(object? sender, KeyEventArgs e) => Run(async () =>
    {
        if (e.Key == Key.Enter) { e.Handled = true; await model.LoadContractors(); }
    });
    // ADR-092 §3.5: Tab przechodzi po komórkach, więc między tabelami ekranu i kolumną operacji przechodzi F6 (Shift+F6 wstecz).
    private bool NextArea(bool back)
    {
        var areas = this.GetVisualDescendants().OfType<Control>()
            .Where(x => x is ConfigurableTable or OperationColumn && x.IsEffectivelyVisible && FirstTarget(x) is not null).ToArray();
        if (areas.Length == 0) return false;
        var current = Array.FindIndex(areas, x => x.IsKeyboardFocusWithin);
        return FirstTarget(areas[current < 0 ? 0 : (current + (back ? areas.Length - 1 : 1)) % areas.Length])!.Focus(NavigationMethod.Directional);

        static Control? FirstTarget(Control area) => area is ConfigurableTable { Rows: ListBox { ItemCount: > 0 } list }
            ? list.ContainerFromIndex(Math.Max(list.SelectedIndex, 0)) ?? list
            : area.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => area is OperationColumn && x.IsEffectivelyEnabled && x.IsEffectivelyVisible);
    }

    private void WindowKeyDown(object? sender, KeyEventArgs e) => Run(async () =>
    {
        if (model.IsBusy) return;
        if (model.DiscardPrompt) { if (e.Key == Key.Escape) model.KeepEditing(); e.Handled = true; return; }
        if (e.Key == Key.F6 && (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)) { e.Handled = NextArea(e.KeyModifiers == KeyModifiers.Shift); return; }
        if (model.IsNewContractorStart && e.Key == Key.Escape) { e.Handled = true; model.CancelNewContractor(); return; }
        if (model.IsNewCompanyVisible && e.Key == Key.Escape) { e.Handled = true; model.CancelNewCompany(); return; }
        if (model.IsPasswordPolicyScreen)
        {
            if (e.Key == Key.Escape) { e.Handled = true; model.ClosePasswordPolicy(); }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; await SavePasswordPolicy(); }
            return;
        }
        if (model.IsUsersSettings)
        {
            if (e.Key == Key.Escape) { e.Handled = true; model.CloseUsersSettings(); }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S && model.Users is { } users) { e.Handled = true; await users.SaveAdminUserAccess(); }
            return;
        }
        if (model.IsOwnPasswordChange)
        {
            if (e.Key == Key.Escape && model.CanCancelPasswordChange) { e.Handled = true; ClearOwnPasswords(); model.CancelOwnPasswordChange(); }
            return;
        }
        if (model.IsCurrencyScreen)
        {
            if (e.Key == Key.Escape) { e.Handled = true; model.CloseCurrencies(); }
            else if (model.Currencies is { IsCurrencySettings: true } currencies && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; await currencies.SaveCurrencySettings(); }
            return;
        }
        // ADR-079: formularz dokumentu — Ctrl+S zapisuje, Esc zamyka (wraca do listy; zmiany chroni pytanie o porzucenie).
        if (model.IsDocumentsScreen && model.Documents is { IsEditing: true } documents)
        {
            if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; await documents.Save(); }
            else if (e.Key == Key.Escape) { e.Handled = true; model.CloseDocumentEditor(); }
            return;
        }
        // ADR-092 §4.6: Ctrl+Z cofa ostatnią zmianę z tabeli; w trakcie pisania cofa samo pisanie (obsługuje pole tekstowe).
        if (model.IsDocumentsScreen && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z && FocusManager?.GetFocusedElement() is not TextBox && model.Documents is { } list)
        { e.Handled = true; await list.Undo(); return; }
        if (model.CanUndoLinked && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z && FocusManager?.GetFocusedElement() is not TextBox)
        { e.Handled = true; await model.UndoLinked(); return; }
        // ADR-087: środki trwałe — Ctrl+S zapisuje kartę, Esc wraca o krok.
        if (model.IsAssetsScreen && model.Assets is { } assets)
        {
            if (assets.Card is { } asset && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; await asset.Save(); }
            else if (e.Key == Key.Escape) { e.Handled = true; model.EscapeAssets(); }
            return;
        }
        if (model.Card is { IsMainTab: false } card)
        {
            if (card.IsFinanceTab)
            {
                if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; if (card.Finance is { } finance) await finance.SaveTradeTerms(); }
                else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N) { e.Handled = true; card.Finance?.NewCreditLimit(); }
                else if (e.Key == Key.F2) { e.Handled = true; card.Finance?.EditCreditLimit(); }
                else if (e.Key == Key.Escape) { e.Handled = true; model.CancelEditor(); }
                return;
            }
            if (card.IsHistoryTab)
            {
                if (e.Key == Key.Escape) { e.Handled = true; if (card.IsNameEditing) card.CancelName(); else model.CancelEditor(); }
                else if (card.IsNameHistoryTab && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; if (card.NameHistory is { IsEditing: true } names) await names.Save(); }
                else if (card is { IsNameHistoryTab: true, IsNameEditing: false } && model.CanEditContractors)
                {
                    if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N) { e.Handled = true; await card.AddName(); }
                    else if (e.Key == Key.F2) { e.Handled = true; await card.CorrectName(); }
                }
                return;
            }
            if (card.IsVerificationsTab) { if (e.Key == Key.Escape) model.CancelEditor(); return; }
            if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { e.Handled = true; await card.SaveDetail(); }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N) { e.Handled = true; await card.AddDetail(); }
            else if (e.Key == Key.F2) { e.Handled = true; await card.EditDetail(); }
            else if (e.Key == Key.Escape) { e.Handled = true; if (card.IsDetailEditing) card.CancelDetail(); else model.CancelEditor(); }
            return;
        }
        if (model.IsEditing && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S)
        { e.Handled = true; if (model.Card is { } open) await open.SaveContractor(); }
        else if (model.IsEditing && e.Key == Key.Escape)
        { e.Handled = true; model.CancelEditor(); }
        else if (model.CanBrowse && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F)
        { e.Handled = true; SearchInput.Focus(); }
        else if (model.CanBrowse && model.CanEditContractors && e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N)
        { e.Handled = true; model.NewContractor(); NewContractorNumberInput.Focus(); }
        else if (model.CanShowSelectedContractor && (e.Key == Key.F2 || TableKeys.IsOpen(e)))
        { e.Handled = true; await model.ShowContractor(); }
    });
}
