using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// ADR-111: wydruk zapisuje się od razu jako PDF i sam się nie otwiera. Przy komunikacie jest „Otwórz”, dopóki ten komunikat widać.
public sealed partial class MainViewModel
{
    private (string Text, string Path)? printed;

    public string? PrintedPath => printed is { } file && file.Text == message ? file.Path : null;
    public bool CanOpenPrinted => PrintedPath is not null && FileOpener is not null;

    public Task OpenPrinted()
    {
        if (busy || PrintedPath is not { } path || FileOpener is not { } open) return Task.CompletedTask;
        if (File.Exists(path)) return open(path);
        Report("Nie znaleziono pliku " + path + " — zapisz wydruk jeszcze raz.");
        return Task.CompletedTask;
    }

    // name — bez rozszerzenia, what — np. „Wydruk księgi”, note — dopisek po ścieżce.
    private async Task SavePrint(string companyName, string folder, string name, string html, string what, string note = "")
    {
        var file = await PrintFiles.Save(companyName, folder, name, html);
        ReportPrinted($"{what} zapisano w {file.Path}{note}.", file);
    }

    private void ReportPrinted(string text, PrintedFile file)
    {
        printed = (text + file.Warning, file.Path);
        Report(printed.Value.Text);
        MarkMessage(file.Warning.Length > 0 ? MessageTone.Warning : MessageTone.Info);
    }
}
