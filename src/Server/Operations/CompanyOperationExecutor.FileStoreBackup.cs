using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Operations;

// ADR-073 §5: roczne bazy plików w kopii, odtworzeniu i usunięciu firmy.
// - Kopia (zwykła i archiwalna) obejmuje bazę firmy i wszystkie jej aktywne bazy plików: pliki .bak obok kopii firmy
//   ({kopia}_Pliki_{rok}.bak), wpisane do manifestu kopii firmy z rozmiarem i SHA-256. Komplet jest samodzielny —
//   rotacja usuwa go w całości, a odtworzenie nie potrzebuje innych kopii.
// - Odtworzenie: komplet musi mieć bazę plików każdego aktywnego roku odtwarzanej firmy. Istniejąca baza plików tej firmy zostaje,
//   a pliki, których w niej nie ma albo których treść jest uszkodzona, bierzemy z kopii; brakująca jest odtwarzana z kompletu pod nazwą wyznaczoną z nazwy bazy firmy.
//   W obu przypadkach plik o treści niezgodnej ze skrótem, którego dobrej wersji nigdzie nie ma, wstrzymuje odtworzenie przed przełączeniem.
// - Usunięcie firmy usuwa jej bazy plików (także robocze z odtwarzania) po potwierdzeniu znacznika CompanyId.
public sealed partial class CompanyOperationExecutor
{
    internal sealed record FileStoreBackup(short Year, string DatabaseName, string FileName, long SizeBytes, string Sha256);

    internal static string FileStoreBackupPath(string companyBackupPath, short year) => Path.Combine(Path.GetDirectoryName(companyBackupPath)!,
        Path.GetFileNameWithoutExtension(companyBackupPath) + CompanyDatabaseNames.FileStoreSuffix + year.ToString("0000", CultureInfo.InvariantCulture) + ".bak");

    // Aktywne bazy plików zapisane w bazie firmy; baza o schemacie sprzed ADR-073 nie ma tabeli — wtedy żadnych.
    private async Task<(short Year, string Database)[]> FileStoresOf(CompanyOperation operation, string companyDatabase, CancellationToken ct)
    {
        await using var connection = new SqlConnection(connections.Database(operation, companyDatabase));
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("""
            IF OBJECT_ID(N'core.FileStores', N'U') IS NOT NULL
                EXEC sys.sp_executesql N'SELECT [Year], [DatabaseName] FROM core.FileStores WHERE [State] = ''Active'' ORDER BY [Year]';
            """, connection);
        var stores = new List<(short, string)>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) stores.Add((reader.GetInt16(0), reader.GetString(1)));
        return [.. stores];
    }

    // Znaczniki bazy plików (CompanyId, rok); null, gdy bazy nie da się otworzyć albo nie ma znaczników.
    private async Task<(Guid CompanyId, short Year)?> FileStoreOwner(CompanyOperation operation, string database, CancellationToken ct)
    {
        try
        {
            await using var connection = new SqlConnection(connections.Database(operation, database));
            await connection.OpenAsync(ct);
            await using var command = new SqlCommand(
                "SELECT name, CONVERT(nvarchar(128), value) FROM sys.extended_properties WHERE class = 0 AND name IN (@company, @year)", connection);
            command.Parameters.AddWithValue("@company", CompanyMarker);
            command.Parameters.AddWithValue("@year", FileStoreYearMarker);
            string? company = null, year = null;
            await using (var reader = await command.ExecuteReaderAsync(ct))
                while (await reader.ReadAsync(ct))
                    if (reader.GetString(0) == CompanyMarker) company = reader.IsDBNull(1) ? null : reader.GetString(1); else year = reader.IsDBNull(1) ? null : reader.GetString(1);
            return Guid.TryParse(company, out var id) && short.TryParse(year, CultureInfo.InvariantCulture, out var y) ? (id, y) : null;
        }
        catch (SqlException) { return null; }
    }

    // Kopia baz plików razem z kopią firmy (po weryfikacji kopii bazy firmy, przed manifestem).
    private async Task<FileStoreBackup[]> BackupFileStores(CompanyOperation operation, string companyBackupPath, CancellationToken ct)
    {
        var result = new List<FileStoreBackup>();
        foreach (var (year, database) in await FileStoresOf(operation, operation.DatabaseName, ct))
        {
            if (!CompanyDatabaseNames.IsFileStore(database, operation.DatabaseName)) throw new OperationFailure("file_store_name_invalid", reconcile: true);
            if (await FileStoreOwner(operation, database, ct) != (operation.CompanyId, year)) throw new OperationFailure("file_store_not_owned", reconcile: true);
            await Renew(operation, LongLease, ct);
            var path = FileStoreBackupPath(companyBackupPath, year);
            await ExecuteMasterFor(database, operation, $"BACKUP DATABASE [{database}] TO DISK = @path WITH COPY_ONLY, CHECKSUM, INIT, FORMAT;", path, ct);
            await ExecuteMasterFor(database, operation, "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;", path, ct);
            var (size, sha) = await Hash(path, ct);
            result.Add(new FileStoreBackup(year, database, Path.GetFileName(path), size, sha));
        }
        return [.. result];
    }

    // Przed usunięciem baz firmy: archiwum musi mieć bazę plików każdego jej aktywnego roku. Manifest zapisany w poprzednim przebiegu
    // mógł od tego czasu stracić wpis, a zgodność skrótów wymienionych w nim plików tego nie wykaże.
    private async Task EnsureFileStoresArchived(CompanyOperation operation, string archivePath, CancellationToken ct)
    {
        var archived = ((await ReadManifest(BackupStorage.ManifestPath(archivePath), ct))?.FileStores ?? []).Select(x => x.Year).ToHashSet();
        if ((await FileStoresOf(operation, operation.DatabaseName, ct)).Any(x => !archived.Contains(x.Year)))
            throw new OperationFailure("archive_file_store_missing", reconcile: true);
    }

    // Odtworzenie baz plików z kompletu (w bazie roboczej firmy, przed przełączeniem nazw).
    private async Task RestoreFileStores(CompanyOperation operation, string source, string working, string target, CancellationToken ct)
    {
        var manifest = await ReadManifest(BackupStorage.ManifestPath(source), ct);
        var years = (manifest?.FileStores ?? []).Select(x => x.Year).ToHashSet();
        if ((await FileStoresOf(operation, working, ct)).Any(x => !years.Contains(x.Year))) throw new OperationFailure("file_store_backup_missing", reconcile: true);
        foreach (var entry in manifest?.FileStores ?? [])
        {
            var name = CompanyDatabaseNames.FileStore(target, entry.Year);
            if (await DatabaseExists(operation, name, ct))
            {
                if (await FileStoreOwner(operation, name, ct) != (operation.CompanyId, entry.Year))
                    throw new OperationFailure("file_store_name_taken", reconcile: true);
                await MergeFileStore(operation, await RestoreFileStore(operation, source, entry, name, ct), name, ct);
            }
            else
            {
                var work = await RestoreFileStore(operation, source, entry, name, ct);
                await EnsureFilesIntact(operation, work, ct);
                await Rename(operation, work, name, ct);
            }
            await ExecuteOn(operation, working, $"""
                UPDATE core.FileStores SET DatabaseName = N'{name}' WHERE [Year] = {entry.Year} AND DatabaseName <> N'{name}';
                """, ct);
        }
    }

    // Bez bazy plików firmy jedyną treścią są pliki z kopii. CHECKSUM i CHECKDB sprawdzają strony bazy, a nie zgodność pliku z jego skrótem.
    private async Task EnsureFilesIntact(CompanyOperation operation, string work, CancellationToken ct)
    {
        await Renew(operation, LongLease, ct);
        await using var connection = new SqlConnection(connections.Database(operation, work));
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT COUNT(*) FROM files.Files WHERE HASHBYTES('SHA2_256', Content) <> Sha256", connection)
        { CommandTimeout = (int)LongLease.TotalSeconds };
        if ((int)(await command.ExecuteScalarAsync(ct))! > 0) throw new OperationFailure("file_store_damaged", reconcile: true);
    }

    // Pliki są niezmienne i rozpoznawane po skrócie: dopisujemy brakujące, uszkodzone zastępujemy sprawdzonymi z kopii, a nowsze od kopii
    // zostają. Plik uszkodzony w kopii, którego dobrej treści nie ma w bazie firmy, wstrzymuje odtworzenie — trzeba wybrać inną kopię.
    private const int DamagedFileError = 51075;

    private async Task MergeFileStore(CompanyOperation operation, string work, string name, CancellationToken ct)
    {
        await Renew(operation, LongLease, ct);
        try
        {
            await ExecuteOn(operation, name, $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @damaged TABLE (Sha256 binary(32) PRIMARY KEY);
            INSERT INTO @damaged SELECT Sha256 FROM files.Files WHERE HASHBYTES('SHA2_256', Content) <> Sha256;
            IF EXISTS (SELECT 1 FROM [{work}].files.Files AS w WHERE HASHBYTES('SHA2_256', w.Content) <> w.Sha256
                AND (w.Sha256 IN (SELECT Sha256 FROM @damaged) OR NOT EXISTS (SELECT 1 FROM files.Files AS f WHERE f.Sha256 = w.Sha256)))
                THROW {DamagedFileError}, N'Plik uszkodzony w kopii i w bazie plików firmy.', 1;
            DELETE FROM files.Files WHERE Sha256 IN (SELECT Sha256 FROM @damaged) AND Sha256 IN (SELECT Sha256 FROM [{work}].files.Files);
            INSERT INTO files.Files (Sha256, Content, Size, ContentType, FileName, ActorId, ActorIssuerId, ActorName, CreatedAtUtc)
            SELECT w.Sha256, w.Content, w.Size, w.ContentType, w.FileName, w.ActorId, w.ActorIssuerId, w.ActorName, w.CreatedAtUtc
            FROM [{work}].files.Files AS w WHERE NOT EXISTS (SELECT 1 FROM files.Files AS f WHERE f.Sha256 = w.Sha256);
            COMMIT TRANSACTION;
            """, ct);
        }
        catch (SqlException error) when (error.Number == DamagedFileError) { throw new OperationFailure("file_store_damaged", reconcile: true); }
        await DropDatabase(operation, work, ct);
    }

    // Baza plików z kopii w bazie roboczej (sprawdzona i ze zaktualizowanym schematem); zwraca jej nazwę.
    private async Task<string> RestoreFileStore(CompanyOperation operation, string source, FileStoreBackup entry, string name, CancellationToken ct)
    {
        var backup = Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileName(entry.FileName));
        if (!File.Exists(backup)) throw new OperationFailure("file_store_backup_missing", reconcile: true);
        var (_, sha) = await Hash(backup, ct);
        if (!string.Equals(sha, entry.Sha256, StringComparison.OrdinalIgnoreCase)) throw new OperationFailure("backup_checksum_mismatch", reconcile: true);
        var work = CompanyDatabaseNames.Working(name, operation.Id);
        await Renew(operation, LongLease, ct);
        if (await DatabaseState(operation, work, ct) is { } state)
        {
            // Robocza baza tej operacji (nazwa z jej identyfikatorem): przerwane odtwarzanie — od nowa.
            if (state != "ONLINE") await DropDatabase(operation, work, ct);
            else if (await Marker(operation, work, RestoreMarker, ct) != operation.Id.ToString("D")) throw new OperationFailure("working_database_not_owned", reconcile: true);
        }
        if (await DatabaseState(operation, work, ct) is null)
        {
            await ExecuteMasterFor(work, operation, "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;", backup, ct);
            await RestoreToWorking(operation, backup, work, ct);
        }
        try { await ExecuteOn(operation, work, $"DBCC CHECKDB([{work}]) WITH NO_INFOMSGS, ALL_ERRORMSGS;", ct); }
        catch (SqlException) { throw new OperationFailure("restore_database_corrupt", reconcile: true); }
        if (await FileStoreOwner(operation, work, ct) != (operation.CompanyId, entry.Year)) throw new OperationFailure("company_identity_mismatch", reconcile: true);
        await using (var files = new CompanyFilesDbContext(new DbContextOptionsBuilder<CompanyFilesDbContext>().UseSqlServer(connections.Database(operation, work)).Options))
        {
            var applied = (await files.Database.GetAppliedMigrationsAsync(ct)).ToArray();
            var known = files.Database.GetMigrations().ToArray();
            if (applied.Length == 0 || !applied.SequenceEqual(known.Take(applied.Length))) throw new OperationFailure("restore_schema_unknown", reconcile: true);
            await files.Database.MigrateAsync(ct);
            var identity = await files.Identity.AsNoTracking().SingleOrDefaultAsync(ct);
            if (identity is null || identity.CompanyId != operation.CompanyId || identity.Year != entry.Year)
                throw new OperationFailure("company_identity_mismatch", reconcile: true);
        }
        return work;
    }

    // Usunięcie firmy: jej bazy plików i robocze bazy plików z odtwarzania — tylko ze znacznikiem tej firmy.
    private async Task DropFileStores(CompanyOperation operation, CancellationToken ct)
    {
        var prefix = operation.DatabaseName + CompanyDatabaseNames.FileStoreSuffix;
        var candidates = new List<string>();
        await using (var master = new SqlConnection(connections.Master(operation)))
        {
            await master.OpenAsync(ct);
            await using var list = new SqlCommand("SELECT name FROM sys.databases WHERE LEFT(name, LEN(@prefix)) = @prefix", master);
            list.Parameters.AddWithValue("@prefix", prefix);
            await using var reader = await list.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) candidates.Add(reader.GetString(0));
        }
        foreach (var database in candidates.Where(x => CompanyDatabaseNames.IsProjectDatabase(x) &&
                     (CompanyDatabaseNames.IsFileStore(x, operation.DatabaseName) || x.Contains("_odtwarzanie_", StringComparison.Ordinal))))
        {
            if (await FileStoreOwner(operation, database, ct) is not { } owner || owner.CompanyId != operation.CompanyId) continue;
            await DropDatabase(operation, database, ct);
            logger.LogInformation("Company operation {OperationId} dropped a file store database of the company", operation.Id);
        }
    }

    private async Task<string?> DatabaseState(CompanyOperation operation, string database, CancellationToken ct)
    {
        await using var master = new SqlConnection(connections.Master(operation));
        await master.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT state_desc FROM sys.databases WHERE name = @name", master);
        command.Parameters.AddWithValue("@name", database);
        return await command.ExecuteScalarAsync(ct) as string;
    }

    private async Task DropDatabase(CompanyOperation operation, string database, CancellationToken ct)
    {
        if (!CompanyDatabaseNames.IsProjectDatabase(database)) throw new OperationFailure("database_name_invalid", reconcile: true);
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(connections.Master(operation));
        await master.OpenAsync(ct);
        var online = await DatabaseState(operation, database, ct) == "ONLINE";
        await using var drop = new SqlCommand((online ? $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " : "") + $"DROP DATABASE [{database}];", master)
        { CommandTimeout = 300 };
        await drop.ExecuteNonQueryAsync(ct);
    }
}
