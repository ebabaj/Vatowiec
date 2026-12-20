using Avalonia.Controls;
using Avalonia.Input.Platform;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-090: okno „Zgłoś błąd”. Widok daje modelowi tylko schowek i zamknięcie.
public partial class BugReportWindow : Window
{
    private readonly BugReportViewModel model;
    private bool confirmedClose;

    // Podgląd w projektancie; program zawsze podaje model.
    public BugReportWindow() : this(new(new(new("0.0.0", 0, null), null, null, [], null, () => Task.FromResult(new BugReportServerInfo())))) { }

    public BugReportWindow(BugReportViewModel model)
    {
        this.model = model;
        model.CopyToClipboard = Copy;
        model.Close = Close;
        model.Confirm = text => AdministrationDialogs.Confirm(this, text);
        model.RunAction = Run;
        DataContext = model;
        InitializeComponent();
        Opened += (_, _) => { TitleInput.Focus(); Run(model.Load); };
        Closing += (_, e) =>
        {
            if (confirmedClose || !model.HasUnsavedText) return;
            e.Cancel = true;
            Run(async () =>
            {
                if (!await AdministrationDialogs.Confirm(this, model.CloseQuestion)) return;
                confirmedClose = true;
                Close();
            });
        };
    }

    private void Run(Func<Task> action) => UiActions.Run(action, _ => model.ReportFailure());

    private async Task<bool> Copy(string text)
    {
        if (Clipboard is not { } clipboard) return false;
        try { await clipboard.SetTextAsync(text); return true; }
        // Schowek zajęty przez inny program — użytkownik może skopiować zaznaczony podgląd.
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or System.Runtime.InteropServices.COMException) { return false; }
    }
}
