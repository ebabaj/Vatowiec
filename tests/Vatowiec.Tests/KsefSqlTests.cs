using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Operations;

namespace Vatowiec.Tests;

// ADR-055: usługa Operations pobiera z KSeF do skrzynki firmy — harmonogram, punkty kontrolne,
// brak ponownego zapisu tych samych faktur, „Pobierz teraz” i błędy. Atrapa KSeF, transakcje wycofywane.
[Trait("Category", "SqlIntegration")]
[Collection("LocalSql")]
public sealed class KsefSqlTests
{
    private static readonly DateTimeOffset Start = new(2099, 5, 10, 12, 0, 0, TimeSpan.Zero);
    private const string DatedToken = "20990501-EC-0000000000-0000000000-00|nip-0000000000|exp-20990801|token-fikcyjny";

    [SqlServerFact]
    public async Task Sync_DownloadsOnlyNewInvoicesFromCheckpointAndHonoursSchedule()
    {
        var keys = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        await using var s = await Open(SqlFixtureDatabases.System, "ConnectionStrings__VatowiecSystemTest");
        await using var a = await Open(SqlFixtureDatabases.CompanyA, "ConnectionStrings__VatowiecCompanyATest");
        try
        {
            var id = Guid.NewGuid();
            var clock = new Clock { Now = Start };
            var store = KsefTests.Store(keys);
            await using var system = s.System();
            system.Companies.Add(new Company(id, "Firma testowa KSeF"));
            await system.SaveChangesAsync();
            system.CompanyDatabases.Add(new CompanyDatabaseRegistration(id, @"localhost\SQLEXPRESS", SqlFixtureDatabases.CompanyA, "LocalWindows"));
            system.KsefSchedules.Add(new KsefSchedule { CompanyId = id, NextRunAtUtc = Start });
            await system.SaveChangesAsync();
            await using (var company = a.Company(id))
            {
                company.CompanyProfiles.Add(new CompanyProfile(id, "Firma testowa — dane fikcyjne", "PL4444444444"));
                company.KsefConfigurations.Add(new KsefConfiguration
                {
                    Environment = KsefEnvironments.Test,
                    IsEnabled = true,
                    DownloadFrom = new DateOnly(2099, 5, 1),
                    ProtectedToken = KsefTokenSeal.Seal(new ServiceKey { PublicKey = store.PublicKey }, DatedToken)
                });
                await company.SaveChangesAsync();
            }
            var hwm = Start.AddMinutes(-4);
            var fake = new FakeClient();
            fake.Packages[KsefRoles.Seller] = new([(Meta("01"), Xml("01")), (Meta("02"), Xml("02"))], false, null, hwm);
            fake.Packages[KsefRoles.Buyer] = new([(Meta("03"), Xml("03"))], false, null, hwm);
            var service = new KsefSyncService(system, null!, fake, store, clock, NullLogger<KsefSyncService>.Instance)
            {
                CompanyFactory = (_, companyId) => a.Company(companyId)
            };

            Assert.Equal(1, await service.RunDue(default));
            Assert.Equal((KsefEnvironments.Test, KsefTests.CompanyNip, DatedToken), fake.Login);
            Assert.Equal(KsefSync.Start(null, new DateOnly(2099, 5, 1)), fake.Calls[0].From);
            await using (var company = a.Company(id))
            {
                Assert.Equal(3, await company.KsefInvoices.CountAsync());
                Assert.Equal(2, await company.KsefInvoices.CountAsync(x => x.Role == KsefRoles.Seller));
                var download = await company.KsefDownloads.SingleAsync();
                Assert.Equal((KsefDownloadStatus.Done, KsefDownloadTriggers.Schedule, 2, 1), (download.Status, download.Trigger, download.SalesCount, download.CostsCount));
                var config = await company.KsefConfigurations.SingleAsync();
                Assert.Equal((hwm, hwm), (config.SalesCheckpointUtc, config.CostsCheckpointUtc));
                Assert.Equal(Start.AddMinutes(60), config.NextRunAtUtc);
                Assert.Equal(new DateOnly(2099, 8, 1), config.TokenValidTo); // token zapisany bez daty — uzupełnia ją pobranie
                Assert.Equal("<Faktura>01</Faktura>", System.Text.Encoding.UTF8.GetString((await company.KsefInvoices.SingleAsync(x => x.KsefNumber.EndsWith("-01"))).Content!));
            }
            Assert.Equal(Start.AddMinutes(60), (await system.KsefSchedules.AsNoTracking().SingleAsync(x => x.CompanyId == id)).NextRunAtUtc);

            // ADR-099: zapisany certyfikat ma pierwszeństwo przed tokenem, a nieważny daje komunikat zamiast cichego przejścia na token.
            using (var own = KsefCertificateTests.Create(true))
            using (var file = KsefCertificateFile.Read(own.RawData, KsefCertificateTests.Key(own, null), null, DateTimeOffset.UtcNow))
            await using (var company = a.Company(id))
            {
                var config = await company.KsefConfigurations.SingleAsync();
                config.ProtectedCertificate = KsefTokenSeal.SealLarge(new ServiceKey { PublicKey = store.PublicKey }, file.Pack());
                config.CertificateValidToUtc = Start.AddDays(1);
                await KsefLogin.Open(company, config, fake, store, clock, default);
                Assert.Equal(own.Subject, fake.CertificateLogin);
                config.CertificateValidToUtc = Start;
                Assert.Equal("ksef_certificate_expired", (await Assert.ThrowsAsync<KsefException>(() => KsefLogin.Open(company, config, fake, store, clock, default))).Code);
                config.CertificateValidToUtc = Start.AddDays(1); config.ProtectedCertificate[^1] ^= 1;
                Assert.Equal("ksef_certificate_unreadable", (await Assert.ThrowsAsync<KsefException>(() => KsefLogin.Open(company, config, fake, store, clock, default))).Code);
            }

            clock.Now = Start.AddMinutes(30); // przed terminem — nic się nie dzieje
            Assert.Equal(0, await service.RunDue(default));

            clock.Now = Start.AddMinutes(61);
            fake.Calls.Clear();
            var hwm2 = clock.Now.AddMinutes(-2);
            fake.Packages[KsefRoles.Seller] = new([(Meta("02"), Xml("02")), (Meta("04"), Xml("04"))], false, null, hwm2); // 02 na styku okien
            fake.Packages.Remove(KsefRoles.Buyer); // brak nowych kosztów powyżej punktu kontrolnego
            Assert.Equal(1, await service.RunDue(default));
            Assert.Equal(hwm, fake.Calls.Single(x => x.Role == KsefRoles.Seller).From);
            await using (var company = a.Company(id))
            {
                Assert.Equal(4, await company.KsefInvoices.CountAsync());
                var second = await company.KsefDownloads.OrderBy(x => x.Id).LastAsync();
                Assert.Equal((1, 0), (second.SalesCount, second.CostsCount));
                var config = await company.KsefConfigurations.SingleAsync();
                Assert.Equal((hwm2, hwm), (config.SalesCheckpointUtc, config.CostsCheckpointUtc));

                // „Pobierz teraz” przy wyłączonym harmonogramie: wykonane, potem firma wypada z harmonogramu.
                config.IsEnabled = false;
                company.KsefDownloads.Add(new KsefDownload { Trigger = KsefDownloadTriggers.Manual, Status = KsefDownloadStatus.Requested, RequestedAtUtc = clock.Now, ActorName = "tester" });
                await company.SaveChangesAsync();
            }
            (await system.KsefSchedules.SingleAsync(x => x.CompanyId == id)).NextRunAtUtc = clock.Now;
            await system.SaveChangesAsync();
            fake.LoginError = new KsefException("ksef_auth_450", "KSeF odrzucił token: Token poza okresem ważności.");
            Assert.Equal(1, await service.RunDue(default));
            await using (var company = a.Company(id))
            {
                var manual = await company.KsefDownloads.OrderBy(x => x.Id).LastAsync();
                Assert.Equal((KsefDownloadTriggers.Manual, KsefDownloadStatus.Failed, "ksef_auth_450"), (manual.Trigger, manual.Status, manual.ErrorCode));
                Assert.Contains("poza okresem", manual.ErrorText);
                Assert.Null((await company.KsefConfigurations.SingleAsync()).NextRunAtUtc);
            }
            Assert.Null((await system.KsefSchedules.AsNoTracking().SingleAsync(x => x.CompanyId == id)).NextRunAtUtc);
            Assert.Equal(KsefTokenSeal.KeyId(store.PublicKey), (await system.ServiceKeys.AsNoTracking().SingleAsync()).KeyId);
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    // Stabilizacja 2 (scenariusze 1, 9, 10): uszkodzona paczka w drugim oknie i nieoczekiwany błąd programu kończą pobranie
    // stanem Failed z kodem; zapisane okno (faktury + punkt kontrolny) zostaje, a pobranie pozostawione w stanie Running
    // po awarii usługi zostaje zamknięte i nie blokuje „Pobierz teraz”. Następne pobranie wznawia od punktu kontrolnego.
    [SqlServerFact]
    public async Task Sync_RecordsPartialFailureClosesInterruptedDownloadAndResumesFromCheckpoint()
    {
        var keys = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        await using var s = await Open(SqlFixtureDatabases.System, "ConnectionStrings__VatowiecSystemTest");
        await using var a = await Open(SqlFixtureDatabases.CompanyA, "ConnectionStrings__VatowiecCompanyATest");
        try
        {
            var id = Guid.NewGuid();
            var clock = new Clock { Now = Start };
            var store = KsefTests.Store(keys);
            await using var system = s.System();
            system.Companies.Add(new Company(id, "Firma testowa KSeF — awarie"));
            await system.SaveChangesAsync();
            system.CompanyDatabases.Add(new CompanyDatabaseRegistration(id, @"localhost\SQLEXPRESS", SqlFixtureDatabases.CompanyA, "LocalWindows"));
            system.KsefSchedules.Add(new KsefSchedule { CompanyId = id, NextRunAtUtc = Start });
            await system.SaveChangesAsync();
            await using (var company = a.Company(id))
            {
                company.CompanyProfiles.Add(new CompanyProfile(id, "Firma testowa — dane fikcyjne", "PL4444444444"));
                company.KsefConfigurations.Add(new KsefConfiguration
                {
                    Environment = KsefEnvironments.Test,
                    IsEnabled = true,
                    DownloadFrom = new DateOnly(2099, 5, 1),
                    ProtectedToken = KsefTokenSeal.Seal(new ServiceKey { PublicKey = store.PublicKey }, "token-fikcyjny")
                });
                // Pozostałość po awarii usługi: pobranie w stanie Running od dwóch godzin.
                company.KsefDownloads.Add(new KsefDownload { Status = KsefDownloadStatus.Running, RequestedAtUtc = Start.AddHours(-2), StartedAtUtc = Start.AddHours(-2) });
                await company.SaveChangesAsync();
            }
            var hwm = Start.AddMinutes(-4);
            var fake = new FakeClient { ExportError = role => role == KsefRoles.Buyer ? new InvalidDataException() : null };
            fake.Packages[KsefRoles.Seller] = new([(Meta("11"), Xml("11")), (Meta("12"), Xml("12"))], false, null, hwm);
            fake.Packages[KsefRoles.Buyer] = new([(Meta("13"), Xml("13"))], false, null, hwm);
            var service = new KsefSyncService(system, null!, fake, store, clock, NullLogger<KsefSyncService>.Instance)
            {
                CompanyFactory = (_, companyId) => a.Company(companyId)
            };

            Assert.Equal(1, await service.RunDue(default));
            await using (var company = a.Company(id))
            {
                var rows = await company.KsefDownloads.OrderBy(x => x.Id).ToArrayAsync();
                Assert.Equal((KsefDownloadStatus.Failed, "ksef_interrupted"), (rows[0].Status, rows[0].ErrorCode));
                Assert.Equal(Start, rows[0].FinishedAtUtc);
                Assert.Equal((KsefDownloadStatus.Failed, "ksef_package_invalid", 2, (int?)null), (rows[1].Status, rows[1].ErrorCode, rows[1].SalesCount, rows[1].CostsCount));
                Assert.Equal(2, await company.KsefInvoices.CountAsync());
                var config = await company.KsefConfigurations.SingleAsync();
                Assert.Equal((hwm, (DateTimeOffset?)null), (config.SalesCheckpointUtc, config.CostsCheckpointUtc));
                Assert.Equal(Start.AddMinutes(60), config.NextRunAtUtc);
                Assert.False(await company.KsefDownloads.AnyAsync(x => x.Status == KsefDownloadStatus.Running));
            }

            // Błąd programu (nieoczekiwany wyjątek) — także zamknięty stanem Failed, z kodem bez treści wyjątku.
            clock.Now = Start.AddMinutes(61);
            fake.ExportError = role => role == KsefRoles.Buyer ? new InvalidOperationException("C:\\serwer\\dane podatnika") : null;
            Assert.Equal(1, await service.RunDue(default));
            await using (var company = a.Company(id))
            {
                var last = await company.KsefDownloads.OrderBy(x => x.Id).LastAsync();
                Assert.Equal((KsefDownloadStatus.Failed, "ksef_unexpected", 0), (last.Status, last.ErrorCode, last.SalesCount));
                Assert.DoesNotContain("dane podatnika", last.ErrorText);
            }

            // Po usunięciu przyczyny: sprzedaż od zapisanego punktu kontrolnego, koszty od początku — bez duplikatów.
            clock.Now = Start.AddMinutes(122);
            fake.ExportError = null;
            fake.Calls.Clear();
            Assert.Equal(1, await service.RunDue(default));
            Assert.Equal(hwm, fake.Calls.Single(x => x.Role == KsefRoles.Seller).From);
            await using (var company = a.Company(id))
            {
                var last = await company.KsefDownloads.OrderBy(x => x.Id).LastAsync();
                Assert.Equal((KsefDownloadStatus.Done, 0, 1), (last.Status, last.SalesCount, last.CostsCount));
                Assert.Equal(3, await company.KsefInvoices.CountAsync());
                Assert.Equal((hwm, hwm), ((await company.KsefConfigurations.SingleAsync()).SalesCheckpointUtc, (await company.KsefConfigurations.SingleAsync()).CostsCheckpointUtc));
            }
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    // Przegląd 2026-12-24. D1: usługa wróciła szybko po awarii przy wyłączonym automacie — firma zostaje w harmonogramie, dopóki
    // przerwane pobranie nie zostanie zamknięte. D2: firma chwilowo nieaktywna nie traci automatycznego pobierania.
    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sync_KeepsScheduleForInterruptedDownloadAndInactiveCompany(bool interrupted)
    {
        var keys = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        await using var s = await Open(SqlFixtureDatabases.System, "ConnectionStrings__VatowiecSystemTest");
        await using var a = await Open(SqlFixtureDatabases.CompanyA, "ConnectionStrings__VatowiecCompanyATest");
        try
        {
            var id = Guid.NewGuid();
            var clock = new Clock { Now = Start };
            var store = KsefTests.Store(keys);
            await using var system = s.System();
            var row = new Company(id, "Firma testowa KSeF — harmonogram");
            system.Companies.Add(row);
            await system.SaveChangesAsync();
            system.CompanyDatabases.Add(new CompanyDatabaseRegistration(id, @"localhost\SQLEXPRESS", SqlFixtureDatabases.CompanyA, "LocalWindows"));
            system.KsefSchedules.Add(new KsefSchedule { CompanyId = id, NextRunAtUtc = Start });
            await system.SaveChangesAsync();
            await using (var company = a.Company(id))
            {
                company.CompanyProfiles.Add(new CompanyProfile(id, "Firma testowa — dane fikcyjne", "PL4444444444"));
                company.KsefConfigurations.Add(new KsefConfiguration
                {
                    Environment = KsefEnvironments.Test,
                    IsEnabled = !interrupted,
                    DownloadFrom = new DateOnly(2099, 5, 1),
                    ProtectedToken = KsefTokenSeal.Seal(new ServiceKey { PublicKey = store.PublicKey }, "token-fikcyjny")
                });
                if (interrupted)
                    company.KsefDownloads.Add(new KsefDownload { Trigger = KsefDownloadTriggers.Manual, Status = KsefDownloadStatus.Running, RequestedAtUtc = Start.AddMinutes(-11), StartedAtUtc = Start.AddMinutes(-10), ActorName = "tester" });
                await company.SaveChangesAsync();
            }
            var service = new KsefSyncService(system, null!, new FakeClient(), store, clock, NullLogger<KsefSyncService>.Instance)
            {
                CompanyFactory = (_, companyId) => a.Company(companyId)
            };
            if (!interrupted)
            {
                row.Deactivate();
                await system.SaveChangesAsync();
                await service.RunDue(default);
                Assert.True((await system.KsefSchedules.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == id))?.NextRunAtUtc > Start, "Harmonogram nieaktywnej firmy usunięty.");
                return;
            }
            await service.RunDue(default);
            var next = (await system.KsefSchedules.AsNoTracking().SingleAsync(x => x.CompanyId == id)).NextRunAtUtc;
            Assert.True(next is not null, "Firma wypadła z harmonogramu, a pobranie zostało w toku.");
            clock.Now = next!.Value;
            await service.RunDue(default);
            await using (var company = a.Company(id))
                Assert.Equal((KsefDownloadStatus.Failed, "ksef_interrupted"), await company.KsefDownloads.Select(x => ValueTuple.Create(x.Status, x.ErrorCode)).SingleAsync());
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    private static KsefMetadata Meta(string suffix) => KsefTests.Metadata($"5555555555-20990105-0123456789AB-{suffix}", $"FV {suffix}/2099");
    private static byte[] Xml(string suffix) => System.Text.Encoding.UTF8.GetBytes($"<Faktura>{suffix}</Faktura>");

    private sealed class FakeClient : IKsefClient
    {
        public Dictionary<string, KsefPackageResult> Packages { get; } = [];
        public List<(string Role, DateTimeOffset From, DateTimeOffset? To)> Calls { get; } = [];
        public (string, string, string)? Login { get; private set; }
        public Exception? LoginError { get; set; }
        public Func<string, Exception?>? ExportError { get; set; }

        public Task<KsefSession> Authenticate(string environment, string nip, string token, CancellationToken ct)
        {
            if (LoginError is { } error) throw error;
            Login = (environment, nip, token);
            return Task.FromResult(new KsefSession(environment, "access-fikcyjny"));
        }

        public string? CertificateLogin { get; private set; }
        public Task<KsefSession> Authenticate(string environment, string nip, System.Security.Cryptography.X509Certificates.X509Certificate2 certificate, CancellationToken ct)
        {
            Assert.True(certificate.HasPrivateKey);
            CertificateLogin = certificate.Subject;
            return Task.FromResult(new KsefSession(environment, "access-fikcyjny"));
        }

        public Task<KsefPackageResult?> Export(KsefSession session, string role, DateTimeOffset from, DateTimeOffset? to, CancellationToken ct)
        {
            Calls.Add((role, from, to));
            if (ExportError?.Invoke(role) is { } error) throw error;
            return Task.FromResult(Packages.GetValueOrDefault(role));
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static async Task<Session> Open(string database, string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        Assert.False(string.IsNullOrWhiteSpace(value), $"Wymagana konfiguracja {variable}.");
        var builder = new SqlConnectionStringBuilder(value);
        Assert.Equal(@"localhost\SQLEXPRESS", builder.DataSource, ignoreCase: true);
        Assert.Equal(database, builder.InitialCatalog);
        if (database == SqlFixtureDatabases.System) DatabaseConnectionPolicy.ValidateSystem(value, true);
        else DatabaseConnectionPolicy.ValidateCompany(value!, true);
        var connection = new SqlConnection(value);
        await connection.OpenAsync();
        return new Session(connection, (SqlTransaction)await connection.BeginTransactionAsync());
    }

    private sealed class Session(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
    {
        public CompanyDbContext Company(Guid id)
        {
            var context = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(connection).Options, new CompanyContext(id));
            context.Database.UseTransaction(transaction);
            return context;
        }

        public SystemDbContext System()
        {
            var context = new SystemDbContext(new DbContextOptionsBuilder<SystemDbContext>().UseSqlServer(connection).Options);
            context.Database.UseTransaction(transaction);
            return context;
        }

        public async ValueTask DisposeAsync()
        {
            try { if (transaction.Connection is not null) await transaction.RollbackAsync(); }
            finally { await transaction.DisposeAsync(); await connection.DisposeAsync(); }
        }
    }
}
