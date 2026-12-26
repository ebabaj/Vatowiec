using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Operations;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-099 §4: wysyłka faktur do KSeF od ustawienia firmy do numeru w dokumencie. API i usługa Operations na jednej, wycofywanej transakcji;
// KSeF — wyłącznie atrapa, dane fikcyjne.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class KsefSubmissionApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) => new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Shift { get; set; }
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Shift;
    }

    [PreservedVatSqlFact]
    public async Task Sending_FromCompanySwitchToKsefNumber_NeverSendsTwice()
    {
        var keys = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        try
        {
            using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
            var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-ksef-send-" + Guid.NewGuid().ToString("N") };
            Assert.True((await users.CreateAsync(owner, password)).Succeeded);
            system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
                CompanyPermission.ViewContractors | CompanyPermission.ManageCompanyIntegrations));
            var store = KsefTests.Store(keys);
            await system.ServiceKeys.Where(x => x.Purpose == ServiceKey.KsefToken).ExecuteDeleteAsync();
            system.ServiceKeys.Add(new ServiceKey { PublicKey = store.PublicKey, KeyId = KsefTokenSeal.KeyId(store.PublicKey), CreatedAtUtc = DateTimeOffset.UtcNow });
            await system.SaveChangesAsync();

            using var db = factory.Create("", A);
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            await db.KsefConfigurations.ExecuteDeleteAsync();
            await db.CompanyProfiles.ExecuteUpdateAsync(u => u.SetProperty(x => x.Nip, KsefTests.CompanyNip));
            var own = await db.Contractors.AsTracking().SingleAsync(x => x.Id == Contractor.OwnCompanyId);
            own.SetIdentifiers(KsefTests.CompanyNip, null, null);
            if (!await db.ContractorAddresses.AnyAsync(x => x.ContractorId == Contractor.OwnCompanyId && x.AddressTypeId == 1))
                db.ContractorAddresses.Add(new ContractorAddress(Contractor.OwnCompanyId, 1) { Street = "Fikcyjna", BuildingNo = "1", PostalCode = "00-001", City = "Warszawa", CountryCode = "PL" });
            var buyer = new Contractor("KSEFSEND-NABYWCA", "Nabywca fikcyjny", "PL", "2222222222", null);
            db.Contractors.Add(buyer);
            await db.SaveChangesAsync();
            db.ContractorAddresses.Add(new ContractorAddress(buyer.Id, 1) { Street = "Polna", BuildingNo = "2", PostalCode = "00-002", City = "Kraków", CountryCode = "PL" });
            await db.SaveChangesAsync();
            var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
            var kr = await db.VatCategories.Where(x => x.Code == "KR").Select(x => x.Id).SingleAsync();
            var rate23 = await db.VatRates.Where(x => x.Code == "23").Select(x => x.Id).SingleAsync();
            var roles = await db.DocumentPartyRoles.ToDictionaryAsync(x => x.Code, x => x.Id);
            var today = PolishTime.Date(DateTimeOffset.UtcNow);

            using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
            await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
            var root = $"/api/v1/companies/{A}";
            async Task<(HttpStatusCode Status, string Body)> Call(HttpMethod method, string path, object? body = null)
            {
                using var response = await client.SendAsync(new HttpRequestMessage(method, root + path) { Content = body is null ? null : JsonContent.Create(body, body.GetType()) });
                return (response.StatusCode, await response.Content.ReadAsStringAsync());
            }
            async Task<T> Ok<T>(HttpMethod method, string path, object? body = null)
            {
                var (status, text) = await Call(method, path, body);
                Assert.True((int)status is >= 200 and < 300, $"{status}: {text}");
                return JsonSerializer.Deserialize<T>(text, Web)!;
            }
            async Task<int> Invoice(string number, DateOnly? issued = null, string kind = "FS", decimal vat = 23m) => (await Ok<DocumentResponse>(HttpMethod.Post, "/documents", new DocumentWriteRequest(new DocumentData(
                new DocumentHeaderData(kinds[kind], CurrencyCode: "PLN", AuthorContractorId: kind == "FS" ? Contractor.OwnCompanyId : buyer.Id, IssueDate: issued ?? today, Number: number, SaleDate: issued ?? today, TotalAmount: 123m),
                Lines: [new(1, Name: "Usługa fikcyjna", Quantity: 1m, UnitPriceNet: 100m, VatCategoryId: kr, VatRateId: rate23, NetAmount: 100m, VatAmount: vat)],
                VatSummaries: [new(kr, rate23, 100m, vat)],
                Parties: [new(roles["Seller"], kind == "FS" ? Contractor.OwnCompanyId : buyer.Id), new(roles["Buyer"], kind == "FS" ? buyer.Id : Contractor.OwnCompanyId)]), OperationId: Guid.NewGuid()))).Id;
            Task<KsefSendPreview> Preview(params int[] ids) => Ok<KsefSendPreview>(HttpMethod.Post, "/ksef/submissions/preview", ids);
            async Task<KsefSendPreview> Send(params int[] ids)
            {
                var checkedRows = await Preview(ids);
                return await Ok<KsefSendPreview>(HttpMethod.Post, "/ksef/submissions", new KsefSendRequest([.. checkedRows.Rows.Select(x => new KsefSendItem(x.DocumentId, x.RowVersion))], checkedRows.Environment));
            }
            async Task<KsefSubmissionItem> State(int id) => Assert.Single(await Ok<KsefSubmissionItem[]>(HttpMethod.Get, $"/ksef/submissions/state?ids={id}"));

            var sale = await Invoice("KSEFSEND 1/2026"); var purchase = await Invoice("KSEFSEND 2/2026", kind: "FZ");

            // Domyślnie wyłączona: bez polecenia na liście, bez sprawdzania i bez zlecenia.
            var settings = await Ok<KsefSettingsResponse>(HttpMethod.Get, "/integrations/ksef");
            Assert.False(settings.SendingEnabled);
            Assert.False((await Ok<DocumentLookups>(HttpMethod.Get, "/document-lookups")).KsefSending);
            var preview = await Preview(sale);
            Assert.Contains("wyłączona", preview.Problem); Assert.Empty(preview.Rows);
            Assert.Contains("ksef_sending_unavailable", (await Call(HttpMethod.Post, "/ksef/submissions", new KsefSendRequest([new(sale, "AAAAAAAAAAE=")], "Production"))).Body);
            settings = await Ok<KsefSettingsResponse>(HttpMethod.Put, "/integrations/ksef",
                new SaveKsefSettingsRequest(KsefEnvironments.Production, null, 60, false, null, settings.RowVersion) { SendingEnabled = true });
            Assert.True(settings.SendingEnabled);
            Assert.Contains("nie ma certyfikatu ani tokenu", (await Preview(sale)).Problem);
            // Zapis bez tego pola (starszy klient) niczego nie włącza ani nie wyłącza.
            settings = await Ok<KsefSettingsResponse>(HttpMethod.Put, "/integrations/ksef", new SaveKsefSettingsRequest(KsefEnvironments.Production, "token-fikcyjny", 60, false, null, settings.RowVersion));
            Assert.True(settings.SendingEnabled);
            Assert.True((await Ok<DocumentLookups>(HttpMethod.Get, "/document-lookups")).KsefSending);

            // Sprawdzenie: powód przy każdej fakturze, której nie da się wysłać; ostrzeżenie nie blokuje.
            var (old, future, gap) = (await Invoice("KSEFSEND 3/2026", today.AddDays(-3)), await Invoice("KSEFSEND 4/2026", today.AddDays(2)), await Invoice("KSEFSEND 5/2026", vat: 22m));
            var empty = (await Ok<DocumentResponse>(HttpMethod.Post, "/documents", new DocumentWriteRequest(new DocumentData(new DocumentHeaderData(kinds["FS"], IssueDate: today)), OperationId: Guid.NewGuid()))).Id;
            preview = await Preview(sale, purchase, old, future, gap, empty, int.MaxValue);
            KsefSendRow Row(int id) => preview.Rows.Single(x => x.DocumentId == id);
            Assert.Null(preview.Problem);
            Assert.Equal((null, "Nabywca fikcyjny", 0), (Row(sale).Problem, Row(sale).Counterparty, Row(sale).Warnings.Length));
            Assert.Contains("faktury sprzedaży", Row(purchase).Problem);
            Assert.Null(Row(old).Problem); Assert.Contains("offline", Assert.Single(Row(old).Warnings));
            Assert.Contains("późniejsza", Row(future).Problem);
            Assert.Null(Row(gap).Problem); Assert.Contains("różni się", Assert.Single(Row(gap).Warnings));
            Assert.StartsWith("Brakuje danych", Row(empty).Problem);
            Assert.Contains("Nie znaleziono", Row(int.MaxValue).Problem);

            // Zlecenie; drugie zlecenie tej samej faktury i zmiana jej treści są odrzucane.
            var created = await Send(sale);
            Assert.Equal((KsefSubmissionStatus.Ready, true), (created.Rows[0].Submission!.Status, created.Rows[0].Submission!.IsActive));
            Assert.Contains("już wysyłana", Assert.Single((await Send(sale)).Rows).Problem);
            Assert.Equal(1, await db.KsefSubmissions.CountAsync(x => x.DocumentId == sale));
            var document = await Ok<DocumentResponse>(HttpMethod.Get, $"/documents/{sale}");
            var changed = new DocumentWriteRequest(document.Data with { Header = document.Data.Header with { Number = "KSEFSEND 1/ZMIANA" } }, document.RowVersion);
            Assert.Contains("document_sending", (await Call(HttpMethod.Put, $"/documents/{sale}", changed)).Body);
            Assert.Equal(HttpStatusCode.Conflict, (await Call(HttpMethod.Delete, $"/documents/{sale}?rowVersion={Uri.EscapeDataString(document.RowVersion)}")).Status);

            // Usługa: numer KSeF w dokumencie, faktura w skrzynce, UPO czeka na bazę plików.
            var clock = new Clock();
            var fake = new FakeKsef();
            var service = new KsefSubmissionService(central.Context(), null!, fake, fake, store, clock, new ConfigurationBuilder().Build(), NullLogger<KsefSubmissionService>.Instance)
            { CompanyFactory = _ => factory.Create("", A), QuickChecks = 1, QuickDelay = TimeSpan.Zero };
            var registration = await system.CompanyDatabases.AsNoTracking().SingleAsync(x => x.CompanyId == A);
            var issuer = await system.InstallationIdentities.Select(x => x.Id).SingleAsync();
            Task<int> Work() => service.RunCompany(registration, issuer, default);

            Assert.Equal(1, await Work());
            var state = await State(sale);
            Assert.Equal((KsefSubmissionStatus.Accepted, fake.Number(1), null), (state.Status, state.KsefNumber, state.StatusText));
            Assert.Equal((KsefEnvironments.Production, KsefTests.CompanyNip, "token-fikcyjny"), fake.Login);
            document = await Ok<DocumentResponse>(HttpMethod.Get, $"/documents/{sale}");
            Assert.Equal((fake.Number(1), "KSEFSEND 1/2026"), (document.Data.Header.KsefNumber, document.Data.Header.Number));
            var inbox = await db.KsefInvoices.SingleAsync(x => x.KsefNumber == fake.Number(1));
            Assert.Equal((KsefRoles.Seller, (int?)sale, (int?)null, "KSEFSEND 1/2026", 123m, true), (inbox.Role, inbox.DocumentId, inbox.DownloadId, inbox.InvoiceNumber, inbox.GrossAmount, inbox.HashMatches));
            Assert.Equal(inbox.Content, Assert.Single(fake.Sent));
            Assert.Contains("numer KSeF", Assert.Single((await Preview(sale)).Rows).Problem);
            Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "KsefSubmission" && x.AfterJson!.Contains("Accepted")));

            // Odpowiedź zginęła: faktura nie jest wysyłana drugi raz, dopóki nie wiadomo, co się z nią stało.
            fake.Lose = true;
            Assert.Null(Assert.Single((await Send(old)).Rows).Problem);
            await Work();
            state = await State(old);
            Assert.Equal((KsefSubmissionStatus.Sending, false), (state.Status, state.CanClose));
            Assert.Contains("Nie wiadomo", state.StatusText);
            clock.Shift = TimeSpan.FromMinutes(3); await Work();
            Assert.Equal((KsefSubmissionStatus.Sending, 2), ((await State(old)).Status, fake.Sent.Count));
            Assert.Contains("już wysyłana", Assert.Single((await Preview(old)).Rows).Problem);
            clock.Shift = TimeSpan.FromMinutes(12); await Work();
            state = await State(old);
            Assert.Equal((KsefSubmissionStatus.Failed, 2), (state.Status, fake.Sent.Count));
            Assert.Contains("wysłać ją ponownie", state.StatusText);
            Assert.Null(Assert.Single((await Preview(old)).Rows).Problem);

            // Odpowiedź zginęła, ale faktura jest w KSeF: rozpoznana po skrócie pliku, bez drugiej wysyłki.
            await Send(old); clock.Shift = default; await Work();
            fake.Found = [new(fake.Number(9), KsefSending.Hash(fake.Sent[^1]), DateTimeOffset.UtcNow)];
            clock.Shift = TimeSpan.FromMinutes(3); await Work();
            Assert.Equal((KsefSubmissionStatus.Accepted, 3), ((await State(old)).Status, fake.Sent.Count));
            Assert.Equal(fake.Number(9), (await Ok<DocumentResponse>(HttpMethod.Get, $"/documents/{old}")).Data.Header.KsefNumber);

            // Odrzucona: powód z KSeF, dokument da się poprawić i wysłać ponownie.
            (fake.Lose, fake.Found, fake.Code) = (false, [], 430); clock.Shift = default;
            await Send(gap); await Work();
            state = await State(gap);
            Assert.Equal((KsefSubmissionStatus.Rejected, 430), (state.Status, state.StatusCode!.Value));
            Assert.Contains("Powód fikcyjny", state.StatusText);
            Assert.Null((await Ok<DocumentResponse>(HttpMethod.Get, $"/documents/{gap}")).Data.Header.KsefNumber);
            document = await Ok<DocumentResponse>(HttpMethod.Get, $"/documents/{gap}");
            Assert.Equal(HttpStatusCode.OK, (await Call(HttpMethod.Put, $"/documents/{gap}", new DocumentWriteRequest(document.Data with { Header = document.Data.Header with { Notes = "poprawiona" } }, document.RowVersion))).Status);

            // Wyłączenie wysyłki przed wysłaniem: zlecenie nie wychodzi; czekające można też anulować.
            fake.Code = 200;
            var waiting = Assert.Single((await Send(gap)).Rows).Submission!;
            Assert.True(waiting.CanClose);
            Assert.Equal(KsefSubmissionStatus.Cancelled, (await Ok<KsefSubmissionItem>(HttpMethod.Post, $"/ksef/submissions/{waiting.Id}/close", new KsefCloseSubmissionRequest(null))).Status);
            Assert.Contains("ksef_submission_finished", (await Call(HttpMethod.Post, $"/ksef/submissions/{waiting.Id}/close", new KsefCloseSubmissionRequest(null))).Body);
            await Send(gap);
            settings = await Ok<KsefSettingsResponse>(HttpMethod.Get, "/integrations/ksef");
            settings = await Ok<KsefSettingsResponse>(HttpMethod.Put, "/integrations/ksef",
                new SaveKsefSettingsRequest(KsefEnvironments.Test, null, 60, false, null, settings.RowVersion) { SendingEnabled = false });
            var sent = fake.Sent.Count;
            await Work();
            Assert.Equal((KsefSubmissionStatus.Failed, sent), ((await State(gap)).Status, fake.Sent.Count));

            // Środowisko do prób: przyjęta faktura nie zmienia dokumentu ani skrzynki.
            settings = await Ok<KsefSettingsResponse>(HttpMethod.Put, "/integrations/ksef",
                new SaveKsefSettingsRequest(KsefEnvironments.Test, "token-fikcyjny", 60, false, null, settings.RowVersion) { SendingEnabled = true });
            preview = await Preview(gap);
            Assert.Contains("do prób", Assert.Single(preview.Notes));
            Assert.Contains("ksef_environment_changed", (await Call(HttpMethod.Post, "/ksef/submissions", new KsefSendRequest([new(gap, Row(gap).RowVersion)], KsefEnvironments.Production))).Body);
            await Send(gap); await Work();
            state = await State(gap);
            Assert.Equal((KsefSubmissionStatus.Accepted, KsefEnvironments.Test), (state.Status, state.Environment));
            Assert.Null((await Ok<DocumentResponse>(HttpMethod.Get, $"/documents/{gap}")).Data.Header.KsefNumber);
            Assert.False(await db.KsefInvoices.AnyAsync(x => x.KsefNumber == state.KsefNumber));
            Assert.Null(Assert.Single((await Preview(gap)).Rows).Problem);

            // Lista dokumentów pokazuje stan wysyłki; UPO jeszcze nie ma.
            var listed = await Ok<DocumentListItem[]>(HttpMethod.Post, "/documents/search", new DocumentSearchRequest(Text: "KSEFSEND"));
            Assert.Equal(("przyjęta", null), (listed.Single(x => x.Id == sale).KsefSubmission, listed.Single(x => x.Id == purchase).KsefSubmission));
            Assert.Equal(KsefText.Submission("Accepted", "Test"), listed.Single(x => x.Id == gap).KsefSubmission);
            Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Get, $"/ksef/submissions/{state.Id}/upo")).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Get, "/ksef/submissions/state?ids=1,x")).Status);
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    // Atrapa KSeF: jedna sesja, kolejne numery; Lose — plik dotarł do atrapy, ale odpowiedź zginęła.
    private sealed class FakeKsef : IKsefClient, IKsefSendingClient
    {
        public List<byte[]> Sent { get; } = [];
        public bool Lose { get; set; }
        public int Code { get; set; } = 200;
        public IReadOnlyList<KsefFoundInvoice> Found { get; set; } = [];
        public (string, string, string)? Login { get; private set; }
        public string Number(int n) => $"4444444444-20261226-0123456789AB-{n:00}";

        public Task<KsefSession> Authenticate(string environment, string nip, string token, CancellationToken ct)
        {
            Login = (environment, nip, token);
            return Task.FromResult(new KsefSession(environment, "access-fikcyjny"));
        }
        public Task<KsefSession> Authenticate(string environment, string nip, System.Security.Cryptography.X509Certificates.X509Certificate2 certificate, CancellationToken ct) => throw new NotSupportedException();
        public Task<KsefPackageResult?> Export(KsefSession session, string role, DateTimeOffset from, DateTimeOffset? to, CancellationToken ct) => throw new NotSupportedException();

        public Task<KsefSendingSession> OpenSession(KsefSession session, CancellationToken ct) => Task.FromResult(new KsefSendingSession($"SES-{Sent.Count}", new byte[32], new byte[16]));
        public Task<string> SendInvoice(KsefSession session, KsefSendingSession sending, byte[] invoice, CancellationToken ct)
        {
            Sent.Add(invoice);
            return Lose ? throw new HttpRequestException("połączenie zerwane") : Task.FromResult($"INV-{Sent.Count}");
        }
        public Task CloseSession(KsefSession session, string sessionReference, CancellationToken ct) => Task.CompletedTask;
        public Task<KsefInvoiceState> InvoiceState(KsefSession session, string sessionReference, string invoiceReference, CancellationToken ct) => Task.FromResult(new KsefInvoiceState(invoiceReference, Code,
            Code == 200 ? "Sukces" : "Powód fikcyjny", Code == 200 ? Number(Sent.Count) : null, DateTimeOffset.UtcNow, KsefSending.Hash(Sent[^1]), null));
        public Task<KsefInvoiceState?> FindInSession(KsefSession session, string sessionReference, string hash, CancellationToken ct) => Task.FromResult<KsefInvoiceState?>(null);
        public Task<IReadOnlyList<KsefFoundInvoice>> FindSales(KsefSession session, string invoiceNumber, DateTimeOffset from, CancellationToken ct) => Task.FromResult(Found);
        public Task<byte[]> Upo(KsefSession session, string sessionReference, string invoiceReference, CancellationToken ct) => Task.FromResult("<UPO/>"u8.ToArray());
    }
}
