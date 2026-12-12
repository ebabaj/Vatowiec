using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-072: RAPORTY → Deklaracje. ADR-079 §10: operacje ekranu są w kolumnie po prawej (MainViewModel.DeclarationOperations);
// tu zostają tylko przyciski panelu wysyłki zaznaczonej deklaracji (ADR-076).
public partial class DeclarationsView : UserControl
{
    public DeclarationsView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private DeclarationsViewModel? Screen => Model.Declarations;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private DeclarationSubmissionViewModel? Submission => Screen?.Submission;
    private void SubmissionCreateClick(object? s, RoutedEventArgs e) => Run(() => Submission?.Create() ?? Task.CompletedTask);
    private void SubmissionSaveClick(object? s, RoutedEventArgs e) => Run(() => Submission?.SaveAgain() ?? Task.CompletedTask);
    private void SubmissionGovClick(object? s, RoutedEventArgs e) => Submission?.OpenSigningPage();
    private void SubmissionFolderClick(object? s, RoutedEventArgs e) => Submission?.OpenFolder();
    private void SubmissionCancelClick(object? s, RoutedEventArgs e) => Run(() => Submission?.Cancel() ?? Task.CompletedTask);
    private void SubmissionAbandonClick(object? s, RoutedEventArgs e) => Run(() => Submission?.Abandon() ?? Task.CompletedTask);
    private void SubmissionCloseClick(object? s, RoutedEventArgs e) => Screen?.CloseSubmission();
    private void SubmissionRefreshClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Submission is not { } submission) return;
        await submission.Refresh();
        if (Screen is { } screen) await screen.Refresh(); // status deklaracji po wysyłce na PRODUKCJĘ
    });

    // Podpisany plik metadanych: XML z podpisem XAdES (np. .xml, .xades, .xml.xades); bramka przyjmuje do 100 KB.
    private void SubmissionSignedClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Submission is not { } submission) return;
        if (await Model.PickFile(new("Wskaż podpisany plik metadanych", "Podpisany plik metadanych (XML, XAdES)", ["*.xml", "*.xades"],
                MainViewModel.DeclarationMaxFileBytes, "Plik jest większy niż 20 MB — to nie jest podpisany plik metadanych. Nie wczytano pliku.")) is not { } file) return;
        await submission.Sign(file.Name, file.Content);
    });
}
