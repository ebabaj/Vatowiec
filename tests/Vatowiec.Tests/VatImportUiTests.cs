using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-051: natywne okno — ekran importu JPK (podgląd, historia z postępem GUS) i zakładka
// „Rejestr VAT” w formularzu dokumentu; zrzuty w %LOCALAPPDATA%\Vatowiec\Verification\ADR-051.
[Collection("LocalSql")]
public sealed class VatImportUiTests
{
    [RealSecurityUiFact]
    public async Task Network_VatImportPreviewHistoryAndDocumentRegisterTabRender()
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
                    var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments", "VerifyRegistries"] };
                    using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                    var window = new MainWindow(model) { Width = 1400, Height = 900 }; lifetime.MainWindow = window;
                    var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-051");
                    Directory.CreateDirectory(output);
                    try
                    {
                        window.Show(); await Task.Delay(150);
                        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Task.Delay(100);
                        await model.OpenVatImport(); await Task.Delay(150);
                        await model.VatImport!.SetFile("JPK_V7M_fikcyjny.xml", Encoding.UTF8.GetBytes("<JPK/>")); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(), x => x.IsEffectivelyVisible && x.Text?.Contains("Okres: 2099-10", StringComparison.Ordinal) == true);
                        Save(window, Path.Combine(output, "vat-import-preview.png"));
                        model.VatImport.EnrichFromGus = true;
                        await model.VatImport.Import(); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<ListBox>(), x => x.IsEffectivelyVisible && x.ItemCount == 1 && x.DataContext is VatImportViewModel);
                        Save(window, Path.Combine(output, "vat-import-history.png"));
                        // Import z kontrahentem do wyboru podmiotu i nieznanym NIP-em: lista z przyczyną i wyborem.
                        api.VatImportList.Insert(0, WorkspaceTestApi.ImportItem(9, true, 0) with { Gus = new(0, 9, 1, 0, 0, false, null, 1) });
                        await model.VatImport.Refresh(); model.VatImport.Selected = model.VatImport.Imports[0]; await Task.Delay(300);
                        model.VatImport.Problems[0].Candidate = model.VatImport.Problems[0].Candidates[1]; await Task.Delay(150);
                        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), x => x.IsEffectivelyVisible && x.IsEnabled && x.DataContext is VatImportProblemRow);
                        Save(window, Path.Combine(output, "vat-import-problems.png"));
                        // ADR-052: podgląd pliku JPK_FA na tym samym ekranie.
                        await model.VatImport.SetFile("fa.xml", Encoding.UTF8.GetBytes("<JPK/>")); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(), x => x.IsEffectivelyVisible && x.Text?.Contains("JPK_FA", StringComparison.Ordinal) == true);
                        Save(window, Path.Combine(output, "jpk-fa-preview.png"));
                        await model.OpenDocuments(); await Task.Delay(150);
                        await model.Documents!.OpenId(7); await Task.Delay(200);
                        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(x => x.IsEffectivelyVisible);
                        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(x => Avalonia.Automation.AutomationProperties.GetAutomationId(x) == "DocumentVatRegisterTab"); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(), x => x.IsEffectivelyVisible && x.Text?.Contains("Netto 23%", StringComparison.Ordinal) == true);
                        Save(window, Path.Combine(output, "document-vat-register.png"));
                        tabs.SelectedIndex = 0; await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), x => x.IsEffectivelyVisible && x.IsEnabled && x.DataContext is LineRow
                            && x.Content as string == "Zapisz w kartotece towarów");
                        Save(window, Path.Combine(output, "document-line-product.png"));
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { Save(window, Path.Combine(output, "failure.png")); completion.TrySetException(ex); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        })
        { IsBackground = true, Name = "Network VAT import screens" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(90)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }

    private static void Save(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
}
