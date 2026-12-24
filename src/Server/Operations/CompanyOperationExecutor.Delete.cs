using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.SharedContracts;

namespace Vatowiec.Operations;

// ADR-045: Requested → CompanyDeactivated → ArchiveWritten → ArchiveVerified → DatabaseDropped → usunięcie danych z System.
// Baza jest usuwana dopiero po zweryfikowanej kopii archiwalnej (o ile zlecona) i tylko gdy jej profil potwierdza firmę.
// Na końcu jedna transakcja System czyści katalog, prawa, kopie, harmonogram, historię operacji i audyt firmy,
// zostawiając wyłącznie wpis w ops.DeletedCompanies. Wyjątek od niezmienności historii otwiera SESSION_CONTEXT
// ustawiony wyłącznie na czas tej transakcji (triggery dopuszczają DELETE tylko wierszy tej firmy).
public sealed partial class CompanyOperationExecutor
{
    internal const string PurgeContextKey = "Vatowiec.PurgeCompanyId";

    private async Task ExecuteDelete(CompanyOperation operation, CancellationToken ct)
    {
        var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == operation.CompanyId, ct);
        if (registration is null || !string.Equals(registration.DatabaseName, operation.DatabaseName, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(registration.ServerName, operation.ServerName, StringComparison.OrdinalIgnoreCase))
            throw new OperationFailure("company_database_changed", reconcile: true);

        if (!HasReached(operation, CompanyOperationStages.CompanyDeactivated))
            (await system.Companies.SingleOrDefaultAsync(x => x.Id == operation.CompanyId, ct)
                ?? throw new OperationFailure("company_missing", reconcile: true)).Deactivate();
        await Checkpoint(operation, CompanyOperationStages.CompanyDeactivated, ct);

        var databaseExists = await DatabaseExists(operation, ct);
        string[] migrations = [];
        if (databaseExists)
        {
            await using var company = CompanyContext(operation);
            var profile = await company.CompanyProfiles.IgnoreQueryFilters().AsNoTracking().Select(x => new { x.CompanyId, x.Nip, x.Regon }).SingleOrDefaultAsync(ct);
            if (profile is null || profile.CompanyId != operation.CompanyId) throw new OperationFailure("company_identity_mismatch", reconcile: true);
            operation.RememberCompany(profile.Nip, profile.Regon); // Zapisuje je Renew przed usunięciem bazy.
            migrations = (await company.Database.GetAppliedMigrationsAsync(ct)).ToArray();
        }
        else if (!HasReached(operation, CompanyOperationStages.ArchiveVerified))
            throw new OperationFailure("database_missing", reconcile: true); // Bez bazy nie da się wykonać archiwum.

        string? archivePath = null;
        long? archiveSize = null; string? archiveSha = null;
        if (operation.CreateArchive == true)
        {
            archivePath = storage.FullPath(operation.BackupFileName ?? throw new OperationFailure("backup_path_invalid", reconcile: true));
            if (HasReached(operation, CompanyOperationStages.ArchiveVerified) && !File.Exists(archivePath))
                throw new OperationFailure("archive_file_missing", reconcile: true);
            await Renew(operation, LongLease, ct);
            // Także po usunięciu bazy: archiwum jest wtedy jedyną kopią danych firmy, więc sprawdzamy je z jego manifestem.
            (archiveSize, archiveSha, _) = await WriteVerifiedBackup(operation, archivePath, CompanyOperationStages.ArchiveWritten,
                CompanyOperationStages.ArchiveVerified, "Archive", migrations, ct);
            if (databaseExists) await EnsureFileStoresArchived(operation, archivePath, ct);
            await EnsureArchiveManifest(operation, archivePath, ct);
        }
        else
        {
            await Checkpoint(operation, CompanyOperationStages.ArchiveWritten, ct);
            await Checkpoint(operation, CompanyOperationStages.ArchiveVerified, ct);
        }

        if (databaseExists)
        {
            if (!CompanyDatabaseNames.IsSafeIdentifier(operation.DatabaseName)) throw new OperationFailure("database_name_invalid", reconcile: true);
            await Renew(operation, Lease, ct);
            SqlConnection.ClearAllPools();
            await using var master = new SqlConnection(connections.Master(operation));
            await master.OpenAsync(ct);
            await using var drop = new SqlCommand(
                $"ALTER DATABASE [{operation.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{operation.DatabaseName}];", master)
            { CommandTimeout = 300 };
            await drop.ExecuteNonQueryAsync(ct);
            logger.LogInformation("Company operation {OperationId} dropped the company database", operation.Id);
        }
        await Checkpoint(operation, CompanyOperationStages.DatabaseDropped, ct);
        await DropPreviousDatabases(operation, ct);
        await DropFileStores(operation, ct); // ADR-073

        // Zwykłe kopie firmy są danymi klienta: usuwamy pliki potwierdzone manifestem. Archiwum zostaje.
        foreach (var backup in await system.CompanyBackups.AsNoTracking().Where(x => x.CompanyId == operation.CompanyId && x.RemovedAtUtc == null).ToArrayAsync(ct))
            if (await DeleteOwnedBackupFiles(backup, operation.ActorIssuerId, ct) == BackupFiles.NotOwned)
                logger.LogWarning("Company operation {OperationId}: backup {BackupId} file kept (not confirmed)", operation.Id, backup.Id);

        await Renew(operation, Lease, ct); // Potwierdza dzierżawę tuż przed czyszczeniem.
        await Purge(operation, archivePath, archiveSize, archiveSha, ct);
    }

    // Manifest wymienia bazy plików, które archiwum zawiera. Po usunięciu bazy firmy nie ma już z czym go porównać, więc przy każdym
    // wznowieniu ma być tym samym plikiem, który zapisano po sprawdzeniu archiwum. Zlecenie sprzed tej zasady nie ma skrótu.
    private static async Task EnsureArchiveManifest(CompanyOperation operation, string archivePath, CancellationToken ct)
    {
        if (operation.ArchiveManifestSha256 is { } expected && (await Hash(BackupStorage.ManifestPath(archivePath), ct)).Sha != expected)
            throw new OperationFailure("archive_manifest_changed", reconcile: true);
    }

    // Bazy pozostawione przez odtworzenie (…_przed_…, niedokończone …_odtwarzanie_…) są danymi tej samej firmy.
    // Usuwane wyłącznie, gdy ich profil potwierdza CompanyId usuwanej firmy.
    private async Task DropPreviousDatabases(CompanyOperation operation, CancellationToken ct)
    {
        var prefix = operation.DatabaseName[..Math.Min(operation.DatabaseName.Length, 90)];
        var candidates = new List<string>();
        await using (var master = new SqlConnection(connections.Master(operation)))
        {
            await master.OpenAsync(ct);
            await using var list = new SqlCommand("""
                SELECT name FROM sys.databases
                WHERE LEFT(name, LEN(@prefix)) = @prefix AND (name LIKE N'%[_]przed[_]%' OR name LIKE N'%[_]odtwarzanie[_]%')
                """, master);
            list.Parameters.AddWithValue("@prefix", prefix);
            await using var reader = await list.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) candidates.Add(reader.GetString(0));
        }
        foreach (var database in candidates.Where(CompanyDatabaseNames.IsProjectDatabase))
        {
            // Baza bez profilu firmy (np. robocza baza plików z odtwarzania, ADR-073) — nie jest bazą firmy; pomijamy.
            try
            {
                await using var company = CompanyContextFor(operation, database);
                var profile = await company.CompanyProfiles.IgnoreQueryFilters().AsNoTracking().Select(x => new { x.CompanyId }).SingleOrDefaultAsync(ct);
                if (profile?.CompanyId != operation.CompanyId) continue;
            }
            catch (SqlException) { continue; }
            SqlConnection.ClearAllPools();
            await using var master = new SqlConnection(connections.Master(operation));
            await master.OpenAsync(ct);
            await using var drop = new SqlCommand($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];", master)
            { CommandTimeout = 300 };
            await drop.ExecuteNonQueryAsync(ct);
            logger.LogInformation("Company operation {OperationId} dropped a previous database of the company", operation.Id);
        }
    }

    public const string HistoryFormat = "vatowiec-company-history-v1";
    public static string HistoryPath(string archivePath) => Path.ChangeExtension(archivePath, ".history.json");

    // ADR-045: archiwum usuwanej historii z bazy System (historia z bazy firmy jest w samej kopii .bak).
    private async Task ArchiveHistory(CompanyOperation operation, string archivePath, CancellationToken ct)
    {
        var id = operation.CompanyId;
        var operations = await system.CompanyOperations.AsNoTracking().Where(x => x.CompanyId == id).OrderBy(x => x.CreatedAtUtc).ToArrayAsync(ct);
        var operationIds = operations.Select(x => x.Id).ToArray();
        var history = new
        {
            Format = HistoryFormat,
            InstallationId = operation.ActorIssuerId,
            CompanyId = id,
            operation.CompanyName,
            operation.DatabaseName,
            DeletionOperationId = operation.Id,
            ExportedAtUtc = clock.GetUtcNow(),
            Operations = operations.Select(x => new
            {
                x.Id,
                x.Kind,
                x.Stage,
                x.Status,
                x.Attempt,
                x.LastErrorCode,
                x.RequestedById,
                x.RequestedByName,
                x.DatabaseName,
                x.BackupFileName,
                x.CreatedAtUtc,
                x.UpdatedAtUtc,
                x.CompletedAtUtc
            }),
            OperationEvents = await system.CompanyOperationEvents.AsNoTracking().Where(x => operationIds.Contains(x.OperationId))
                .OrderBy(x => x.Id).ToArrayAsync(ct),
            UserAdministrationChanges = await system.UserAdministrationChanges.AsNoTracking().Where(x => x.CompanyId == id)
                .OrderBy(x => x.Id).ToArrayAsync(ct),
            CompanyAccess = await system.CompanyAccesses.AsNoTracking().Where(x => x.CompanyId == id)
                .Select(x => new { x.UserId, x.Permissions, x.CreatedAtUtc, x.UpdatedAtUtc }).ToArrayAsync(ct),
            Backups = await system.CompanyBackups.AsNoTracking().Where(x => x.CompanyId == id).OrderBy(x => x.Id).ToArrayAsync(ct),
            BackupSchedule = await system.CompanyBackupSchedules.AsNoTracking().Where(x => x.CompanyId == id)
                .Select(x => new { x.Frequency, x.Mode, x.PreferredHour, x.UpdatedAtUtc }).SingleOrDefaultAsync(ct),
            BackupSettingChanges = await system.BackupSettingChanges.AsNoTracking().Where(x => x.CompanyId == id)
                .OrderBy(x => x.Id).ToArrayAsync(ct)
        };
        Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
        await File.WriteAllTextAsync(HistoryPath(archivePath), System.Text.Json.JsonSerializer.Serialize(history, ManifestJson), ct);
    }

    private async Task<bool> DatabaseExists(CompanyOperation operation, CancellationToken ct)
    {
        await using var master = new SqlConnection(connections.Master(operation));
        await master.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name = @name", master);
        command.Parameters.AddWithValue("@name", operation.DatabaseName);
        return (int)(await command.ExecuteScalarAsync(ct))! > 0;
    }

    private async Task Purge(CompanyOperation operation, string? archivePath, long? archiveSize, string? archiveSha, CancellationToken ct)
    {
        var id = operation.CompanyId;
        await using var transaction = await system.Database.BeginTransactionAsync(ct);
        await UserAdministrationService.Lock(system, ct);
        await system.Database.ExecuteSqlInterpolatedAsync($"EXEC sys.sp_set_session_context @key = {PurgeContextKey}, @value = {id};", ct);
        try
        {
            // Przy usuwaniu z archiwum: usuwana historia z System trafia obok kopii bazy (stan z tej samej transakcji).
            if (archivePath is not null) await ArchiveHistory(operation, archivePath, ct);
            await system.BackupReminderSnoozes.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.CompanyBackupSchedules.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.BackupSettingChanges.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.UserAdministrationChanges.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.CompanyAccesses.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.CompanyBackups.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            var operations = system.CompanyOperations.Where(x => x.CompanyId == id).Select(x => x.Id);
            await system.CompanyOperationEvents.Where(x => operations.Contains(x.OperationId)).ExecuteDeleteAsync(ct);
            await system.CompanyOperations.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.CompanyDatabases.Where(x => x.CompanyId == id).ExecuteDeleteAsync(ct);
            await system.Companies.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
            if (!await system.DeletedCompanies.AnyAsync(x => x.CompanyId == id, ct))
                system.DeletedCompanies.Add(new DeletedCompany(id, operation.CompanyName, operation.CompanyNip, operation.CompanyRegon, clock.GetUtcNow(),
                    operation.RequestedById!.Value, operation.RequestedByName, archiveSize is null ? null : operation.BackupFileName, archiveSize, archiveSha));
            system.Entry(operation).State = EntityState.Detached; // Wiersz zlecenia usunięto powyżej.
            await system.SaveChangesAsync(ct);
        }
        finally
        {
            // Po błędzie transakcja może być już wycofana — nie przesłaniamy pierwotnego wyjątku.
            try { await system.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key = N'Vatowiec.PurgeCompanyId', @value = NULL;", CancellationToken.None); }
            catch (SqlException) { }
        }
        await transaction.CommitAsync(ct);
        logger.LogInformation("Company {CompanyId} deleted and purged", id);
    }
}
