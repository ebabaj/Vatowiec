using System.ComponentModel;
using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// ADR-034/035: Ustawienia instalacji → Bezpieczeństwo → Polityka haseł (administrator instalacji). Stabilizacja 3
// (§12 krok 6): wydzielony z MainViewModel; otwarcie i zamknięcie ekranu (z pytaniem o porzucenie zmian) zostają
// w MainViewModel.
public sealed class PasswordPolicyViewModel(
    IVatowiecApiClient api, ScreenHost host, Func<bool> isOpen, Func<bool> isInstallationAdministrator, Action unsavedChanged)
    : INotifyPropertyChanged
{
    private PasswordPolicyEditor? passwordPolicyEditor;
    private PasswordPolicyHistoryRow[] passwordPolicyHistory = [];
    private int policyHistoryOffset;
    private bool policyHistoryLoaded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public PasswordPolicyEditor? PasswordPolicyEditor => passwordPolicyEditor;
    public PasswordPolicyHistoryRow[] PasswordPolicyHistory => passwordPolicyHistory;
    public bool HasPasswordPolicy => passwordPolicyEditor != null;
    public bool HasPolicyHistory => policyHistoryLoaded;
    public bool IsPolicyHistoryEmpty => policyHistoryLoaded && passwordPolicyHistory.Length == 0;
    public bool CanSavePasswordPolicy => isOpen() && isInstallationAdministrator() && !host.IsBusy() && passwordPolicyEditor is { IsDirty: true, IsValid: true };
    public bool PolicyHistoryHasNext { get; private set; }
    public bool PolicyHistoryHasPrevious => policyHistoryOffset > 0;
    public bool IsDirty => passwordPolicyEditor?.IsDirty == true;

    // Pełne wczytanie ekranu — otwarcie ekranu (MainViewModel) w ramach własnego Run.
    internal async Task Load() { await ReadPasswordPolicy(); await ReadPolicyHistory(0); }

    private async Task ReadPasswordPolicy()
    {
        passwordPolicyEditor = null; host.ChangedAll();
        AcceptPasswordPolicy(new(await api.PasswordPolicy()));
    }

    private void AcceptPasswordPolicy(PasswordPolicyEditor value)
    {
        passwordPolicyEditor = value;
        value.PropertyChanged += (_, _) => { Changed(nameof(CanSavePasswordPolicy)); unsavedChanged(); };
    }

    public Task SavePasswordPolicy(bool confirmDisable) => host.Run(async () =>
    {
        if (!isOpen() || passwordPolicyEditor is not { IsDirty: true, IsValid: true }) return;
        await api.SavePasswordPolicy(passwordPolicyEditor.Request(confirmDisable));
        await ReadPasswordPolicy();
        await ReadPolicyHistory(0); host.Report("Zapisano politykę haseł. Złożoność, historia i ważność są egzekwowane niezależnie przez serwer.");
    });

    public Task RefreshPasswordPolicy()
    {
        if (host.IsBusy() || !isOpen()) return Task.CompletedTask;
        Task Refresh() => host.Run(async () => { passwordPolicyHistory = []; policyHistoryLoaded = false; await ReadPasswordPolicy(); await ReadPolicyHistory(0); });
        if (passwordPolicyEditor?.IsDirty == true) { host.RequestDiscard(() => _ = Refresh()); return Task.CompletedTask; }
        return Refresh();
    }

    private async Task ReadPolicyHistory(int offset)
    {
        passwordPolicyHistory = []; policyHistoryLoaded = false; PolicyHistoryHasNext = false;
        var rows = await api.PasswordPolicyHistory(offset);
        passwordPolicyHistory = rows.Take(50).Select(x => new PasswordPolicyHistoryRow(x)).ToArray();
        PolicyHistoryHasNext = rows.Length > 50; policyHistoryOffset = offset; policyHistoryLoaded = true;
    }

    public Task LoadPolicyHistory(int direction) => host.Run(() => ReadPolicyHistory(Math.Max(0, policyHistoryOffset + direction * 50)));

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    internal void Refresh() => Changed(string.Empty);
}
