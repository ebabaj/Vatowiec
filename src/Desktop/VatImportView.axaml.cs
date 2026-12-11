using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-051: DOKUMENTY → Import rejestru VAT (JPK).
public partial class VatImportView : UserControl
{
    public const long MaxFileBytes = 30 * 1024 * 1024;
    public VatImportView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private VatImportViewModel? Screen => Model.VatImport;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void ChooseClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Screen is not { } screen || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Wybierz plik JPK_V7M, JPK_V7K albo JPK_FA",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Plik JPK (XML)") { Patterns = ["*.xml"] }, FilePickerFileTypes.All]
        });
        if (files.Count != 1) return;
        await using var stream = await files[0].OpenReadAsync();
        if (stream.CanSeek && stream.Length > MaxFileBytes) { screen.Reject("Plik jest większy niż 30 MB — to nie wygląda na miesięczny JPK."); return; }
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        await screen.SetFile(files[0].Name, memory.ToArray());
    });

    private void ImportClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Import() ?? Task.CompletedTask);
    private void RefreshClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Refresh() ?? Task.CompletedTask);
    private void KeepAllClick(object? s, RoutedEventArgs e) => Screen?.DecideAll(false);
    private void ReplaceAllClick(object? s, RoutedEventArgs e) => Screen?.DecideAll(true);
    private void ResumeGusClick(object? s, RoutedEventArgs e) => Run(() => Screen?.ResumeGus() ?? Task.CompletedTask);
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();
    private void ChooseCandidateClick(object? s, RoutedEventArgs e) =>
        Run(() => s is Control { DataContext: VatImportProblemRow row } && Screen is { } screen ? screen.Choose(row) : Task.CompletedTask);
}
