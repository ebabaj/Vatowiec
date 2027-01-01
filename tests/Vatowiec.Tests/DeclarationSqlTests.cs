using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-072/073: tabela deklaracji i roczna baza plików. Tworzy własną firmę i jej bazę plików na localhost\SQLEXPRESS
// i usuwa je po teście (tylko bazy ze znacznikami tej firmy). Zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DeclarationSqlTests
{
    [ProvisioningSqlFact]
    public async Task Declaration_FromFile_CreatesYearFileStoreThroughOperations_AndKeepsHistory()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna deklaracji " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var route = $"/api/v1/companies/{provision.CompanyId:D}/declarations";
            var xml = Encoding.UTF8.GetBytes(Jpk);
            var request = new DeclarationAddRequest(Guid.NewGuid(), "JPK_V7M_2026-10.xml", Convert.ToBase64String(xml), @"C:\Raporty\JPK\JPK_V7M_2026-10.xml",
                "KOMPUTER", true, null, "ABC123", null);

            // Brak bazy plików roku: API zleca jej założenie usłudze Operations i prosi o ponowienie.
            using (var pending = await client.PostAsJsonAsync(route, request))
            {
                Assert.Equal(HttpStatusCode.Conflict, pending.StatusCode);
                Assert.Contains("file_store_pending", await pending.Content.ReadAsStringAsync());
            }
            using (var again = await client.PostAsJsonAsync(route, request)) Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.False(await DatabaseExists(fileStore)); // API niczego nie tworzy w SQL Server.
            await using (var db = tx.Context())
            {
                var operation = Assert.Single(await db.CompanyOperations.AsNoTracking().Where(x => x.Kind == CompanyOperationKinds.FileStore &&
                    x.CompanyId == provision.CompanyId).ToArrayAsync()); // Jedno zlecenie mimo dwóch prób.
                Assert.Equal(fileStore, operation.DatabaseName);
                Assert.True(await Executor(db, clock, "worker").RunNext(default));
                var done = await db.CompanyOperations.AsNoTracking().SingleAsync(x => x.Id == operation.Id);
                Assert.Equal((CompanyOperationStatuses.Completed, (string?)null), (done.Status, done.LastErrorCode));
            }
            Assert.True(await DatabaseExists(fileStore));
            Assert.Equal(1, await Scalar(provision.DatabaseName, $"SELECT COUNT(*) FROM core.FileStores WHERE [Year] = 2026 AND DatabaseName = N'{fileStore}'"));

            using var created = await client.PostAsJsonAsync(route, request);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var row = (await created.Content.ReadFromJsonAsync<DeclarationResponse>())!;
            Assert.Equal(("JPK_V7M", 202610, (byte?)1, "JPK_V7M/2026/10/1", DeclarationStatuses.Sent, true, true),
                (row.FormCode, row.Period, row.Purpose, row.DocumentNumber, row.Status, row.IsExternal, row.FileAvailable));
            Assert.Equal((150m, 0m, 0m, 20m, "1271", "ABC123"), (row.TaxDue, row.Surplus, row.CarryForward, row.PreviousSurplus, row.TaxOfficeCode, row.ReferenceNumber));
            Assert.Equal(1, await Scalar(fileStore, "SELECT COUNT(*) FROM files.Files"));
            using (var replay = await client.PostAsJsonAsync(route, request))
            {
                Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
                Assert.Equal(row.Id, (await replay.Content.ReadFromJsonAsync<DeclarationResponse>())!.Id);
            }
            using (var duplicate = await client.PostAsJsonAsync(route, request with { OperationId = Guid.NewGuid() }))
            {
                Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
                Assert.Contains("declaration_duplicate", await duplicate.Content.ReadAsStringAsync());
            }

            // Edycja w komórce: konflikt tylko, gdy ktoś zmienił to samo pole.
            using (var conflict = await client.PatchAsJsonAsync($"{route}/{row.Id}/fields", new DeclarationFieldRequest("Status", "Przyjęty", "Created")))
                Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            using (var accepted = await client.PatchAsJsonAsync($"{route}/{row.Id}/fields", new DeclarationFieldRequest("Status", "Przyjęty", "Sent")))
            {
                Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
                row = (await accepted.Content.ReadFromJsonAsync<DeclarationResponse>())!;
                Assert.Equal(DeclarationStatuses.Accepted, row.Status);
            }
            using (var date = await client.PatchAsJsonAsync($"{route}/{row.Id}/fields", new DeclarationFieldRequest("UpoReceiptDate", "2026-11-24 13:40", null)))
            {
                Assert.Equal(HttpStatusCode.OK, date.StatusCode);
                row = (await date.Content.ReadFromJsonAsync<DeclarationResponse>())!;
                Assert.Equal(new DateTimeOffset(2026, 11, 24, 13, 40, 0, TimeSpan.FromHours(1)), row.UpoReceiptDate);
            }

            // Serwer przyjmuje UPO tylko jako PDF albo XML o zwykłej nazwie, a jako położenie pliku tylko pełną ścieżkę XML.
            var pdf = Encoding.ASCII.GetBytes("%PDF-1.4 fikcyjne UPO");
            var wrong = new List<string>();
            foreach (var (kind, name, body) in new[] { ("UpoPdf", "UPO.exe", pdf), ("UpoPdf", @"..\UPO.pdf", pdf), ("UpoPdf", @"C:\Raporty\UPO.pdf", pdf), ("UpoPdf", "UPO.pdf", Encoding.ASCII.GetBytes("MZ")),
                ("UpoXml", "UPO.pdf", Encoding.UTF8.GetBytes("<UPO/>")), ("UpoXml", "UPO.xml", Encoding.UTF8.GetBytes("to nie XML")) })
            {
                using var refused = await client.PostAsJsonAsync($"{route}/{row.Id}/upo", new DeclarationUpoRequest(kind, name, Convert.ToBase64String(body), row.RowVersion));
                if (refused.StatusCode != HttpStatusCode.BadRequest) wrong.Add(name);
            }
            foreach (var path in new[] { @"C:\Raporty\program.exe", @"C:\Raporty\..\JPK.xml", "JPK.xml" })
            {
                using var refused = await client.PatchAsJsonAsync($"{route}/{row.Id}/fields", new DeclarationFieldRequest("FilePath", path, row.FilePath));
                if (refused.StatusCode != HttpStatusCode.BadRequest) wrong.Add(path);
            }
            Assert.Empty(wrong);
            using (var upo = await client.PostAsJsonAsync($"{route}/{row.Id}/upo", new DeclarationUpoRequest("UpoPdf", "UPO.pdf", Convert.ToBase64String(pdf), row.RowVersion)))
            {
                Assert.Equal(HttpStatusCode.OK, upo.StatusCode);
                row = (await upo.Content.ReadFromJsonAsync<DeclarationResponse>())!;
                Assert.Equal("UPO.pdf", row.UpoPdfFileName);
            }
            var file = (await client.GetFromJsonAsync<DeclarationFileResponse>($"{route}/{row.Id}/files/Xml"))!;
            Assert.Equal(xml, Convert.FromBase64String(file.ContentBase64));
            Assert.Equal(pdf, Convert.FromBase64String((await client.GetFromJsonAsync<DeclarationFileResponse>($"{route}/{row.Id}/files/UpoPdf"))!.ContentBase64));
            Assert.Equal(2, await Scalar(fileStore, "SELECT COUNT(*) FROM files.Files"));
            await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => Execute(fileStore, "UPDATE files.Files SET FileName = N'x'")); // Plik niezmienny.

            // Wysłanej deklaracji nie usuwa się; niewysłaną tak — z wpisem w historii.
            using (var sent = await client.DeleteAsync($"{route}/{row.Id}?rowVersion={Uri.EscapeDataString(row.RowVersion)}"))
                Assert.Equal(HttpStatusCode.Conflict, sent.StatusCode);
            using (var draft = await client.PatchAsJsonAsync($"{route}/{row.Id}/fields", new DeclarationFieldRequest("Status", "Created", "Accepted")))
                row = (await draft.Content.ReadFromJsonAsync<DeclarationResponse>())!;
            using (var removed = await client.DeleteAsync($"{route}/{row.Id}?rowVersion={Uri.EscapeDataString(row.RowVersion)}"))
                Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            Assert.Empty((await client.GetFromJsonAsync<DeclarationResponse[]>(route))!);
            Assert.Equal(6, await Scalar(provision.DatabaseName, "SELECT COUNT(*) FROM audit.DocumentChanges WHERE RecordType = 'Declaration'"));
        }
        finally
        {
            await DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    // ADR-074: usługa Operations pyta bramkę JPK (atrapa) o deklaracje z numerem referencyjnym: najpierw „trwa weryfikacja”,
    // potem UPO zgodne z plikiem → status „Przyjęty”, UPO w bazie plików, dane UPO w wierszu. UPO innego pliku nie jest przyjmowane.
    [ProvisioningSqlFact]
    public async Task GatewaySync_SavesMatchingUpo_AndRejectsUpoOfAnotherFile()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var admin = await Account(scope.ServiceProvider, true, "Fixture!1a-" + Guid.NewGuid().ToString("N"));
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna bramki " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            Vatowiec.Core.Infrastructure.Persistence.CompanyDbContext Company() => new(
                new DbContextOptionsBuilder<Vatowiec.Core.Infrastructure.Persistence.CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options,
                new Vatowiec.Core.Application.CompanyContext(provision.CompanyId));
            var actor = new Vatowiec.Core.Infrastructure.Persistence.DeclarationActor(admin.Id, Guid.NewGuid(), admin.UserName!, "test");
            var xml = Encoding.UTF8.GetBytes(Jpk);
            var other = Encoding.UTF8.GetBytes(Jpk.Replace("<tns:Miesiac>10</tns:Miesiac>", "<tns:Miesiac>11</tns:Miesiac>", StringComparison.Ordinal));
            async Task<DeclarationResponse> Add(byte[] content, string reference)
            {
                await using var db = tx.Context();
                await using var data = Company();
                var service = new Vatowiec.Core.Infrastructure.Persistence.DeclarationService(data,
                    new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFileStorage(data, db, provision.CompanyId, clock), clock);
                return (await service.Add(new DeclarationAddRequest(Guid.NewGuid(), "JPK.xml", Convert.ToBase64String(content), null, null, true, null, reference, null), actor, default)).Result;
            }
            await Assert.ThrowsAsync<Vatowiec.Core.Infrastructure.Persistence.Files.FileStorePendingException>(() => Add(xml, "ref1"));
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var first = await Add(xml, "ref1");
            var second = await Add(other, "ref2");

            var replies = new Queue<Vatowiec.Core.Application.JpkGatewayStatus>([
                new(120, "Sesja została poprawnie zakończona. Trwa weryfikacja dokumentu", "ref1", null, null),
                new(200, "Przetwarzanie dokumentu zakończone poprawnie. Wygenerowano UPO", "ref2", null, JpkGatewayTests.Upo("ref2", xml)), // UPO innego pliku
                new(200, "Przetwarzanie dokumentu zakończone poprawnie. Wygenerowano UPO", "ref1", null, JpkGatewayTests.Upo("ref1", xml))]);
            var asked = new List<string>();
            var gateway = new JpkSubmissionSqlTests.FakeGateway((reference) => { asked.Add(reference); return replies.Dequeue(); });
            async Task<int> Sync()
            {
                await using var db = tx.Context();
                var registration = await db.CompanyDatabases.AsNoTracking().SingleAsync(x => x.CompanyId == provision.CompanyId);
                var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["OperationsConnections:LocalWindows"] = Local }).Build();
                var service = new Vatowiec.Operations.JpkGatewaySyncService(db, new Vatowiec.Operations.OperationsConnections(configuration,
                    new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = "Development" }), gateway, clock, configuration,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<Vatowiec.Operations.JpkGatewaySyncService>.Instance)
                { CompanyFactory = _ => Company() };
                return await service.RunCompany(registration, Guid.NewGuid(), default);
            }

            Assert.Equal(2, await Sync()); // ref1 → 120, ref2 → UPO innego pliku
            Assert.Equal(["ref1", "ref2"], asked);
            await using (var data = Company())
            {
                var a = await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == first.Id);
                Assert.Equal((DeclarationStatuses.Processing, 120, (byte[]?)null), (a.Status, a.GatewayStatusCode, a.UpoSha256));
                var b = await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == second.Id);
                Assert.Equal((DeclarationStatuses.Sent, 200, (byte[]?)null), (b.Status, b.GatewayStatusCode, b.UpoSha256));
                Assert.Contains("innego pliku", b.GatewayStatusText);
            }
            Assert.Equal(0, await Sync()); // za wcześnie na ponowienie; ref2 zakończone
            clock.Advance(TimeSpan.FromMinutes(3));
            Assert.Equal(1, await Sync());
            Assert.Equal(["ref1", "ref2", "ref1"], asked);

            // Przegląd 98c977d, R11: UPO dołączone ręcznie nie może dotyczyć innej deklaracji ani zastąpić dowodu z bramki.
            async Task<string> Attach(int id, string upo)
            {
                await using var db = tx.Context();
                await using var data = Company();
                var service = new Vatowiec.Core.Infrastructure.Persistence.DeclarationService(data,
                    new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFileStorage(data, db, provision.CompanyId, clock), clock);
                var version = Convert.ToBase64String((await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == id)).RowVersion);
                try { return (await service.AttachUpo(id, new("UpoXml", "UPO.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(upo)), version), actor, default)).UpoFileName!; }
                catch (Vatowiec.Core.Infrastructure.Persistence.DeclarationException error) { return error.Code; }
            }
            Assert.Equal("validation_failed", await Attach(second.Id, "<JPK/>"));
            Assert.Equal("upo_mismatch", await Attach(second.Id, JpkGatewayTests.Upo("ref1", other)));
            Assert.Equal("upo_mismatch", await Attach(second.Id, JpkGatewayTests.Upo("ref2", xml)));
            Assert.Equal("UPO.xml", await Attach(second.Id, JpkGatewayTests.Upo("ref2", other)));
            Assert.Equal("upo_confirmed", await Attach(first.Id, JpkGatewayTests.Upo("ref1", xml, accepted: false)));

            // Dane UPO z bramki i jego numer się nie zmieniają; UPO dołączone ręcznie do innego numeru odłącza dopiero zgoda użytkownika.
            async Task<(string Result, string? Token)> Write(int id, string field, string? value, string? seen, string? agreement = null)
            {
                await using var db = tx.Context();
                await using var data = Company();
                var service = new Vatowiec.Core.Infrastructure.Persistence.DeclarationService(data,
                    new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFileStorage(data, db, provision.CompanyId, clock), clock);
                try { await service.UpdateField(id, new(field, value, seen, agreement), actor, default); return ("OK", null); }
                catch (Vatowiec.Core.Infrastructure.Persistence.DeclarationException error) { return (error.Code, null); }
                catch (Vatowiec.Core.Infrastructure.Documents.DocumentConfirmationException asked) { return (asked.Confirmation.Questions.Single().Code, asked.Confirmation.Token); }
            }
            Assert.Equal("upo_confirmed", (await Write(first.Id, DeclarationFields.UpoReferenceNumber, null, "ref1")).Result);
            Assert.Equal("upo_confirmed", (await Write(first.Id, DeclarationFields.ReferenceNumber, "ref9", "ref1")).Result);
            var other9 = await Write(second.Id, DeclarationFields.ReferenceNumber, "ref9", "ref2");
            Assert.Equal("upo_other_number", other9.Result);
            await using (var data = Company())
                Assert.Equal(("ref2", "UPO.xml"), await data.Declarations.AsNoTracking().Where(x => x.Id == second.Id).Select(x => ValueTuple.Create(x.ReferenceNumber, x.UpoFileName)).SingleAsync());
            Assert.Equal("OK", (await Write(second.Id, DeclarationFields.ReferenceNumber, "ref9", "ref2", other9.Token)).Result);
            await using (var data = Company())
            {
                var changed = await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == second.Id);
                Assert.Equal(("ref9", null, null, (int?)null), (changed.ReferenceNumber, changed.UpoSha256, changed.UpoFileName, changed.GatewayStatusCode));
                Assert.Contains(await Vatowiec.Core.Infrastructure.Persistence.DeclarationService.GatewayPending(data, clock.GetUtcNow(), TimeSpan.Zero, default), x => x.Id == second.Id);
            }
            // Powrót do właściwego numeru: UPO dołącza się od nowa, a zgodny numer nie wymaga pytania.
            Assert.Equal("OK", (await Write(second.Id, DeclarationFields.ReferenceNumber, null, "ref9")).Result);
            Assert.Equal("UPO.xml", await Attach(second.Id, JpkGatewayTests.Upo("ref2", other)));
            Assert.Equal("OK", (await Write(second.Id, DeclarationFields.ReferenceNumber, "ref2", null)).Result);
            await using (var data = Company())
            {
                var a = await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == first.Id);
                Assert.Equal((DeclarationStatuses.Accepted, 200, "ref1", "1271", "UPO_ref1.xml"), (a.Status, a.GatewayStatusCode, a.UpoReferenceNumber, a.UpoTaxOfficeCode, a.UpoFileName));
                Assert.Equal(new DateTimeOffset(2026, 11, 24, 13, 40, 5, TimeSpan.FromHours(1)), a.UpoReceiptDate?.AddTicks(-(a.UpoReceiptDate.Value.Ticks % TimeSpan.TicksPerSecond)));
                Assert.Equal(Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(xml)), a.UpoDocumentHash);
                Assert.NotNull(a.UpoSha256);
                Assert.True(await data.DocumentChanges.AnyAsync(x => x.RecordType == "Declaration" && x.RecordId == a.Id && x.ActorId == Vatowiec.Operations.JpkGatewaySyncService.ActorId));
            }
            Assert.Equal(4, await Scalar(fileStore, "SELECT COUNT(*) FROM files.Files")); // dwa pliki JPK, UPO z bramki i UPO dołączone wyżej
            clock.Advance(TimeSpan.FromMinutes(3));
            Assert.Equal(0, await Sync()); // wszystko zakończone — bramka nie jest pytana
            Assert.Equal(3, asked.Count);

            // Stabilizacja 2 (scenariusze 3 i 4): bramka odrzuca zapytanie o jeden numer (HTTP 400) — zapis przy tej deklaracji,
            // kolejna deklaracja sprawdzana dalej (kolejka nie stoi). Bramka niedostępna — jedno zapytanie w obiegu, bez zapisu.
            var third = await Add(Encoding.UTF8.GetBytes(Jpk.Replace("<tns:Miesiac>10</tns:Miesiac>", "<tns:Miesiac>09</tns:Miesiac>", StringComparison.Ordinal)), "ref3");
            var fourth = await Add(Encoding.UTF8.GetBytes(Jpk.Replace("<tns:Miesiac>10</tns:Miesiac>", "<tns:Miesiac>08</tns:Miesiac>", StringComparison.Ordinal)), "ref4");
            asked.Clear();
            gateway = new JpkSubmissionSqlTests.FakeGateway(reference =>
            {
                asked.Add(reference);
                return reference == "ref3"
                    ? throw new Vatowiec.Core.Infrastructure.Integrations.JpkGatewayRejectedException(null, "Bramka MF odrzuciła zapytanie o status tego numeru referencyjnego (HTTP 400).")
                    : new(120, "Sesja została poprawnie zakończona. Trwa weryfikacja dokumentu", reference, null, null);
            });
            Assert.Equal(2, await Sync());
            Assert.Equal(["ref3", "ref4"], asked);
            await using (var data = Company())
            {
                var c = await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == third.Id);
                Assert.Equal((DeclarationStatuses.Sent, (int?)null), (c.Status, c.GatewayStatusCode));
                Assert.Contains("HTTP 400", c.GatewayStatusText);
                Assert.Equal(clock.GetUtcNow(), c.GatewayCheckedAtUtc);
                Assert.Equal(DeclarationStatuses.Processing, (await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == fourth.Id)).Status);
            }
            clock.Advance(TimeSpan.FromMinutes(3));
            asked.Clear();
            gateway = new JpkSubmissionSqlTests.FakeGateway(reference => { asked.Add(reference); throw new Vatowiec.Core.Infrastructure.Integrations.JpkGatewayException("Bramka JPK: HTTP 500."); });
            Assert.Equal(0, await Sync());
            Assert.Single(asked); // bez odpytywania kolejnych numerów niedostępnej bramki
            await using (var data = Company())
                Assert.Contains("HTTP 400", (await data.Declarations.AsNoTracking().SingleAsync(x => x.Id == third.Id)).GatewayStatusText);
        }
        finally
        {
            await DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    [Fact]
    public void FileStoreNames_AreReservedForCompanies_AndBoundToTheCompanyDatabase()
    {
        Assert.Equal("Vatowiec_Przyklad_Pliki_2026", CompanyDatabaseNames.FileStore("Vatowiec_Przyklad", 2026));
        Assert.True(CompanyDatabaseNames.IsFileStore("Vatowiec_Przyklad_Pliki_2026", "Vatowiec_Przyklad"));
        Assert.False(CompanyDatabaseNames.IsFileStore("Vatowiec_Przyklad_Pliki_2026", "Vatowiec_Przyk"));
        Assert.False(CompanyDatabaseNames.IsFileStore("Vatowiec_Przyklad_Pliki_26", "Vatowiec_Przyklad"));
        // Firma nie może dostać nazwy bazy w kształcie bazy plików innej firmy.
        Assert.False(CompanyDatabaseNames.IsCompanyDatabase(CompanyDatabaseNames.FromCompanyName("Przyklad Pliki 2026")));
        Assert.Throws<ArgumentOutOfRangeException>(() => CompanyDatabaseNames.FileStore("Vatowiec_Przyklad", 1999));
    }

    internal static async Task DropFileStore(string database, Guid companyId)
    {
        if (!await DatabaseExists(database)) return;
        var marker = await Scalar<string>(database, "SELECT CONVERT(nvarchar(128), value) FROM sys.extended_properties WHERE class = 0 AND name = N'Vatowiec.CompanyId'");
        if (marker != companyId.ToString("D") || !database.Contains(CompanyDatabaseNames.FileStoreSuffix, StringComparison.Ordinal)) return;
        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
        await Execute("master", $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];");
    }

    // Fikcyjny plik JPK_V7M(3): nagłówek, podmiot i część deklaracyjna (P_39, P_51), bez ewidencji.
    // Plik trafia do bazy plików roku deklaracji, a nie roku, w którym działa test.
    internal const int JpkYear = 2026;
    internal const string Jpk = """
        <?xml version="1.0" encoding="UTF-8"?>
        <tns:JPK xmlns:tns="http://crd.gov.pl/wzor/2025/12/19/14090/">
          <tns:Naglowek>
            <tns:KodFormularza kodSystemowy="JPK_V7M (3)" wersjaSchemy="1-0E">JPK_VAT</tns:KodFormularza>
            <tns:WariantFormularza>3</tns:WariantFormularza>
            <tns:DataWytworzeniaJPK>2026-11-24T13:37:57</tns:DataWytworzeniaJPK>
            <tns:NazwaSystemu>Program testowy</tns:NazwaSystemu>
            <tns:CelZlozenia poz="P_7">1</tns:CelZlozenia>
            <tns:KodUrzedu>1271</tns:KodUrzedu>
            <tns:Rok>2026</tns:Rok>
            <tns:Miesiac>10</tns:Miesiac>
          </tns:Naglowek>
          <tns:Podmiot1 rola="Podatnik"><tns:OsobaNiefizyczna><tns:NIP>1111111111</tns:NIP><tns:PelnaNazwa>Firma fikcyjna</tns:PelnaNazwa></tns:OsobaNiefizyczna></tns:Podmiot1>
          <tns:Deklaracja>
            <tns:Naglowek><tns:KodFormularzaDekl>VAT-7</tns:KodFormularzaDekl><tns:WariantFormularzaDekl>23</tns:WariantFormularzaDekl></tns:Naglowek>
            <tns:PozycjeSzczegolowe><tns:P_38>170</tns:P_38><tns:P_39>20</tns:P_39><tns:P_48>20</tns:P_48><tns:P_51>150</tns:P_51><tns:P_53>0</tns:P_53><tns:P_62>0</tns:P_62></tns:PozycjeSzczegolowe>
            <tns:Pouczenia>1</tns:Pouczenia>
          </tns:Deklaracja>
        </tns:JPK>
        """;
}
