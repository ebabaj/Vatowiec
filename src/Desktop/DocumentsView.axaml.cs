using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-049: DOKUMENTY → lista i formularz dokumentu.
public partial class DocumentsView : UserControl
{
    public DocumentsView()
    {
        InitializeComponent();
        DocumentsRoot.DataContextChanged += (_, _) => WatchStart();
        // Ctrl+A zaznacza całą listę, także niewczytane porcje (ListBox zna tylko wczytane); w edytorze komórki należy do tekstu.
        DocumentRowsList.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.A || e.KeyModifiers != KeyModifiers.Control || e.Source is TextBox) return;
            e.Handled = true;
            Run(() => Screen?.MarkAll() ?? Task.CompletedTask);
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Handled || e.Key != Key.N || e.KeyModifiers != KeyModifiers.Control || Screen is not { IsEditing: false, CanAddRow: true } screen) return;
            e.Handled = true;
            Run(screen.AddRow);
        });
        DocumentTable.NextToFill = (row, column) => Screen?.NextToFill(row, column, [.. (DocumentTable.Columns ?? []).Select(c => c.Id)]);
        AddHandler(TableCells.CellLinkOpenedEvent, (_, e) =>
        {
            if (e.Row is not Vatowiec.SharedContracts.DocumentListItem row) return;
            e.Handled = true;
            Run(() => Model.OpenDocumentLink(row, e.Column));
        });
    }
    // Nowy dokument: kursor w numerze faktury (rodzaj jest już wybrany). Po narysowaniu formularza — wcześniej pole jest niewidoczne.
    private DocumentsViewModel? watched;
    private void WatchStart()
    {
        if (watched is { } old) { old.Started -= FocusNumber; old.RowAdded -= FocusRow; old.Moved -= KeepTab; }
        watched = DocumentsRoot.DataContext as DocumentsViewModel;
        if (watched is { } model) { model.Started += FocusNumber; model.RowAdded += FocusRow; model.Moved += KeepTab; }
    }
    // §11.19: nowy wiersz listy — kursor od razu na rodzaju dokumentu (§11.23) albo w pierwszej pustej komórce, po narysowaniu wiersza.
    private void FocusRow(Vatowiec.SharedContracts.DocumentListItem row) => Dispatcher.UIThread.Post(() =>
    {
        if (Screen is { IsEditing: false } screen && screen.Rows.FirstOrDefault(x => x.Id == row.Id) is { } shown)
            DocumentRowsList.FindAncestorOfType<ConfigurableTable>()?.GoToFirstEmpty(shown, screen.EditableColumns, screen.CellLock, screen.NextToFill(shown, "", [.. (DocumentTable.Columns ?? []).Select(c => c.Id)]));
    }, DispatcherPriority.Background);
    // §11.28: sąsiedni dokument otwiera się na tej samej zakładce, a gdy jej nie ma (np. „Księga”) — na pierwszej.
    private void KeepTab() => Dispatcher.UIThread.Post(() => { if (DocumentTabs.SelectedItem is TabItem { IsVisible: false }) DocumentTabs.SelectedIndex = 0; }, DispatcherPriority.Background);
    private void FocusNumber() => Dispatcher.UIThread.Post(() => { if (DocumentNumberInput.IsEffectivelyVisible) DocumentNumberInput.Focus(NavigationMethod.Tab); }, DispatcherPriority.Background);
    private MainViewModel Model => (MainViewModel)DataContext!;
    private DocumentsViewModel? Screen => Model.Documents;
    private DocumentEditor? Editor => Screen?.Editor;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));
    // ADR-090: zakładka do opisu miejsca w zgłoszeniu. Zdarzenie dochodzi też z list wewnątrz zakładki — liczą się tylko same zakładki.
    private void TabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && sender is TabControl { SelectedItem: TabItem tab }) (DataContext as MainViewModel)?.RememberReportTab(ReportPlaces.Document, tab.Header as string);
    }
    private static T? Row<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;

    // ADR-079: Enter w polu wyszukiwania szuka (działania ekranu są w kolumnie operacji — MainViewModel.DocumentOperations).
    private void SearchKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Run(() => Screen?.Search() ?? Task.CompletedTask);
    }
    private void RowDoubleTapped(object? s, TappedEventArgs e) => Run(() => Screen?.Open() ?? Task.CompletedTask);
    // ADR-057: Ctrl+O na wierszu otwiera dokument (jak „Pokaż” w kartotece).
    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen?.CanOpen != true) return;
        e.Handled = true;
        Run(() => Screen.Open());
    }
    private void SearchContractorsClick(object? s, RoutedEventArgs e) => Run(() => Screen?.SearchContractors() ?? Task.CompletedTask);
    private void LoadAccountsClick(object? s, RoutedEventArgs e) => Run(() => Row<BankAccountRow>(s) is { } row && Screen is { } screen ? screen.LoadAccounts(row) : Task.CompletedTask);

    private void AddLineClick(object? s, RoutedEventArgs e) => Editor?.AddLine();
    private void RemoveLineClick(object? s, RoutedEventArgs e) { if (Row<LineRow>(s) is { } row) Editor?.RemoveLine(row); }
    private void SaveLineAsProductClick(object? s, RoutedEventArgs e) =>
        Run(() => Row<LineRow>(s) is { } row && Screen is { } screen ? screen.SaveLineAsProduct(row) : Task.CompletedTask);
    // ADR-092 §4.7 B: towar pozycji — tylko wybrany z podpowiedzi; inny tekst wraca do zapisanego, puste pole usuwa powiązanie.
    // Kliknięcie myszą zamyka listę, zanim pole dostanie wybraną pozycję, dlatego wybór czytamy dopiero po obsłudze kliknięcia.
    private void ProductPicked(object? s, EventArgs e) => AfterPick(s, (box, _) => TakeProduct(box));
    private void ProductLeft(object? s, RoutedEventArgs e)
    {
        if (s is not AutoCompleteBox { IsDropDownOpen: false, IsKeyboardFocusWithin: false } box || Row<LineRow>(box) is not { } row) return;
        if (string.IsNullOrWhiteSpace(box.Text)) Editor?.SetLineCell(row, ProductSearch.Column, null);
        else TakeProduct(box);
        if (box.Text != row.ProductText) box.SetCurrentValue(AutoCompleteBox.TextProperty, row.ProductText);
    }
    // Kontrahentem zostaje tylko pozycja wybrana z podpowiedzi; sam wpisany tekst czeka na wybór (DocumentEditor.CounterpartyText).
    private void CounterpartyPicked(object? s, EventArgs e)
    {
        AfterPick(s, (box, editor) =>
        {
            if (box.SelectedItem is not CellChoice { Value: { } id } chosen || chosen.Label != box.Text) return;
            editor.SetCounterparty(int.Parse(id, System.Globalization.CultureInfo.InvariantCulture), chosen.Label);
            // Długa nazwa ma być widoczna od początku, a nie od końca.
            if (box.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } inner) inner.CaretIndex = 0;
        });
    }
    private void AfterPick(object? s, Action<AutoCompleteBox, DocumentEditor> take)
    {
        if (s is not AutoCompleteBox box || Editor is not { } editor) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (ReferenceEquals(Editor, editor)) take(box, editor); });
    }
    private void NewCounterpartyClick(object? s, RoutedEventArgs e) => Screen?.NewContractor();
    private void TakeProduct(AutoCompleteBox? box)
    {
        if (box is { SelectedItem: CellChoice { Value: { } id } chosen } && chosen.Label == box.Text && Row<LineRow>(box) is { } row && row.Product.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) != id)
            Editor?.SetLineCell(row, ProductSearch.Column, id, chosen);
    }
    private void CreateAssetClick(object? s, RoutedEventArgs e) => Run(() => Row<LineRow>(s) is { } row ? Model.CreateAssetFromLine(row) : Task.CompletedTask); // ADR-087
    private void AddPaymentClick(object? s, RoutedEventArgs e) => Editor?.AddPayment();
    private void RemovePaymentClick(object? s, RoutedEventArgs e) { if (Row<PaymentRow>(s) is { } row) Editor?.RemovePayment(row); }
    private void AddVatClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.VatSummaries.Add(new VatSummaryRow(x.Choices)); }
    private void AddPartyClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.Parties.Add(new PartyRow(x.Choices)); }
    // ADR-061: karta kontrahenta strony otwiera się w miejscu dokumentu; Esc wraca do dokumentu.
    private void OpenCard(int? contractorId, bool saveToRegister) =>
        Run(() => Screen?.OpenContractorCard(contractorId, saveToRegister) ?? Task.CompletedTask);
    private void RowCardClick(object? s, RoutedEventArgs e) => OpenCard(Row<PartyRow>(s)?.Contractor?.Id, false);
    private void RegisterOpenClick(object? s, RoutedEventArgs e) => OpenCard(Row<PartyRow>(s)?.Contractor?.Id, true);
    private void PartyCardClick(object? s, RoutedEventArgs e) => OpenCard(Row<DocumentPartyBox>(s)?.ContractorId, false);
    private void PartyRegisterClick(object? s, RoutedEventArgs e) => OpenCard(Row<DocumentPartyBox>(s)?.ContractorId, true);
    private void AddAccountClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.BankAccounts.Add(new BankAccountRow(x.Choices)); }
    private void AddSettlementClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.Settlements.Add(new SettlementRow(x.Choices)); }
    private void AddDescriptionClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.Descriptions.Add(new DescriptionRow(x.Choices)); }
    private void AddRelationClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.Relations.Add(new RelationRow(x.Choices)); }
    private void ShowAllContractorsClick(object? s, RoutedEventArgs e) => Run(() => Screen?.ShowAllContractors() ?? Task.CompletedTask);
    private void AddRateClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.ExchangeRates.Add(new RateRow(x.Choices)); }

    // Wiersze bez zależności indeksowych usuwamy z właściwej kolekcji edytora.
    private void RemoveRowClick(object? s, RoutedEventArgs e)
    {
        if (Editor is not { } x || (s as Control)?.DataContext is not EditorRow row) return;
        _ = row switch
        {
            VatSummaryRow v => x.VatSummaries.Remove(v),
            PartyRow p => x.Parties.Remove(p),
            BankAccountRow b => x.BankAccounts.Remove(b),
            SettlementRow st => x.Settlements.Remove(st),
            DescriptionRow d => x.Descriptions.Remove(d),
            RelationRow r => x.Relations.Remove(r),
            RateRow k => x.ExchangeRates.Remove(k),
            _ => false
        };
    }
}
