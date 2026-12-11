using System.Net;
using System.Net.Http.Json;
using System.Text;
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

            var pdf = Encoding.ASCII.GetBytes("%PDF-1.4 fikcyjne UPO");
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

    [Fact]
    public void FileStoreNames_AreReservedForCompanies_AndBoundToTheCompanyDatabase()
    {
        Assert.Equal("Vatowiec_Tenjin_Pliki_2026", CompanyDatabaseNames.FileStore("Vatowiec_Tenjin", 2026));
        Assert.True(CompanyDatabaseNames.IsFileStore("Vatowiec_Tenjin_Pliki_2026", "Vatowiec_Tenjin"));
        Assert.False(CompanyDatabaseNames.IsFileStore("Vatowiec_Tenjin_Pliki_2026", "Vatowiec_Ten"));
        Assert.False(CompanyDatabaseNames.IsFileStore("Vatowiec_Tenjin_Pliki_26", "Vatowiec_Tenjin"));
        // Firma nie może dostać nazwy bazy w kształcie bazy plików innej firmy.
        Assert.False(CompanyDatabaseNames.IsCompanyDatabase(CompanyDatabaseNames.FromCompanyName("Tenjin Pliki 2026")));
        Assert.Throws<ArgumentOutOfRangeException>(() => CompanyDatabaseNames.FileStore("Vatowiec_Tenjin", 1999));
    }

    private static async Task DropFileStore(string database, Guid companyId)
    {
        if (!await DatabaseExists(database)) return;
        var marker = await Scalar<string>(database, "SELECT CONVERT(nvarchar(128), value) FROM sys.extended_properties WHERE class = 0 AND name = N'Vatowiec.CompanyId'");
        if (marker != companyId.ToString("D") || !database.Contains(CompanyDatabaseNames.FileStoreSuffix, StringComparison.Ordinal)) return;
        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
        await Execute("master", $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];");
    }

    // Fikcyjny plik JPK_V7M(3): nagłówek, podmiot i część deklaracyjna (P_39, P_51), bez ewidencji.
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
