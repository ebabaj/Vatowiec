using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    // Stabilizacja 3 (§12 krok 5): przypomnienie i ekran kopii w prawdziwym oknie — wiązania z modelem kopii firmy.
    [RealSecurityUiFact]
    public async Task Backups_ReminderAndScreen_BindToCompanyBackupsModel_InRealWindow()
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
                    var api = new FakeApi { BackupData = Status(A, reminderDue: true, canManage: true) };
                    using var model = new MainViewModel(_ => api) { UserName = "operator" };
                    var window = new MainWindow(model); lifetime.MainWindow = window;
                    try
                    {
                        window.Show(); await model.Login("fixture-password");
                        model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
                        var reminder = Find<Border>(window, "DashboardBackupReminder");
                        await Until(() => reminder.IsEffectivelyVisible);
                        Assert.Contains(reminder.GetVisualDescendants().OfType<TextBlock>(),
                            x => x.Text == model.CompanyBackups!.BackupReminderText);

                        await model.OpenCompanyBackups();
                        await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(x => AutomationProperties.GetAutomationId(x) == "LastBackup" && x.IsEffectivelyVisible));
                        var last = Find<TextBlock>(window, "LastBackup");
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
                        await model.Logout(); finished.TrySetResult();
                    }
                    catch (Exception e) { finished.TrySetException(e); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Company backups UI verification" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(40));
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
