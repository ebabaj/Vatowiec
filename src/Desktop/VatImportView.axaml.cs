using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-051: DOKUMENTY → Import rejestru VAT (JPK).
public partial class VatImportView : UserControl
{
    // Stabilizacja 2 (przegląd §6.1 A7, pkt 6.4): plik idzie do API jako Base64 w JSON (+33%), a API przyjmuje domyślnie
    // najwyżej 30 MB treści żądania (limit Kestrela, celowo niezmieniany). 20 MB pliku = ok. 28 MB żądania — jak deklaracje.
    public const long MaxFileBytes = 20 * 1024 * 1024;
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
        const string tooLarge = "Plik jest większy niż 20 MB — tyle przyjmuje import (miesięczny JPK jest zwykle znacznie mniejszy).";
        if (stream.CanSeek && stream.Length > MaxFileBytes) { screen.Reject(tooLarge); return; }
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        if (memory.Length > MaxFileBytes) { screen.Reject(tooLarge); return; }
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
