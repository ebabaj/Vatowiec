using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-051: DOKUMENTY → Import rejestru VAT (JPK). ADR-079 §10: operacje ekranu są w kolumnie po prawej
// (MainViewModel.VatImportOperations); tu zostaje tylko wybór podmiotu z GUS przy kontrahencie nieuzupełnionym.
public partial class VatImportView : UserControl
{
    public VatImportView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private VatImportViewModel? Screen => Model.VatImport;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void ChooseCandidateClick(object? s, RoutedEventArgs e) =>
        Run(() => s is Control { DataContext: VatImportProblemRow row } && Screen is { } screen ? screen.Choose(row) : Task.CompletedTask);
}
