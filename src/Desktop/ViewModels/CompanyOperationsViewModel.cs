using System.ComponentModel;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Ustawienia instalacji → FIRMY (administrator instalacji): tworzenie firmy (ADR-044 krok 1), lista zleceń usługi
// Operations, usuwanie (ADR-045), odtwarzanie z kopii (ADR-044 krok 3) i polityka kopii instalacji. Klient tylko zleca
// i odczytuje stan przez API. Stabilizacja 3 (§12 krok 4): wydzielony z MainViewModel; nawigacja zostaje w MainViewModel.
public sealed class CompanyOperationsViewModel(
    IVatowiecApiClient api, ScreenHost host, Func<bool> isOpen, Func<bool> isInstallationAdministrator, LocalBackups? local = null) : INotifyPropertyChanged
{
    private const int CompanyOperationsPage = 50;
    private CompanyOperationRow[] companyOperations = [];
    private ServerProfileResponse[] serverProfiles = [];
    private ServerProfileResponse? selectedServerProfile;
    private CompanyOperationRow? selectedCompanyOperation;
    private string newCompanyName = "";
    private int companyOperationsOffset;
    // Ten sam klucz przy ponowieniu po utracie odpowiedzi; nowy po sukcesie albo zmianie danych.
    private Guid provisionOperationKey = Guid.NewGuid();

    public event PropertyChangedEventHandler? PropertyChanged;

    // ADR-110: trzy działy na wspólnych danych (InstallationSections); zlecenia usługi widać w każdym.
    private string part = InstallationSections.NewCompany;
    public string Part
    {
        get => part;
        set { part = value; deleteConfirmStep = 0; restoreConfirmVisible = false; }
    }
    public bool IsNewCompanyPart => part == InstallationSections.NewCompany;
    public bool IsRestorePart => part == InstallationSections.Restore;
    public bool IsDeletePart => part == InstallationSections.DeleteCompany;
    public bool IsDirty => newCompanyName.Trim().Length > 0 || IsPolicyDirty;
    private bool IsPolicyDirty => backupPolicy != null && (policyUsersMayRequest != backupPolicy.UsersMayRequestBackups || policyRetained.Trim() != backupPolicy.RetainedBackupsPerCompany.ToString());
    internal void Discard() { newCompanyName = ""; if (backupPolicy != null) AcceptBackupPolicy(backupPolicy); }

    // ADR-091 §10: na jednym komputerze ekran mówi o tym komputerze, a nie o serwerze.
    public bool IsLocal => local != null;
    public string RetryHint => IsLocal
        ? "Operację, która wymaga sprawdzenia, ponów dopiero po wyjaśnieniu przyczyny. Program nigdy nie usuwa ani nie przejmuje bazy o niepotwierdzonym pochodzeniu."
        : "Ponowienie operacji wymagającej sprawdzenia ma sens dopiero po wyjaśnieniu stanu serwera SQL. Program nigdy nie usuwa ani nie przejmuje bazy o niepotwierdzonym pochodzeniu.";
    public string PolicyText => IsLocal ? "Użytkownicy firm mogą tworzyć kopie zapasowe (administrator zawsze może)"
        : "Użytkownicy firm mogą zlecać kopie na serwerze (administrator instalacji może zawsze)";
    public string DeleteHint => "Usunięcie czyści bazę firmy, jej kopie, prawa użytkowników, historię operacji i audyt. Zostaje tylko wpis w rejestrze usuniętych firm " +
        $"(nazwa, NIP, REGON, data, wykonawca) oraz — jeśli wybrano — kopia archiwalna {ArchivePlace}.";
    public string ArchiveText => $"Przed usunięciem utwórz kopię archiwalną {ArchivePlace} (zalecane)";
    private string ArchivePlace => IsLocal ? "na tym komputerze" : "na serwerze";
    public string RestoreHint => IsLocal
        ? "Na liście są kopie firm i archiwa usuniętych firm z tego komputera. Kopię z innego dysku albo komputera wgraj najpierw do folderu na przeniesione kopie: " +
          "wszystkie pliki o tym samym początku nazwy (NAZWA.bak, NAZWA.manifest.json i NAZWA_Pliki_ROK.bak). Pojawi się na liście w ciągu kilku minut — kliknij „Odśwież listę kopii”. " +
          "Program najpierw odtwarza kopię obok i sprawdza ją, a dopiero potem przełącza dane firmy."
        : "Kopie firm, archiwa usuniętych firm oraz pliki z manifestem VATowca umieszczone w podkatalogu _import katalogu kopii na serwerze. " +
          "Kopia jest najpierw odtwarzana do bazy roboczej i sprawdzana; dopiero potem następuje przełączenie.";

    public CompanyOperationRow[] CompanyOperations => companyOperations;
    public ServerProfileResponse[] ServerProfiles => serverProfiles;
    public bool HasNoCompanyOperations => isOpen() && companyOperations.Length == 0;
    public bool CompanyOperationsHasNext { get; private set; }
    public bool CompanyOperationsHasPrevious => companyOperationsOffset > 0;
    public bool HasOtherCompanyOperations => CompanyOperationsHasPrevious || CompanyOperationsHasNext;
    public ServerProfileResponse? SelectedServerProfile
    {
        get => selectedServerProfile;
        set { if (selectedServerProfile != value) { selectedServerProfile = value; provisionOperationKey = Guid.NewGuid(); host.ChangedAll(); } }
    }
    public string NewCompanyName
    {
        get => newCompanyName;
        set { if (newCompanyName != value) { newCompanyName = value; provisionOperationKey = Guid.NewGuid(); host.ChangedAll(); } }
    }
    public CompanyOperationRow? SelectedCompanyOperation
    {
        get => selectedCompanyOperation;
        set { selectedCompanyOperation = value; host.ChangedAll(); }
    }
    // ADR-045: program pyta tylko o nazwę firmy; nazwę bazy wyznacza serwer (tu wyłącznie podgląd).
    public string? NewCompanyDatabaseName => CompanyDatabaseNames.FromCompanyName(newCompanyName);
    public string NewCompanyDatabaseText => string.IsNullOrWhiteSpace(newCompanyName) ? ""
        : NewCompanyDatabaseName is { } database ? $"Baza SQL: {database}" : "Nazwa firmy musi zawierać litery lub cyfry.";
    public bool IsServerChoiceVisible => serverProfiles.Length > 1;
    public bool CanProvisionCompany => isOpen() && isInstallationAdministrator() && !host.IsBusy() &&
        NewCompanyDatabaseName != null && newCompanyName.Trim().Length <= 256 && selectedServerProfile != null;
    public bool CanRetryCompanyOperation => isOpen() && isInstallationAdministrator() && !host.IsBusy() &&
        selectedCompanyOperation?.CanRetry == true;
    public Guid ProvisionOperationKey => provisionOperationKey;

    // Pełne wczytanie ekranu — wywołuje je otwarcie ekranu (MainViewModel) w ramach własnego Run.
    internal async Task Load()
    {
        serverProfiles = await api.ServerProfiles();
        selectedServerProfile = serverProfiles.Length == 1 ? serverProfiles[0] : null;
        await ReadCompanyOperations(0);
        await ReadBackupPolicy();
        await ReadInstallationCompanies();
        await ReadRestoreSources();
    }

    public Task RefreshCompanyOperations(int direction = 0) =>
        host.Run(() => ReadCompanyOperations(Math.Max(0, companyOperationsOffset + direction * CompanyOperationsPage)));

    private async Task ReadCompanyOperations(int offset)
    {
        if (!isOpen()) return;
        var rows = await api.CompanyOperations(offset);
        var selected = selectedCompanyOperation?.Value.Id;
        companyOperations = rows.Take(CompanyOperationsPage).Select(x => new CompanyOperationRow(x, IsLocal)).ToArray();
        CompanyOperationsHasNext = rows.Length > CompanyOperationsPage;
        companyOperationsOffset = offset;
        selectedCompanyOperation = companyOperations.FirstOrDefault(x => x.Value.Id == selected);
    }

    public Task ProvisionCompany()
    {
        if (!CanProvisionCompany) return Task.CompletedTask;
        return host.Run(async () =>
        {
            var name = newCompanyName.Trim();
            var operation = await api.ProvisionCompany(new(provisionOperationKey, name, selectedServerProfile!.Key));
            newCompanyName = ""; provisionOperationKey = Guid.NewGuid();
            await ReadCompanyOperations(0);
            selectedCompanyOperation = companyOperations.FirstOrDefault(x => x.Value.Id == operation.Id);
            host.Report($"Przyjęto zlecenie utworzenia firmy „{operation.CompanyName}”. Baza powstaje w tle; odśwież listę, aby zobaczyć postęp.");
        });
    }

    public Task RetryCompanyOperation()
    {
        if (!CanRetryCompanyOperation) return Task.CompletedTask;
        var row = selectedCompanyOperation!;
        return host.Run(async () =>
        {
            await api.RetryCompanyOperation(row.Value.Id, new(row.Value.RowVersion));
            await ReadCompanyOperations(companyOperationsOffset);
            host.Report("Zlecono ponowienie. Usługa ponownie sprawdzi stan bazy przed kontynuacją.");
        });
    }

    // ADR-045: usuwanie firmy. Jedno zwykłe potwierdzenie; bez kopii archiwalnej dodatkowe ostrzeżenie o nieodwracalności.
    private InstallationCompanyResponse[] installationCompanies = [];
    private DeletedCompanyResponse[] deletedCompanies = [];
    private InstallationCompanyResponse? companyToDelete;
    private bool deleteWithArchive = true;
    private int deleteConfirmStep; // 0 brak, 1 pytanie, 2 ostrzeżenie bez archiwum
    private Guid deleteOperationKey = Guid.NewGuid();

    public InstallationCompanyResponse[] InstallationCompanies => installationCompanies.Where(x => x.IsActive).ToArray();
    public DeletedCompanyResponse[] DeletedCompanies => deletedCompanies;
    public string[] DeletedCompanyLines => deletedCompanies.Select(x =>
        $"{x.CompanyName} — usunięta {x.DeletedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} przez {x.DeletedByName}" +
        (x.Nip is null ? "" : $" · NIP {x.Nip}") + (x.HasArchive ? " · jest kopia archiwalna" : " · bez kopii archiwalnej")).ToArray();
    public bool HasDeletedCompanies => deletedCompanies.Length > 0;
    public InstallationCompanyResponse? CompanyToDelete
    {
        get => companyToDelete;
        set { companyToDelete = value; deleteConfirmStep = 0; deleteOperationKey = Guid.NewGuid(); host.ChangedAll(); }
    }
    public bool DeleteWithArchive
    {
        get => deleteWithArchive;
        set { deleteWithArchive = value; deleteConfirmStep = 0; deleteOperationKey = Guid.NewGuid(); host.ChangedAll(); }
    }
    public bool CanRequestCompanyDelete => isOpen() && isInstallationAdministrator() && !host.IsBusy() && companyToDelete != null && deleteConfirmStep == 0;
    public bool IsDeleteConfirmVisible => isOpen() && deleteConfirmStep == 1;
    public bool IsDeleteWithoutArchiveWarningVisible => isOpen() && deleteConfirmStep == 2;
    public string DeleteConfirmText => companyToDelete is null ? "" : $"Czy na pewno chcesz usunąć firmę „{companyToDelete.Name}”?" +
        (deleteWithArchive ? $" Przed usunięciem powstanie kopia archiwalna {ArchivePlace}." : "");
    public string DeleteWithoutArchiveText => companyToDelete is null ? "" :
        $"Nie wybrano kopii archiwalnej. Usunięcie firmy „{companyToDelete.Name}” razem z bazą {companyToDelete.DatabaseName}, " +
        "jej kopiami, prawami użytkowników i historią jest nieodwracalne. Obowiązek przechowywania dokumentacji podatkowej spoczywa na podatniku.";
    public bool CanCancelCompanyOperation => isOpen() && isInstallationAdministrator() && !host.IsBusy() &&
        selectedCompanyOperation?.CanCancel == true;

    private async Task ReadInstallationCompanies()
    {
        installationCompanies = await api.InstallationCompanies();
        deletedCompanies = await api.DeletedCompanies();
        if (companyToDelete != null) companyToDelete = installationCompanies.FirstOrDefault(x => x.CompanyId == companyToDelete.CompanyId && x.IsActive);
    }

    public void RequestCompanyDelete()
    {
        if (!CanRequestCompanyDelete) return;
        deleteConfirmStep = 1; host.ChangedAll();
    }

    public void CancelCompanyDeleteConfirmation() { deleteConfirmStep = 0; host.ChangedAll(); }

    public Task ConfirmCompanyDelete()
    {
        if (companyToDelete == null || deleteConfirmStep == 0 || host.IsBusy()) return Task.CompletedTask;
        if (deleteConfirmStep == 1 && !deleteWithArchive) { deleteConfirmStep = 2; host.ChangedAll(); return Task.CompletedTask; }
        var company = companyToDelete;
        return host.Run(async () =>
        {
            await api.DeleteCompany(new(deleteOperationKey, company.CompanyId, deleteWithArchive, ConfirmWithoutArchive: !deleteWithArchive));
            deleteConfirmStep = 0; deleteOperationKey = Guid.NewGuid(); companyToDelete = null; deleteWithArchive = true;
            await ReadCompanyOperations(0);
            await ReadInstallationCompanies();
            host.Report($"Przyjęto zlecenie usunięcia firmy „{company.Name}”. Firma jest już niedostępna; usuwanie trwa w tle.");
        });
    }

    public Task CancelCompanyOperation()
    {
        if (!CanCancelCompanyOperation) return Task.CompletedTask;
        var row = selectedCompanyOperation!;
        return host.Run(async () =>
        {
            await api.CancelCompanyOperation(row.Value.Id, new(row.Value.RowVersion));
            await ReadCompanyOperations(companyOperationsOffset);
            await ReadInstallationCompanies();
            host.Report("Anulowano usuwanie. Firma jest ponownie dostępna.");
        });
    }

    // ADR-044 krok 3: odtwarzanie z kopii.
    private RestoreSourceRow[] restoreSources = [];
    private RestoreSourceRow? selectedRestoreSource;
    private bool restoreConfirmVisible;
    private Guid restoreOperationKey = Guid.NewGuid();

    public RestoreSourceRow[] RestoreSources => restoreSources;
    public bool HasRestoreSources => restoreSources.Length > 0;
    public RestoreSourceRow? SelectedRestoreSource
    {
        get => selectedRestoreSource;
        set { selectedRestoreSource = value; restoreConfirmVisible = false; restoreOperationKey = Guid.NewGuid(); host.ChangedAll(); }
    }
    public bool CanRequestRestore => isOpen() && isInstallationAdministrator() && !host.IsBusy() && selectedRestoreSource != null && !restoreConfirmVisible;
    public bool IsRestoreConfirmVisible => isOpen() && restoreConfirmVisible;
    public string RestoreConfirmText => selectedRestoreSource?.ConfirmText ?? "";

    private async Task ReadRestoreSources()
    {
        var selected = selectedRestoreSource?.Key;
        restoreSources = (await api.RestoreSources()).Select(x => new RestoreSourceRow(x)).ToArray();
        selectedRestoreSource = restoreSources.FirstOrDefault(x => x.Key == selected);
    }

    // Kopia wgrana do folderu przeniesionych kopii trafia na listę po odczycie przez usługę — bez ponownego otwierania ekranu.
    public Task RefreshRestoreSources() => host.Run(async () =>
    {
        await ReadRestoreSources();
        if (selectedRestoreSource == null) restoreConfirmVisible = false;
    });

    public void OpenImportFolder()
    {
        if (local == null) return;
        try { DeclarationsViewModel.Launch(local.ImportFolder()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { host.Report($"Nie udało się otworzyć folderu: {Path.Combine(local.Root, LocalBackups.ImportFolderName)}."); }
    }

    public void RequestRestore() { if (CanRequestRestore) { restoreConfirmVisible = true; host.ChangedAll(); } }
    public void CancelRestoreConfirmation() { restoreConfirmVisible = false; host.ChangedAll(); }

    public Task ConfirmRestore()
    {
        if (!restoreConfirmVisible || selectedRestoreSource == null || host.IsBusy()) return Task.CompletedTask;
        var source = selectedRestoreSource.Value;
        return host.Run(async () =>
        {
            await api.RestoreCompany(new(restoreOperationKey, source.Source, source.BackupId,
                source.Source == "Deleted" ? source.CompanyId : null, source.FileName, ConfirmReplace: source.CompanyExists));
            restoreConfirmVisible = false; restoreOperationKey = Guid.NewGuid(); selectedRestoreSource = null;
            await ReadCompanyOperations(0);
            await ReadRestoreSources();
            await ReadInstallationCompanies();
            host.Report($"Przyjęto zlecenie odtworzenia firmy „{source.CompanyName}”. Odtwarzanie trwa w tle.");
        });
    }

    // Polityka kopii instalacji (tylko administrator instalacji).
    private BackupPolicyResponse? backupPolicy;
    private bool policyUsersMayRequest;
    private string policyRetained = "";

    public bool HasBackupPolicy => backupPolicy != null;
    public bool PolicyUsersMayRequest { get => policyUsersMayRequest; set { policyUsersMayRequest = value; host.ChangedAll(); } }
    public string PolicyRetained { get => policyRetained; set { policyRetained = value; host.ChangedAll(); } }
    public bool CanSaveBackupPolicy => isOpen() && !host.IsBusy() && backupPolicy != null &&
        int.TryParse(policyRetained, out var retained) && retained is >= 1 and <= 365 &&
        (policyUsersMayRequest != backupPolicy.UsersMayRequestBackups || retained != backupPolicy.RetainedBackupsPerCompany);

    private async Task ReadBackupPolicy() => AcceptBackupPolicy(await api.BackupPolicy());

    private void AcceptBackupPolicy(BackupPolicyResponse value)
    {
        backupPolicy = value; policyUsersMayRequest = value.UsersMayRequestBackups; policyRetained = value.RetainedBackupsPerCompany.ToString();
    }

    public Task SaveBackupPolicy() => !CanSaveBackupPolicy ? Task.CompletedTask : host.Run(async () =>
    {
        if (backupPolicy == null) return;
        AcceptBackupPolicy(await api.SaveBackupPolicy(new(policyUsersMayRequest, int.Parse(policyRetained), backupPolicy.RowVersion)));
        host.Report("Zapisano ustawienia kopii zapasowych instalacji.");
    });

    // Wywołuje ChangedAll okna — ekran odświeża się razem z resztą okna, jak przed wydzieleniem.
    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

// Local — instalacja na jednym komputerze: bez odsyłania do serwera SQL i konfiguracji usługi (ADR-091 §10).
public sealed record CompanyOperationRow(CompanyOperationResponse Value, bool Local = false)
{
    public string Name => Value.Kind switch { "Backup" => "Kopia: ", "Delete" => "Usunięcie: ", "Restore" => "Odtworzenie: ", "FileStore" => "Baza plików: ", _ => "" } + Value.CompanyName;
    public bool CanRetry => Value.Status is "Failed" or "NeedsReconciliation";
    public bool CanCancel => Value.Kind == "Delete" && Value.Status is "Pending" or "Failed" or "NeedsReconciliation" && Value.Stage is not ("DatabaseDropped" or "Ready");
    public string Stage => Value.Stage switch
    {
        "Requested" => "Przyjęte",
        "DatabaseCreated" => "Baza utworzona",
        "SchemaApplied" => "Schemat bazy utworzony",
        "ProfileInitialized" => "Profil firmy zapisany",
        "BackupWritten" => "Kopia zapisana",
        "BackupVerified" => "Kopia zweryfikowana",
        "CompanyDeactivated" => "Firma zablokowana",
        "ArchiveWritten" => "Archiwum zapisane",
        "ArchiveVerified" => "Archiwum zweryfikowane",
        "DatabaseDropped" => "Baza usunięta",
        "DatabaseRestored" => "Kopia odtworzona do bazy roboczej",
        "RestoreVerified" => "Kopia sprawdzona",
        "SchemaUpgraded" => "Schemat zaktualizowany",
        "Switched" => "Baza przełączona",
        "Ready" => Value.Kind == "Backup" ? "Kopia gotowa" : "Firma gotowa",
        _ => Value.Stage
    };
    public string Status => Value.Status switch
    {
        "Pending" when Local => Value.Attempt > 0 ? "Oczekuje na ponowienie" : "Oczekuje na wykonanie",
        "Pending" => Value.Attempt > 0 ? "Oczekuje na ponowienie przez usługę" : "Oczekuje na usługę VATowiec Operations",
        "Running" => "W toku",
        "Failed" => "Błąd — wymaga ponowienia",
        "NeedsReconciliation" => "Wymaga sprawdzenia przez administratora",
        "Completed" => "Zakończone",
        "Cancelled" => "Anulowane",
        _ => Value.Status
    };
    public string Error => (Local ? LocalError : null) ?? ServerError;
    private const string AskFirst = "Zanim ponowisz, wybierz POMOC → Zgłoś błąd.";
    private string? LocalError => Value.LastErrorCode switch
    {
        "database_not_owned" => "Na tym komputerze jest już baza o tej nazwie, która nie należy do tej operacji. Program jej nie przejmie ani nie usunie.",
        "backup_root_missing" => "Program nie ma ustawionego folderu kopii. Uruchom go ponownie.",
        "backup_storage_failed" => "Nie udało się zapisać, odczytać lub usunąć pliku kopii. Sprawdź wolne miejsce na dysku.",
        "database_missing" => "Baza utworzona wcześniej przez tę operację zniknęła. " + AskFirst,
        "company_identity_mismatch" => "Baza zawiera dane innej firmy. " + AskFirst,
        "schema_history_unknown" => "Baza ma nieznaną historię zmian budowy. " + AskFirst,
        "previous_database_name_taken" => "Nazwa dla dotychczasowej bazy jest zajęta. " + AskFirst,
        "database_name_taken" => "Docelowa nazwa bazy jest zajęta. " + AskFirst,
        "working_database_not_owned" or "working_database_missing" or "restore_switch_incomplete" => "Stan baz odtworzenia nie zgadza się z planem. " + AskFirst,
        "archive_file_missing" => "Plik kopii archiwalnej zniknął. Usuwanie firmy wstrzymano. " + AskFirst,
        "archive_file_store_missing" => "W archiwum brakuje bazy plików jednego z lat (JPK, UPO i inne pliki firmy). Usuwanie wstrzymano, a bazy firmy zostały na tym komputerze. " + AskFirst,
        "server_profile_missing" or "server_profile_invalid" or "server_profile_mismatch" or "server_profile_policy" => "Program nie ma połączenia z bazą danych tej operacji. Uruchom go ponownie.",
        { } code when code.StartsWith("sql_", StringComparison.Ordinal) => $"Błąd bazy danych nr {code[4..]}. Uruchom ponownie program i spróbuj jeszcze raz.",
        _ => null
    };
    private string ServerError => Value.LastErrorCode switch
    {
        null => "",
        "database_not_owned" => "Na serwerze istnieje baza o tej nazwie, która nie należy do tej operacji. Program jej nie przejmie ani nie usunie.",
        "database_missing" => "Baza utworzona wcześniej przez tę operację zniknęła z serwera. Sprawdź serwer SQL przed ponowieniem.",
        "company_identity_mismatch" => "Baza zawiera profil innej firmy. Sprawdź serwer SQL przed ponowieniem.",
        "schema_history_unknown" => "Baza ma nieznaną historię migracji. Sprawdź serwer SQL przed ponowieniem.",
        "catalog_conflict" => "Katalog instalacji zawiera już tę firmę lub bazę. Sprawdź stan przed ponowieniem.",
        "backup_root_missing" => "Usługa VATowiec Operations nie ma skonfigurowanego katalogu kopii (Operations:BackupRoot).",
        "backup_storage_failed" => "Nie udało się zapisać, odczytać lub usunąć pliku kopii. Sprawdź uprawnienia katalogu kopii i wolne miejsce.",
        "backup_file_missing" => "Plik kopii zniknął przed zakończeniem operacji. Zleć nową kopię.",
        "company_database_changed" => "Baza firmy zmieniła się od zlecenia. Sprawdź stan przed ponowieniem.",
        "company_missing" => "Firma nie istnieje już w katalogu instalacji.",
        "backup_checksum_mismatch" => "Suma kontrolna pliku kopii nie zgadza się z manifestem lub rejestrem. Plik mógł zostać uszkodzony.",
        "restore_manifest_invalid" => "Brak lub nieprawidłowy manifest VATowca obok pliku kopii.",
        "restore_company_mismatch" => "Manifest wskazuje inną firmę niż zlecenie.",
        "restore_database_corrupt" => "Kontrola spójności (CHECKDB) odtworzonej bazy wykazała błędy. Firma nie została przełączona.",
        "restore_schema_unknown" => "Kopia pochodzi z nowszej wersji programu albo ma nieznaną historię schematu.",
        "previous_database_name_taken" => "Nazwa dla dotychczasowej bazy jest zajęta. Sprawdź serwer SQL przed ponowieniem.",
        "database_name_taken" => "Docelowa nazwa bazy jest zajęta. Sprawdź serwer SQL przed ponowieniem.",
        "working_database_not_owned" or "working_database_missing" or "restore_switch_incomplete" => "Stan baz odtworzenia nie zgadza się z planem. Sprawdź serwer SQL przed ponowieniem.",
        "archive_file_missing" => "Plik kopii archiwalnej zniknął. Usuwanie firmy wstrzymano; sprawdź katalog archiwum i to, czy baza firmy jest jeszcze na serwerze SQL.",
        "file_store_backup_missing" => "W kopii brakuje bazy plików jednego z lat (JPK, UPO i inne pliki firmy). Danych firmy nie zmieniono. Sprawdź katalog kopii albo odtwórz inną kopię.",
        "archive_file_store_missing" => "W archiwum brakuje bazy plików jednego z lat (JPK, UPO i inne pliki firmy). Usuwanie wstrzymano, a bazy firmy zostały na serwerze. Sprawdź katalog archiwum.",
        "file_store_damaged" => "Jeden z plików firmy (np. JPK albo UPO) jest uszkodzony w kopii, a program nie znalazł jego dobrej wersji. Danych firmy nie zmieniono. Odtwórz inną kopię.",
        "archive_manifest_changed" => "Opis archiwum (manifest) zmienił się po sprawdzeniu archiwum, więc nie wiadomo, czy archiwum jest kompletne. Usuwanie wstrzymano. Przywróć pierwotny plik opisu w katalogu archiwum i ponów operację.",
        "backup_manifest_missing" => "Obok pliku kopii brakuje jej opisu (manifestu), więc nie da się potwierdzić, że plik jest nienaruszony. Sprawdź katalog kopii.",
        "backup_manifest_invalid" => "Opis kopii (manifest) jest uszkodzony albo należy do innej operacji. Sprawdź katalog kopii.",
        "server_profile_missing" or "server_profile_invalid" or "server_profile_mismatch" or "server_profile_policy" =>
            "Usługa VATowiec Operations nie ma zgodnego profilu połączenia dla wybranego serwera. Popraw konfigurację usługi i ponów.",
        var code when code.StartsWith("sql_", StringComparison.Ordinal) => $"Błąd SQL Server nr {code[4..]}. Sprawdź uprawnienia usługi i dostępność serwera.",
        _ => "Operacja nie powiodła się. Usługa ponowi ją automatycznie albo wymaga ręcznego ponowienia."
    };
    public string Summary => $"{Name} — {Stage} · {Status}" + (Value.Attempt > 1 ? $" · próba {Value.Attempt}" : "");
    public string Details => $"Zlecił: {Value.RequestedByName} · {Value.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
        (Value.CompletedAtUtc is { } done ? $" · zakończono {done.ToLocalTime():yyyy-MM-dd HH:mm}" : "");
}

public sealed record RestoreSourceRow(RestoreSourceResponse Value)
{
    public string Key => $"{Value.Source}:{Value.BackupId}:{Value.CompanyId}:{Value.FileName}";
    public string Text => Value.Source switch
    {
        "Backup" => $"{Value.CompanyName} — kopia z {Value.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} ({Size})" +
            (Value.Kind == "PreRestore" ? " · stan sprzed odtworzenia" : ""),
        "Deleted" => $"{Value.CompanyName} — archiwum usuniętej firmy z {Value.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} ({Size})",
        _ => $"{Value.CompanyName} — plik {Value.FileName} z {Value.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} ({Size})" +
            (Value.CompanyExists ? " · zastąpi dane istniejącej firmy" : " · przywróci lub doda firmę")
    };
    public string ConfirmText => Value.CompanyExists
        ? $"Dane firmy „{Value.CompanyName}” zostaną zastąpione stanem z kopii z {Value.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}. " +
          "Na czas przełączenia firma będzie niedostępna. Dotychczasowa baza zostanie zachowana pod nazwą z dopiskiem „_przed_” " +
          "i dodatkowo powstanie kopia bezpieczeństwa. Czy na pewno odtworzyć?"
        : $"Firma „{Value.CompanyName}” zostanie przywrócona z kopii z {Value.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} " +
          "z tym samym identyfikatorem. Otrzymasz do niej pełne prawa; innym użytkownikom trzeba je nadać ponownie. Czy odtworzyć?";
    private string Size => $"{Math.Max(0.1, Value.SizeBytes / 1048576.0):0.0} MB";
}
