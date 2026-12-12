using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-072: RAPORTY → Deklaracje.
public partial class DeclarationsView : UserControl
{
    // Tyle przyjmuje baza plików (CompanyFileStorage.MaxFileBytes).
    public const long MaxFileBytes = 20 * 1024 * 1024;
    public DeclarationsView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private DeclarationsViewModel? Screen => Model.Declarations;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private async Task<(string Name, byte[] Content, string? Path)?> Pick(string title, FilePickerFileType type)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [type, FilePickerFileTypes.All]
        });
        if (files.Count != 1) return null;
        await using var stream = await files[0].OpenReadAsync();
        // Stabilizacja 2 (przegląd §2.1 A8): za duży plik — zwykły komunikat, nie „nieoczekiwany błąd”; sprawdzane także po
        // odczycie (strumień bez długości).
        const string tooLarge = "Plik jest większy niż 20 MB — tyle przyjmuje baza plików. Nie wczytano pliku.";
        if (stream.CanSeek && stream.Length > MaxFileBytes) { Model.ReportNotice(tooLarge); return null; }
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        if (memory.Length > MaxFileBytes) { Model.ReportNotice(tooLarge); return null; }
        return (files[0].Name, memory.ToArray(), files[0].TryGetLocalPath());
    }

    private void AddClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Screen is not { } screen) return;
        if (await Pick("Wybierz plik deklaracji (JPK_V7M / JPK_V7K)", new FilePickerFileType("Plik deklaracji (XML)") { Patterns = ["*.xml"] }) is not { } file) return;
        await screen.AddFromFile(file.Name, file.Content, file.Path, isExternal: true);
    });

    private void AttachUpoClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Screen is not { } screen) return;
        if (await Pick("Wybierz UPO (XML albo PDF)", new FilePickerFileType("UPO (XML, PDF)") { Patterns = ["*.xml", "*.pdf"] }) is not { } file) return;
        await screen.AttachUpo(file.Name, file.Content);
    });

    private void OpenFileClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Open(DeclarationFileKinds.Xml) ?? Task.CompletedTask);
    private void OpenUpoClick(object? s, RoutedEventArgs e) => Run(() => Screen?.OpenUpo() ?? Task.CompletedTask);
    private void OpenFolderClick(object? s, RoutedEventArgs e) => Screen?.OpenFolder();
    private void DeleteClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Delete() ?? Task.CompletedTask);
    private void RefreshClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Refresh() ?? Task.CompletedTask);
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();

    // ADR-076: panel wysyłki do bramki MF.
    private DeclarationSubmissionViewModel? Submission => Screen?.Submission;
    private void SubmitClick(object? s, RoutedEventArgs e) => Run(() => Screen?.OpenSubmission() ?? Task.CompletedTask);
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
        if (await Pick("Wskaż podpisany plik metadanych", new FilePickerFileType("Podpisany plik metadanych (XML, XAdES)") { Patterns = ["*.xml", "*.xades"] }) is not { } file) return;
        await submission.Sign(file.Name, file.Content);
    });
}
