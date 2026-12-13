using System.Diagnostics;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Identity;

namespace Vatowiec.DatabaseTools;

internal static class LocalDatabases
{
    private const string Server = @"localhost\SQLEXPRESS";
    private const string Marker = "Vatowiec.LocalTestPurpose";
    private const string SystemDatabase = "Vatowiec_System";
    private static readonly string[] TestDatabases =
        ["Vatowiec_System_Test", "Vatowiec_Company_A_Test", "Vatowiec_Company_B_Test"];
    private static readonly (Guid Id, string Name, string Database)[] DemoCompanies =
    [
        (Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), "Firma demonstracyjna A — dane fikcyjne", "Vatowiec_Company_A_Dev"),
        (Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002"), "Firma demonstracyjna B — dane fikcyjne", "Vatowiec_Company_B_Dev")
    ];


    private static string Connection(string database) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = true,
        Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = true,
        ConnectTimeout = 5,
        Pooling = false
    }.ConnectionString;

    private static string Purpose(string database) => TestDatabases.Contains(database, StringComparer.Ordinal)
        ? "VATowiec SQL test fixture v2" : "VATowiec M0 fictional company demonstration v1";

    private static void CheckName(string database)
    {
        if (database != SystemDatabase &&
            !DemoCompanies.Any(x => x.Database == database) && !TestDatabases.Contains(database, StringComparer.Ordinal))
            throw new InvalidOperationException("Baza spoza jawnej listy lokalnych baz testowych VATowca.");
    }

    private static string Identifier(string database)
    {
        CheckName(database);
        return $"[{database}]"; // Wyłącznie stałe nazwy po sprawdzeniu allowlisty.
    }

    private static async Task<int> Execute(string database, string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(Connection(database));
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 60 };
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> Scalar(string database, string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(Connection(database));
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 15 };
        command.Parameters.AddRange(parameters);
        return await command.ExecuteScalarAsync();
    }

    public static async Task EnsureLocalServer()
    {
        var local = await Scalar("master", """
            SELECT CASE WHEN CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')) = @machine
                AND CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName')) = N'SQLEXPRESS'
                AND CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) = 17
                AND CONVERT(nvarchar(128), SERVERPROPERTY('Edition')) LIKE N'Express%'
                AND CONVERT(nvarchar(128), CONNECTIONPROPERTY('auth_scheme')) IN (N'NTLM', N'KERBEROS')
                THEN 1 ELSE 0 END;
            """, new SqlParameter("@machine", Environment.MachineName));
        if (!Equals(local, 1)) throw new InvalidOperationException("Wymagana lokalna instancja SQL Server 2025 Express i Windows Authentication.");
        Console.WriteLine($"Serwer: {Server}; SQL Server 2025 Express; Windows Authentication; TLS.");
    }

    private static async Task<bool> Exists(string database)
    {
        CheckName(database);
        return Equals(await Scalar("master", "SELECT COUNT(*) FROM sys.databases WHERE name = @name;",
            new SqlParameter("@name", database)), 1);
    }

    private static async Task CheckOwnership(string database)
    {
        CheckName(database);
        var marker = await Scalar(database,
            "SELECT CONVERT(nvarchar(256), value) FROM sys.extended_properties WHERE class = 0 AND name = @marker;",
            new SqlParameter("@marker", Marker));
        if (!Equals(marker, Purpose(database)))
            throw new InvalidOperationException($"Niepotwierdzone przeznaczenie {database}; nie będzie zmieniana ani usuwana.");
    }

    public static async Task Inspect()
    {
        await using var connection = new SqlConnection(Connection("master"));
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT name, state_desc FROM sys.databases ORDER BY database_id;", connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) Console.WriteLine($"{reader.GetString(0)} | {reader.GetString(1)}");
        foreach (var database in TestDatabases)
            if (await Exists(database)) { await CheckOwnership(database); Console.WriteLine($"Baza testowa runnera: {database}."); }
    }

    private static async Task CreateOrCheck(string database)
    {
        CheckName(database);
        if (await Exists(database))
        {
            await CheckOwnership(database);
            Console.WriteLine($"Istniejąca własna baza testowa: {database}.");
            return;
        }
        await Execute("master", $"CREATE DATABASE {Identifier(database)};");
        await Execute(database,
            "EXEC sys.sp_addextendedproperty @name = @marker, @value = @purpose;",
            new SqlParameter("@marker", Marker), new SqlParameter("@purpose", Purpose(database)));
        Console.WriteLine($"Utworzono: {database} ({Purpose(database)}).");
    }

    private static SystemDbContext SystemContext(string database)
    {
        DatabaseConnectionPolicy.ValidateSystem(Connection(database), true);
        return new SystemDbContext(new DbContextOptionsBuilder<SystemDbContext>().UseSqlServer(Connection(database)).Options);
    }

    private static CompanyDbContext CompanyContext(string database, Guid? companyId)
    {
        DatabaseConnectionPolicy.ValidateCompany(Connection(database), true);
        return new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Connection(database)).Options,
            new CompanyContext(companyId));
    }

    public static async Task Initialize()
    {
        // Sprawdź wszystkie zastane cele przed pierwszą operacją zmieniającą dane.
        foreach (var database in new[] { SystemDatabase }.Concat(DemoCompanies.Select(x => x.Database)))
            if (await Exists(database)) await CheckOwnership(database);
        await CreateOrCheck(SystemDatabase);
        await using var system = SystemContext(SystemDatabase);
        await system.Database.MigrateAsync();
        foreach (var (id, name, database) in DemoCompanies)
        {
            await CreateOrCheck(database);
            await using var company = CompanyContext(database, id);
            await company.Database.MigrateAsync();
            await using var transaction = await company.Database.BeginTransactionAsync();
            var profile = await company.CompanyProfiles.IgnoreQueryFilters().SingleOrDefaultAsync();
            if (profile is null) company.CompanyProfiles.Add(new CompanyProfile(id, name));
            else if (profile.CompanyId != id) throw new InvalidOperationException($"Obcy profil w {database}.");
            if (!await company.Contractors.AnyAsync(x => x.Code == "DEMO"))
                company.Contractors.Add(new Contractor("DEMO", $"Kontrahent {name} — fikcyjny", "PL"));
            await company.SaveChangesAsync();
            var demoId = await company.Contractors.Where(x => x.Code == "DEMO").Select(x => x.Id).SingleAsync();
            if (!await company.ContractorAddresses.AnyAsync(x => x.ContractorId == demoId))
                company.ContractorAddresses.Add(new ContractorAddress(demoId, 1)
                { Name = "Adres demonstracyjny", Street = "Fikcyjna", City = "Miejscowość testowa", CountryCode = "PL", IsDefault = true });
            if (!await company.ContractorBankAccounts.AnyAsync(x => x.ContractorId == demoId))
                company.ContractorBankAccounts.Add(new ContractorBankAccount(demoId, "DEMO-RACHUNEK-NIE-DO-PLATNOSCI", "PLN")
                { Name = "Fikcyjny rachunek", IsDefault = true });
            if (!await company.ContractorContacts.AnyAsync(x => x.ContractorId == demoId))
                company.ContractorContacts.Add(new ContractorContact(demoId, "Fikcyjny kontakt")
                { Email = "demo@example.invalid", Street = "Fikcyjna" });
            await company.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        // Katalog publikujemy po poprawnym zainicjalizowaniu obu profili.
        await using (var transaction = await system.Database.BeginTransactionAsync())
        {
            foreach (var (id, name, database) in DemoCompanies)
            {
                if (!await system.Companies.AnyAsync(x => x.Id == id)) system.Companies.Add(new Company(id, name));
                var registration = await system.CompanyDatabases.SingleOrDefaultAsync(x => x.CompanyId == id);
                if (registration is null)
                    system.CompanyDatabases.Add(new CompanyDatabaseRegistration(id, Server, database, "LocalWindows"));
                else if (registration.ServerName != Server || registration.DatabaseName != database || registration.ConnectionProfileKey != "LocalWindows")
                    throw new InvalidOperationException("Niezgodna lokalizacja przykładowej firmy w katalogu.");
            }
            await system.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await Verify();
    }

    // Bazy testów niszczących: osobne, tymczasowe i puste. Prawdziwe bazy developerskie (konta, firmy z aplikacji,
    // dane demonstracyjne A/B) pozostają nietknięte. Testy z wycofywanymi transakcjami i tworzące własne bazy firm
    // korzystają z baz developerskich bez trwałych zmian.
    public static async Task PrepareTests()
    {
        foreach (var database in TestDatabases)
        {
            if (await Exists(database)) await DropTestDatabase(database);
            await Execute("master", $"CREATE DATABASE {Identifier(database)};");
            await Execute(database, "EXEC sys.sp_addextendedproperty @name = @marker, @value = @purpose;",
                new SqlParameter("@marker", Marker), new SqlParameter("@purpose", Purpose(database)));
        }
        await using (var system = SystemContext(TestDatabases[0])) await system.Database.MigrateAsync();
        foreach (var database in TestDatabases.Skip(1))
        {
            await using var company = CompanyContext(database, null);
            await company.Database.MigrateAsync();
        }
        Console.WriteLine($"Utworzono puste bazy testowe: {string.Join(", ", TestDatabases)} (migracje System i firm).");
    }

    public static async Task CleanupTests()
    {
        foreach (var database in TestDatabases)
            if (await Exists(database)) await DropTestDatabase(database);
        Console.WriteLine("Usunięto bazy testowe.");
    }

    private static async Task DropTestDatabase(string database)
    {
        if (!TestDatabases.Contains(database, StringComparer.Ordinal)) throw new InvalidOperationException("Usuwać wolno wyłącznie bazy testowe runnera.");
        await CheckOwnership(database); // Znacznik przeznaczenia testowego; obcej bazy o tej nazwie nie usuwamy.
        SqlConnection.ClearAllPools();
        await Execute("master", $"ALTER DATABASE {Identifier(database)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {Identifier(database)};");
    }

    // only — fragment pełnej nazwy testu (klasa albo metoda), np. FakturaXlSqlTests: uruchamia tylko pasujące testy SQL
    // (polecenie właściciela 2026-12-13: bez pełnego przebiegu przy zmianie jednego obszaru). Bez niego — wszystkie.
    public static async Task Test(string? only = null)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Vatowiec.slnx"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Nie znaleziono Vatowiec.slnx.");
        // Fragment trafia do filtra dotnet test — tylko litery, cyfry, kropka i podkreślenie (bez składni filtra: & | ! ( ) =).
        if (only is not null && (only.Length == 0 || !only.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_')))
            throw new InvalidOperationException("Fragment nazwy testu: litery, cyfry, kropka albo podkreślenie (np. FakturaXlSqlTests).");
        // Testy z wycofaniem (rollback) i tworzące bazy firm korzystają z istniejącej, zmigrowanej bazy System.
        await using (var system = SystemContext(SystemDatabase))
            if ((await system.Database.GetPendingMigrationsAsync()).Any()) throw new InvalidOperationException("Najpierw wykonaj migrate-system.");
        await PrepareTests();
        try
        {
            var reportName = $"sql-integration-{Guid.NewGuid():N}.trx";
            var reportDirectory = Path.Combine(root.FullName, "TestResults");
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            // Wszystkie testy SQL (kategoria SqlIntegration); Personal jest wstrzymany (AGENTS.md). Próby na plikach właściciela
            // spoza repozytorium (OptionalLocalSample*, LocalSampleFact) uruchamia tylko właściciel ze zmienną — bez niej są pominięte.
            foreach (var argument in new[] { "test", "Vatowiec.slnx", "-c", "Debug", "--no-build",
                         "--filter", "Category=SqlIntegration&FullyQualifiedName!~Personal&FullyQualifiedName!~OptionalLocalSample" +
                             (only is null ? "" : "&FullyQualifiedName~" + only), "--logger", "console;verbosity=minimal",
                         "--logger", $"trx;LogFileName={reportName}", "--results-directory", reportDirectory })
                start.ArgumentList.Add(argument);
            start.Environment["DOTNET_ENVIRONMENT"] = "Development";
            start.Environment["VATOWIEC_DATABASE_PER_COMPANY_SQL"] = "1";
            start.Environment["VATOWIEC_DEMO_RESET_AUTHORIZED"] = "1";
            start.Environment["VATOWIEC_PRESERVED_VAT_SQL"] = "1";
            start.Environment["VATOWIEC_PROVISIONING_SQL"] = "1";
            start.Environment["ConnectionStrings__VatowiecSystemTest"] = Connection(TestDatabases[0]);
            start.Environment["ConnectionStrings__VatowiecCompanyATest"] = Connection(TestDatabases[1]);
            start.Environment["ConnectionStrings__VatowiecCompanyBTest"] = Connection(TestDatabases[2]);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Nie uruchomiono testów.");
            await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput()),
                process.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError()), process.WaitForExitAsync());
            var report = XDocument.Load(Path.Combine(reportDirectory, reportName));
            var counters = report.Descendants().Single(x => x.Name.LocalName == "Counters");
            var passed = (int?)counters.Attribute("passed") ?? 0;
            var total = (int?)counters.Attribute("total") ?? 0;
            var failed = (int?)counters.Attribute("failed") ?? 0;
            Console.WriteLine($"TRX: {total} testów SQL, {passed} zaliczonych, {failed} niezaliczonych, {total - passed - failed} pominiętych. {Path.Combine(reportDirectory, reportName)}");
            if (only is not null && total == 0)
                throw new InvalidOperationException($"Żaden test SQL nie pasuje do „{only}”.");
            if (process.ExitCode != 0 || passed == 0 || total != passed)
                throw new InvalidOperationException((only is null ? "Pełny przebieg SQL" : $"Przebieg SQL „{only}”") +
                    " musi mieć wszystkie testy zaliczone, bez pominięć; sprawdź TRX.");
            await CheckEmptyFixtures();
        }
        finally
        {
            await CleanupTests();
        }
    }

    private static async Task CheckEmptyFixtures()
    {
        await using var system = SystemContext(TestDatabases[0]);
        if (await system.Companies.AnyAsync() || await system.CompanyDatabases.AnyAsync() ||
            await system.CompanyAccesses.AnyAsync() || await system.UserSessions.AnyAsync() ||
            await system.ExchangeRates.AnyAsync() || await system.ExchangeRateOperations.AnyAsync())
            throw new InvalidOperationException("Testy pozostawiły firmy lub sesje w testowej bazie systemowej.");
        if (!(await system.Database.GetAppliedMigrationsAsync()).SequenceEqual(system.Database.GetMigrations()))
            throw new InvalidOperationException("Testy zmieniły historię testowej bazy systemowej.");
        foreach (var database in TestDatabases.Skip(1))
        {
            await using var company = CompanyContext(database, null);
            var left = new List<string>();
            if (await company.CompanyProfiles.IgnoreQueryFilters().AnyAsync()) left.Add("CompanyProfile");
            // Kontrahenta 0 (własna firma) zakłada migracja — jest w każdej świeżej bazie firmy, także po teście z wycofaniem.
            if (await company.Contractors.IgnoreQueryFilters().AnyAsync(x => x.Id != 0)) left.Add("Contractors");
            if (await company.ContractorChanges.IgnoreQueryFilters().AnyAsync()) left.Add("ContractorChanges");
            if (await company.ExternalVerifications.IgnoreQueryFilters().AnyAsync()) left.Add("ExternalVerifications");
            if (await company.DataPortConfigurations.IgnoreQueryFilters().AnyAsync()) left.Add("DataPortConfigurations");
            if (await company.CurrencyOperations.IgnoreQueryFilters().AnyAsync()) left.Add("CurrencyOperations");
            if (!(await company.Database.GetAppliedMigrationsAsync()).SequenceEqual(company.Database.GetMigrations())) left.Add("historia migracji");
            if (left.Count > 0)
                throw new InvalidOperationException($"Testy nie wycofały danych lub historii w {database}: {string.Join(", ", left)}.");
        }
        Console.WriteLine("Potwierdzono sprzątanie danych testowych w bazach testowych; historie migracji zachowane.");
    }

    private static async Task ShowSchema(DbContext context, string database, string[] expectedTables, string migrationSuffix)
    {
        await CheckOwnership(database);
        var applied = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        if (applied.Length == 0 || !applied[^1].EndsWith(migrationSuffix, StringComparison.Ordinal) ||
            (await context.Database.GetPendingMigrationsAsync()).Any() || context.Database.HasPendingModelChanges())
            throw new InvalidOperationException($"Niezgodna historia migracji w {database}.");
        await using var connection = new SqlConnection(Connection(database));
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            SELECT s.name + '.' + t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE t.is_ms_shipped = 0 ORDER BY s.name, t.name;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        if (!tables.Order().SequenceEqual(expectedTables.Order()))
            throw new InvalidOperationException($"Nieoczekiwane tabele w {database}.");
        Console.WriteLine($"{database}: {string.Join(", ", tables)}; migracje {string.Join(", ", applied)}.");
    }

    public static async Task Verify()
    {
        await using var system = SystemContext(SystemDatabase);
        await ShowSchema(system, SystemDatabase, ["core.Companies", "core.CompanyDatabases", "dbo.__EFMigrationsHistory",
            "security.Users", "security.Roles", "security.UserRoles", "security.UserClaims", "security.UserLogins",
            "security.UserTokens", "security.RoleClaims", "security.CompanyAccess", "security.UserSessions", "security.Installation", "security.GusConfiguration", "security.RegistryConfigurations", "audit.RegistryConfigurationChanges", "audit.UserAdministrationChanges", "security.PasswordPolicy", "audit.PasswordPolicyChanges", "security.UserPasswordHistory", "ref.TaxIdentifierSchemes", "security.TableViews", "audit.TableViewChanges", "ops.CompanyOperations", "ops.CompanyOperationEvents", "ops.CompanyBackups", "ops.BackupPolicy", "ops.CompanyBackupSchedules", "ops.BackupSettingChanges", "ops.BackupReminderSnoozes", "ops.DeletedCompanies", "ops.RestoreImportFiles", "security.ServerTlsConfiguration", "security.ServerTlsState", "audit.ServerTlsChanges", "ref.Currencies", "ref.ExchangeRates", "ops.ExchangeRateSync", "ops.ExchangeRateConflicts", "audit.ExchangeRateOperations", "ops.ServiceKeys", "ops.KsefSchedules"], "_KsefServiceKeys");
        if (await system.InstallationIdentities.CountAsync() != 1 || (await system.InstallationIdentities.SingleAsync()).Id == Guid.Empty)
            throw new InvalidOperationException("Brak trwałej identyfikacji instalacji.");
        // Firmy demonstracyjne A/B muszą istnieć; firmy utworzone z aplikacji (ADR-044) są dozwolone obok nich.
        var demoIds = DemoCompanies.Select(x => x.Id).ToArray();
        if (await system.Companies.CountAsync(x => demoIds.Contains(x.Id)) != 2 || await system.CompanyDatabases.CountAsync(x => demoIds.Contains(x.CompanyId)) != 2 ||
            await system.Companies.CountAsync() != await system.CompanyDatabases.CountAsync())
            throw new InvalidOperationException("Katalog musi zawierać obie firmy demonstracyjne, a każda firma dokładnie jedno wskazanie bazy.");
        var provisioned = await system.Companies.CountAsync(x => !demoIds.Contains(x.Id));
        if (provisioned > 0) Console.WriteLine($"  Firmy utworzone z aplikacji: {provisioned} (bez kontroli danych demonstracyjnych).");
        var now = DateTimeOffset.UtcNow;
        Console.WriteLine($"  Identity: użytkownicy={await system.Users.CountAsync()}, role={await system.Roles.CountAsync()}, przypisania={await system.CompanyAccesses.CountAsync()}, aktywne sesje={await system.UserSessions.CountAsync(x => x.RevokedAtUtc == null && x.ExpiresAtUtc > now)}.");
        foreach (var (id, _, database) in DemoCompanies)
        {
            var registration = await system.CompanyDatabases.SingleAsync(x => x.CompanyId == id);
            if (registration.ServerName != Server || registration.DatabaseName != database)
                throw new InvalidOperationException("Błędna lokalizacja firmy.");
            await using var company = CompanyContext(database, id);
            await ShowSchema(company, database, ["core.CompanyProfile", "core.Contractors", "core.ContractorTradeTerms", "core.ContractorCreditLimits", "ref.PaymentMethods", "core.ContractorAddresses", "core.ContractorContacts", "core.ContractorBankAccounts", "core.IdempotentOperations", "ref.AddressTypes", "audit.ContractorChanges", "audit.ExternalVerifications", "security.DataPortConfiguration", "ref.Currencies", "audit.CurrencyOperations", "dbo.__EFMigrationsHistory",
                "doc.Documents", "doc.DocumentKinds", "doc.NumberingSeries", "doc.NumberingCounters", "doc.DocumentLines", "doc.DocumentVatSummaries",
                "doc.DocumentParties", "doc.DocumentPartyRoles", "doc.DocumentRelations", "doc.DocumentRelationKinds", "doc.DocumentDescriptions",
                "doc.DocumentBankAccounts", "doc.DocumentPayments", "doc.DocumentSettlements", "doc.DocumentExchangeRates", "ref.DocumentDescriptionKinds",
                "ref.ExchangeRateKinds", "ref.VatRates", "ref.VatCategories", "ref.VatFaMappings", "ref.GtuCodes", "ref.ProcedureCodes",
                "ref.AccountingCategories", "core.Products", "core.ProductGroups", "audit.DocumentChanges",
                "doc.VatRegisterImports", "doc.VatRegisterEntries", "doc.VatRegisterAmounts", "doc.VatRegisterMarkers", "doc.VatRegisterImportContractors",
                "security.FakturaXlConfiguration", "doc.FakturaXlFetches", "doc.FakturaXlFetchDocuments", "doc.FakturaXlDocuments",
                "security.KsefConfiguration", "ksef.Downloads", "ksef.Invoices", "core.ContractorNames"], "_ContractorCodeOptional");
            var profile = await company.CompanyProfiles.IgnoreQueryFilters().SingleAsync();
            if (profile.CompanyId != id)
                throw new InvalidOperationException("Niezgodna tożsamość danych firmy.");
            Console.WriteLine($"  CompanyId={id}; profil=1; kontrahenci={await company.Contractors.CountAsync()}; NIP/REGON puste, dane fikcyjne.");
        }
    }

    public static async Task SeedUsers()
    {
        await CheckOwnership(SystemDatabase);
        var config = new ConfigurationBuilder().AddUserSecrets("vatowiec-api-development")
            .AddEnvironmentVariables().Build();
        var operatorName = config["DemoUsers:Operator:UserName"];
        var operatorPassword = config["DemoUsers:Operator:Password"];
        var readerName = config["DemoUsers:Reader:UserName"];
        var readerPassword = config["DemoUsers:Reader:Password"];
        if (new[] { operatorName, operatorPassword, readerName, readerPassword }.Any(string.IsNullOrWhiteSpace) ||
            string.Equals(operatorName, readerName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ustaw lokalnie odrębne DemoUsers:Operator/Reader:UserName i Password (user-secrets API lub zmienne środowiskowe).");
        await using var system = SystemContext(SystemDatabase);
        if ((await system.Database.GetPendingMigrationsAsync()).Any())
            throw new InvalidOperationException("Najpierw wykonaj migracje poleceniem initialize.");
        var services = new ServiceCollection().AddLogging().AddSingleton(system);
        services.AddVatowiecIdentity();
        await using var provider = services.BuildServiceProvider();
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var initializer = new DemoUserInitializer(system, users, roles);
        foreach (var (name, password, role) in new[]
                 { (operatorName!, operatorPassword!, "Operator"), (readerName!, readerPassword!, "Reader") })
        {
            var read = CompanyPermission.ViewProfile | CompanyPermission.ViewExchangeRates;
            var operatorA = read | CompanyPermission.ViewContractors | CompanyPermission.EditContractors |
                CompanyPermission.AcceptWarnings | CompanyPermission.VerifyRegistries | CompanyPermission.ManageCompanyIntegrations |
                CompanyPermission.ManageCurrencies;
            var access = role == "Operator"
                ? new Dictionary<Guid, CompanyPermission>
                {
                    [DemoCompanies[0].Id] = operatorA,
                    [DemoCompanies[1].Id] = read | CompanyPermission.ViewContractors
                }
                : new Dictionary<Guid, CompanyPermission> { [DemoCompanies[0].Id] = read };
            var created = await initializer.CreateIfMissing(name, password, role, access);
            Console.WriteLine(created ? $"Utworzono brakujące konto demonstracyjne: {name}." : $"Pominięto istniejące konto: {name}; hasło, role i uprawnienia bez zmian.");
        }
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(", ", result.Errors.Select(x => x.Code)));
    }

    public static async Task BackupSystem()
        => await Backup(SystemDatabase);

    public static async Task GrantInstallationAdministrator(string login)
    {
        await CheckOwnership(SystemDatabase);
        await using var system = SystemContext(SystemDatabase);
        await CheckKnownHistory(system);
        if ((await system.Database.GetPendingMigrationsAsync()).Any()) throw new InvalidOperationException("Najpierw wykonaj jawną migrację System.");
        var services = new ServiceCollection().AddLogging().AddSingleton(system);
        services.AddVatowiecIdentity();
        await using var provider = services.BuildServiceProvider();
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var user = await users.FindByNameAsync(login) ?? throw new InvalidOperationException("Nie znaleziono wskazanego istniejącego konta.");
        await using var transaction = await system.Database.BeginTransactionAsync();
        if (!await roles.RoleExistsAsync(InstallationRoles.Administrator))
            Ensure(await roles.CreateAsync(new IdentityRole<Guid>(InstallationRoles.Administrator) { Id = Guid.NewGuid() }));
        if (!await users.IsInRoleAsync(user, InstallationRoles.Administrator))
        {
            Ensure(await users.AddToRoleAsync(user, InstallationRoles.Administrator));
            Ensure(await users.UpdateSecurityStampAsync(user));
        }
        await transaction.CommitAsync();
        Console.WriteLine($"Nadano centralną rolę administratora instalacji kontu {user.UserName}. Zaloguj się ponownie. Uprawnienia firm bez zmian.");
    }

    private static async Task Backup(string database)
    {
        await CheckOwnership(database);
        var directory = (string?)await Scalar("master", "SELECT CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultBackupPath'));");
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("Brak jawnego katalogu backupów lokalnej instancji SQL.");
        var backup = Path.Combine(directory, $"{database}_before_contractors_{Guid.NewGuid():N}.bak");
        await Execute("master", $"BACKUP DATABASE {Identifier(database)} TO DISK = @path WITH COPY_ONLY, CHECKSUM;",
            new SqlParameter("@path", backup));
        await Execute("master", "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;", new SqlParameter("@path", backup));
        Console.WriteLine($"Backup {database} COPY_ONLY i VERIFYONLY z CHECKSUM: {backup}");
    }

    public static async Task MigrateContractors()
    {
        // Wyłącznie trzy konkretne lokalne bazy demonstracyjne. Nigdy API startup.
        foreach (var database in new[] { SystemDatabase }.Concat(DemoCompanies.Select(x => x.Database)))
            await CheckOwnership(database);
        await using (var system = SystemContext(SystemDatabase)) await CheckKnownHistory(system);
        foreach (var (id, _, database) in DemoCompanies)
        {
            await using var company = CompanyContext(database, id);
            await CheckKnownHistory(company);
            if ((await company.CompanyProfiles.IgnoreQueryFilters().SingleAsync()).CompanyId != id)
                throw new InvalidOperationException($"Obcy profil w {database}; odmowa migracji.");
        }
        foreach (var database in new[] { SystemDatabase }.Concat(DemoCompanies.Select(x => x.Database))) await Backup(database);
        await using (var system = SystemContext(SystemDatabase)) await system.Database.MigrateAsync();
        foreach (var (id, _, database) in DemoCompanies)
        {
            await using var company = CompanyContext(database, id);
            await company.Database.MigrateAsync();
        }
        await Verify();
    }

    private static async Task CheckKnownHistory(DbContext context)
    {
        var applied = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        var known = context.Database.GetMigrations().ToArray();
        if (applied.Length == 0 || !applied.SequenceEqual(known.Take(applied.Length)))
            throw new InvalidOperationException("Nieznana historia migracji. Przerwano przed zmianą schematów.");
    }

    public static async Task MigrateSystem()
    {
        await CheckOwnership(SystemDatabase);
        await using var system = SystemContext(SystemDatabase);
        await CheckKnownHistory(system);
        await system.Database.MigrateAsync();
        await Verify();
    }
}
