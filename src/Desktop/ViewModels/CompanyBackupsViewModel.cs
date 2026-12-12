using System.ComponentModel;
using System.Net.Http;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-044 krok 2 / ADR-045: FIRMA → Kopie zapasowe i przypomnienie po otwarciu firmy (polityka instalacji —
// CompanyOperationsViewModel). Klient tylko zleca i odczytuje stan; kopii nie można pobrać. Stabilizacja 3 (§12 krok 5):
// wydzielony z MainViewModel; model żyje, dopóki firma jest otwarta (przypomnienie jest widoczne także poza ekranem
// kopii), nawigacja zostaje w MainViewModel.
public sealed class CompanyBackupsViewModel(
    IVatowiecApiClient api, Guid companyId, ScreenHost host, Func<Guid?> currentCompanyId,
    Func<bool> isScreenOpen, Func<bool> isWorkspace, Func<bool> isReminderPlace) : INotifyPropertyChanged
{
    public static readonly string[] BackupFrequencyCodes = ["Never", "Daily", "Every7Days", "Every30Days"];
    public static readonly string[] BackupFrequencyNames = ["Nigdy", "Codziennie", "Co 7 dni", "Co 30 dni"];
    public static readonly string[] BackupModeCodes = ["Reminder", "Automatic"];
    public static readonly string[] BackupModeNames = ["Przypomnienie", "Kopia automatyczna na serwerze"];
    public static readonly string[] BackupHours = Enumerable.Range(0, 24).Select(x => $"{x:00}:00").ToArray();

    private CompanyBackupStatusResponse? backupStatus;
    private int backupFrequencyIndex, backupModeIndex, backupHourIndex;
    private Guid backupOperationKey = Guid.NewGuid();
    private bool backupReminderVisible;

    public event PropertyChangedEventHandler? PropertyChanged;

    public CompanyBackupStatusResponse? BackupStatus => backupStatus;
    public CompanyBackupItem[] Backups => backupStatus?.Backups ?? [];
    public string[] BackupLines => Backups.Select(x => $"{x.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} · " +
        $"{Math.Max(0.1, x.SizeBytes / 1048576.0):0.0} MB · " + (x.IsAutomatic ? "kopia automatyczna" : "zlecił: " + x.RequestedByName)).ToArray();
    public bool HasNoBackups => isScreenOpen() && backupStatus != null && backupStatus.Backups.Length == 0;
    public string LastBackupText => backupStatus == null ? "" : backupStatus.LastSuccessAtUtc is { } last
        ? $"Ostatnia udana kopia: {last.ToLocalTime():yyyy-MM-dd HH:mm}" : "Ta firma nie ma jeszcze żadnej kopii.";
    public string RetentionText => backupStatus == null ? "" : $"Na serwerze zostaje {backupStatus.RetainedBackupsPerCompany} najnowszych kopii tej firmy; starsze są usuwane automatycznie. Kopii nie można pobrać przez aplikację.";
    public string LatestBackupOperationText => backupStatus?.LatestOperation is not { } op || op.Status == "Completed" ? ""
        : $"Ostatnie zlecenie kopii: {new CompanyOperationRow(op).Status}" + (op.LastErrorCode == null ? "" : " — " + new CompanyOperationRow(op).Error);
    public bool CanRequestBackup => isWorkspace() && !host.IsBusy() && backupStatus?.CanRequest == true &&
        backupStatus.LatestOperation?.Status is not ("Pending" or "Running");
    public bool CanEditBackupSchedule => isScreenOpen() && !host.IsBusy() && backupStatus?.CanManageSchedule == true;
    public bool IsBackupHourVisible => backupModeIndex == 1;
    public int BackupFrequencyIndex { get => backupFrequencyIndex; set { backupFrequencyIndex = value; host.ChangedAll(); } }
    public int BackupModeIndex { get => backupModeIndex; set { backupModeIndex = value; host.ChangedAll(); } }
    public int BackupHourIndex { get => backupHourIndex; set { backupHourIndex = value; host.ChangedAll(); } }
    public bool HasBackupScheduleChanges => backupStatus is { } s && (BackupFrequencyCodes[backupFrequencyIndex] != s.Schedule.Frequency ||
        BackupModeCodes[backupModeIndex] != s.Schedule.Mode || backupHourIndex != s.Schedule.PreferredHour);
    public bool CanSaveBackupSchedule => CanEditBackupSchedule && HasBackupScheduleChanges;
    public string BackupScheduleText => backupStatus?.Schedule.IsDefault == true ? "Ustawienia domyślne instalacji (co 30 dni, przypomnienie)." : "";
    public bool IsBackupReminderVisible => backupReminderVisible && isReminderPlace();
    public string BackupReminderText => backupStatus?.LastSuccessAtUtc is { } last
        ? $"Zgodnie z harmonogramem tej firmy czas na kopię zapasową. Ostatnia kopia: {last.ToLocalTime():yyyy-MM-dd HH:mm}."
        : "Zgodnie z harmonogramem tej firmy czas na kopię zapasową. Ta firma nie ma jeszcze żadnej kopii.";

    // Otwarcie ekranu (MainViewModel w ramach własnego Run, po pokazaniu ekranu).
    internal Task Open()
    {
        backupReminderVisible = false;
        return ReadBackupStatus();
    }

    public Task RefreshCompanyBackups() => host.Run(ReadBackupStatus);

    private async Task ReadBackupStatus()
    {
        if (currentCompanyId() == null) return;
        AcceptBackupStatus(await api.CompanyBackups(companyId));
    }

    private void AcceptBackupStatus(CompanyBackupStatusResponse value)
    {
        if (currentCompanyId() != companyId || value.CompanyId != companyId) throw new ApiException(502, "API zwróciło kopie innej firmy. Odmowa wyświetlenia.");
        backupStatus = value;
        backupFrequencyIndex = Math.Max(0, Array.IndexOf(BackupFrequencyCodes, value.Schedule.Frequency));
        backupModeIndex = Math.Max(0, Array.IndexOf(BackupModeCodes, value.Schedule.Mode));
        backupHourIndex = Math.Clamp(value.Schedule.PreferredHour, 0, 23);
    }

    public Task RequestCompanyBackup() => !CanRequestBackup ? Task.CompletedTask : host.Run(async () =>
    {
        if (currentCompanyId() == null) return;
        var operation = await api.RequestCompanyBackup(companyId, new(backupOperationKey));
        backupOperationKey = Guid.NewGuid(); backupReminderVisible = false;
        await ReadBackupStatus();
        host.Report(operation.Status is "Pending" or "Running"
            ? "Przyjęto zlecenie kopii. Kopię na serwerze wykonuje usługa VATowiec Operations; odśwież widok, aby zobaczyć wynik."
            : "Zlecenie kopii zostało już przyjęte wcześniej.");
    });

    public Task SaveBackupSchedule() => !CanSaveBackupSchedule ? Task.CompletedTask : host.Run(async () =>
    {
        if (currentCompanyId() == null || backupStatus == null) return;
        AcceptBackupStatus(await api.SaveBackupSchedule(companyId, new(BackupFrequencyCodes[backupFrequencyIndex],
            BackupModeCodes[backupModeIndex], backupHourIndex, backupStatus.Schedule.RowVersion)));
        host.Report("Zapisano harmonogram kopii tej firmy.");
    });

    // Opuszczenie ekranu kopii: harmonogram w formularzu wraca do zera, nowy klucz zlecenia; stan kopii i przypomnienie zostają.
    internal void ResetScreen()
    {
        backupFrequencyIndex = backupModeIndex = backupHourIndex = 0; backupOperationKey = Guid.NewGuid();
    }

    // Po otwarciu firmy: ciche sprawdzenie, czy wg harmonogramu należy przypomnieć o kopii. Błąd nie przerywa pracy.
    internal async Task CheckBackupReminder()
    {
        try
        {
            var status = await api.CompanyBackups(companyId);
            if (currentCompanyId() != companyId || status.CompanyId != companyId) return;
            backupStatus = status; backupReminderVisible = status.ReminderDue;
            host.ChangedAll();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or NotSupportedException) { }
    }

    public Task BackupFromReminder() => RequestCompanyBackup();

    public Task SnoozeBackupReminder() => host.Run(async () =>
    {
        if (currentCompanyId() == null) return;
        backupReminderVisible = false;
        backupStatus = await api.SnoozeBackupReminder(companyId);
        host.Report("Przypomnienie o kopii pojawi się najwcześniej jutro.");
    });

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
