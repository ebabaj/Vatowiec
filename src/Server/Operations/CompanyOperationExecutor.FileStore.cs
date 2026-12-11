using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Operations;

// ADR-073: roczna baza plików firmy. Requested → DatabaseCreated → SchemaApplied → Ready (wpis w core.FileStores firmy).
// Wykonanie jest idempotentne: baza o znacznikach tej firmy i tego roku jest przyjmowana także przy kolejnym zleceniu;
// baza o tej nazwie bez tych znaczników — nigdy (wymaga decyzji administratora).
public sealed partial class CompanyOperationExecutor
{
    internal const string FileStoreYearMarker = "Vatowiec.FileStoreYear";

    private async Task ExecuteFileStore(CompanyOperation operation, CancellationToken ct)
    {
        var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == operation.CompanyId, ct)
            ?? throw new OperationFailure("company_unavailable", reconcile: false);
        if (!string.Equals(registration.ServerName, operation.ServerName, StringComparison.OrdinalIgnoreCase) ||
            !CompanyDatabaseNames.IsFileStore(operation.DatabaseName, registration.DatabaseName))
            throw new OperationFailure("database_name_invalid", reconcile: true);
        var year = short.Parse(operation.DatabaseName[^4..], System.Globalization.CultureInfo.InvariantCulture);
        await EnsureFileStoreDatabase(operation, year, ct);
        await Checkpoint(operation, CompanyOperationStages.DatabaseCreated, ct);
        await ApplyFileStoreSchema(operation, year, ct);
        await Checkpoint(operation, CompanyOperationStages.SchemaApplied, ct);
        await RegisterFileStore(operation, registration, year, ct);
        operation.Reach(CompanyOperationStages.Ready, clock.GetUtcNow(), Lease);
        operation.Complete(clock.GetUtcNow());
        system.CompanyOperationEvents.Add(Event(operation, "Completed"));
        await system.SaveChangesAsync(ct);
    }

    internal static (string Marker, string Value)[] FileStoreMarkers(CompanyOperation operation, short year) =>
    [
        (CompanyMarker, operation.CompanyId.ToString("D")),
        (FileStoreYearMarker, year.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        (InstallationMarker, operation.ActorIssuerId.ToString("D"))
    ];

    private async Task EnsureFileStoreDatabase(CompanyOperation operation, short year, CancellationToken ct)
    {
        var name = operation.DatabaseName;
        await using (var master = new SqlConnection(connections.Master(operation)))
        {
            await master.OpenAsync(ct);
            await using var exists = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name = @name", master);
            exists.Parameters.AddWithValue("@name", name);
            if ((int)(await exists.ExecuteScalarAsync(ct))! == 0)
            {
                if (operation.Stage != CompanyOperationStages.Requested) throw new OperationFailure("database_missing", reconcile: true);
                // Nazwa wyznaczona przez serwer i sprawdzona ścisłym wzorcem (IsFileStore).
                await using (var create = new SqlCommand($"CREATE DATABASE [{name}];", master) { CommandTimeout = 120 })
                    await create.ExecuteNonQueryAsync(ct);
                foreach (var (marker, value) in FileStoreMarkers(operation, year))
                {
                    await using var mark = new SqlCommand($"EXEC [{name}].sys.sp_addextendedproperty @name = @marker, @value = @value;", master);
                    mark.Parameters.AddWithValue("@marker", marker);
                    mark.Parameters.AddWithValue("@value", value);
                    await mark.ExecuteNonQueryAsync(ct);
                }
                logger.LogInformation("Company operation {OperationId} created a file store database", operation.Id);
            }
        }
        await VerifyFileStoreOwnership(operation, year, ct);
    }

    private async Task VerifyFileStoreOwnership(CompanyOperation operation, short year, CancellationToken ct)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var connection = new SqlConnection(connections.Database(operation, operation.DatabaseName));
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand(
            "SELECT name, CONVERT(nvarchar(128), value) FROM sys.extended_properties WHERE class = 0 AND name LIKE N'Vatowiec.%'", connection);
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) found[reader.GetString(0)] = reader.IsDBNull(1) ? "" : reader.GetString(1);
        // Znacznik instalacji nie jest wymagany do przyjęcia bazy (ta sama firma i rok), ale musi być obecny.
        if (FileStoreMarkers(operation, year).Where(x => x.Marker != InstallationMarker).Any(x => !found.TryGetValue(x.Marker, out var value) || value != x.Value) ||
            !found.ContainsKey(InstallationMarker))
            throw new OperationFailure("database_not_owned", reconcile: true);
    }

    private CompanyFilesDbContext FilesContext(CompanyOperation operation) => new(
        new DbContextOptionsBuilder<CompanyFilesDbContext>().UseSqlServer(connections.Database(operation, operation.DatabaseName)).Options);

    private async Task ApplyFileStoreSchema(CompanyOperation operation, short year, CancellationToken ct)
    {
        await VerifyFileStoreOwnership(operation, year, ct);
        await using var files = FilesContext(operation);
        var applied = (await files.Database.GetAppliedMigrationsAsync(ct)).ToArray();
        var known = files.Database.GetMigrations().ToArray();
        if (!applied.SequenceEqual(known.Take(applied.Length))) throw new OperationFailure("schema_history_unknown", reconcile: true);
        await files.Database.MigrateAsync(ct);
        if ((await files.Database.GetPendingMigrationsAsync(ct)).Any()) throw new OperationFailure("schema_incomplete", reconcile: false);
        var identity = await files.Identity.AsNoTracking().SingleOrDefaultAsync(ct);
        if (identity is null)
        {
            files.Identity.Add(new FileStoreIdentity { CompanyId = operation.CompanyId, Year = year, OperationId = operation.Id, CreatedAtUtc = clock.GetUtcNow() });
            await files.SaveChangesAsync(ct);
        }
        else if (identity.CompanyId != operation.CompanyId || identity.Year != year)
            throw new OperationFailure("company_identity_mismatch", reconcile: true);
    }

    private async Task RegisterFileStore(CompanyOperation operation, CompanyDatabaseRegistration registration, short year, CancellationToken ct)
    {
        await using var company = new CompanyDbContext(
            new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(connections.Company(registration)).Options,
            new CompanyContext(operation.CompanyId));
        var existing = await company.FileStores.SingleOrDefaultAsync(x => x.Year == year, ct);
        if (existing is not null)
        {
            if (existing.DatabaseName != operation.DatabaseName || existing.State != FileStore.Active)
                throw new OperationFailure("file_store_conflict", reconcile: true);
            return;
        }
        company.FileStores.Add(new FileStore(year, operation.DatabaseName, operation.Id));
        await company.SaveChangesAsync(ct);
    }
}
