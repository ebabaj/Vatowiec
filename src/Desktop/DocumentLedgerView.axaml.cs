using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-082 §4, ADR-085 §3.2: zakładka ewidencji dokumentu (księga albo ewidencja przychodów); logika w DocumentLedgerViewModel.
public partial class DocumentLedgerView : UserControl
{
    public DocumentLedgerView() => InitializeComponent();
    private DocumentLedgerViewModel? Panel => DataContext as DocumentLedgerViewModel;

    private void Run(Func<Task> action) =>
        UiActions.Run(action, error => (TopLevel.GetTopLevel(this)?.DataContext as MainViewModel)?.ReportUnexpectedError(error));

    private static LedgerDraftRow? Row(object? sender) => (sender as Control)?.DataContext as LedgerDraftRow;

    private void ProposeClick(object? s, RoutedEventArgs e) { if (Panel is { } p) Run(p.Propose); }
    private void ManualClick(object? s, RoutedEventArgs e) => Panel?.WriteManually();
    private void SaveProposalClick(object? s, RoutedEventArgs e) { if (Panel is { } p) Run(p.SaveProposal); }
    private void CancelProposalClick(object? s, RoutedEventArgs e) => Panel?.CancelProposal();
    private void SaveEntryClick(object? s, RoutedEventArgs e) { if (Panel is { } p && Row(s) is { } row) Run(() => p.SaveEntry(row)); }
    private void UndoEntryClick(object? s, RoutedEventArgs e) { if (Panel is { } p && Row(s) is { } row) p.Undo(row); }
    private void WithdrawClick(object? s, RoutedEventArgs e) { if (Panel is { } p && Row(s) is { } row) Run(() => p.Withdraw(row)); }
}
