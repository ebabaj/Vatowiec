using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-069: zakładka „Rejestr VAT” dokumentu; logika w DocumentVatRegisterViewModel.
public partial class DocumentVatRegisterView : UserControl
{
    public DocumentVatRegisterView() => InitializeComponent();
    private void Run(Func<Task> action) =>
        UiActions.Run(action, error => (TopLevel.GetTopLevel(this)?.DataContext as MainViewModel)?.ReportUnexpectedError(error));

    private DocumentVatRegisterViewModel? VatPanel => DataContext as DocumentVatRegisterViewModel;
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
}
