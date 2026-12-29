using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using Avalonia.Threading;

namespace Vatowiec.Desktop;

public partial class PersonalSetupWindow : Window
{
    private readonly IPersonalBackend backend;
    private readonly Action<MainWindow>? openLogin;
    private readonly ProgramWindows windows;
    private bool busy;
    private bool handingOff;
    public PersonalSetupWindow() : this(new PersonalBackend()) { }
    public PersonalSetupWindow(IPersonalBackend backend, Action<MainWindow>? openLogin = null, ProgramWindows? windows = null)
    {
        this.windows = windows ?? new(); this.backend = backend; this.openLogin = openLogin; InitializeComponent();
        Opened += async (_, _) => await Inspect();
        Closed += (_, _) => { SetupPassword.Text = ""; SetupPasswordConfirmation.Text = ""; };
        PersonalWindowLifetime.Attach(this, backend, () => handingOff);
        backend.Failed += error => Dispatcher.UIThread.Post(() => { SetupStatus.Text = error; SetupForm.IsEnabled = false; });
    }
    private void Busy(bool value) { busy = value; SetupProgress.IsVisible = value; SetupForm.IsEnabled = !value; OpenPersonalLogin.IsEnabled = !value; RetryPersonalCheck.IsEnabled = !value; }
    private async Task Inspect()
    {
        if (busy) return; Busy(true);
        try
        {
            var status = await backend.Send(new()); ShowStatus(status);
            if (!status.Success) { SetupForm.IsEnabled = false; return; }
            SetupCompany.Text = status.CompanyName ?? ""; SetupNip.Text = status.Nip ?? "";
            SetupCompany.IsReadOnly = SetupNip.IsReadOnly = status.CompanyName != null;
            SetupForm.IsVisible = !status.Complete; OpenPersonalLogin.IsVisible = false;
            if (!status.Complete) SetupTitle.Text = "Witaj w VATowcu";
            if (status.Complete) await OpenLogin();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        { SetupStatus.Text = ex.Message; RetryPersonalCheck.IsVisible = true; }
        finally { Busy(false); if (RetryPersonalCheck.IsVisible) SetupForm.IsEnabled = false; }
    }
    private void ShowStatus(PersonalSetupStatus status)
    {
        SetupStatus.Text = status.Message; RetryPersonalCheck.IsVisible = !status.Success;
    }
    private async void InitializeClick(object? sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (string.IsNullOrEmpty(SetupPassword.Text) || SetupPassword.Text != SetupPasswordConfirmation.Text)
        { SetupStatus.Text = "Wpisz takie samo niepuste hasło w obu polach."; SetupPassword.Text = SetupPasswordConfirmation.Text = ""; return; }
        var command = new PersonalSetupCommand
        {
            Operation = "initialize",
            UserName = SetupLogin.Text,
            Password = SetupPassword.Text,
            CompanyName = SetupCompany.Text,
            Nip = SetupNip.Text
        };
        SetupPassword.Text = SetupPasswordConfirmation.Text = ""; Busy(true);
        try
        {
            var status = await backend.Send(command, ShowStatus); ShowStatus(status);
            if (status.Complete) { SetupForm.IsVisible = false; OpenPersonalLogin.IsVisible = true; }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        { SetupStatus.Text = ex.Message; RetryPersonalCheck.IsVisible = true; }
        finally { command.Password = null; Busy(false); }
    }
    private async Task OpenLogin()
    {
        // ADR-091: po nowszej wersji programu start robi kopię i dostosowuje bazy — okno pokazuje kolejne etapy.
        var status = await backend.Send(new() { Operation = "serve" }, ShowStatus); ShowStatus(status);
        if (!status.Success || status.Stage != "ready" || !PersonalApiIdentity.TryParse(status.ApiAddress ?? "", out var installationId)) return;
        var store = new PersonalLoginPreferencesStore(new FileLoginPreferencesStore(Path.Combine(backend.Root, "login-preferences.json")), installationId);
        var model = new MainViewModel(connect: backend.Connect, preferencesStore: store,
            credentialStore: new WindowsLoginCredentialStore(), apiAddressOverride: status.ApiAddress)
        { Windows = windows, LocalBackups = new(Path.Combine(backend.Root, PersonalLocalPaths.BackupFolderName)) };
        // ADR-093: zamknięcie jednego z kilku okien nie kończy programu; część serwerową zatrzymuje dopiero ostatnie.
        MainWindow Create(MainViewModel content)
        {
            var window = new MainWindow(content);
            PersonalWindowLifetime.Attach(window, backend, () => windows.Count > 1);
            return window;
        }
        windows.Show = (next, from) => Create(next).ShowBeside(from);
        var login = Create(model);
        backend.Failed += error => Dispatcher.UIThread.Post(() => { foreach (var content in windows.Models.ToArray()) content.NotifyPersonalFailure(error); });
        handingOff = true;
        if (openLogin != null) openLogin(login);
        else if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        { lifetime.MainWindow = login; login.Show(); Close(); }
    }
    private async void LoginClick(object? sender, RoutedEventArgs e)
    {
        if (busy) return; Busy(true);
        try { await OpenLogin(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException) { SetupStatus.Text = ex.Message; }
        finally { Busy(false); }
    }
    private async void RetryClick(object? sender, RoutedEventArgs e) => await Inspect();
}
