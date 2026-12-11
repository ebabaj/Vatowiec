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
        if (stream.CanSeek && stream.Length > MaxFileBytes) throw new ArgumentException("Plik jest większy niż 20 MB — tyle przyjmuje baza plików.");
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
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
}
