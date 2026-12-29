using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Personal;

// ADR-091: aktualizacja baz instalacji na jednym komputerze po zainstalowaniu nowszego programu.
// Najpierw kopie wszystkich baz (BACKUP + VERIFYONLY), potem wyłącznie brakujące migracje — nigdy reset ani ponowne
// zakładanie. Historia migracji musi być początkiem znanej programowi; baza z nowszej wersji jest odrzucana bez zmian.
// Przerwana aktualizacja wznawia się przy następnym uruchomieniu od pierwszej brakującej migracji.
public sealed partial class PersonalInstallation
{
    public string BackupRoot => Path.Combine(Root, PersonalLocalPaths.BackupFolderName);
    internal const string UpdateBackupFolder = "_aktualizacja";

    public async Task Update(Func<PersonalSetupStatus, Task> progress)
    {
        await using (var guard = await Open(Target.System)) { } // Potwierdza instancję i znacznik własności tej instalacji.
        await using var system = SystemDb();
        var systemPending = Pending(system.Database.GetMigrations(), await system.Database.GetAppliedMigrationsAsync());
        // Najpierw historie wszystkich baz: baza z nowszej wersji ma zatrzymać aktualizację, zanim cokolwiek się zmieni.
        var companiesPending = await CompaniesPending(system);
        if (!systemPending && !companiesPending) return;

        await progress(new(true, "Aktualizacja: kopia zapasowa danych przed zmianą…", "update", Final: false));
        var folder = Path.Combine(BackupRoot, UpdateBackupFolder, DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
        await BackupEverything(folder);

        await progress(new(true, "Aktualizacja: dostosowanie bazy programu do nowej wersji…", "update", Final: false));
        if (systemPending) await system.Database.MigrateAsync();
        foreach (var company in await Registrations(system))
        {
            await progress(new(true, "Aktualizacja: dostosowanie baz firm do nowej wersji…", "update", Final: false));
            var database = await RenameLegacy(system, company);
            if (!await IsOnline(database)) continue; // Niedostępna baza jednej firmy nie blokuje programu ani pozostałych firm.
            await using (var db = CompanyDb(database, company.CompanyId))
                if (Pending(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync())) await db.Database.MigrateAsync();
            foreach (var store in await FileStores(database))
                await using (var files = FilesDb(store))
                    if (Pending(files.Database.GetMigrations(), await files.Database.GetAppliedMigrationsAsync())) await files.Database.MigrateAsync();
        }
        await progress(new(true, "Aktualizacja danych zakończona.", "update", Final: false));
    }

    // true — brakuje migracji; wyjątek — historia nie jest początkiem znanej programowi (nowsza albo obca baza).
    public static bool Pending(IEnumerable<string> available, IEnumerable<string> applied)
    {
        var known = available.Order(StringComparer.Ordinal).ToArray(); var done = applied.Order(StringComparer.Ordinal).ToArray();
        if (done.Length == 0 || !done.SequenceEqual(known.Take(done.Length), StringComparer.Ordinal))
            throw new PersonalSetupException("Dane zapisano w nowszej lub innej wersji VATowca. Niczego nie zmieniono. Zainstaluj najnowszą wersję programu.");
        return done.Length < known.Length;
    }

    private sealed record Registration(Guid CompanyId, string Name, string Database);
    private async Task<Registration[]> Registrations(SystemDbContext system) => await (
        from company in system.Companies.AsNoTracking()
        join database in system.CompanyDatabases.AsNoTracking() on company.Id equals database.CompanyId
        where database.ServerName == Target.Server
        orderby company.Name
        select new Registration(company.Id, company.Name, database.DatabaseName)).ToArrayAsync();

    private async Task<bool> CompaniesPending(SystemDbContext system)
    {
        var pending = false;
        foreach (var company in await Registrations(system))
        {
            if (company.Database == Target.LegacyCompany) pending = true;
            if (!await IsOnline(company.Database)) continue;
            await using (var db = CompanyDb(company.Database, company.CompanyId))
                pending |= Pending(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
            foreach (var store in await FileStores(company.Database))
                await using (var files = FilesDb(store))
                    pending |= Pending(files.Database.GetMigrations(), await files.Database.GetAppliedMigrationsAsync());
        }
        return pending;
    }

    // Instalacje 0.1.x nadawały bazie pierwszej firmy nazwę zastrzeżoną dla Personal, której nie obsługują kopie
    // i odtwarzanie (ADR-044/045). Zmieniamy samą nazwę bazy; pliki na dysku zostają.
    private async Task<string> RenameLegacy(SystemDbContext system, Registration company)
    {
        if (company.Database != Target.LegacyCompany) return company.Database;
        var name = CompanyDatabaseName(company.Name);
        if (await DatabaseExists(Target.LegacyCompany))
        {
            if (await DatabaseExists(name)) throw new PersonalSetupException("Nazwa bazy firmy jest zajęta. Niczego nie nadpisano.");
            await using var master = await Open("master"); await using var rename = master.CreateCommand();
            rename.CommandTimeout = 300;
            rename.CommandText = $"ALTER DATABASE [{Target.LegacyCompany}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; ALTER DATABASE [{Target.LegacyCompany}] MODIFY NAME = [{name}]; ALTER DATABASE [{name}] SET MULTI_USER;";
            await rename.ExecuteNonQueryAsync();
        }
        else if (!await DatabaseExists(name)) return company.Database; // Brak obu baz: firma zostaje niedostępna, bez zgadywania.
        await system.CompanyDatabases.Where(x => x.CompanyId == company.CompanyId && x.DatabaseName == Target.LegacyCompany)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.DatabaseName, name));
        State.CompanyDatabase = name; Save();
        return name;
    }

    // Nazwa bazy jak w sieci (ADR-045); nazwa bez liter i cyfr albo zastrzeżona — nazwa ogólna.
    public static string CompanyDatabaseName(string company) =>
        CompanyDatabaseNames.FromCompanyName(company) is { } name && CompanyDatabaseNames.IsCompanyDatabase(name) ? name : "Vatowiec_Firma";

    private async Task BackupEverything(string folder)
    {
        Directory.CreateDirectory(folder);
        await using var master = await Open("master");
        var databases = new List<string>();
        await using (var list = master.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sys.databases WHERE database_id > 4 AND state_desc = N'ONLINE' ORDER BY name";
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync()) databases.Add(reader.GetString(0));
        }
        foreach (var database in databases.Where(x => x == Target.System || Target.IsCompany(x)))
        {
            foreach (var sql in new[]
            {
                $"BACKUP DATABASE [{database}] TO DISK = @path WITH COPY_ONLY, CHECKSUM, INIT, FORMAT;",
                "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;"
            })
            {
                await using var command = master.CreateCommand();
                command.CommandTimeout = 3600; command.CommandText = sql;
                command.Parameters.AddWithValue("@path", Path.Combine(folder, database + ".bak"));
                await command.ExecuteNonQueryAsync();
            }
        }
    }

    private async Task<string[]> FileStores(string companyDatabase)
    {
        await using var connection = new SqlConnection(Target.Connection(companyDatabase)); await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF OBJECT_ID(N'core.FileStores', N'U') IS NOT NULL
                EXEC sys.sp_executesql N'SELECT [DatabaseName] FROM core.FileStores WHERE [State] = ''Active'' ORDER BY [Year]';
            """;
        var names = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync()) while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        var online = new List<string>();
        foreach (var name in names.Where(x => CompanyDatabaseNames.IsFileStore(x, companyDatabase))) if (await IsOnline(name)) online.Add(name);
        return [.. online];
    }

    private async Task<bool> IsOnline(string database)
    {
        await using var master = await Open("master"); await using var command = master.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name AND state_desc = N'ONLINE'";
        command.Parameters.AddWithValue("@name", database);
        return Equals(await command.ExecuteScalarAsync(), 1);
    }

    private CompanyDbContext CompanyDb(string database, Guid company) => CompanyDatabaseContextFactory.For(Target.Connection(database), company);
    private CompanyFilesDbContext FilesDb(string database) =>
        new(new DbContextOptionsBuilder<CompanyFilesDbContext>().UseSqlServer(Target.Connection(database)).Options);
}
