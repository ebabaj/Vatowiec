using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-055: DOKUMENTY → Faktury z KSeF.
public partial class KsefView : UserControl
{
    public KsefView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private KsefViewModel? Screen => Model.Ksef;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void DownloadClick(object? s, RoutedEventArgs e) => Run(() => Screen?.RequestDownload() ?? Task.CompletedTask);
    private void ShowClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Show() ?? Task.CompletedTask);
    private void SelectMissingClick(object? s, RoutedEventArgs e) => Screen?.SelectMissing();
    private void PreviewClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Preview() ?? Task.CompletedTask);
    private void AddClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Add() ?? Task.CompletedTask);
    private void XmlClick(object? s, RoutedEventArgs e) =>
        Run(() => Screen?.ShowXml() ?? Task.CompletedTask);
    private void HideXmlClick(object? s, RoutedEventArgs e) => Screen?.HideXml();
    private void PdfClick(object? s, RoutedEventArgs e) => Run(() => Screen?.ShowPdf(OpenFile) ?? Task.CompletedTask);

    private async Task OpenFile(string path)
    {
        if (TopLevel.GetTopLevel(this)?.Launcher is not { } launcher || !await launcher.LaunchFileInfoAsync(new FileInfo(path)))
            Model.ReportNotice($"Nie udało się otworzyć pliku PDF w domyślnym programie (czy jest zainstalowany program do plików PDF?). Plik zapisano: {path}");
    }
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();
}
