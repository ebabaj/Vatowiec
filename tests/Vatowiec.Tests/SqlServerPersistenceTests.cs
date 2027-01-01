using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Tests;

// Jawnie opróżnione i oznaczone trzy bazy demonstracyjne. Testy nie wykonują trwałego DDL baz (zmiana nazw w teście
// migracji ADR-078 dzieje się w transakcji testu i jest wycofywana).
[Trait("Category", "SqlIntegration")]
[Collection("LocalSql")]
public sealed class SqlServerPersistenceTests
{
    [SqlServerFact]
    public async Task SystemSchema_ContainsOnlyCatalogAndItsOwnMigrationHistory()
    {
        await using var session = await Session.Open(SqlFixtureDatabases.System, "ConnectionStrings__VatowiecSystemTest");
        await using var context = session.System();
        Assert.Equal(context.Database.GetMigrations(), await context.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        using var command = new SqlCommand("SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID('core')", session.Connection, session.Transaction);
        Assert.Equal(2, (int)(await command.ExecuteScalarAsync())!);
        context.Companies.Add(new Company(Guid.NewGuid(), "Katalog testowy"));
        await context.SaveChangesAsync();
    }

    [SqlServerFact]
    public async Task SeparateCompanyDatabases_KeepSameIdentifiersAndCodesIndependent()
    {
        await using var a = await Session.CompanyA();
        await using var b = await Session.CompanyB();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        var contractorId = Guid.NewGuid();
        await a.Seed(idA);
        await b.Seed(idB);
        await using var first = a.Company(idA);
        await using var second = b.Company(idB);
        Assert.EndsWith("_ContractorNumberRepairAdr112", (await first.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Empty(await first.Database.GetPendingMigrationsAsync());
        Assert.Equal("KLIENT", (await first.Contractors.SingleAsync(x => x.Id != 0)).Code);
        Assert.Equal("KLIENT", (await second.Contractors.SingleAsync(x => x.Id != 0)).Code);
        Assert.Equal(idA, (await first.CompanyProfiles.SingleAsync()).CompanyId);
        Assert.Equal(idB, (await second.CompanyProfiles.SingleAsync()).CompanyId);
    }

    [SqlServerFact]
    public async Task MigrationHistories_ArePhysicallyIndependent()
    {
        await using var a = await Session.CompanyA();
        await using var b = await Session.CompanyB();
        await using var s = await Session.Open(SqlFixtureDatabases.System, "ConnectionStrings__VatowiecSystemTest");
        await using var first = a.Company(null);
        await using var second = b.Company(null);
        await using var system = s.System();
        using var command = new SqlCommand("DELETE FROM dbo.__EFMigrationsHistory;", a.Connection, a.Transaction);
        Assert.Equal(first.Database.GetMigrations().Count(), await command.ExecuteNonQueryAsync());
        Assert.Empty(await first.Database.GetAppliedMigrationsAsync());
        Assert.Equal(first.Database.GetMigrations(), await first.Database.GetPendingMigrationsAsync());
        Assert.Equal(second.Database.GetMigrations(), await second.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await second.Database.GetPendingMigrationsAsync());
        Assert.Equal(system.Database.GetMigrations(), await system.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await system.Database.GetPendingMigrationsAsync());
        // Usunięcie wpisu historii w A jest wycofywane przez Session.DisposeAsync.
    }

    [SqlServerFact]
    public async Task LocalForeignKey_RejectsUnknownParentThroughRawSql()
    {
        await using var session = await Session.CompanyA();
        await session.Seed(Guid.NewGuid());
        using var command = new SqlCommand("""
            INSERT core.Contractors (ParentId, Code, CountryCode, IsActive, CreatedAtUtc, UpdatedAtUtc)
            VALUES (2147483647, N'FOREIGN', N'PL', 1, SYSUTCDATETIME(), SYSUTCDATETIME());
            """, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("@foreignCompany", Guid.NewGuid());
        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number);
        Assert.Contains("FK_Contractors_Contractors_ParentId", error.Message);
    }

    [SqlServerFact]
    public async Task SystemCatalog_EnforcesCompanyForeignKeyAndUniqueDatabaseLocation()
    {
        await using var session = await Session.Open(SqlFixtureDatabases.System, "ConnectionStrings__VatowiecSystemTest");
        await using var context = session.System();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        context.CompanyDatabases.Add(new CompanyDatabaseRegistration(a, "test-sql", "test-company", "TestWindows"));
        var orphan = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(547, Assert.IsType<SqlException>(orphan.InnerException).Number);
        context.ChangeTracker.Clear();
        context.Companies.AddRange(new Company(a, "Firma testowa A"), new Company(b, "Firma testowa B"));
        context.CompanyDatabases.Add(new CompanyDatabaseRegistration(a, "test-sql", "test-company", "TestWindows"));
        await context.SaveChangesAsync();
        context.CompanyDatabases.Add(new CompanyDatabaseRegistration(b, "test-sql", "test-company", "TestWindows"));
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Contains(Assert.IsType<SqlException>(duplicate.InnerException).Number, new[] { 2601, 2627 });
    }

    [SqlServerFact]
    public async Task MissingContext_ReturnsNoDataAndRejectsWrites()
    {
        await using var session = await Session.CompanyA();
        var id = Guid.NewGuid();
        await session.Seed(id);
        await using var context = session.Company(null);
        Assert.Empty(await context.CompanyProfiles.ToListAsync());
        Assert.Empty(await context.Contractors.Where(x => x.Id != 0).ToListAsync());
        context.Contractors.Add(new Contractor("NEW", "Test", "PL"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task WrongContext_RejectsForeignInsertUpdateAndDelete()
    {
        await using var session = await Session.CompanyA();
        var id = Guid.NewGuid();
        await session.Seed(id);
        await using var context = session.Company(Guid.NewGuid());
        Assert.Empty(await context.Contractors.Where(x => x.Id != 0).ToListAsync());
        context.Contractors.Add(new Contractor("NEW", "Test", "PL"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();
        var foreign = await context.Contractors.IgnoreQueryFilters().SingleAsync(x => x.Id != 0);
        foreign.Rename("Niedozwolona zmiana");
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        context.Contractors.Remove(foreign);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task DuplicateCode_RollsBackWholeSave()
    {
        await using var session = await Session.CompanyA();
        var id = Guid.NewGuid();
        await session.Seed(id);
        await using (var context = session.Company(id))
        {
            context.Contractors.Add(new Contractor("UNIQUE", "Test", "PL"));
            context.Contractors.Add(new Contractor("KLIENT", "Duplicate", "PL"));
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }
        await using var verify = session.Company(id);
        Assert.Single(await verify.Contractors.Where(x => x.Id != 0).ToListAsync());
    }

    [SqlServerFact]
    public async Task PhysicalProfile_RequiredForWritesAndCannotBeDeleted()
    {
        await using var session = await Session.CompanyA();
        var id = Guid.NewGuid();
        await using (var context = session.Company(id))
        {
            context.Contractors.Add(new Contractor("ORPHAN", "Test", "PL"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        }
        await session.Seed(id);
        await using var seeded = session.Company(id);
        seeded.CompanyProfiles.Remove(await seeded.CompanyProfiles.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => seeded.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task SingletonProfile_RejectsAnotherCompanyEvenThroughRawSql()
    {
        await using var session = await Session.CompanyA();
        await session.Seed(Guid.NewGuid());
        using var command = new SqlCommand("""
            INSERT core.CompanyProfile (SingletonKey, CompanyId, Name, CreatedAtUtc, UpdatedAtUtc)
            VALUES (2, NEWID(), N'Druga firma', SYSUTCDATETIME(), SYSUTCDATETIME());
            """, session.Connection, session.Transaction);
        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number);
    }

    [SqlServerFact]
    public async Task RowVersion_RejectsStaleProfileAndContractorUpdates()
    {
        await using var session = await Session.CompanyA();
        var id = Guid.NewGuid();
        await session.Seed(id);
        await using var first = session.Company(id);
        await using var stale = session.Company(id);
        var profile = await first.CompanyProfiles.SingleAsync();
        var staleProfile = await stale.CompanyProfiles.SingleAsync();
        profile.Rename("Nowa nazwa");
        await first.SaveChangesAsync();
        staleProfile.Rename("Nieaktualna nazwa");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
        stale.ChangeTracker.Clear();
        var contractor = await first.Contractors.SingleAsync(x => x.Id != 0);
        var staleContractor = await stale.Contractors.SingleAsync(x => x.Id != 0);
        contractor.Rename("Nowa nazwa");
        await first.SaveChangesAsync();
        staleContractor.Rename("Nieaktualna nazwa");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task MetadataAndRollback_KeepDedicatedDatabaseEmpty()
    {
        var id = Guid.NewGuid();
        await using (var session = await Session.CompanyA())
        {
            await session.Seed(id);
            await using var context = session.Company(id);
            var contractor = await context.Contractors.SingleAsync(x => x.Id != 0);
            Assert.Equal(8, contractor.RowVersion.Length); // rowversion SQL Server ma zawsze 8 bajtów.
            Assert.NotEqual(default, contractor.CreatedAtUtc);
            Assert.Equal(contractor.CreatedAtUtc, contractor.UpdatedAtUtc);
        }
        await using var check = await Session.CompanyA();
        await using var verify = check.Company(id);
        Assert.Empty(await verify.Contractors.Where(x => x.Id != 0).ToListAsync());
        Assert.Empty(await verify.CompanyProfiles.ToListAsync());
    }

    // ADR-055: oryginał faktury z KSeF jest niezmienny i nieusuwalny; powiązanie z dokumentem wolno zmieniać.
    [SqlServerTheory]
    [InlineData("UPDATE ksef.Invoices SET Content = 0x01")]
    [InlineData("UPDATE ksef.Invoices SET KsefNumber = '5555555555-20990101-AAAAAAAAAAAA-00'")]
    [InlineData("DELETE FROM ksef.Invoices")]
    public async Task KsefInvoice_OriginalIsImmutable(string forbidden)
    {
        await using var a = await Session.CompanyA();
        var id = Guid.NewGuid();
        await a.Seed(id);
        await using (var context = a.Company(id))
        {
            var download = new KsefDownload { RequestedAtUtc = DateTimeOffset.UtcNow, Status = KsefDownloadStatus.Done };
            context.KsefDownloads.Add(download);
            await context.SaveChangesAsync();
            context.KsefInvoices.Add(new KsefInvoice
            {
                KsefNumber = "5555555555-20990101-0123456789AB-00",
                Role = KsefRoles.Buyer,
                Content = "<Faktura/>"u8.ToArray(),
                InvoiceNumber = "FV 1/2099",
                DownloadId = download.Id
            });
            await context.SaveChangesAsync();
        }
        using (var allowed = new SqlCommand("UPDATE ksef.Invoices SET DocumentId = NULL, InvoiceNumber = N'FV 1/2099 (lista)'", a.Connection, a.Transaction))
            Assert.Equal(1, await allowed.ExecuteNonQueryAsync());
        using var command = new SqlCommand(forbidden, a.Connection, a.Transaction);
        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Contains(error.Number, new[] { 51055, 51056 });
    }

    // ADR-078: zmiana nazwy core.ContractorCreateOperations → core.IdempotentOperations zachowuje wiersze w obie strony
    // (Down i Up migracji w transakcji testu, wycofywane przy Session.DisposeAsync).
    [SqlServerFact]
    public async Task IdempotentOperationsRename_KeepsStoredResultsBothWays()
    {
        await using var a = await Session.CompanyA();
        await using var company = a.Company(null);
        var migrations = company.Database.GetMigrations().ToArray();
        var rename = Array.FindIndex(migrations, x => x.EndsWith("_IdempotentOperationsRename", StringComparison.Ordinal));
        var migrator = company.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        async Task Run(string sql)
        {
            foreach (var batch in sql.Split("\nGO", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                using var command = new SqlCommand(batch, a.Connection, a.Transaction);
                await command.ExecuteNonQueryAsync();
            }
        }
        async Task<object?> Scalar(string sql)
        {
            using var command = new SqlCommand(sql, a.Connection, a.Transaction);
            return await command.ExecuteScalarAsync();
        }
        var operation = Guid.NewGuid();
        await Run($"INSERT core.IdempotentOperations (OperationId, ActorId, ActorIssuerId, OperationKind, RequestHash, ContractorId, ResponseJson) " +
            $"VALUES ('{operation}', '{Guid.NewGuid()}', '{Guid.NewGuid()}', N'Document', 'fixture-hash', NULL, N'{{\"fikcyjny\":true}}')");
        var before = (int)(await Scalar("SELECT COUNT(*) FROM core.IdempotentOperations"))!;

        await Run(migrator.GenerateScript(migrations[rename], migrations[rename - 1], Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions.NoTransactions));
        Assert.IsType<DBNull>(await Scalar("SELECT OBJECT_ID('core.IdempotentOperations')")); // brak tabeli o tej nazwie
        Assert.Equal(before, (int)(await Scalar("SELECT COUNT(*) FROM core.ContractorCreateOperations"))!);
        Assert.Equal("fixture-hash", await Scalar($"SELECT RequestHash FROM core.ContractorCreateOperations WHERE OperationId = '{operation}'"));

        await Run(migrator.GenerateScript(migrations[rename - 1], migrations[rename], Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions.NoTransactions));
        Assert.IsType<DBNull>(await Scalar("SELECT OBJECT_ID('core.ContractorCreateOperations')")); // brak tabeli o tej nazwie
        Assert.Equal(before, (int)(await Scalar("SELECT COUNT(*) FROM core.IdempotentOperations"))!);
        Assert.Equal("Document", await Scalar($"SELECT OperationKind FROM core.IdempotentOperations WHERE OperationId = '{operation}'"));
        foreach (var name in new[] { "PK_IdempotentOperations", "FK_IdempotentOperations_Contractors_ContractorId" })
            Assert.Equal(1, (int)(await Scalar($"SELECT COUNT(*) FROM sys.objects WHERE name = '{name}' AND parent_object_id = OBJECT_ID('core.IdempotentOperations')"))!);
        Assert.Equal(1, (int)(await Scalar("SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_IdempotentOperations_ContractorId' AND object_id = OBJECT_ID('core.IdempotentOperations')"))!);
        Assert.Empty(await company.Database.GetPendingMigrationsAsync());
    }

    private sealed class Session(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
    {
        public SqlConnection Connection { get; } = connection;
        public SqlTransaction Transaction { get; } = transaction;

        public static Task<Session> CompanyA() => Open(SqlFixtureDatabases.CompanyA, "ConnectionStrings__VatowiecCompanyATest");
        public static Task<Session> CompanyB() => Open(SqlFixtureDatabases.CompanyB, "ConnectionStrings__VatowiecCompanyBTest");

        public static async Task<Session> Open(string database, string variable)
        {
            var value = Environment.GetEnvironmentVariable(variable);
            Assert.False(string.IsNullOrWhiteSpace(value), $"Wymagana konfiguracja {variable}.");
            var builder = new SqlConnectionStringBuilder(value);
            Assert.Equal(@"localhost\SQLEXPRESS", builder.DataSource, ignoreCase: true);
            Assert.Equal(database, builder.InitialCatalog);
            Assert.True(builder.IntegratedSecurity);
            if (database == SqlFixtureDatabases.System) DatabaseConnectionPolicy.ValidateSystem(value, true);
            else DatabaseConnectionPolicy.ValidateCompany(value!, true);
            var connection = new SqlConnection(value);
            try
            {
                await connection.OpenAsync();
                return new Session(connection, (SqlTransaction)await connection.BeginTransactionAsync());
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }

        public CompanyDbContext Company(Guid? id)
        {
            var context = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>()
                .UseSqlServer(Connection).Options, new CompanyContext(id));
            context.Database.UseTransaction(Transaction);
            return context;
        }

        public SystemDbContext System()
        {
            var context = new SystemDbContext(new DbContextOptionsBuilder<SystemDbContext>()
                .UseSqlServer(Connection).Options);
            context.Database.UseTransaction(Transaction);
            return context;
        }

        public async Task Seed(Guid companyId)
        {
            await using var context = Company(companyId);
            Assert.False(await context.CompanyProfiles.IgnoreQueryFilters().AnyAsync(), "Baza *_Test musi być pusta.");
            context.CompanyProfiles.Add(new CompanyProfile(companyId, "Firma testowa — dane fikcyjne"));
            context.Contractors.Add(new Contractor("KLIENT", "Kontrahent testowy", "PL"));
            await context.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            // Błąd z wyzwalacza wycofuje transakcję po stronie serwera (Connection == null).
            try { if (Transaction.Connection is not null) await Transaction.RollbackAsync(); }
            finally
            {
                await Transaction.DisposeAsync();
                await Connection.DisposeAsync();
            }
        }
    }
}
