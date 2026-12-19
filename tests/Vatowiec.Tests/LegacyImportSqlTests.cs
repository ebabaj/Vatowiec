using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-080: import ze starego VATowca na fikcyjnej firmie (własna baza firmy i baza plików roku, usuwane po teście).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class LegacyImportSqlTests
{
    // Firma założona na czas testu: klient z pełnymi prawami, klient bez prawa edycji kontrahentów, baza firmy i jeden obieg usługi Operations.
    private sealed record Setup(HttpClient Client, HttpClient Reader, string Route, Func<CompanyDbContext> Company, string DatabaseName, string AdminName, Func<Task<bool>> Worker);

    private static async Task InCompany(Func<Setup, Task> body)
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var reader = await Account(scope.ServiceProvider, false, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna import " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, (short)PolishTime.Today(clock).Year);
        try
        {
            await using (var db = tx.Context())
            {
                Assert.True(await Executor(db, clock, "worker").RunNext(default));
                // Sama edycja dokumentów nie wystarcza — import zakłada też kontrahentów.
                db.CompanyAccesses.Add(new(reader.Id, provision.CompanyId, CompanyPermission.ViewProfile | CompanyPermission.ViewContractors | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments));
                await db.SaveChangesAsync();
            }
            CompanyDbContext Company() => new(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options, new CompanyContext(provision.CompanyId));
            using var client = Client(app); await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            using var asReader = Client(app); await GusConfigurationSqlTests.Login(asReader, reader.UserName!, password);
            var route = $"/api/v1/companies/{provision.CompanyId:D}/legacy-import";
            await body(new(client, asReader, route, Company, provision.DatabaseName, admin.UserName!, async () =>
            {
                await using var db = tx.Context();
                return await Executor(db, clock, "worker").RunNext(default);
            }));
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    [ProvisioningSqlFact]
    public Task ScanAcceptAndReadBack() => InCompany(async x =>
    {
        static LegacyPackageRequest Package(LegacyFixture data) => new("FIKCYJNA", Convert.ToBase64String(data.Zip()));
        var (client, asReader, route, Company) = (x.Client, x.Reader, x.Route, x.Company);
        var request = Package(LegacyFixture.Company().Set("DK", 1, "MIASTO", "Nowe Miasto").Set("DK", 1, "KONTO", "61 1090 1014 0000 0712 1981 2874").Set("DK", 1, "TEL", "600 100 200")
            .Add("DKA", ("DST_KLI", "0001"), ("NAZWA", "Dawna Łódź"), ("MIASTO", "Stare Miasto"))
            .Add("DKA", ("DST_KLI", "0001"), ("DATAOD", "2022.03.01"), ("NAZWA", "Żółta Łódź"), ("NAZWA_CD", "spółka z o.o."), ("MIASTO", "Nowe Miasto")));

        // Firma bez NIP w Vatowcu i dane innej firmy — wstrzymane; nic nie jest zapisane.
        var scan = await Ok<LegacyScan>(client.PostAsJsonAsync(route + "/scan", request));
        Assert.Contains("nie ma NIP w Vatowcu", Assert.Single(scan.Findings, f => f.Kind == LegacyFindingKinds.Blocking).Text, StringComparison.Ordinal);
        await Execute(x.DatabaseName, "UPDATE core.Contractors SET TaxId = '1234563218' WHERE Id = 0");
        scan = await Ok<LegacyScan>(client.PostAsJsonAsync(route + "/scan", Package(LegacyFixture.Company("9999999999"))));
        Assert.Contains("innej firmy", Assert.Single(scan.Findings, f => f.Kind == LegacyFindingKinds.Blocking).Text, StringComparison.Ordinal);
        await Fails(client.PostAsJsonAsync(route, Package(LegacyFixture.Company("9999999999"))), HttpStatusCode.Conflict, "legacy_package_blocked");
        await Fails(client.PostAsJsonAsync(route + "/scan", new LegacyPackageRequest("FIKCYJNA", "AAAA")), HttpStatusCode.BadRequest, "legacy_package_invalid");
        await Fails(client.PostAsJsonAsync(route + "/scan", new LegacyPackageRequest(" ", request.ContentBase64)), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(asReader.PostAsJsonAsync(route + "/scan", request), HttpStatusCode.Forbidden);

        scan = await Ok<LegacyScan>(client.PostAsJsonAsync(route + "/scan", request));
        Assert.Equal((false, (int?)null, 2023), (scan.IsBlocked, scan.BatchId, scan.Years.Single().Year));
        Assert.Empty(await Ok<LegacyBatch[]>(client.GetAsync(route)));

        // Baza plików roku powstaje w usłudze Operations, potem to samo żądanie zapisuje paczkę raz.
        await Fails(client.PostAsJsonAsync(route, request), HttpStatusCode.Conflict, "file_store_pending");
        Assert.True(await x.Worker());
        var batch = await Ok<LegacyBatch>(client.PostAsJsonAsync(route, request), HttpStatusCode.Created);
        Assert.Equal((LegacyBatchStates.Open, "FIKCYJNA", x.AdminName), (batch.State, batch.SourceName, batch.ActorName));
        Assert.Equal(batch.Id, (await Ok<LegacyBatch>(client.PostAsJsonAsync(route, request))).Id);
        Assert.Equal(batch, Assert.Single(await Ok<LegacyBatch[]>(client.GetAsync(route))));
        var stored = await Ok<LegacyScan>(client.GetAsync($"{route}/{batch.Id}/scan"));
        Assert.Equal((batch.Id, scan.ContentSha256, scan.Findings.Length), (stored.BatchId!.Value, stored.ContentSha256, stored.Findings.Length));
        await Fails(client.GetAsync($"{route}/{batch.Id + 1}/scan"), HttpStatusCode.NotFound, "legacy_batch_not_found");
        await using (var db = Company())
        {
            Assert.Equal((1, 0, 1), (await db.LegacyImportBatches.CountAsync(), await db.Documents.CountAsync(), await db.Contractors.CountAsync()));
            Assert.Equal(1, await db.DocumentChanges.CountAsync(c => c.RecordType == "LegacyImportBatch" && c.RecordId == batch.Id));
        }
        await Mappings(client, $"{route}/{batch.Id}/mappings", Company);
        await Contractors(client, asReader, $"{route}/{batch.Id}/contractors", Company);
    });

    // Próba na katalogach właściciela (tylko odczyt, poza repozytorium): VATOWIEC_LEGACY_SAMPLE — katalogi rozdzielone średnikiem, VATOWIEC_LEGACY_REPORT — plik
    // z samymi liczbami. Zatwierdza wszystkie propozycje programu; to, co czeka na decyzję użytkownika, zostaje.
    [LocalSampleFact("VATOWIEC_LEGACY_SAMPLE", preservedVatSql: true)]
    public async Task OptionalLocalSample_OwnerCatalogues()
    {
        List<string> report = [];
        foreach (var directory in Environment.GetEnvironmentVariable("VATOWIEC_LEGACY_SAMPLE")!.Split(';', StringSplitOptions.RemoveEmptyEntries))
            await InCompany(async x =>
            {
                var files = Directory.GetFiles(directory).Where(f => LegacyTables.ByFileName(Path.GetFileName(f)) is not null).Select(f => (Path.GetFileName(f), File.ReadAllBytes(f))).ToArray();
                var zip = LegacyFixture.Zip(files);
                var own = LegacyPackage.Read(zip)["DK"].Active.First(r => r["DST_KLI"] == LegacyRows.OwnCompany);
                var number = LegacyContractors.Number(own);
                await using (var db = x.Company()) await db.Contractors.Where(c => c.Id == 0).ExecuteUpdateAsync(s => s.SetProperty(c => c.TaxId, number));
                var request = new LegacyPackageRequest("PRÓBA", Convert.ToBase64String(zip));
                await Fails(x.Client.PostAsJsonAsync(x.Route, request), HttpStatusCode.Conflict, "file_store_pending");
                Assert.True(await x.Worker());
                var batch = await Ok<LegacyBatch>(x.Client.PostAsJsonAsync(x.Route, request), HttpStatusCode.Created);
                report.Add($"=== katalog {report.Count(l => l.StartsWith("===", StringComparison.Ordinal)) + 1}");
                await SampleStep2(x, $"{x.Route}/{batch.Id}", report);
            });
        if (Environment.GetEnvironmentVariable("VATOWIEC_LEGACY_REPORT") is { Length: > 0 } path) await File.WriteAllLinesAsync(path, report);
    }

    private static async Task SampleStep2(Setup x, string route, List<string> report)
    {
        static string Counts(IEnumerable<string> values) => string.Join(", ", values.GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));
        var mappings = await Ok<LegacyMappingView>(x.Client.GetAsync(route + "/mappings"));
        mappings = await Ok<LegacyMappingView>(x.Client.PutAsJsonAsync(route + "/mappings", mappings.Rows.Where(m => m.Proposal is not null).Select(m => new LegacyMappingWrite(m.Kind, m.Key, m.Proposal!, m.RowVersion)).ToArray()));
        report.Add("słowniki zatwierdzone: " + Counts(mappings.Rows.Where(m => m.IsApproved).Select(m => m.Kind)));
        report.Add("słowniki do decyzji: " + Counts(mappings.Rows.Where(m => !m.IsApproved).Select(m => $"{m.Kind} {m.Key}")));
        var view = await Ok<LegacyContractorView>(x.Client.GetAsync(route + "/contractors"));
        report.Add("kontrahenci: " + Counts(view.Rows.Select(c => c.State)));
        report.Add("propozycje wśród do decyzji: " + Counts(view.Rows.Where(c => c.State == LegacyContractorStates.Decision).Select(c => c.Proposal?.Action ?? "brak")));
        var started = DateTime.UtcNow;
        if (view.Rows.Where(c => c.State == LegacyContractorStates.Decision && c.Proposal is not null).Select(c => new LegacyContractorDecisionWrite(c.Key, c.Proposal)).ToArray() is { Length: > 0 } items)
            view = await Ok<LegacyContractorView>(x.Client.PutAsJsonAsync(route + "/contractors/decisions", new LegacyContractorDecisions(view.PlanToken, items)));
        report.Add("po zatwierdzeniu propozycji: " + Counts(view.Rows.Select(c => c.State)));
        var ready = view.Rows.Count(c => c.State == LegacyContractorStates.Ready);
        var moved = await Ok<LegacyContractorMoved>(x.Client.PostAsJsonAsync(route + "/contractors", new LegacyContractorMove(view.PlanToken)));
        Assert.Equal(ready, moved.Created + moved.Linked);
        Assert.Equal(ready, moved.View.Rows.Count(c => c.State == LegacyContractorStates.Moved));
        await using var db = x.Company();
        Assert.Equal(moved.Created + 1, await db.Contractors.CountAsync());
        report.Add($"przeniesieni: nowi {moved.Created}, połączeni {moved.Linked}; adresy {await db.ContractorAddresses.CountAsync()}, kontakty {await db.ContractorContacts.CountAsync()}, rachunki {await db.ContractorBankAccounts.CountAsync()}, "
            + $"wersje nazw {await db.ContractorNames.CountAsync()}, z kodem {await db.Contractors.CountAsync(c => c.Code != null)}; {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
    }

    // Krok 2a: propozycja niczego nie zapisuje; zatwierdzenie zapisuje odpowiednik, zakłada nowy rodzaj dokumentu i wykrywa cudzą zmianę.
    private static async Task Mappings(HttpClient client, string route, Func<CompanyDbContext> company)
    {
        var view = await Ok<LegacyMappingView>(client.GetAsync(route));
        Assert.All(view.Rows, x => Assert.False(x.IsApproved));
        var kind = view.Rows.Single(x => x.Kind == LegacyMappingKinds.DocumentKind && x.Key == "FS|S");
        Assert.NotNull(kind.Proposal!.DocumentKindId);
        var category = view.Rows.Single(x => x.Kind == LegacyMappingKinds.Category && x.Key.StartsWith("S1", StringComparison.Ordinal));
        var country = view.Rows.Single(x => x.Kind == LegacyMappingKinds.Country);
        LegacyMappingWrite Write(LegacyMappingRow x, LegacyTarget target) => new(x.Kind, x.Key, target, x.RowVersion);
        await Fails(client.PutAsJsonAsync(route, new[] { Write(country, new(CountryCode: "Polska")) }), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(client.PutAsJsonAsync(route, new[] { Write(kind, new(DocumentKindId: 99999)) }), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(client.PutAsJsonAsync(route, new[] { new LegacyMappingWrite(LegacyMappingKinds.Category, "X|0", new(), null) }), HttpStatusCode.Conflict, "legacy_mapping_unknown");
        // Jeden błędny odpowiednik wycofuje cały zapis, także nowy rodzaj dokumentu.
        await Fails(client.PutAsJsonAsync(route, new[] { Write(kind, new(NewSymbol: "STARY")), Write(country, new()) }), HttpStatusCode.BadRequest, "validation_failed");
        var writes = new[] { Write(kind, new(NewSymbol: "stary")), Write(category, new()), Write(country, new(CountryCode: "pl")) };
        view = await Ok<LegacyMappingView>(client.PutAsJsonAsync(route, writes));
        Assert.Equal(3, view.Rows.Count(x => x.IsApproved));
        var saved = view.Rows.Single(x => x.Key == category.Key);
        Assert.Equal((new LegacyTarget(), (LegacyTarget?)null), (saved.Target, saved.Proposal)); // świadomie bez ujęcia w księdze
        await using (var db = company())
        {
            var created = await db.DocumentKinds.SingleAsync(x => x.Symbol == "STARY");
            Assert.Equal(("Sale", created.Id), (created.Direction, view.Rows.Single(x => x.Key == "FS|S").Target!.DocumentKindId!.Value));
            Assert.Equal((3, 1), (await db.DocumentChanges.CountAsync(x => x.RecordType == "LegacyMapping"), await db.DocumentChanges.CountAsync(x => x.RecordType == "DocumentKind" && x.RecordId == created.Id)));
        }
        await Ok<LegacyMappingView>(client.PutAsJsonAsync(route, new[] { Write(category, new()) }));  // ta sama treść drugi raz — bez zmian
        await Fails(client.PutAsJsonAsync(route, new[] { Write(category, new(AccountingCategoryId: view.Categories[0].Id)) }), HttpStatusCode.Conflict, "legacy_mapping_changed");
    }

    // Krok 2b: plan, decyzja, przeniesienie z historią i audytem; powtórzone żądanie nie zakłada nikogo drugi raz.
    private static async Task Contractors(HttpClient client, HttpClient reader, string route, Func<CompanyDbContext> company)
    {
        await Fails(reader.GetAsync(route), HttpStatusCode.Forbidden);
        var view = await Ok<LegacyContractorView>(client.GetAsync(route));
        Assert.Equal(["Own", "Create", "Create"], view.Rows.Select(x => x.Choice?.Action));
        Assert.All(view.Rows, x => Assert.Equal(LegacyContractorStates.Ready, x.State));
        int linked;
        await using (var db = company())
        {
            var existing = new Contractor("ŁÓDŹ", "Zupełnie inna firma", "PL", "4444444444");
            db.Contractors.AddRange(existing, new Contractor(null, "Dostawca w Vatowcu", "PL", "2222222222"));
            await db.SaveChangesAsync();
            linked = await db.Contractors.Where(x => x.TaxId == "2222222222").Select(x => x.Id).SingleAsync();
        }
        // Kartoteka zmieniła się po pokazaniu planu — przeniesienie i decyzja odmawiają.
        await Fails(client.PostAsJsonAsync(route, new LegacyContractorMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");
        await Fails(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", new("Create"))])), HttpStatusCode.Conflict, "legacy_plan_stale");
        view = await Ok<LegacyContractorView>(client.GetAsync(route));
        Assert.Equal([LegacyContractorStates.Ready, LegacyContractorStates.Decision, LegacyContractorStates.Ready], view.Rows.Select(x => x.State));
        Assert.Contains("zajęty", view.Rows[1].Remark, StringComparison.Ordinal);
        Assert.Equal(new LegacyContractorChoice("Link", linked, null, "DOSTAWCA"), view.Rows[2].Choice);
        await Fails(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", new("Link", 0))])), HttpStatusCode.BadRequest, "validation_failed");
        view = await Ok<LegacyContractorView>(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", new("Create", Code: "łódź 2"))])));
        Assert.Equal((LegacyContractorStates.Ready, "ŁÓDŹ 2", true), (view.Rows[1].State, view.Rows[1].Choice!.Code, view.Rows[1].IsDecided));
        view = await Ok<LegacyContractorView>(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", null)])));
        Assert.Equal(LegacyContractorStates.Decision, view.Rows[1].State);
        view = await Ok<LegacyContractorView>(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", new("Create", Code: "ŁÓDŹ 2"))])));

        var request = new LegacyContractorMove(view.PlanToken);
        var moved = await Ok<LegacyContractorMoved>(client.PostAsJsonAsync(route, request));
        Assert.Equal((1, 2), (moved.Created, moved.Linked));
        Assert.All(moved.View.Rows, x => Assert.Equal(LegacyContractorStates.Moved, x.State));
        await Fails(client.PostAsJsonAsync(route, request), HttpStatusCode.Conflict, "legacy_plan_stale");
        await Fails(client.PostAsJsonAsync(route, new LegacyContractorMove(moved.View.PlanToken)), HttpStatusCode.Conflict, "legacy_nothing_ready");
        await Fails(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(moved.View.PlanToken, [new("0001", new("Create"))])), HttpStatusCode.Conflict, "legacy_contractor_moved");
        await using (var db = company())
        {
            var created = await db.Contractors.SingleAsync(x => x.Code == "ŁÓDŹ 2");
            Assert.Equal(("Żółta Łódź spółka z o.o.", "1111111111", "PL"), (created.Name, created.TaxId, created.CountryCode));
            Assert.Equal("Dostawca w Vatowcu", (await db.Contractors.SingleAsync(x => x.Code == "DOSTAWCA")).Name); // karty istniejącego nie zmieniamy
            var links = await db.LegacyRecordLinks.OrderBy(x => x.SourceKey).ToListAsync();
            Assert.Equal([(0, false), (created.Id, true), (linked, false)], links.Select(x => (x.TargetId, x.IsCreated)));
            Assert.All(await db.ContractorChanges.Where(x => x.ContractorId == created.Id || x.ContractorId == linked).ToListAsync(), x => Assert.StartsWith("legacy-", x.CorrelationId, StringComparison.Ordinal));
            Assert.Equal(2, await db.ContractorAddresses.CountAsync(x => x.ContractorId == created.Id));
            Assert.Equal(new DateOnly(2022, 3, 1), await db.ContractorAddresses.Where(x => x.ContractorId == created.Id && x.IsDefault).Select(x => x.ValidFrom).SingleAsync());
            Assert.Equal(2, await db.ContractorNames.CountAsync(x => x.ContractorId == created.Id));
            Assert.Equal((1, 1), (await db.ContractorBankAccounts.CountAsync(x => x.ContractorId == created.Id && !x.IsDefault), await db.ContractorContacts.CountAsync(x => x.ContractorId == created.Id && x.Phone == "+48600100200")));
        }
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await call;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task Fails(Task<HttpResponseMessage> call, HttpStatusCode expected, string? code = null)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {text}");
        if (code is not null) Assert.Contains($"\"{code}\"", text, StringComparison.Ordinal);
    }
}
