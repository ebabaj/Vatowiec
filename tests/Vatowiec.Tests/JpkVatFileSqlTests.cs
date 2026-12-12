using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-075: generator JPK_V7M na fikcyjnej firmie (własna baza firmy i baza plików 2026 na localhost\SQLEXPRESS, usuwane
// po teście): podgląd, pouczenia, wytworzenie z Lp. wierszy, ponowienie, zastąpienie niewysłanego pliku, utrwalenie
// numeru KSeF przy statusie „Przyjęty” i korekta z odsyłaczem. Zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class JpkVatFileSqlTests
{
    private const string KsefNumber = "1234563218-20260310-ABCDEF123456-01";

    [ProvisioningSqlFact]
    public async Task Generate_ReplaceUnsent_PersistKsefOnAcceptance_AndCorrect()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna JPK " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var company = provision.DatabaseName;
            // Parametry firmy (ADR-067) i Podmiot1: fikcyjny NIP, osoba niefizyczna, kontakt „Dla JPK”.
            await Execute(company, "UPDATE core.CompanyProfile SET VatTaxOfficeCode = '1271', JpkVatForm = 1;" +
                "UPDATE core.Contractors SET TaxId = '1234563218', LegalFormId = NULL WHERE Id = 0;" +
                "INSERT INTO core.ContractorContacts (ContractorId, Name, PositionId, Email) VALUES (0, N'Biuro', 2, N'biuro@example.com');");
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var root = $"/api/v1/companies/{provision.CompanyId:D}";

            var kr = await Scalar(company, "SELECT Id FROM ref.VatCategories WHERE Code = 'KR'");
            var rate = await Scalar(company, "SELECT Id FROM ref.VatRates WHERE Code = '23'");
            var fs = await Scalar(company, "SELECT Id FROM doc.DocumentKinds WHERE Symbol = 'FS'");
            var line = new DocumentLineData(LineNumber: 1, Name: "Usługa", VatCategoryId: kr, VatRateId: rate, NetAmount: 100, VatAmount: 23);
            var data = new DocumentData(new DocumentHeaderData(fs, KsefNumber: KsefNumber, Number: "FIX-JPK/1", IssueDate: new(2026, 10, 5),
                SaleDate: new(2026, 10, 5), AuthorContractorId: Contractor.OwnCompanyId), Lines: [line], VatSummaries: [new(kr, rate, 100, 23)]);
            using (var created = await client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid())))
            {
                Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
                var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>())!;
                var register = root + $"/documents/{document.Id}/vat-register";
                var proposal = (await (await client.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest())).Content.ReadFromJsonAsync<VatEntryProposal>())!;
                Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries))).StatusCode);
            }
            var entryId = await Scalar(company, "SELECT Id FROM doc.VatRegisterEntries");

            // Podgląd: złożenie, wiersz sprzedaży i deklaracja z ewidencji.
            var request = new JpkVatFileRequest(202610, true, true, null, false);
            var preview = await Preview(client, root, request);
            Assert.True(preview.Errors.Length == 0, string.Join(Environment.NewLine, preview.Errors));
            Assert.Equal(("JPK_V7M", (byte)1, true, 1, 0, 23m), (preview.Form, preview.Purpose, preview.DeclarationAllowed, preview.SaleRows, preview.PurchaseRows, preview.OutputTax));
            Assert.Equal([("P_19", 100L), ("P_20", 23L), ("P_37", 100L), ("P_38", 23L), ("P_51", 23L)],
                preview.Declaration.Where(x => x.Amount != 0).Select(x => (x.Field, x.Amount)));

            // Bez pouczeń plik z deklaracją nie powstaje; potem — baza plików 2026 przez usługę Operations i ponowienie.
            var operation = Guid.NewGuid();
            using (var noInstructions = await client.PostAsJsonAsync(root + "/jpk-vat", request with { OperationId = operation }))
                Assert.Contains("jpk_vat_instructions", await noInstructions.Content.ReadAsStringAsync());
            var generate = request with { OperationId = operation, InstructionsAccepted = true, ComputerName = "KOMPUTER" };
            using (var pending = await client.PostAsJsonAsync(root + "/jpk-vat", generate))
                Assert.Contains("file_store_pending", await pending.Content.ReadAsStringAsync());
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            // Oddzielne połączenia firmy jak dla dwóch klientów. System jest współdzieloną transakcją fixture.
            await using var central = tx.Context();
            var actor = new DeclarationActor(admin.Id, await central.InstallationIdentities.Select(x => x.Id).SingleAsync(), admin.UserName!, "test");
            async Task<(JpkVatGenerateResponse Result, bool Replay)> Generate()
            {
                await using var data = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>()
                    .UseSqlServer(Local + ";Database=" + company).Options, new CompanyContext(provision.CompanyId));
                var files = new CompanyFileStorage(data, central, provision.CompanyId, clock);
                return await new JpkVatFileService(data, files, clock).Generate(generate, actor, default);
            }
            var attempts = await Task.WhenAll(Generate(), Generate());
            var first = Assert.Single(attempts, x => !x.Replay).Result;
            Assert.Equal(first.ContentBase64, Assert.Single(attempts, x => x.Replay).Result.ContentBase64);
            Assert.StartsWith("JPK_V7M_202610_zlozenie_", first.FileName);
            Assert.Equal(("JPK_V7M/2026/10/1", DeclarationStatuses.Created, false, 23m), (first.Declaration.DocumentNumber, first.Declaration.Status,
                first.Declaration.IsExternal, first.Declaration.TaxDue));
            var xml = JpkV7Compare.Load(Convert.FromBase64String(first.ContentBase64))!;
            Assert.Empty(JpkV7Schema.Validate(xml, JpkV7Forms.Monthly));
            Assert.Equal(first.Declaration.Id, (await Generated(client, root, generate, HttpStatusCode.OK)).Declaration.Id); // ponowienie
            foreach (var changed in new[] { generate with { Period = 202611 }, generate with { ReplaceUnsent = true },
                generate with { InstructionsAccepted = false }, generate with { Input = new(PreviousSurplus: 7) } })
            {
                using var collision = await client.PostAsJsonAsync(root + "/jpk-vat", changed);
                Assert.Equal(HttpStatusCode.Conflict, collision.StatusCode);
                Assert.Contains("operation_payload_mismatch", await collision.Content.ReadAsStringAsync());
            }

            // Drugi plik przed wysyłką: pytanie, potem zastąpienie niewysłanego.
            var second = generate with { OperationId = Guid.NewGuid() };
            using (var unsent = await client.PostAsJsonAsync(root + "/jpk-vat", second))
                Assert.Contains("jpk_vat_unsent_exists", await unsent.Content.ReadAsStringAsync());
            var replaced = await Generated(client, root, second with { ReplaceUnsent = true }, HttpStatusCode.Created);
            Assert.Equal([replaced.Declaration.Id], (await client.GetFromJsonAsync<DeclarationResponse[]>(root + "/declarations"))!.Select(x => x.Id));
            Assert.Equal(1, await Scalar(company, $"SELECT COUNT(*) FROM tax.DeclarationEntries WHERE DeclarationId = {replaced.Declaration.Id} AND EntryId = {entryId} AND LineNumber = 1 AND KsefMarker = '{KsefNumber}'"));
            Assert.Equal(0, await Scalar(company, $"SELECT COUNT(*) FROM tax.DeclarationEntries WHERE DeclarationId = {first.Declaration.Id}"));

            // Wysłany — oznaczenie KSeF jeszcze nieutrwalone; „Przyjęty” — utrwalone w wierszu ewidencji (ADR-069 §7.10 pkt 2).
            var route = root + $"/declarations/{replaced.Declaration.Id}/fields";
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(route, new DeclarationFieldRequest("Status", "Wysłany", "Created"))).StatusCode);
            Assert.Equal(0, await Scalar(company, "SELECT COUNT(*) FROM doc.VatRegisterEntries WHERE KsefMarker IS NOT NULL"));
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(route, new DeclarationFieldRequest("Status", "Przyjęty", "Sent"))).StatusCode);
            Assert.Equal(1, await Scalar(company, $"SELECT COUNT(*) FROM doc.VatRegisterEntries WHERE Id = {entryId} AND KsefMarker = '{KsefNumber}'"));

            // Korekta: bez zmian w ewidencji program nie podpowiada żadnej części; plik korekty ma odsyłacz.
            var correction = await Preview(client, root, request);
            Assert.Equal(((byte)2, replaced.Declaration.Id, false, false), (correction.Purpose, correction.CorrectsDeclarationId, correction.SuggestRecords, correction.SuggestDeclaration));
            Assert.Contains(correction.Warnings, x => x.Contains("nie różnią się", StringComparison.Ordinal));
            Assert.Equal("z pliku JPK_V7M/2026/10/1", correction.SuggestedInputSource);
            var corrected = await Generated(client, root, new JpkVatFileRequest(202610, true, false, null, false, Guid.NewGuid()), HttpStatusCode.Created);
            Assert.Equal(((byte?)2, (decimal?)null), (corrected.Declaration.Purpose, corrected.Declaration.TaxDue));
            Assert.Equal(replaced.Declaration.Id, await Scalar(company, $"SELECT CorrectsDeclarationId FROM tax.Declarations WHERE Id = {corrected.Declaration.Id}"));
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    private static async Task<JpkVatPreviewResponse> Preview(HttpClient client, string root, JpkVatFileRequest request)
    {
        using var response = await client.PostAsJsonAsync(root + "/jpk-vat/preview", request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JpkVatPreviewResponse>())!;
    }

    private static async Task<JpkVatGenerateResponse> Generated(HttpClient client, string root, JpkVatFileRequest request, HttpStatusCode expected)
    {
        using var response = await client.PostAsJsonAsync(root + "/jpk-vat", request);
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JpkVatGenerateResponse>())!;
    }
}
