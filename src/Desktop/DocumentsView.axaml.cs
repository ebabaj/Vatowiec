using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-049: DOKUMENTY → lista i formularz dokumentu.
public partial class DocumentsView : UserControl
{
    public DocumentsView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private DocumentsViewModel? Screen => Model.Documents;
    private DocumentEditor? Editor => Screen?.Editor;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));
    private static T? Row<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;

    // ADR-079: Enter w polu wyszukiwania szuka (działania ekranu są w kolumnie operacji — MainViewModel.DocumentOperations).
    private void SearchKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Run(() => Screen?.Search() ?? Task.CompletedTask);
    }
    private void RowDoubleTapped(object? s, TappedEventArgs e) => Run(() => Screen?.Open() ?? Task.CompletedTask);
    // ADR-057: Enter na wierszu otwiera dokument (jak „Pokaż” w kartotece).
    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Screen?.CanOpen != true) return;
        e.Handled = true;
        Run(() => Screen.Open());
    }
    private void SearchContractorsClick(object? s, RoutedEventArgs e) => Run(() => Screen?.SearchContractors() ?? Task.CompletedTask);
    private void LoadAccountsClick(object? s, RoutedEventArgs e) => Run(() => Row<BankAccountRow>(s) is { } row && Screen is { } screen ? screen.LoadAccounts(row) : Task.CompletedTask);

    private void AddLineClick(object? s, RoutedEventArgs e) => Editor?.AddLine();
    private void RemoveLineClick(object? s, RoutedEventArgs e) { if (Row<LineRow>(s) is { } row) Editor?.RemoveLine(row); }
    private void SaveLineAsProductClick(object? s, RoutedEventArgs e) =>
        Run(() => Row<LineRow>(s) is { } row && Screen is { } screen ? screen.SaveLineAsProduct(row) : Task.CompletedTask);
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
    private void AddRateClick(object? s, RoutedEventArgs e) { if (Editor is { } x) x.ExchangeRates.Add(new RateRow(x.Choices)); }

    // ADR-069: działania zakładki „Rejestr VAT”.
    private DocumentVatRegisterViewModel? VatPanel => Screen?.Editor?.VatPanel;
    private void VatProposeClick(object? s, RoutedEventArgs e) { if (VatPanel is { } p) Run(p.Propose); }
    private void VatRecalculateClick(object? s, RoutedEventArgs e) { if (VatPanel is { } p) Run(p.Recalculate); }
    private void VatBadDebtClick(object? s, RoutedEventArgs e) { if (VatPanel is { } p) Run(p.ProposeBadDebt); }
    private void VatSaveProposalClick(object? s, RoutedEventArgs e) { if (VatPanel is { } p) Run(p.SaveProposal); }
    private void VatCancelProposalClick(object? s, RoutedEventArgs e) => VatPanel?.CancelProposal();
    private void VatChangePeriodClick(object? s, RoutedEventArgs e)
    {
        if (VatPanel is { } p && (s as Control)?.DataContext is VatEntryRow row) Run(() => p.ChangePeriod(row));
    }
    private void VatWithdrawClick(object? s, RoutedEventArgs e)
    {
        if (VatPanel is { } p && (s as Control)?.DataContext is VatEntryRow row) Run(() => p.Withdraw(row));
    }
    private void VatReviewClick(object? s, RoutedEventArgs e)
    {
        if (VatPanel is { } p && (s as Control)?.DataContext is VatCoverageRow row) Run(() => p.Review(row));
    }
    private void VatUnreviewClick(object? s, RoutedEventArgs e)
    {
        if (VatPanel is { } p && (s as Control)?.DataContext is VatCoverageRow row) Run(() => p.Unreview(row));
    }

    // ADR-082 §4: działania zakładki „Księga”.
    private DocumentKpirViewModel? KpirPanel => Screen?.Editor?.KpirPanel;
    private void KpirProposeClick(object? s, RoutedEventArgs e) { if (KpirPanel is { } p) Run(p.Propose); }
    private void KpirManualClick(object? s, RoutedEventArgs e) => KpirPanel?.WriteManually();
    private void KpirSaveProposalClick(object? s, RoutedEventArgs e) { if (KpirPanel is { } p) Run(p.SaveProposal); }
    private void KpirCancelProposalClick(object? s, RoutedEventArgs e) => KpirPanel?.CancelProposal();
    private void KpirSaveEntryClick(object? s, RoutedEventArgs e)
    {
        if (KpirPanel is { } p && (s as Control)?.DataContext is KpirDraftRow row) Run(() => p.SaveEntry(row));
    }
    private void KpirUndoEntryClick(object? s, RoutedEventArgs e)
    {
        if (KpirPanel is { } p && (s as Control)?.DataContext is KpirDraftRow row) p.Undo(row);
    }
    private void KpirWithdrawClick(object? s, RoutedEventArgs e)
    {
        if (KpirPanel is { } p && (s as Control)?.DataContext is KpirDraftRow row) Run(() => p.Withdraw(row));
    }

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
