using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-079 §16: Ctrl+C w prawdziwym oknie i prawdziwym schowku Windows. Co jest w schowku, odczytuje osobny proces — tak jak program, do
// którego użytkownik wkleja; osobny proces też na chwilę schowek blokuje. Tekst, który był w schowku przed testem, wraca do niego.
[Collection("LocalSql")]
public sealed class TableCopyUiTests
{
    private const byte Ctrl = 0x11, C = 0x43;

    [RealSecurityUiFact]
    public async Task CtrlC_PutsCellIntoWindowsClipboard()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    static DocumentListItem Item(int id, decimal? amount) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, 2), null, "PLN", amount, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");
                    var api = new WorkspaceTestApi
                    {
                        AdditionalPermissions = ["ViewDocuments"], // bez prawa edycji: wszystkie komórki tylko do odczytu
                        DocumentList = [Item(7, 1234567.89m), Item(9, -1500m), Item(11, null)]
                    };
                    using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                    var window = new MainWindow(model) { Width = 1280, Height = 720 }; lifetime.MainWindow = window;
                    string? before = null; var saved = false;
                    try
                    {
                        window.Show(); await Task.Delay(150);
                        var clipboard = window.Clipboard!;
                        var formats = await clipboard.GetDataFormatsAsync();
                        before = await clipboard.TryGetTextAsync();
                        Assert.True(before is not null || formats.Count == 0, "W schowku Windows jest coś innego niż tekst — test by to usunął. Wyczyść schowek i uruchom test ponownie.");
                        saved = true;
                        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Task.Delay(100);
                        await model.OpenDocuments(); await Task.Delay(300);
                        await Steps(window, model);
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { completion.TrySetException(ex); }
                    finally
                    {
                        if (saved) try { if (before is null) await window.Clipboard!.ClearAsync(); else { await window.Clipboard!.SetTextAsync(before); await window.Clipboard!.FlushAsync(); } } catch (Exception ex) { completion.TrySetException(ex); }
                        window.Close(); lifetime.Shutdown();
                    }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(110));
        thread.Join(TimeSpan.FromSeconds(10));
    }

    private static async Task Steps(Window window, MainViewModel model)
    {
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == "DocumentRows");
        var table = TableUi.Table(window, "DocumentRows");
        Control Cell(int row, string column) => (Control)list.ContainerFromIndex(row)!.GetVisualDescendants().OfType<TableCells>().First()
            .Children[Array.FindIndex(table.Columns!, x => x.Id == column)];
        async Task Show(string column) { Cell(0, column).BringIntoView(); await Task.Delay(150); }
        var amount = table.Columns!.Single(x => x.Id is "TotalAmount"); var copied = $"Skopiowano wartość z kolumny „{amount.Label}”.";
        window.Activate(); await Task.Delay(100);

        // Zgłoszenie: w schowku jest poprzednia wartość; kliknięcie kwoty i Ctrl+C ma ją zastąpić.
        await window.Clipboard!.SetTextAsync("POPRZEDNIA");
        Assert.Equal("POPRZEDNIA", await ClipboardOfWindows());
        await Show(amount.Id); await TableUi.Click(Cell(0, amount.Id)); await TableUi.Press(C, Ctrl);
        await Until(() => model.Message == copied);
        Assert.Equal("1234567,89", await ClipboardOfWindows());
        // Wielokrotne kopiowanie kolejnych komórek: za każdym razem nowa wartość.
        foreach (var (row, expected) in new[] { (1, "-1500,00"), (0, "1234567,89"), (1, "-1500,00") })
        {
            model.ReportNotice(""); await TableUi.Click(Cell(row, amount.Id)); await TableUi.Press(C, Ctrl); await Until(() => model.Message == copied);
            Assert.Equal(expected, await ClipboardOfWindows());
        }

        // „Kopiuj wartość” z menu prawego przycisku, kliknięte myszą.
        await Show("Number"); await TableUi.RightClick(Cell(0, "Number")); await Until(() => table.OpenedCellMenu?.IsOpen == true); await Task.Delay(200);
        await TableUi.Click(table.OpenedCellMenu!.Items.OfType<MenuItem>().Single(x => Equals(x.Header, ConfigurableTable.CopyLabel)));
        await Until(() => model.Message.Contains("Skopiowano", StringComparison.Ordinal) && model.Message != copied);
        Assert.Equal("FV 7/2026", await ClipboardOfWindows());

        // Schowek zablokowany przez inny program: błąd zamiast „Skopiowano”, a w schowku nadal poprzednia wartość.
        await Show(amount.Id); await TableUi.Click(Cell(0, amount.Id));
        using (var holder = await HoldClipboard())
        {
            await TableUi.Press(C, Ctrl);
            await Until(() => model.MessageTone == MessageTone.Error);
            Assert.StartsWith("Nie skopiowano", model.Message);
            holder.StandardInput.Close(); await holder.WaitForExitAsync();
        }
        Assert.Equal("FV 7/2026", await ClipboardOfWindows());
        await TableUi.Press(C, Ctrl); await Until(() => model.Message == copied); Assert.Equal("1234567,89", await ClipboardOfWindows());

        // Pusta kwota: Ctrl+V nie wklei poprzedniej.
        await TableUi.Click(Cell(2, amount.Id)); await TableUi.Press(C, Ctrl); await Until(() => model.Message.Contains("jest pusta", StringComparison.Ordinal));
        Assert.Equal("", await ClipboardOfWindows());
    }

    // Schowek odczytany poza programem.
    private static async Task<string> ClipboardOfWindows()
    {
        using var process = PowerShell("[Console]::OutputEncoding = [Text.Encoding]::UTF8; Add-Type -AssemblyName System.Windows.Forms; [Console]::Out.Write([Windows.Forms.Clipboard]::GetText())");
        var text = await process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        return text;
    }

    // Osobny proces trzyma otwarty schowek, dopóki test nie zamknie jego wejścia (albo nie skończy się sam po 20 s).
    private static async Task<Process> HoldClipboard()
    {
        var process = PowerShell("""
            Add-Type -Name Native -Namespace Hold -MemberDefinition '[DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr w); [DllImport("user32.dll")] public static extern bool CloseClipboard();'
            for ($i = 0; $i -lt 20 -and -not ($held = [Hold.Native]::OpenClipboard([IntPtr]::Zero)); $i++) { Start-Sleep -Milliseconds 50 }
            [Console]::Out.WriteLine($held)
            [void][Console]::In.ReadToEndAsync().Wait(20000)
            [void][Hold.Native]::CloseClipboard()
            """);
        Assert.Equal("True", await process.StandardOutput.ReadLineAsync());
        return process;
    }

    private static Process PowerShell(string script)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        foreach (var argument in new[] { "-NoProfile", "-STA", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)) }) start.ArgumentList.Add(argument);
        return Process.Start(start)!;
    }
}
