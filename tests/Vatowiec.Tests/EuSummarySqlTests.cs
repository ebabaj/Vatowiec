using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-096 na fikcyjnej firmie (własna baza firmy i plików 2026, usuwane po teście): dokumenty → ewidencja VAT → podgląd, decyzja przy dokumencie,
// plik VAT-UE, zastąpienie niewysłanego, korekta VAT-UEK i osobna droga wysyłki. Zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class EuSummarySqlTests
{
    private const int Period = 202610;

    [ProvisioningSqlFact]
    public async Task FromRegister_ThroughDecision_ToSummaryAndCorrection()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna UE " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var company = provision.DatabaseName;
            await Execute(company, "UPDATE core.CompanyProfile SET VatTaxOfficeCode = '1271', JpkVatForm = 1;" +
                "UPDATE core.Contractors SET TaxId = '1234563218', VatEuId = 'PL1234563218', LegalFormId = NULL WHERE Id = 0;");
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var root = $"/api/v1/companies/{provision.CompanyId:D}";
            async Task<int> Contractor(string name, string country, string? vat)
            {
                await Execute(company, $"INSERT INTO core.Contractors (CountryCode, VatEuId, IsActive, CreatedAtUtc, UpdatedAtUtc) VALUES ('{country}', {(vat is null ? "NULL" : $"'{vat}'")}, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());" +
                    $"INSERT INTO core.ContractorNames (ContractorId, Name, ValidFrom, CreatedAtUtc, UpdatedAtUtc) SELECT MAX(Id), N'{name}', '2000-01-01', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET() FROM core.Contractors;");
                return await Scalar(company, "SELECT MAX(Id) FROM core.Contractors");
            }
            var (german, french) = (await Contractor("Fiktive GmbH", "DE", "DE123456789"), await Contractor("Fiktive SARL", "FR", null));
            async Task<int> Document(string kind, string role, int contractor, string category, string? rate, decimal net, string number, string? buyerRate = null, bool triangular = false)
            {
                var categoryId = await Scalar(company, $"SELECT Id FROM ref.VatCategories WHERE Code = '{category}'");
                int? rateId = rate is null ? null : await Scalar(company, $"SELECT Id FROM ref.VatRates WHERE Code = '{rate}'");
                var data = new DocumentData(new DocumentHeaderData(await Scalar(company, $"SELECT Id FROM doc.DocumentKinds WHERE Symbol = '{kind}'"), Number: number, IssueDate: new(2026, 10, 5),
                        ReceivedDate: kind == "FZ" ? new(2026, 10, 6) : null, SaleDate: new(2026, 10, 5)),
                    VatSummaries: [new(categoryId, rateId, net, 0)],
                    Parties: [new(await Scalar(company, $"SELECT Id FROM doc.DocumentPartyRoles WHERE Code = '{role}'"), contractor)],
                    Descriptions: triangular ? [new(await Scalar(company, "SELECT Id FROM ref.DocumentDescriptionKinds WHERE Code = 'TRIANGULAR'"))] : null);
                var document = await Read<DocumentResponse>(client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid())), HttpStatusCode.Created);
                var register = root + $"/documents/{document.Id}/vat-register";
                var proposal = await Read<VatEntryProposal>(client.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(
                    BuyerRateId: buyerRate is null ? null : await Scalar(company, $"SELECT Id FROM ref.VatRates WHERE Code = '{buyerRate}'"))), HttpStatusCode.OK);
                using var saved = await client.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries));
                Assert.True(saved.StatusCode == HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
                return document.Id;
            }

            // Miesiąc bez transakcji z UE: nie ma czego składać.
            var empty = await Preview(client, root);
            Assert.Null(empty.Form); Assert.Empty(empty.Rows); Assert.Empty(empty.Errors);

            await Document("FS", "Buyer", german, "WDT", "0", 1000.40m, "FIX-UE/1");
            var service = await Document("FS", "Buyer", french, "EU_SERV", "NP", 500m, "FIX-UE/2");
            var last = await Document("FZ", "Seller", german, "WNT", null, 300m, "FIX-UE/3", "23", triangular: true);

            // Brak numeru VAT UE i ostatni w transakcji trójstronnej: plik czeka, a program wskazuje dokumenty.
            var waiting = await Preview(client, root);
            Assert.Equal(EuSummaryForms.Summary, waiting.Form);
            Assert.Null(waiting.Fingerprint);
            Assert.Contains(waiting.Errors, x => x.Contains("FIX-UE/2", StringComparison.Ordinal) && x.Contains("numeru VAT UE", StringComparison.Ordinal));
            Assert.Contains(waiting.Errors, x => x.Contains("FIX-UE/3", StringComparison.Ordinal) && x.Contains("trójstronnej", StringComparison.Ordinal));
            Assert.Equal([("K_21", 1000L, 1000L), ("K_23", 300L, 0L), ("K_12", 500L, 0L)], waiting.Comparison.Select(x => (x.Field, x.Declared, x.Reported)));

            // Decyzje: powód jest obowiązkowy; ponowna decyzja ze starą wersją to konflikt.
            var decisions = root + "/eu-summary/decisions";
            using (var refused = await client.PostAsJsonAsync(decisions, new EuSummaryDecisionRequest([new(service, "Service", false, " ", null)])))
                Assert.Contains("eu_summary_reason", await refused.Content.ReadAsStringAsync());
            var both = new EuSummaryDecisionRequest([new(service, "Service", false, "Usługa zwolniona w kraju nabywcy", null), new(last, "Acquisition", true, null, null)]);
            using (var saved = await client.PostAsJsonAsync(decisions, both)) Assert.True(saved.StatusCode == HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync());
            using (var stale = await client.PostAsJsonAsync(decisions, both)) Assert.Contains("eu_summary_decision_changed", await stale.Content.ReadAsStringAsync());
            Assert.Equal(2, await Scalar(company, "SELECT COUNT(*) FROM audit.DocumentChanges WHERE RecordType = 'EuSummaryDecision'"));

            var ready = await Preview(client, root);
            Assert.True(ready.Errors.Length == 0, string.Join(Environment.NewLine, ready.Errors));
            Assert.Equal((EuSummaryForms.Summary, 2), (ready.Form, ready.Positions));
            Assert.Contains("nie wykazano: FIX-UE/2", ready.Comparison.Single(x => x.Field == "K_12").Explanation);

            // Plik: pouczenie, baza plików roku przez usługę Operations, ponowienie tej samej operacji.
            var request = new EuSummaryRequest(Period, OperationId: Guid.NewGuid(), ComputerName: "KOMPUTER", Fingerprint: ready.Fingerprint);
            using (var refused = await client.PostAsJsonAsync(root + "/eu-summary", request)) Assert.Contains("eu_summary_instructions", await refused.Content.ReadAsStringAsync());
            request = request with { InstructionsAccepted = true };
            using (var pending = await client.PostAsJsonAsync(root + "/eu-summary", request)) Assert.Contains("file_store_pending", await pending.Content.ReadAsStringAsync());
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var file = await Generate(client, root, request, HttpStatusCode.Created);
            Assert.StartsWith("VAT-UE_202610_", file.FileName);
            Assert.Equal(("VAT-UE", "VAT-UE/2026/10/1", (int?)Period), (file.Declaration.FormCode, file.Declaration.DocumentNumber, file.Declaration.Period));
            Assert.Equal(file.Declaration.Id, (await Generate(client, root, request, HttpStatusCode.OK)).Declaration.Id);
            var next = request with { OperationId = Guid.NewGuid() };
            using (var unsent = await client.PostAsJsonAsync(root + "/eu-summary", next)) Assert.Contains("eu_summary_unsent_exists", await unsent.Content.ReadAsStringAsync());
            // Ten sam plik (bez daty wytworzenia) zastępuje poprzedni — z tą samą treścią.
            var replaced = await Generate(client, root, next with { ReplaceUnsent = true }, HttpStatusCode.Created);
            Assert.Equal(file.ContentBase64, replaced.ContentBase64);

            // Numer wpisany ręcznie nie trafia do bramki JPK, a wysyłka tą bramką jest wstrzymana.
            var fields = root + $"/declarations/{replaced.Declaration.Id}/fields";
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(fields, new DeclarationFieldRequest("ReferenceNumber", Guid.NewGuid().ToString("N"), null))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(fields, new DeclarationFieldRequest("Status", "Wysłany", "Created"))).StatusCode);
            await using (var data = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>()
                .UseSqlServer(Local + ";Database=" + company).Options, new CompanyContext(provision.CompanyId)))
                Assert.Empty(await DeclarationService.GatewayPending(data, clock.GetUtcNow(), TimeSpan.Zero, default));

            // Bez zmian korekty nie ma; po uzupełnieniu numeru i cofnięciu wyłączenia — VAT-UEK tylko ze zmienioną pozycją.
            Assert.Null((await Preview(client, root)).Form);
            await Execute(company, $"UPDATE core.Contractors SET VatEuId = 'FR12345678901' WHERE Id = {french}");
            var seen = (await Preview(client, root)).Rows.SelectMany(x => x.Documents).Single(x => x.DocumentId == service).DecisionVersion;
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(decisions, new EuSummaryDecisionRequest([new(service, "Service", null, null, seen)]))).StatusCode);
            var correction = await Preview(client, root);
            Assert.True(correction.Errors.Length == 0, string.Join(Environment.NewLine, correction.Errors));
            Assert.Equal((EuSummaryForms.Correction, 1, (int?)replaced.Declaration.Id), (correction.Form, correction.Positions, correction.CorrectsDeclarationId));
            Assert.Equal([(1000L, (long?)1000L), (300L, 300L), (500L, null)], correction.Rows.Select(x => (x.Amount!.Value, x.Filed)));
            var corrected = await Generate(client, root, new(Period, true, false, Guid.NewGuid(), null, correction.Fingerprint), HttpStatusCode.Created);
            Assert.Equal("VAT-UEK/2026/10/1", corrected.Declaration.DocumentNumber);
            var content = EuSummaryFile.Read(JpkV7Compare.Load(Convert.FromBase64String(corrected.ContentBase64))!)!;
            Assert.Equal((new EuSummaryKey("Service", "FR", "12345678901", false), null, (long?)500), (content.Changes.Single().Key, content.Changes.Single().Was, content.Changes.Single().Now));
            Assert.Equal(replaced.Declaration.Id, await Scalar(company, $"SELECT CorrectsDeclarationId FROM tax.Declarations WHERE Id = {corrected.Declaration.Id}"));

            // Odrzucony plik o tej samej treści wysyła się ponownie, a nie tworzy drugi raz.
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(root + $"/declarations/{corrected.Declaration.Id}/fields", new DeclarationFieldRequest("Status", "Odrzucony", "Created"))).StatusCode);
            using var same = await client.PostAsJsonAsync(root + "/eu-summary", new EuSummaryRequest(Period, true, false, Guid.NewGuid()));
            Assert.Contains("eu_summary_same_file", await same.Content.ReadAsStringAsync());
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026), provision.CompanyId);
            await DropOwned(provision);
        }
    }

    private static Task<EuSummaryPreviewResponse> Preview(HttpClient client, string root) =>
        Read<EuSummaryPreviewResponse>(client.PostAsJsonAsync(root + "/eu-summary/preview", new EuSummaryRequest(Period)), HttpStatusCode.OK);

    private static Task<EuSummaryGenerateResponse> Generate(HttpClient client, string root, EuSummaryRequest request, HttpStatusCode expected) =>
        Read<EuSummaryGenerateResponse>(client.PostAsJsonAsync(root + "/eu-summary", request), expected);

    private static async Task<T> Read<T>(Task<HttpResponseMessage> sent, HttpStatusCode expected)
    {
        using var response = await sent;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
