using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.Operations;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-044 krok 3 na lokalnym SQLEXPRESS: odtworzenie istniejącej, usuniętej i przeniesionej firmy.
// Zmiany w Vatowiec_System są wycofywane; bazy i pliki utworzone przez test są usuwane w finally.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class CompanyRestoreSqlTests
{
    private static string BackupBase => Environment.GetEnvironmentVariable("VATOWIEC_BACKUP_ROOT") ?? @"C:\ProgramData\Vatowiec\Backups";

    private sealed class Scenario : IAsyncDisposable
    {
        public required PreservedSystemTransaction Tx { get; init; }
        public required Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> App { get; init; }
        public required ApplicationUser Admin { get; init; }
        public required string Password { get; init; }
        public required string Root { get; init; }
        public MutableClock Clock { get; } = new(DateTimeOffset.UtcNow);
        public List<string> Prefixes { get; } = [];
        public OperationRequester Requester => new(Admin.Id, Admin.UserName!);
        public CompanyOperationExecutor Executor(SystemDbContext db, Func<string, Task>? afterCheckpoint = null) =>
            CompanyProvisioningSqlTests.Executor(db, Clock, "worker", afterCheckpoint, Root);

        public async ValueTask DisposeAsync()
        {
            // Wyłącznie bazy tego testu: nazwy z unikalnym sufiksem przebiegu.
            foreach (var prefix in Prefixes)
                foreach (var database in await Databases(prefix))
                    if (CompanyDatabaseNames.IsProjectDatabase(database)) await Drop(database);
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
            App.Dispose();
            await Tx.DisposeAsync();
        }
    }

    private static async Task<Scenario> Start()
    {
        var tx = await PreservedSystemTransaction.Open();
        var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var root = Path.Combine(BackupBase, "tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return new Scenario { Tx = tx, App = app, Admin = admin, Password = password, Root = root };
    }

    private static async Task<CompanyOperation> Provision(Scenario s, string name)
    {
        CompanyOperation operation;
        await using (var db = s.Tx.Context())
            (operation, _) = await new CompanyOperationRequests(db, s.Clock).RequestProvision(s.Requester, Guid.NewGuid(), name, "LocalWindows", Server, default);
        s.Prefixes.Add(operation.DatabaseName);
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        return operation;
    }

    private static CompanyDbContext Company(string database, Guid companyId) => new(
        new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + database).Options, new CompanyContext(companyId));

    private static async Task AddContractor(string database, Guid companyId, string code)
    {
        await using var company = Company(database, companyId);
        company.Contractors.Add(new Contractor(code, "Kontrahent fikcyjny " + code, "PL"));
        await company.SaveChangesAsync();
    }

    private static async Task<string[]> Codes(string database, Guid companyId)
    {
        await using var company = Company(database, companyId);
        return await company.Contractors.Where(x => x.Id != Contractor.OwnCompanyId).OrderBy(x => x.Code).Select(x => x.Code!).ToArrayAsync();
    }

    private static async Task<long> Backup(Scenario s, Guid companyId)
    {
        Guid operation;
        await using (var db = s.Tx.Context()) operation = (await new CompanyBackupService(db, s.Clock).Request(s.Requester, companyId, Guid.NewGuid(), default)).Operation.Id;
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        await using (var db = s.Tx.Context()) return (await db.CompanyBackups.SingleAsync(x => x.OperationId == operation)).Id;
    }

    private static async Task<CompanyOperation> Run(Scenario s, Guid operationId)
    {
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        await using (var db = s.Tx.Context()) return await db.CompanyOperations.AsNoTracking().SingleAsync(x => x.Id == operationId);
    }

    private static async Task<string[]> Databases(string prefix)
    {
        await using var connection = new SqlConnection(Local + ";Database=master");
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT name FROM sys.databases WHERE LEFT(name, LEN(@prefix)) = @prefix", connection);
        command.Parameters.AddWithValue("@prefix", prefix);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names.ToArray();
    }

    // Przegląd 2026-12-24, A7: nieudana kopia bezpieczeństwa (tu: zajęta nazwa katalogu) nie zostawia firmy wyłączonej; baza jest nietknięta,
    // a po usunięciu przyczyny ponowienie kończy odtwarzanie.
    [ProvisioningSqlFact]
    public async Task Existing_FailedSafetyCopyKeepsCompanyActive()
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Nieudana kopia " + Guid.NewGuid().ToString("N")[..8]);
        var company = provisioned.CompanyId;
        await AddContractor(provisioned.DatabaseName, company, "PRZED");
        var backup = await Backup(s, company);
        await AddContractor(provisioned.DatabaseName, company, "PO");
        var blocker = Path.Combine(s.Root, "_prerestore");
        await File.WriteAllTextAsync(blocker, "");
        Guid restore;
        await using (var db = s.Tx.Context())
            restore = (await new CompanyOperationRequests(db, s.Clock).RequestRestore(s.Requester,
                new RestoreCompanyRequest(Guid.NewGuid(), "Backup", backup, null, null, true), Server, "LocalWindows", default)).Operation.Id;
        var failed = await Run(s, restore);
        Assert.NotEqual(CompanyOperationStatuses.Completed, failed.Status);
        Assert.Equal(["PO", "PRZED"], await Codes(provisioned.DatabaseName, company));
        await using (var db = s.Tx.Context()) Assert.True((await db.Companies.AsNoTracking().SingleAsync(x => x.Id == company)).IsActive);

        File.Delete(blocker);
        s.Clock.Advance(TimeSpan.FromMinutes(20)); // usługa ponawia sama
        Assert.Equal(CompanyOperationStatuses.Completed, (await Run(s, restore)).Status);
        Assert.Equal(["PRZED"], await Codes(provisioned.DatabaseName, company));
        await using (var db = s.Tx.Context()) Assert.True((await db.Companies.AsNoTracking().SingleAsync(x => x.Id == company)).IsActive);
    }

    [ProvisioningSqlFact]
    public async Task Existing_RestoreKeepsPreviousDatabaseAndSafetyCopy_ThenDeletedCompanyComesBackFromArchive()
    {
        await using var s = await Start();
        var name = "Odtwarzana " + Guid.NewGuid().ToString("N")[..8];
        var provisioned = await Provision(s, name);
        var company = provisioned.CompanyId;
        await AddContractor(provisioned.DatabaseName, company, "PRZED");
        var backup = await Backup(s, company);
        await AddContractor(provisioned.DatabaseName, company, "PO");

        // API: tylko administrator instalacji; zastąpienie danych wymaga potwierdzenia.
        using var admin = Client(s.App);
        await GusConfigurationSqlTests.Login(admin, s.Admin.UserName!, s.Password);
        var sources = (await admin.GetFromJsonAsync<RestoreSourceResponse[]>("/api/v1/installation/restore-sources"))!;
        Assert.Contains(sources, x => x.Source == "Backup" && x.BackupId == backup && x.CompanyExists);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/installation/company-operations/restore",
            new RestoreCompanyRequest(Guid.NewGuid(), "Backup", backup, null, null, false))).StatusCode);
        using var accepted = await admin.PostAsJsonAsync("/api/v1/installation/company-operations/restore",
            new RestoreCompanyRequest(Guid.NewGuid(), "Backup", backup, null, null, true));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var requested = (await accepted.Content.ReadFromJsonAsync<CompanyOperationResponse>())!;

        var restore = await Run(s, requested.Id);
        Assert.Equal((CompanyOperationStatuses.Completed, RestoreModes.Existing, (string?)null), (restore.Status, restore.RestoreMode, restore.LastErrorCode));
        Assert.Equal(["PRZED"], await Codes(provisioned.DatabaseName, company)); // Stan z kopii pod właściwą nazwą.
        Assert.Equal(["PO", "PRZED"], await Codes(restore.PreviousDatabaseName!, company)); // Dotychczasowa baza zachowana obok.
        Assert.False((await Databases(restore.WorkingDatabaseName!)).Any());
        await using (var db = s.Tx.Context())
        {
            Assert.True((await db.Companies.AsNoTracking().SingleAsync(x => x.Id == company)).IsActive);
            Assert.Equal(provisioned.DatabaseName, (await db.CompanyDatabases.AsNoTracking().SingleAsync(x => x.CompanyId == company)).DatabaseName);
            var safety = await db.CompanyBackups.AsNoTracking().SingleAsync(x => x.OperationId == restore.Id);
            Assert.Equal(CompanyBackup.PreRestoreKind, safety.Kind);
            Assert.True(File.Exists(Path.Combine(s.Root, safety.FileName)));
            // Stabilizacja 2 (przegląd §5.1 A7): kopia sprzed odtworzenia nie jest „ostatnią udaną kopią” firmy.
            var regular = await db.CompanyBackups.AsNoTracking().SingleAsync(x => x.Id == backup);
            Assert.True(safety.CreatedAtUtc >= regular.CreatedAtUtc);
            Assert.Equal(regular.CreatedAtUtc, await new CompanyBackupService(db, TimeProvider.System).LastSuccess(company, default));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["CompanyConnections:LocalWindows"] = Local }).Build();
            await using var resolved = await new CompanyDatabaseResolver(db, configuration, NullLogger<CompanyDatabaseResolver>.Instance)
                .Resolve(s.Admin.Id, company, CompanyPermission.ViewProfile, isDevelopment: true);
            Assert.Equal(["PRZED"], await resolved.Context.Contractors.Where(x => x.Id != Contractor.OwnCompanyId).Select(x => x.Code!).ToArrayAsync());
        }

        // Usunięcie z archiwum usuwa też bazę …_przed_…; przywrócenie z archiwum pod tym samym CompanyId.
        Guid deletion;
        await using (var db = s.Tx.Context())
            deletion = (await new CompanyOperationRequests(db, s.Clock).RequestDelete(s.Requester, Guid.NewGuid(), company, true, false, default)).Operation.Id;
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        Assert.Empty(await Databases(provisioned.DatabaseName));
        await using (var db = s.Tx.Context()) Assert.True(await db.DeletedCompanies.AnyAsync(x => x.CompanyId == company));

        CompanyOperation back;
        await using (var db = s.Tx.Context())
            (back, _) = await new CompanyOperationRequests(db, s.Clock).RequestRestore(s.Requester,
                new RestoreCompanyRequest(Guid.NewGuid(), "Deleted", null, company, null, false), Server, "LocalWindows", default);
        Assert.Equal(RestoreModes.Deleted, back.RestoreMode);
        back = await Run(s, back.Id);
        Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (back.Status, back.LastErrorCode));
        Assert.Equal(["PRZED"], await Codes(provisioned.DatabaseName, company));
        await using (var db = s.Tx.Context())
        {
            Assert.Equal(name, (await db.Companies.AsNoTracking().SingleAsync(x => x.Id == company && x.IsActive)).Name);
            Assert.Equal(provisioned.DatabaseName, (await db.CompanyDatabases.AsNoTracking().SingleAsync(x => x.CompanyId == company)).DatabaseName);
            Assert.Equal(CompanyPermissionCatalog.All, (await db.CompanyAccesses.AsNoTracking().SingleAsync(x => x.CompanyId == company && x.UserId == s.Admin.Id)).Permissions);
            Assert.Contains(await db.UserAdministrationChanges.AsNoTracking().Where(x => x.CompanyId == company).Select(x => x.Operation).ToArrayAsync(), x => x == "CompanyRestorerAccessGranted");
            Assert.False(await db.DeletedCompanies.AnyAsync(x => x.CompanyId == company));
        }
    }

    // ADR-073 §5: roczna baza plików jedzie w komplecie kopii — usunięcie firmy usuwa ją razem z kopią, odtworzenie
    // z archiwum zakłada ją z powrotem i plik daje się odczytać.
    [ProvisioningSqlFact]
    public async Task FileStore_IsPartOfTheBackupSet_DroppedWithTheCompany_AndRestoredFromArchive()
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Pliki " + Guid.NewGuid().ToString("N")[..8]);
        var company = provisioned.CompanyId;
        var store = CompanyDatabaseNames.FileStore(provisioned.DatabaseName, 2026);
        var content = System.Text.Encoding.UTF8.GetBytes("<fikcyjny-plik/>");
        var actor = new Vatowiec.Core.Infrastructure.Persistence.Files.FileActor(s.Admin.Id, Guid.NewGuid(), s.Admin.UserName!);
        await using (var db = s.Tx.Context())
        await using (var data = Company(provisioned.DatabaseName, company))
            await Assert.ThrowsAsync<Vatowiec.Core.Infrastructure.Persistence.Files.FileStorePendingException>(() =>
                new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFileStorage(data, db, company, s.Clock).Put(2026, content, "a.xml", "application/xml", actor, default));
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        byte[] sha;
        await using (var db = s.Tx.Context())
        await using (var data = Company(provisioned.DatabaseName, company))
            sha = await new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFileStorage(data, db, company, s.Clock).Put(2026, content, "a.xml", "application/xml", actor, default);

        var backup = await Backup(s, company);
        string backupFile;
        await using (var db = s.Tx.Context()) backupFile = Path.Combine(s.Root, (await db.CompanyBackups.SingleAsync(x => x.Id == backup)).FileName);
        var stores = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(BackupStorage.ManifestPath(backupFile))).RootElement.GetProperty("fileStores");
        var entry = Assert.Single(stores.EnumerateArray());
        Assert.Equal((2026, store), (entry.GetProperty("year").GetInt16(), entry.GetProperty("databaseName").GetString()));
        var storeBackup = Path.Combine(Path.GetDirectoryName(backupFile)!, entry.GetProperty("fileName").GetString()!);
        Assert.True(File.Exists(storeBackup));

        Guid deletion;
        await using (var db = s.Tx.Context())
            deletion = (await new CompanyOperationRequests(db, s.Clock).RequestDelete(s.Requester, Guid.NewGuid(), company, true, false, default)).Operation.Id;
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        Assert.False(await DatabaseExists(store)); // Baza plików usunięta razem z firmą.
        Assert.False(File.Exists(storeBackup)); // Zwykła kopia usunięta w całości, z kopią bazy plików.

        CompanyOperation back;
        await using (var db = s.Tx.Context())
            (back, _) = await new CompanyOperationRequests(db, s.Clock).RequestRestore(s.Requester,
                new RestoreCompanyRequest(Guid.NewGuid(), "Deleted", null, company, null, false), Server, "LocalWindows", default);
        back = await Run(s, back.Id);
        Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (back.Status, back.LastErrorCode));
        Assert.True(await DatabaseExists(store));
        Assert.False((await Databases(CompanyDatabaseNames.Working(store, back.Id))).Any());
        await using (var db = s.Tx.Context())
        await using (var data = Company(provisioned.DatabaseName, company))
        {
            var file = await new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFileStorage(data, db, company, s.Clock).Get(2026, sha, default);
            Assert.Equal(content, file!.Content);
        }
    }

    [ProvisioningSqlFact]
    public async Task Import_FromAnotherInstallationWithOlderSchema_IsMigratedAndRegisteredWithTheSameCompanyId()
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Przenoszona " + Guid.NewGuid().ToString("N")[..8]);
        var company = provisioned.CompanyId;
        await AddContractor(provisioned.DatabaseName, company, "IMPORT");
        // Starsza wersja programu: baza bez ostatniej migracji.
        await using (var older = Company(provisioned.DatabaseName, company))
        {
            var migrations = older.Database.GetMigrations().ToArray();
            await older.GetService<IMigrator>().MigrateAsync(migrations[^2]);
        }
        var backupId = await Backup(s, company);
        string backupFile;
        await using (var db = s.Tx.Context()) backupFile = Path.Combine(s.Root, (await db.CompanyBackups.SingleAsync(x => x.Id == backupId)).FileName);
        var import = Path.Combine(s.Root, BackupImportScanner.ImportFolder);
        Directory.CreateDirectory(import);
        File.Copy(backupFile, Path.Combine(import, "obca_kopia.bak"));
        File.Copy(BackupStorage.ManifestPath(backupFile), Path.Combine(import, "obca_kopia.manifest.json"));

        // „Inna instalacja”: firmy tu nie ma i nie ma jej w rejestrze usuniętych.
        Guid deletion;
        await using (var db = s.Tx.Context())
            deletion = (await new CompanyOperationRequests(db, s.Clock).RequestDelete(s.Requester, Guid.NewGuid(), company, false, true, default)).Operation.Id;
        s.Clock.Advance(CompanyOperationRequests.DeleteWithoutArchiveGrace + TimeSpan.FromSeconds(1));
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        await using (var db = s.Tx.Context()) await db.DeletedCompanies.Where(x => x.CompanyId == company).ExecuteDeleteAsync();
        Assert.Empty(await Databases(provisioned.DatabaseName));

        await using (var db = s.Tx.Context())
        {
            var storage = new BackupStorage(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Operations:BackupRoot"] = s.Root }).Build());
            Assert.Equal(1, await new BackupImportScanner(db, storage, s.Clock, NullLogger<BackupImportScanner>.Instance).Scan(default));
        }
        RestoreSourceResponse source;
        await using (var db = s.Tx.Context())
            source = Assert.Single(await new CompanyOperationRequests(db, s.Clock).RestoreSources(default), x => x.Source == "Import");
        Assert.Equal(("_import/obca_kopia.bak", company, false), (source.FileName, source.CompanyId, source.CompanyExists));

        CompanyOperation restore;
        await using (var db = s.Tx.Context())
            (restore, _) = await new CompanyOperationRequests(db, s.Clock).RequestRestore(s.Requester,
                new RestoreCompanyRequest(Guid.NewGuid(), "Import", null, null, source.FileName, false), Server, "LocalWindows", default);
        Assert.Equal(RestoreModes.Import, restore.RestoreMode);
        restore = await Run(s, restore.Id);
        Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (restore.Status, restore.LastErrorCode));
        Assert.Equal(["IMPORT"], await Codes(provisioned.DatabaseName, company));
        await using (var restored = Company(provisioned.DatabaseName, company))
            Assert.Equal(restored.Database.GetMigrations(), await restored.Database.GetAppliedMigrationsAsync()); // Schemat zaktualizowany.
        await using (var db = s.Tx.Context())
            Assert.True(await db.CompanyAccesses.AnyAsync(x => x.CompanyId == company && x.UserId == s.Admin.Id));
    }

    [ProvisioningSqlFact]
    public async Task DamagedBackupFile_IsRejectedBeforeTouchingTheCompany()
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Uszkodzona " + Guid.NewGuid().ToString("N")[..8]);
        await AddContractor(provisioned.DatabaseName, provisioned.CompanyId, "ZOSTAJE");
        var backupId = await Backup(s, provisioned.CompanyId);
        await using (var db = s.Tx.Context())
        {
            // SQL Server zakłada na plikach kopii własne uprawnienia; podmiana pliku zamiast dopisywania.
            var path = Path.Combine(s.Root, (await db.CompanyBackups.SingleAsync(x => x.Id == backupId)).FileName);
            var bytes = await File.ReadAllBytesAsync(path);
            File.Delete(path);
            bytes[^1] ^= 0xFF;
            await File.WriteAllBytesAsync(path, bytes);
        }
        CompanyOperation restore;
        await using (var db = s.Tx.Context())
            (restore, _) = await new CompanyOperationRequests(db, s.Clock).RequestRestore(s.Requester,
                new RestoreCompanyRequest(Guid.NewGuid(), "Backup", backupId, null, null, true), Server, "LocalWindows", default);
        restore = await Run(s, restore.Id);
        Assert.Equal((CompanyOperationStatuses.NeedsReconciliation, "backup_checksum_mismatch"), (restore.Status, restore.LastErrorCode));
        Assert.Equal(["ZOSTAJE"], await Codes(provisioned.DatabaseName, provisioned.CompanyId));
        Assert.Empty(await Databases(restore.WorkingDatabaseName!));
        await using (var db = s.Tx.Context()) Assert.True((await db.Companies.AsNoTracking().SingleAsync(x => x.Id == provisioned.CompanyId)).IsActive);
    }

    // Pliki firmy w bazie plików 2026 r. — zapis i odczyt tak jak robi to API.
    private sealed class FileScenario(Scenario s, CompanyOperation provisioned)
    {
        public string Store { get; } = CompanyDatabaseNames.FileStore(provisioned.DatabaseName, 2026);

        private async Task<T> Files<T>(Func<CompanyFileStorage, Task<T>> action)
        {
            await using var db = s.Tx.Context();
            await using var data = Company(provisioned.DatabaseName, provisioned.CompanyId);
            return await action(new(data, db, provisioned.CompanyId, s.Clock));
        }

        // Pierwszy plik roku zleca założenie bazy plików.
        public async Task Open()
        {
            await Assert.ThrowsAsync<FileStorePendingException>(() => Put("<pierwszy/>"));
            await using var db = s.Tx.Context();
            Assert.True(await s.Executor(db).RunNext(default));
        }

        public Task<byte[]> Put(string text, string actor = "tester") => Files(x => x.Put(2026, System.Text.Encoding.UTF8.GetBytes(text), "a.xml", "application/xml", new(s.Admin.Id, Guid.NewGuid(), actor), default));
        public Task<StoredFile?> Read(byte[] sha) => Files(x => x.Get(2026, sha, default));
        public async Task<string?> Get(byte[] sha) => await Read(sha) is { } file ? System.Text.Encoding.UTF8.GetString(file.Content) : null;

        public async Task Change(string sql, byte[] sha)
        {
            await using var connection = new SqlConnection(Local + ";Database=" + Store);
            await connection.OpenAsync();
            await using var command = new SqlCommand($"DISABLE TRIGGER files.TR_Files_Immutable ON files.Files; {sql} WHERE Sha256 = @sha; ENABLE TRIGGER files.TR_Files_Immutable ON files.Files;", connection);
            command.Parameters.AddWithValue("@sha", sha);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        public Task Damage(byte[] sha) => Change("UPDATE files.Files SET Content = CONVERT(varbinary(max), 'x' + SUBSTRING(CONVERT(varchar(max), Content), 2, 8000))", sha);

        // Wstrzymane odtworzenie blokuje następne zlecenie tej firmy, a programem nie da się go zakończyć — test robi to wprost w bazie.
        public async Task Finish(Guid operation)
        {
            await using var db = s.Tx.Context();
            Assert.Equal(1, await db.CompanyOperations.Where(x => x.Id == operation).ExecuteUpdateAsync(x => x.SetProperty(o => o.Status, CompanyOperationStatuses.Cancelled)));
        }

        public async Task<CompanyOperation> Restore(long backup)
        {
            Guid id;
            await using (var db = s.Tx.Context())
                id = (await new CompanyOperationRequests(db, s.Clock).RequestRestore(s.Requester, new RestoreCompanyRequest(Guid.NewGuid(), "Backup", backup, null, null, true), Server, "LocalWindows", default)).Operation.Id;
            return await Run(s, id);
        }
    }

    // Weryfikacja przeglądu 98c977d, R16: plik o uszkodzonej treści jest zastępowany sprawdzonym z kopii (i przy ponownym dodaniu tego
    // samego pliku), a uszkodzony w obu miejscach wstrzymuje odtworzenie, zanim zmieni się baza firmy.
    [ProvisioningSqlFact]
    public async Task Existing_RestoreRepairsDamagedFiles_AndStopsWhenBackupIsDamagedToo()
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Uszkodzone pliki " + Guid.NewGuid().ToString("N")[..8]);
        var files = new FileScenario(s, provisioned);
        await files.Open();
        var (first, second) = (await files.Put("<jeden/>", "autor"), await files.Put("<drugi/>"));
        var backup = await Backup(s, provisioned.CompanyId);
        var newer = await files.Put("<nowszy/>", "autor");
        await files.Damage(first); await files.Damage(newer);
        await Assert.ThrowsAsync<StoredFileCorruptException>(() => files.Get(first));

        var restored = await files.Restore(backup);
        Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (restored.Status, restored.LastErrorCode));
        Assert.Equal(("<jeden/>", "<drugi/>"), (await files.Get(first), await files.Get(second)));
        await Assert.ThrowsAsync<StoredFileCorruptException>(() => files.Get(newer)); // Kopia go nie ma.

        // Ponowne dodanie tego samego pliku naprawia treść, a autor pierwszego zapisu zostaje.
        Assert.Equal(newer, await files.Put("<nowszy/>", "ktoś inny"));
        var repaired = (await files.Read(newer))!;
        Assert.Equal(("<nowszy/>", "autor"), (System.Text.Encoding.UTF8.GetString(repaired.Content), repaired.ActorName));

        await files.Damage(second);
        var damaged = await Backup(s, provisioned.CompanyId);
        await AddContractor(provisioned.DatabaseName, provisioned.CompanyId, "PO");
        var refused = await files.Restore(damaged);
        Assert.Equal((CompanyOperationStatuses.NeedsReconciliation, "file_store_damaged"), (refused.Status, refused.LastErrorCode));
        Assert.Equal(["PO"], await Codes(provisioned.DatabaseName, provisioned.CompanyId));
        Assert.Equal(("<jeden/>", "<nowszy/>"), (await files.Get(first), await files.Get(newer)));

        // Domknięcie przeglądu 98c977d: bez bazy plików firmy uszkodzony plik jest tylko w kopii — też wstrzymuje odtworzenie.
        await Drop(files.Store);
        await files.Finish(refused.Id);
        refused = await files.Restore(damaged);
        Assert.Equal((CompanyOperationStatuses.NeedsReconciliation, "file_store_damaged"), (refused.Status, refused.LastErrorCode));
        Assert.Equal(["PO"], await Codes(provisioned.DatabaseName, provisioned.CompanyId));
        Assert.False(await DatabaseExists(files.Store));
        await files.Finish(refused.Id);
        s.Clock.Advance(TimeSpan.FromMinutes(2)); // Nazwa poprzedniej bazy ma czas z dokładnością do minuty.
        restored = await files.Restore(backup);
        Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (restored.Status, restored.LastErrorCode));
        Assert.Equal(("<jeden/>", "<drugi/>"), (await files.Get(first), await files.Get(second)));
    }

    // Weryfikacja przeglądu 98c977d, R15: wznowione usuwanie nie usuwa baz, gdy w manifeście archiwum brakuje roku plików firmy.
    [ProvisioningSqlFact]
    public Task Delete_ResumedWithManifestMissingFileYear_StopsBeforeDrop() => DeleteWithChangedManifest(CompanyOperationStages.ArchiveVerified, "archive_file_store_missing");

    // Domknięcie przeglądu 98c977d, R15: po usunięciu bazy firmy lat plików nie ma z czym porównać — zmianę manifestu pokazuje jego skrót.
    [ProvisioningSqlFact]
    public Task Delete_ResumedAfterDropWithChangedManifest_KeepsFileStoreAndCatalog() => DeleteWithChangedManifest(CompanyOperationStages.DatabaseDropped, "archive_manifest_changed");

    private static async Task DeleteWithChangedManifest(string interrupted, string expected)
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Niepelne archiwum " + Guid.NewGuid().ToString("N")[..8]);
        var files = new FileScenario(s, provisioned);
        await files.Open();
        var sha = await files.Put("<plik/>");
        Guid id; string manifest;
        await using (var db = s.Tx.Context())
            id = (await new CompanyOperationRequests(db, s.Clock).RequestDelete(s.Requester, Guid.NewGuid(), provisioned.CompanyId, true, false, default)).Operation.Id;
        await using (var db = s.Tx.Context())
            Assert.True(await s.Executor(db, stage => stage == interrupted ? throw new InvalidOperationException("injected") : Task.CompletedTask).RunNext(default));
        await using (var db = s.Tx.Context())
        {
            var state = await db.CompanyOperations.AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.Equal(interrupted, state.Stage);
            manifest = BackupStorage.ManifestPath(Path.Combine(s.Root, state.BackupFileName!));
            s.Clock.Advance(state.NextAttemptAtUtc!.Value - s.Clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        }
        var original = await File.ReadAllBytesAsync(manifest);
        var incomplete = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
        Assert.Single(incomplete["fileStores"]!.AsArray());
        incomplete["fileStores"] = new System.Text.Json.Nodes.JsonArray();
        await File.WriteAllTextAsync(manifest, incomplete.ToJsonString());

        var stopped = await Run(s, id);
        Assert.Equal((CompanyOperationStatuses.NeedsReconciliation, expected), (stopped.Status, stopped.LastErrorCode));
        Assert.True(await DatabaseExists(files.Store));
        if (interrupted == CompanyOperationStages.ArchiveVerified) Assert.Equal("<plik/>", await files.Get(sha));
        await using (var db = s.Tx.Context())
        {
            Assert.True(await db.Companies.AnyAsync(x => x.Id == provisioned.CompanyId));
            Assert.False(await db.DeletedCompanies.AnyAsync(x => x.CompanyId == provisioned.CompanyId));
            // Po przywróceniu pierwotnego manifestu ponowienie kończy usuwanie.
            await File.WriteAllBytesAsync(manifest, original);
            var operation = await db.CompanyOperations.SingleAsync(x => x.Id == id);
            operation.Retry(s.Clock.GetUtcNow());
            await db.SaveChangesAsync();
        }
        await using (var db = s.Tx.Context()) Assert.True(await s.Executor(db).RunNext(default));
        await using (var db = s.Tx.Context()) Assert.True(await db.DeletedCompanies.AnyAsync(x => x.CompanyId == provisioned.CompanyId));
        Assert.False(await DatabaseExists(files.Store));
    }

    // Przegląd 98c977d, R16: starsza baza plików tej samej firmy dostaje brakujące pliki z kopii i zachowuje swoje nowsze, a komplet bez
    // bazy plików aktywnego roku wstrzymuje odtworzenie, zanim zmieni się cokolwiek w bazie firmy.
    [ProvisioningSqlFact]
    public async Task Existing_RestoreAddsFilesMissingInOlderFileStore_AndRejectsIncompleteSet()
    {
        await using var s = await Start();
        var provisioned = await Provision(s, "Starsze pliki " + Guid.NewGuid().ToString("N")[..8]);
        var company = provisioned.CompanyId;
        var files = new FileScenario(s, provisioned);
        await files.Open();
        var (old, missing) = (await files.Put("<stary/>"), await files.Put("<brakujacy/>"));
        var backup = await Backup(s, company);
        var newer = await files.Put("<nowszy/>");
        // Baza plików sprzed zapisu drugiego pliku (np. odtworzona osobno przez administratora SQL).
        await files.Change("DELETE files.Files", missing);
        Assert.Null(await files.Get(missing));

        var restored = await files.Restore(backup);
        Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (restored.Status, restored.LastErrorCode));
        Assert.Equal(("<stary/>", "<brakujacy/>", "<nowszy/>"), (await files.Get(old), await files.Get(missing), await files.Get(newer)));
        Assert.Empty(await Databases(CompanyDatabaseNames.Working(files.Store, restored.Id)));

        string manifest;
        await using (var db = s.Tx.Context()) manifest = BackupStorage.ManifestPath(Path.Combine(s.Root, (await db.CompanyBackups.SingleAsync(x => x.Id == backup)).FileName));
        var incomplete = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
        incomplete["fileStores"] = new System.Text.Json.Nodes.JsonArray();
        await File.WriteAllTextAsync(manifest, incomplete.ToJsonString());
        await AddContractor(provisioned.DatabaseName, company, "PO");
        var refused = await files.Restore(backup);
        Assert.Equal((CompanyOperationStatuses.NeedsReconciliation, "file_store_backup_missing"), (refused.Status, refused.LastErrorCode));
        Assert.Equal(["PO"], await Codes(provisioned.DatabaseName, company));
        Assert.Equal("<nowszy/>", await files.Get(newer));
    }
}
