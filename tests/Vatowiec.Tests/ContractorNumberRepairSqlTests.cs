using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-112 na fikcyjnej firmie (własna baza, usuwana po teście): podgląd, zamknięty okres, zakresy, numer zachowany na dokumencie, VAT-UE, księga i audyt.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class ContractorNumberRepairSqlTests
{
    [ProvisioningSqlFact]
    public async Task Repair_ChangesAllowedDocuments_AndKeepsOldNumberOnOthers()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!), Guid.NewGuid(), "Firma fikcyjna numer " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        try
        {
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var company = provision.DatabaseName;
            await Execute(company, "UPDATE core.CompanyProfile SET VatTaxOfficeCode = '1271', JpkVatForm = 1; UPDATE core.Contractors SET TaxId = '1234563218' WHERE Id = 0;" +
                "INSERT INTO core.Contractors (CountryCode, TaxId, IsActive, CreatedAtUtc, UpdatedAtUtc) VALUES ('DE', '123456789', 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());" +
                "INSERT INTO core.ContractorNames (ContractorId, Name, ValidFrom, CreatedAtUtc, UpdatedAtUtc) SELECT MAX(Id), N'Fiktive GmbH', '2000-01-01', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET() FROM core.Contractors;");
            var contractor = await Scalar(company, "SELECT MAX(Id) FROM core.Contractors");
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var root = $"/api/v1/companies/{provision.CompanyId:D}";
            var repair = root + $"/contractors/{contractor}/number-repair";
            var (wdt, rate, kind, buyer) = (await Scalar(company, "SELECT Id FROM ref.VatCategories WHERE Code = 'WDT'"), await Scalar(company, "SELECT Id FROM ref.VatRates WHERE Code = '0'"),
                await Scalar(company, "SELECT Id FROM doc.DocumentKinds WHERE Symbol = 'FS'"), await Scalar(company, "SELECT Id FROM doc.DocumentPartyRoles WHERE Code = 'Buyer'"));
            async Task<int> Document(int month, string number, bool register)
            {
                DateOnly day = new(2026, month, 5);
                var data = new DocumentData(new DocumentHeaderData(kind, Number: number, IssueDate: day, SaleDate: day), VatSummaries: [new(wdt, rate, 100 * month, 0)], Parties: [new(buyer, contractor)]);
                var document = await Read<DocumentResponse>(client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid())), HttpStatusCode.Created);
                if (!register) return document.Id;
                var route = root + $"/documents/{document.Id}/vat-register";
                var proposal = await Read<VatEntryProposal>(client.PostAsJsonAsync(route + "/proposal", new VatEntryProposalRequest()), HttpStatusCode.OK);
                using var saved = await client.PostAsJsonAsync(route, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries));
                Assert.True(saved.StatusCode == HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
                return document.Id;
            }
            var (october, november, december) = (await Document(10, "FIX-N/1", true), await Document(11, "FIX-N/2", true), await Document(12, "FIX-N/3", false));
            foreach (var number in new[] { "DE123456789", "WPISANY" })
                await Execute(company, $"INSERT INTO doc.KpirEntries (DocumentId, Period, EventDate, EntryKind, CounterpartyCountryCode, CounterpartyTaxId, SalesRevenue, CreatedAtUtc, UpdatedAtUtc) VALUES ({december}, 202612, '2026-12-05', 'Regular', 'DE', '{number}', 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");

            async Task<(string? Tax, string? Vat)> OnDocument(int id)
            {
                var view = (await client.GetFromJsonAsync<DocumentResponse>(root + $"/documents/{id}"))!.PartyViews.Single(x => x.ContractorId == contractor);
                return (view.TaxId, view.VatEuId);
            }
            Task<ContractorNumberRepairPreview> Preview(ContractorNumberRepairRequest value) => Read<ContractorNumberRepairPreview>(client.PostAsJsonAsync(repair + "/preview", value), HttpStatusCode.OK);
            async Task Refused(ContractorNumberRepairRequest value, HttpStatusCode status, string code)
            {
                using var response = await client.PostAsJsonAsync(repair, value);
                var text = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == status && text.Contains(code, StringComparison.Ordinal), text);
            }

            // Propozycja programu, a zwykła zmiana w komórce nadal jest zablokowana (ADR-062).
            var start = (await client.GetFromJsonAsync<ContractorNumberRepairStart>(repair))!;
            Assert.Equal(("123456789", null, null, "DE123456789", 3, 0), (start.TaxId, start.VatEuId, start.SuggestedTaxId, start.SuggestedVatEuId, start.Documents, start.Kept));
            var card = (await client.GetFromJsonAsync<ContractorResponse>(root + $"/contractors/{contractor}"))!;
            using (var locked = await client.PatchAsJsonAsync(root + $"/contractors/{contractor}/fields", new ContractorFieldWriteRequest("VatEuId", "DE123456789", null, card.RowVersion)))
                Assert.Contains(ContractorIdentity.LockedCode, await locked.Content.ReadAsStringAsync());

            // Ten sam numer w innym polu: w JPK nic się nie zmienia, a VAT-UE dostaje numer.
            var request = new ContractorNumberRepairRequest(null, "de 123456789", NumberRepairScopes.All);
            var first = await Preview(request);
            Assert.Equal((NumberRepairKinds.Classification, "DE123456789", 3, 0), (first.Kind, first.NewVatEuId, first.Changed, first.Kept));
            Assert.Contains(first.Consequences, x => x.StartsWith("JPK_V7: w ewidencji VAT nic się nie zmieni", StringComparison.Ordinal));
            Assert.Contains(first.Consequences, x => x.StartsWith("VAT-UE:", StringComparison.Ordinal));
            Assert.Contains(first.Consequences, x => x.StartsWith("VIES:", StringComparison.Ordinal));
            Assert.NotEmpty(first.Warnings);

            // Zamknięcie miesiąca po podglądzie: stary plan odrzucony, październik zachowuje dawny numer.
            await Execute(company, "INSERT INTO core.ClosedPeriods (Area, Period, ActorId, ActorIssuerId, ActorName, ClosedAtUtc) VALUES ('VAT', 202610, NEWID(), NEWID(), N'test', SYSDATETIMEOFFSET())");
            request = request with { OperationId = Guid.NewGuid(), PlanToken = first.PlanToken, AcceptWarnings = true };
            await Refused(request, HttpStatusCode.Conflict, "number_repair_stale");
            var second = await Preview(request);
            Assert.Equal((2, 1), (second.Changed, second.Kept));
            Assert.Contains("zamknięta", Assert.Single(second.Documents, x => !x.Changes).Why);
            request = request with { PlanToken = second.PlanToken };
            await Refused(request with { AcceptWarnings = false }, (HttpStatusCode)422, "number_repair_warnings");
            var saved = await Read<ContractorNumberRepairResult>(client.PostAsJsonAsync(repair, request), HttpStatusCode.OK);
            Assert.Equal(new ContractorNumberRepairResult(2, 1, 0), saved);
            Assert.Equal(saved, await Read<ContractorNumberRepairResult>(client.PostAsJsonAsync(repair, request), HttpStatusCode.OK)); // ponowienie tej samej operacji
            await Refused(request with { VatEuId = "DE111111111" }, HttpStatusCode.Conflict, "operation_payload_mismatch");
            Assert.Equal(("123456789", null), await OnDocument(october));
            Assert.Equal((null, "DE123456789"), await OnDocument(november));
            Assert.Equal(1, await Scalar(company, "SELECT COUNT(*) FROM doc.DocumentPartyNumbers"));
            Assert.Equal(2, await Scalar(company, "SELECT COUNT(*) FROM audit.DocumentChanges WHERE RecordType = 'DocumentCounterparty'"));
            Assert.Equal(1, await Scalar(company, "SELECT COUNT(*) FROM audit.ContractorChanges WHERE RecordType = 'ContractorNumberRepair'"));
            var october26 = await Read<EuSummaryPreviewResponse>(client.PostAsJsonAsync(root + "/eu-summary/preview", new EuSummaryRequest(202610)), HttpStatusCode.OK);
            Assert.Contains(october26.Errors, x => x.Contains("FIX-N/1", StringComparison.Ordinal)); // zamknięty miesiąc nadal nie ma numeru VAT UE
            var november26 = await Read<EuSummaryPreviewResponse>(client.PostAsJsonAsync(root + "/eu-summary/preview", new EuSummaryRequest(202611)), HttpStatusCode.OK);
            Assert.Empty(november26.Errors);

            // Inny numer od grudnia: wymaga potwierdzenia podmiotu i ustalenia; wpis księgi z numerem wpisanym ręcznie zostaje.
            var typo = new ContractorNumberRepairRequest(null, "DE123456780", NumberRepairScopes.FromDate, new(2026, 12, 1), OperationId: Guid.NewGuid(), AcceptWarnings: true);
            var third = await Preview(typo);
            Assert.Equal((NumberRepairKinds.Identifier, 1, 2), (third.Kind, third.Changed, third.Kept));
            typo = typo with { PlanToken = third.PlanToken };
            await Refused(typo, (HttpStatusCode)422, "number_repair_same_entity");
            Assert.Equal(new ContractorNumberRepairResult(1, 2, 1), await Read<ContractorNumberRepairResult>(client.PostAsJsonAsync(repair, typo with { SameEntity = true, Reason = "Literówka" }), HttpStatusCode.OK));
            Assert.Equal([("123456789", null), (null, "DE123456789"), (null, "DE123456780")], new[] { await OnDocument(october), await OnDocument(november), await OnDocument(december) });
            Assert.Equal(1, await Scalar(company, "SELECT COUNT(*) FROM doc.KpirEntries WHERE CounterpartyTaxId = 'DE123456780'"));
            Assert.Equal(1, await Scalar(company, "SELECT COUNT(*) FROM doc.KpirEntries WHERE CounterpartyTaxId = 'WPISANY'"));
            // Listy dokumentów i ewidencji czytają numer dokumentu, nie karty.
            var list = await Read<DocumentListItem[]>(client.PostAsJsonAsync(root + "/documents/search", new DocumentSearchRequest(ContractorId: contractor)), HttpStatusCode.OK);
            Assert.Equal("123456789", list.Single(x => x.Id == october).CounterpartyTaxId);
            Assert.Null(list.Single(x => x.Id == november).CounterpartyTaxId);

            // Po otwarciu miesiąca powtórzona naprawa obejmuje resztę i nie zostawia zachowanych numerów.
            await Execute(company, "DELETE FROM core.ClosedPeriods");
            var rest = new ContractorNumberRepairRequest(null, "DE123456780", NumberRepairScopes.All, OperationId: Guid.NewGuid(), SameEntity: true, Reason: "Literówka", AcceptWarnings: true);
            var fourth = await Preview(rest);
            Assert.Equal((2, 0), (fourth.Changed, fourth.Kept));
            Assert.Contains(fourth.Consequences, x => x.StartsWith("JPK_V7: nowy numer wejdzie", StringComparison.Ordinal));
            await Read<ContractorNumberRepairResult>(client.PostAsJsonAsync(repair, rest with { PlanToken = fourth.PlanToken }), HttpStatusCode.OK);
            Assert.Equal(0, await Scalar(company, "SELECT COUNT(*) FROM doc.DocumentPartyNumbers"));
            Assert.Equal((null, "DE123456780"), await OnDocument(october));
            using var nothing = await client.PostAsJsonAsync(repair + "/preview", rest);
            Assert.Contains("number_repair_nothing", await nothing.Content.ReadAsStringAsync());
            using var own = await client.PostAsJsonAsync(root + "/contractors/0/number-repair/preview", rest);
            Assert.Contains("number_repair_own_company", await own.Content.ReadAsStringAsync());
        }
        finally { await DropOwned(provision); }
    }

    private static async Task<T> Read<T>(Task<HttpResponseMessage> sent, HttpStatusCode expected)
    {
        using var response = await sent;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
