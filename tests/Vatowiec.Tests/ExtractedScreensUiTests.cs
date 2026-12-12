using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// Stabilizacja 3 (§12): ekrany wydzielone z MainViewModel w prawdziwym oknie — wiązania AXAML z modelami ekranów
// (DataContext sekcji, $parent[Window], listy x:Static). Uruchamiane z VATOWIEC_REAL_UI=1, każdy test osobno.
public sealed partial class DesktopTests
{
    // §12 krok 5: przypomnienie i ekran kopii — model kopii firmy.
    [RealSecurityUiFact]
    public Task Backups_ReminderAndScreen_BindToCompanyBackupsModel_InRealWindow()
    {
        var api = new FakeApi { BackupData = Status(A, reminderDue: true, canManage: true) };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            var reminder = Find<Border>(window, "DashboardBackupReminder");
            await Until(() => reminder.IsEffectivelyVisible);
            Assert.Contains(reminder.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == model.CompanyBackups!.BackupReminderText);

            await model.OpenCompanyBackups();
            var last = await Shown<TextBlock>(window, "LastBackup");
            Assert.Equal("Ta firma nie ma jeszcze żadnej kopii.", last.Text);
            Assert.False(reminder.IsEffectivelyVisible);
            var frequency = Find<ComboBox>(window, "BackupFrequency");
            Assert.Equal(4, frequency.ItemCount); Assert.Equal(3, frequency.SelectedIndex);
            Assert.False(Find<Button>(window, "SaveBackupSchedule").IsEffectivelyEnabled);
            frequency.SelectedIndex = 1;
            Assert.Equal(1, model.CompanyBackups!.BackupFrequencyIndex);
            Click(window, "SaveBackupSchedule");
            await Until(() => api.ScheduleWrites.Count == 1);
            Assert.Equal("Daily", api.ScheduleWrites[0].Frequency);
            Click(window, "CloseCompanyBackups");
            await Until(() => model.IsDashboard);
        });
    }

    // §12 krok 7: Ustawienia instalacji — wybór usługi, edytor środowiska, stan i klucz GUS.
    [RealSecurityUiFact]
    public Task InstallationSettings_BindToInstallationSettingsModel_InRealWindow()
    {
        var api = new FakeApi { InstallationAdmin = true };
        return InRealWindow(api, "installation-admin", async (window, model) =>
        {
            await model.OpenGusSettings();
            var status = await Shown<TextBlock>(window, "GusStatus");
            Assert.Equal("Nie skonfigurowano", status.Text);
            Assert.Equal(model.InstallationSettings!.GusEnvironment, Find<TextBlock>(window, "GusEnvironment").Text);
            var service = Find<ComboBox>(window, "RegistryService");
            Assert.Equal(0, service.SelectedIndex);
            Assert.Equal(model.InstallationSettings!.RegistrySettingsEditor!.TestUrl, Find<TextBox>(window, "RegistryTestUrl").Text);
            Assert.Equal("GUS", model.InstallationSettings!.RegistrySettingsEditor!.Source);
            service.SelectedIndex = 1;
            Assert.Equal("MF", model.InstallationSettings!.RegistrySettingsEditor!.Source);
            await Until(() => Find<TextBox>(window, "RegistryTestWl2Url").IsEffectivelyVisible && !status.IsEffectivelyVisible);
            service.SelectedIndex = 0;
            await Until(() => status.IsEffectivelyVisible);
            Find<TextBox>(window, "GusKey").Text = "fake-key";
            Click(window, "SaveGusKey");
            await Until(() => api.GusSaves == 1 && status.Text == "Skonfigurowano");
            Click(window, "CloseGusSettings");
            await Until(() => model.InstallationSettings == null);
        });
    }

    // §12 krok 8: Ustawienia firmy → Integracje zewnętrzne (DataPort, KSeF) obok sekcji Podatki.
    [RealSecurityUiFact]
    public Task CompanySettings_BindToCompanyIntegrationsModel_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenDataPortSettings();
            var status = await Shown<TextBlock>(window, "DataPortStatus");
            Assert.Equal("Nie skonfigurowano", status.Text);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == model.CurrentCompany);
            Assert.Contains("Brak tokenu KSeF", Find<TextBlock>(window, "KsefSettingsStatus").Text);
            var environment = Find<ComboBox>(window, "KsefEnvironment");
            Assert.Equal(3, environment.ItemCount); Assert.Equal(0, environment.SelectedIndex);
            Find<TextBox>(window, "KsefInterval").Text = "30";
            Assert.Equal("30", model.CompanyIntegrations!.KsefInterval);
            Find<TextBox>(window, "KsefToken").Text = "token-fikcyjny";
            Click(window, "SaveKsefSettings");
            await Until(() => api.KsefSaves.Count == 1);
            Assert.Equal(("token-fikcyjny", 30), (api.KsefSaves[0].Token, api.KsefSaves[0].IntervalMinutes));
            await Until(() => Find<TextBlock>(window, "KsefSettingsStatus").Text?.Contains("Token zapisany") == true);
            Click(window, "CloseCompanySettings");
            await Until(() => model.CompanyIntegrations == null);
        });
    }

    private static async Task<T> Shown<T>(Window window, string id) where T : Control
    {
        await Until(() => window.GetVisualDescendants().OfType<T>().Any(x => AutomationProperties.GetAutomationId(x) == id && x.IsEffectivelyVisible));
        return Find<T>(window, id);
    }

    private static async Task InRealWindow(IVatowiecApiClient api, string user, Func<Window, MainViewModel, Task> body)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    using var model = new MainViewModel(_ => api) { UserName = user };
                    var window = new MainWindow(model); lifetime.MainWindow = window;
                    try
                    {
                        window.Show(); await model.Login("fixture-password");
                        await body(window, model);
                        await model.Logout(); finished.TrySetResult();
                    }
                    catch (Exception e) { finished.TrySetException(e); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Extracted screen UI verification" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(40));
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
