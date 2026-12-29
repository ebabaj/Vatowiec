using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-103 na fikcyjnej firmie (własna baza firmy i plików 2027, usuwane po teście): księga 2026 → pozycje PIT-36L, wpis w pozycji z wersją i audytem,
// PESEL bez prawa, plik, zastąpienie niewysłanego i korekta. Zegar stoi w lutym 2027 r. Zmiany w Vatowiec_System są wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class TaxReturnSqlTests
{
    [ProvisioningSqlFact]
    public async Task FromLedger_ThroughEntries_ToFileAndCorrection()
    {
        var clock = new MutableClock(new DateTimeOffset(2027, 2, 20, 10, 0, 0, TimeSpan.Zero));
        await using var tx = await PreservedSystemTransaction.Open();
        using var root = App(tx);
        using var app = root.WithWebHostBuilder(x => x.ConfigureServices(services => { services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(clock); }));
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        CompanyOperation provision;
        await using (var system = tx.Context())
            (provision, _) = await new CompanyOperationRequests(system, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna PIT " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        try
        {
            await using (var system = tx.Context()) Assert.True(await Executor(system, clock, "worker").RunNext(default));
            var database = provision.DatabaseName;
            CompanyDbContext Open() => new(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + database).Options, new CompanyContext(provision.CompanyId));
            using var client = Client(app);
            await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            var url = $"/api/v1/companies/{provision.CompanyId:D}/tax-returns";
            Task<TaxReturnResponse> Preview(TaxReturnRequest? request = null) => Read<TaxReturnResponse>(client.PostAsJsonAsync(url + "/preview", request ?? new(2026)), HttpStatusCode.OK);
            async Task Refused(string path, object value, string code)
            {
                using var response = await client.PostAsJsonAsync(url + path, value);
                Assert.Contains(code, await response.Content.ReadAsStringAsync());
            }

            // Bez podatnika i formy program mówi, czego brakuje.
            Assert.Contains("Właściciel", Assert.Single((await Preview()).Errors));
            int contact;
            await using (var db = Open())
            {
                await Execute(database, "UPDATE core.Contractors SET TaxId = '1234563218' WHERE Id = 0;");
                var owner = new ContractorContact(0, "Przykładowy")
                {
                    FirstName = "Jan",
                    PositionId = ContactPosition.OwnerId,
                    TaxOfficeCode = "1210",
                    BirthDate = new(1980, 5, 17),
                    TaxId = "1234563218",
                    Street = "Wymyślona",
                    BuildingNo = "1",
                    PostalCode = "00-001",
                    City = "Przykładowo",
                    CountryCode = "PL"
                };
                db.ContractorContacts.Add(owner);
                db.TaxYearSettings.Add(new() { Year = 2026, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.Linear, AdvancePayments = AdvancePaymentModes.Monthly });
                await db.SaveChangesAsync();
                contact = owner.Id;
                var document = new Document { DocumentKindId = (await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS")).Id, Number = "FIX-ADR103/1", IssueDate = new(2026, 3, 10) };
                db.Documents.Add(document);
                await db.SaveChangesAsync();
                db.KpirEntries.Add(new() { DocumentId = document.Id, Period = 202603, EventDate = new(2026, 3, 10), ProofNumber = document.Number, SalesRevenue = 100_000m, OtherExpenses = 40_000m, CounterpartyCountryCode = "PL" });
                await db.SaveChangesAsync();
            }

            var ready = await Preview();
            Assert.True(ready.Errors.Length == 0, string.Join(Environment.NewLine, ready.Errors));
            Assert.Equal((TaxReturnForms.Linear, contact, 11_400m, 11_400m), (ready.Form, ready.ContactId!.Value, ready.Tax!.Value, ready.ToPay!.Value));
            Assert.Contains(ready.Warnings, x => x.Contains("spisu z natury", StringComparison.Ordinal));
            TaxReturnRow Row(TaxReturnResponse from, string key) => from.Rows.Single(x => x.Key == key);
            Assert.Equal(("60000.00", TaxReturnSources.Computed, false), (Row(ready, "P_30").Value, Row(ready, "P_30").Source, Row(ready, "P_30").IsEditable));

            // Wpis w pozycji: zła wartość, pozycja wyliczona i stara wersja są odrzucane; każda zmiana jest w historii.
            TaxReturnFieldRequest Entry(string key, string? value, string? seen = null) => new(2026, TaxReturnForms.Linear, contact, key, value, seen);
            await Refused("/fields", Entry("P_30", "1"), "tax_return_computed");
            await Refused("/fields", Entry("P_172", "12"), "validation_failed");
            await Refused("/fields", Entry("P_9999", "1"), "validation_failed");
            async Task Save(TaxReturnFieldRequest value)
            {
                using var response = await client.PostAsJsonAsync(url + "/fields", value);
                Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
            }
            await Save(Entry("P_172", "0000000000"));
            await Refused("/fields", Entry("P_172", "0000000001"), "tax_return_changed");
            var charity = await Preview();
            Assert.Equal((TaxReturnSources.Entered, "171.0"), (Row(charity, "P_172").Source, Row(charity, "P_173").Value));
            await Save(Entry("P_172", null, Row(charity, "P_172").RowVersion));
            Assert.Null(Row(await Preview(), "P_172").Value);
            Assert.Equal(2, await Scalar(database, "SELECT COUNT(*) FROM audit.DocumentChanges WHERE RecordType = 'TaxReturnEntry'"));

            // PESEL (dziecko w PIT/O): bez prawa jest zasłonięty, nie da się go wpisać ani wytworzyć z nim pliku; w historii go nie ma.
            const string pesel = "PIT/O:P_E[1].P_E1", number = "80051712345";
            await using (var system = tx.Context())
            await using (var db = Open())
            {
                var actor = new DeclarationActor(admin.Id, Guid.NewGuid(), "Tester", "test");
                TaxReturnService Service(bool right) => new(db, new CompanyFileStorage(db, system, provision.CompanyId, clock), clock, TaxRuleBook.BuiltIn, right);
                Assert.Equal("pesel_denied", (await Assert.ThrowsAsync<DeclarationException>(() => Service(false).Save(Entry(pesel, number), actor, default))).Code);
                await Service(true).Save(Entry(pesel, number), actor, default);
                var hidden = await Service(false).Preview(new(2026), default);
                Assert.True(hidden.HidesPesel);
                Assert.DoesNotContain(hidden.Rows, x => x.Value == number);
                Assert.Equal("pesel_denied", (await Assert.ThrowsAsync<DeclarationException>(() =>
                    Service(false).Generate(new(2026, InstructionsAccepted: true, OperationId: Guid.NewGuid()), actor, default))).Code);
                Assert.Equal(0, await Scalar(database, $"SELECT COUNT(*) FROM audit.DocumentChanges WHERE RecordType = 'TaxReturnEntry' AND CONCAT(BeforeJson, AfterJson) LIKE '%{number}%'"));
                await Service(true).Save(Entry(pesel, null, Row(await Service(true).Preview(new(2026), default), pesel).RowVersion), actor, default);
            }

            // Plik: pouczenie, baza plików roku przez usługę Operations, ponowienie tej samej operacji, pytanie o niewysłany.
            var request = new TaxReturnRequest(2026, TaxReturnForms.Linear, contact, OperationId: Guid.NewGuid(), ComputerName: "KOMPUTER", Fingerprint: (await Preview()).Fingerprint);
            await Refused("", request, "tax_return_instructions");
            request = request with { InstructionsAccepted = true };
            await Refused("", request, "file_store_pending");
            await using (var system = tx.Context()) Assert.True(await Executor(system, clock, "worker").RunNext(default));
            Task<TaxReturnGenerateResponse> Generate(TaxReturnRequest value, HttpStatusCode expected) => Read<TaxReturnGenerateResponse>(client.PostAsJsonAsync(url, value), expected);
            var file = await Generate(request, HttpStatusCode.Created);
            Assert.StartsWith("PIT-36L_2026_", file.FileName);
            Assert.Equal((TaxReturnForms.Linear, (int?)202612, (decimal?)11_400m, "1234563218"), (file.Declaration.FormCode, file.Declaration.Period, file.Declaration.TaxDue, file.Declaration.TaxId));
            Assert.Equal(file.Declaration.Id, (await Generate(request, HttpStatusCode.OK)).Declaration.Id);
            await Refused("", request with { OperationId = Guid.NewGuid() }, "tax_return_unsent_exists");
            var replaced = await Generate(request with { OperationId = Guid.NewGuid(), ReplaceUnsent = true }, HttpStatusCode.Created);
            Assert.Equal(file.ContentBase64, replaced.ContentBase64);

            // Po wysłaniu: numer nie trafia do bramki JPK, termin w kalendarzu pokazuje wpłatę, a kolejne zeznanie jest korektą.
            var declarations = $"/api/v1/companies/{provision.CompanyId:D}/declarations/{replaced.Declaration.Id}/fields";
            foreach (var change in new DeclarationFieldRequest[] { new("ReferenceNumber", Guid.NewGuid().ToString("N"), null), new("Status", "Wysłany", "Created") })
                Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(declarations, change)).StatusCode);
            await using (var db = Open()) Assert.Empty(await DeclarationService.GatewayPending(db, clock.GetUtcNow(), TimeSpan.Zero, default));
            var calendar = (await client.GetFromJsonAsync<TaxCalendarResponse>($"/api/v1/companies/{provision.CompanyId:D}/tax-calendar?from=2027-01-01&to=2027-12-31"))!;
            var deadline = Assert.Single(calendar.Deadlines, x => x.Kind == TaxDeadlineKinds.ReturnLinear);
            Assert.Equal((11_400m, true), (deadline.Amount!.Value, deadline.Note!.Contains("Zostaje wpłata", StringComparison.Ordinal)));

            var correction = await Preview();
            Assert.True(correction.IsCorrection);
            Assert.Equal(replaced.Declaration.Id, correction.CorrectsDeclarationId);
            Assert.True(Row(correction, "P_7").IsMissing);
            await Save(Entry("P_7", "1"));
            var corrected = await Generate(new(2026, TaxReturnForms.Linear, contact, true, true, OperationId: Guid.NewGuid()), HttpStatusCode.Created);
            Assert.Equal((byte?)2, corrected.Declaration.Purpose);
            Assert.Equal(replaced.Declaration.Id, await Scalar(database, $"SELECT CorrectsDeclarationId FROM tax.Declarations WHERE Id = {corrected.Declaration.Id}"));
        }
        finally
        {
            // Pliki trafiają do bazy roku wytworzenia i roku, którego dotyczą.
            foreach (var year in new[] { 2026, 2027 })
                await DeclarationSqlTests.DropFileStore(CompanyDatabaseNames.FileStore(provision.DatabaseName, year), provision.CompanyId);
            await DropOwned(provision);
        }
    }

    private static async Task<T> Read<T>(Task<HttpResponseMessage> sent, HttpStatusCode expected)
    {
        using var response = await sent;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
