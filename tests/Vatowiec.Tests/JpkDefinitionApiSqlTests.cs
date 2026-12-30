using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-089 §10 krok 5: kryterium przyjęcia — wymyślona następna wersja księgi z nowym polem i zupełnie nowy plik „flota” powstają wyłącznie z tego, co
// administrator wpisuje na ekranie (API), bez zmiany kodu: pola własne, wzór, ustawienia, próbny plik, zatwierdzenie i pliki firmy. Własna firma (baza
// i baza plików usuwane po teście), baza systemowa w wycofywanej transakcji.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class JpkDefinitionApiSqlTests
{
    private const string Route = "/api/v1/installation/jpk-definitions", FieldRoute = "/api/v1/installation/own-fields";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly January = new(2026, 1, 1), June = new(2026, 6, 30);

    private static JpkSchemaUpload Upload(string name, byte[] content) => new(name, Convert.ToBase64String(content));
    private static string[] Values(string contentBase64, string element) =>
        [.. JpkV7Compare.Load(Convert.FromBase64String(contentBase64))!.Descendants().Where(x => x.Name.LocalName == element).Select(x => x.Value)];

    [ProvisioningSqlFact]
    public async Task NewVersionAndWhollyNewFile_WithoutCodeChange()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var administrator = await Account(scope.ServiceProvider, true, password);
        var accountant = await Account(scope.ServiceProvider, false, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
        {
            // Definicje i pola dodane lokalnie przez właściciela — usunięte tylko w wycofywanej transakcji.
            await db.JpkDefinitions.ExecuteDeleteAsync();
            await db.OwnFields.ExecuteDeleteAsync();
            (provision, _) = await new Core.Infrastructure.Operations.CompanyOperationRequests(db, clock).RequestProvision(new(administrator.Id, administrator.UserName!),
                Guid.NewGuid(), "Firma fikcyjna definicje " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        }
        try
        {
            await using (var db = tx.Context())
            {
                Assert.True(await Executor(db, clock, "worker").RunNext(default));
                db.CompanyAccesses.Add(new(accountant.Id, provision.CompanyId, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments
                    | CompanyPermission.ViewContractors | CompanyPermission.EditContractors));
                await db.SaveChangesAsync();
            }
            await Execute(provision.DatabaseName, "UPDATE core.CompanyProfile SET IncomeTaxOfficeCode = '1271';" +
                "UPDATE core.Contractors SET TaxId = '1234563218', LegalFormId = 1 WHERE Id = 0;" +
                "INSERT INTO core.ContractorContacts (ContractorId, FirstName, Name, PositionId, BirthDate) VALUES (0, N'Jan', N'Przykładowy', 1, '1980-02-03');");
            CompanyDbContext Company() => new(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options, new CompanyContext(provision.CompanyId));
            int entry;
            await using (var db = Company())
            {
                db.TaxYearSettings.Add(new TaxYearSetting { Year = 2026, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.Linear });
                var fs = await db.DocumentKinds.Where(x => x.Symbol == "FS").Select(x => x.Id).SingleAsync();
                var document = new Document { DocumentKindId = fs, Number = "FIX/1", IssueDate = new(2026, 3, 10) };
                db.Documents.Add(document);
                await db.SaveChangesAsync();
                var row = new KpirEntry
                {
                    DocumentId = document.Id,
                    Period = 202603,
                    EventDate = new(2026, 3, 10),
                    ProofNumber = "FIX/1",
                    CounterpartyCountryCode = "PL",
                    CounterpartyTaxId = "1111111111",
                    CounterpartyName = "Nabywca fikcyjny",
                    CounterpartyAddress = "Przykładowa 1, 00-001 Warszawa",
                    Description = "Sprzedaż usług",
                    SalesRevenue = 1000
                };
                db.KpirEntries.Add(row);
                await db.SaveChangesAsync();
                entry = row.Id;
            }
            using var admin = Client(app); await GusConfigurationSqlTests.Login(admin, administrator.UserName!, password);
            using var clerk = Client(app); await GusConfigurationSqlTests.Login(clerk, accountant.UserName!, password);
            var company = $"/api/v1/companies/{provision.CompanyId:D}";
            Task<JpkDefinitionDetails> Save(JpkDefinitionDetails x, JpkDefinition d) => Ok<JpkDefinitionDetails>(admin.PutAsJsonAsync($"{Route}/{x.Summary.Id}", new JpkDefinitionWriteRequest(d, x.RowVersion!), Web));
            Task<HttpResponseMessage> Approve(JpkDefinitionDetails x) => admin.PostAsJsonAsync($"{Route}/{x.Summary.Id}/approve", new JpkDefinitionVersionRequest(x.RowVersion!), Web);
            Task<JpkDefinitionDetails> Fresh(JpkDefinitionDetails x) => Ok<JpkDefinitionDetails>(admin.GetAsync($"{Route}/{x.Summary.Id}"));
            Task<OwnFieldItem> Add(OwnField x) => Ok<OwnFieldItem>(admin.PostAsJsonAsync(FieldRoute, new OwnFieldWriteRequest(x, true, null), Web));
            Task<JpkDefinitionTrial> Try(JpkDefinitionDetails x, JpkLedgerRequest ledger) =>
                Ok<JpkDefinitionTrial>(admin.PostAsJsonAsync($"{Route}/{x.Summary.Id}/trial", new JpkDefinitionTrialRequest(provision.CompanyId, ledger, null, x.RowVersion!), Web));

            // Tylko administrator instalacji i tylko z tokenem CSRF.
            var create = new JpkDefinitionCreateRequest(Upload(JpkSchemaFixture.LedgerName, JpkSchemaFixture.Ledger()), null, "http://jpk.example.pl", null, "JPK_PKPIR (3)");
            Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync(Route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync(Route, create, Web)).StatusCode);
            admin.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
            await Refused(admin.PostAsJsonAsync(Route, create, Web), HttpStatusCode.BadRequest, "csrf_invalid");
            await GusConfigurationSqlTests.Csrf(admin);
            var start = await Ok<JpkDefinitionsResponse>(admin.GetAsync(Route));
            Assert.Equal((JpkDefinitionDefaults.All.Length, 0), (start.Definitions.Length, start.OwnFields.Length));
            Assert.Equal("JPK_PKPIR (3)", (await Ok<JpkDefinitionDetails>(admin.GetAsync(Route + "/built-in?code=" + Uri.EscapeDataString("JPK_PKPIR (3)")))).Summary.SystemCode);
            await Refused(admin.GetAsync(Route + "/built-in?code=JPK_BRAK"), HttpStatusCode.NotFound, "jpk_definition_not_found");

            // Nowa wersja księgi: ustawienia przechodzą, a uwaga dotyczy tylko nowego pola i miesiąca.
            var bonus = await Add(JpkSchemaFixture.Bonus);
            await Refused(admin.PostAsJsonAsync(FieldRoute, new OwnFieldWriteRequest(JpkSchemaFixture.Bonus, true, null), Web), HttpStatusCode.Conflict, "own_field_exists");
            var draft = await Ok<JpkDefinitionDetails>(admin.PostAsJsonAsync(Route, create, Web));
            Assert.Equal(("JPK_PKPIR (4)", 0, JpkDefinitionStatuses.Draft, 2), (draft.Summary.SystemCode, draft.Definition.FromPeriod, draft.Summary.Status, draft.Changes.Length));
            Assert.Contains(draft.Problems, x => x.Path == "PKPIRWiersz/K_18");
            var stale = draft;
            var content = draft.Definition with { FromPeriod = 202601, Fields = [.. draft.Definition.Fields, new("PKPIRWiersz/K_18", "wpis.pole.premia", JpkMissing.Block, "Uzupełnij premię.")] };
            // Danych formularza ze schematu nie da się podmienić.
            draft = await Save(draft, content with { SystemCode = "JPK_INNY (9)" });
            Assert.Equal(("JPK_PKPIR (4)", 0), (draft.Definition.SystemCode, draft.Problems.Length));
            await Refused(admin.PutAsJsonAsync($"{Route}/{draft.Summary.Id}", new JpkDefinitionWriteRequest(content, stale.RowVersion!), Web), HttpStatusCode.Conflict, "jpk_definition_stale");
            await Refused(Approve(draft), HttpStatusCode.Conflict, "jpk_definition_untested");

            // Próbny plik: bez premii wstrzymany uwagą przy wpisie, z premią — zgodny ze schematem i z różnicą od obecnego pliku.
            var request = new JpkLedgerRequest(JpkLedgerKinds.Kpir, true, January, June, new(Opening: 0, Closing: 0));
            var trial = await Try(draft, request);
            Assert.Equal((false, (int?)entry), (trial.IsValid, Assert.Single(trial.Remarks, x => x.IsBlocking && x.Text == "Uzupełnij premię.").EntryId));
            await Refused(Approve(draft), HttpStatusCode.Conflict, "jpk_definition_untested");
            var own = company + "/own-fields/" + OwnFieldPlaces.Kpir;
            var change = new OwnValuesRequest([new("premia", null, new("premia", 12.5m))]);
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync($"/api/v1/companies/{Guid.NewGuid():D}/own-fields/Kpir/{entry}", change, Web)).StatusCode);
            await Ok<OwnFieldsResponse>(clerk.PutAsJsonAsync($"{own}/{entry}", change, Web));
            await Refused(clerk.PutAsJsonAsync($"{own}/{entry}", new OwnValuesRequest([new("premia", null, new("premia", 99m))]), Web), HttpStatusCode.Conflict, "own_field_conflict");
            await Refused(clerk.PutAsJsonAsync($"{own}/{entry}", new OwnValuesRequest([new("premia", new("premia", 12.5m), new("premia", Text: "dużo"))]), Web), HttpStatusCode.BadRequest, "Premia cyfrowa");
            var values = await Ok<OwnFieldsResponse>(clerk.GetAsync(own));
            Assert.Equal((entry, 12.5m), (Assert.Single(values.Values).RecordId, values.Values[0].Value.Amount!.Value));
            trial = await Try(draft, request);
            Assert.True(trial.IsValid, string.Join(Environment.NewLine, trial.Problems.Concat(trial.Remarks.Select(x => x.Text))));
            Assert.Equal(["12.50"], Values(trial.ContentBase64!, "K_18"));
            Assert.StartsWith("JPK_PKPIR (3)", trial.Compared);
            draft = await Fresh(draft);
            Assert.True(draft.IsTested);

            // Zatwierdzona definicja obowiązuje od razu; nie zmienia się jej, a pola, z którego korzysta, nie da się ukryć.
            var ledgers = company + "/jpk-ledgers";
            Assert.Equal("JPK_PKPIR (3)", (await Ok<JpkLedgerPreview>(clerk.PostAsJsonAsync(ledgers + "/preview", request, Web))).FormLabel);
            var approved = await Ok<JpkDefinitionDetails>(Approve(draft));
            Assert.Equal(JpkDefinitionStatuses.Approved, approved.Summary.Status);
            await Refused(admin.PutAsJsonAsync($"{Route}/{approved.Summary.Id}", new JpkDefinitionWriteRequest(content, approved.RowVersion!), Web), HttpStatusCode.Conflict, "jpk_definition_approved");
            await Refused(admin.PutAsJsonAsync($"{FieldRoute}/{bonus.Id}", new OwnFieldWriteRequest(bonus.Field, false, bonus.RowVersion), Web), HttpStatusCode.Conflict, "own_field_used");
            var preview = await Ok<JpkLedgerPreview>(clerk.PostAsJsonAsync(ledgers + "/preview", request, Web));
            Assert.Equal(("JPK_PKPIR (4)", true), (preview.FormLabel, preview.CanGenerate));
            var ledger = await Generate(clerk, ledgers, request with { Fingerprint = preview.Fingerprint, OperationId = Guid.NewGuid() }, tx, clock);
            Assert.Equal(("12.50", "4"), (Assert.Single(Values(ledger.ContentBase64, "K_18")), ledger.Declaration.FormVariant));

            // Zupełnie nowy plik: brakujący schemat typów podany z adresem, potem wzór od nagłówka księgi.
            await Add(JpkSchemaFixture.Fuel); await Add(JpkSchemaFixture.Mileage);
            var fleet = new JpkDefinitionCreateRequest(Upload(JpkSchemaFixture.FleetName, JpkSchemaFixture.Fleet()), null, null, approved.Summary.Id, null);
            await Refused(admin.PostAsJsonAsync(Route, fleet, Web), HttpStatusCode.BadRequest, "TypyFloty.xsd");
            var second = await Ok<JpkDefinitionDetails>(admin.PostAsJsonAsync(Route, fleet with { Others = [Upload(JpkSchemaFixture.TypesName, JpkSchemaFixture.Types())] }, Web));
            Assert.Equal((0, 2), (second.Changes.Length, second.Files.Length));
            second = await Save(second, JpkSchemaFixture.FleetSettings(second.Definition));
            Assert.Empty(second.Problems);
            var car = await Ok<AssetDetails>(clerk.PostAsJsonAsync(company + "/assets/", new AssetWriteRequest(new("FIX-1", "Ciągnik fikcyjny", Symbol: "746", AcquiredOn: new(2026, 1, 5), AcceptedOn: new(2026, 1, 5),
                EnteredOn: new(2026, 1, 5), AcquisitionKind: AssetAcquisitions.Invoice, Items: [new("Cena zakupu", 50_000)], Terms: [new(202601, DepreciationMethods.Linear, 20)]), OperationId: Guid.NewGuid(), AcceptWarnings: true), Web));
            var all = new JpkLedgerRequest("JPK_FLOTA", true, January, June);
            trial = await Try(second, all);
            Assert.Equal((false, true), (trial.IsValid, trial.Remarks.Any(x => x.IsBlocking && x.Text == "Uzupełnij paliwo pojazdu.")));
            await Ok<OwnFieldsResponse>(clerk.PutAsJsonAsync($"{company}/own-fields/{OwnFieldPlaces.Asset}/{car.Id}", new OwnValuesRequest([new("paliwo", null, new("paliwo", Text: "prąd"))]), Web));
            trial = await Try(second, all);
            Assert.True(trial.IsValid, string.Join(Environment.NewLine, trial.Problems.Concat(trial.Remarks.Select(x => x.Text))));
            Assert.Equal(("E", "1", (string?)null), (Assert.Single(Values(trial.ContentBase64!, "Paliwo")), Assert.Single(Values(trial.ContentBase64!, "LiczbaPojazdow")), trial.Compared));
            Assert.Contains(trial.Remarks, x => !x.IsBlocking && x.Text == "Brak przebiegu.");
            second = await Ok<JpkDefinitionDetails>(Approve(await Fresh(second)));
            Assert.Contains(await Ok<JpkLedgerChoice[]>(clerk.GetAsync(ledgers + "/choices")), x => x.Kind == "JPK_FLOTA" && x.Label == "Pojazdy firmy");
            preview = await Ok<JpkLedgerPreview>(clerk.PostAsJsonAsync(ledgers + "/preview", all, Web));
            Assert.True(preview.CanGenerate, string.Join(Environment.NewLine, preview.Remarks.Select(x => x.Text)));
            var made = await Generate(clerk, ledgers, all with { Input = preview.Input, Fingerprint = preview.Fingerprint, OperationId = Guid.NewGuid() }, tx, clock);
            Assert.Equal(("JPK_FLOTA", 202606), (made.Declaration.FormCode, made.Declaration.Period));

            await ContractorColumns(clerk, company, Add, Company);

            // Przeniesienie do innej instalacji: definicja, schematy i pola własne w jednym pliku.
            var file = await Ok<JpkDefinitionFile>(admin.GetAsync($"{Route}/{second.Summary.Id}/export"));
            await Refused(admin.PostAsJsonAsync(Route + "/import", new JpkDefinitionImportRequest(Convert.ToBase64String("{}"u8)), Web), HttpStatusCode.BadRequest, "jpk_definition_file");
            await using (var db = tx.Context()) await db.OwnFields.Where(x => x.Name == "przebieg").ExecuteDeleteAsync();
            var imported = await Ok<JpkDefinitionDetails>(admin.PostAsJsonAsync(Route + "/import", new JpkDefinitionImportRequest(file.ContentBase64), Web));
            Assert.Equal((JpkDefinitionStatuses.Draft, 0, false), (imported.Summary.Status, imported.Problems.Length, imported.IsTested));
            Assert.Contains((await Ok<JpkDefinitionsResponse>(admin.GetAsync(Route))).OwnFields, x => x.Field.Name == "przebieg");
            await Try(imported, all);
            await Refused(Approve(await Fresh(imported)), HttpStatusCode.Conflict, "jpk_definition_overlap");

            // Wycofanie: wraca wzór programu, a wytworzone pliki zostają.
            await Ok<IncomeTaxDeleted>(admin.DeleteAsync($"{Route}/{approved.Summary.Id}?rowVersion={Uri.EscapeDataString(approved.RowVersion!)}"));
            Assert.Equal("JPK_PKPIR (3)", (await Ok<JpkLedgerPreview>(clerk.PostAsJsonAsync(ledgers + "/preview", request, Web))).FormLabel);
            Assert.Equal(2, (await Ok<DeclarationResponse[]>(clerk.GetAsync(company + "/declarations"))).Length);

            // Historia niezmienna (błąd unieważnia transakcję — na końcu).
            await using (var db = tx.Context())
            {
                Assert.Equal(["Create", "Approve", "Create", "Approve", "Create", "Withdraw"], await db.JpkDefinitionChanges.AsNoTracking()
                    .Where(x => x.ActorId == administrator.Id && x.RecordType == JpkDefinitionChange.Definition).OrderBy(x => x.Id).Select(x => x.Operation).ToArrayAsync());
                var error = await Assert.ThrowsAsync<SqlException>(() => db.JpkDefinitionChanges.Where(x => x.ActorId == administrator.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Operation, "Inna")));
                Assert.True(SqlErrors.IsImmutableHistory(error), error.Message);
            }
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(CompanyDatabaseNames.FileStore(provision.DatabaseName, 2026), provision.CompanyId);
            await DropOwned(provision);
        }
    }

    // ADR-089 §5: pole własne kontrahenta jako kolumna tabeli — układ użytkownika, a sortowanie, filtr, wyszukiwanie i liczby po stronie serwera.
    private static async Task ContractorColumns(HttpClient clerk, string company, Func<OwnField, Task<OwnFieldItem>> add, Func<CompanyDbContext> open)
    {
        var view = company + "/table-views/Contractors";
        var before = await Ok<TableViewResponse>(clerk.GetAsync(view));
        // Układ zapisany, zanim administrator dodał pola — nowe kolumny są w nim widoczne od razu.
        await Ok<TableViewResponse>(clerk.PutAsJsonAsync(view + "/mine", new TableViewRequest(["Code", "Name"], ColumnOrder: [.. before.Columns.Select(x => x.Id)]), Web));
        await add(new(OwnFieldPlaces.Contractor, "segment", "Segment", OwnFieldKinds.Choice, ["detal", "hurt"]));
        await add(new(OwnFieldPlaces.Contractor, "prog", "Próg", OwnFieldKinds.Amount));
        await add(new(OwnFieldPlaces.Contractor, "od_kiedy", "Współpraca od", OwnFieldKinds.Date));
        var shown = await Ok<TableViewResponse>(clerk.GetAsync(view));
        Assert.Equal(["Own:od_kiedy", "Own:prog", "Own:segment"], shown.VisibleColumns.Where(OwnColumns.Is).Order(StringComparer.Ordinal));
        Assert.Equal(["detal", "hurt"], shown.Columns.Single(x => x.Id == "Own:segment").Choices!);
        var hidden = await Ok<TableViewResponse>(clerk.PutAsJsonAsync(view + "/mine",
            new TableViewRequest(["Code", "Own:segment"], RowVersion: shown.UserVersion, ColumnOrder: shown.ColumnOrder), Web));
        Assert.Equal(["Code", "Own:segment"], hidden.VisibleColumns);

        int[] ids;
        await using (var db = open())
        {
            Contractor[] rows = [new("AA", "Fikcyjny A", "PL"), new("BB", "Fikcyjny B", "PL"), new("CC", "Fikcyjny C", "PL")];
            db.Contractors.AddRange(rows);
            await db.SaveChangesAsync();
            ids = [.. rows.Select(x => x.Id)];
        }
        var own = company + "/own-fields/" + OwnFieldPlaces.Contractor;
        await Ok<OwnFieldsResponse>(clerk.PutAsJsonAsync($"{own}/{ids[0]}", new OwnValuesRequest([new("segment", null, new("segment", Text: "hurt")), new("prog", null, new("prog", 10.5m)), new("od_kiedy", null, new("od_kiedy", Date: new(2026, 1, 2)))]), Web));
        await Ok<OwnFieldsResponse>(clerk.PutAsJsonAsync($"{own}/{ids[1]}", new OwnValuesRequest([new("segment", null, new("segment", Text: "detal")), new("prog", null, new("prog", 2m))]), Web));
        await Refused(clerk.PutAsJsonAsync($"{own}/{ids[1]}", new OwnValuesRequest([new("segment", null, new("segment", Text: "hurt"))]), Web), HttpStatusCode.Conflict, "own_field_conflict");

        string[] columns = ["Code", "Own:segment", "Own:prog", "Own:od_kiedy"];
        async Task<ContractorResponse[]> Search(ContractorSearchRequest x) => await Ok<ContractorResponse[]>(clerk.PostAsJsonAsync(company + "/contractors/search", x with { VisibleColumns = columns }, Web));
        async Task<string> Codes(ContractorSearchRequest x) => string.Join(" ", (await Search(x)).Select(c => c.Code));
        // Puste wartości na końcu (także własna firma), kwoty jak liczby.
        Assert.Equal("BB AA FIRMA CC", await Codes(new(Sort: [new("Own:prog")])));
        Assert.Equal("AA BB FIRMA CC", await Codes(new(Sort: [new("Own:segment", true)])));
        Assert.Equal("AA", await Codes(new(Query: "hur")));
        Assert.Equal("AA", await Codes(new(Filters: [new("Own:prog", From: "5")])));
        Assert.Equal("AA", await Codes(new(Filters: [new("Own:od_kiedy", From: "2026-01-01", To: "2026-01-31")])));
        Assert.Equal("BB CC FIRMA", await Codes(new(Sort: [new("Code")], Filters: [new("Own:segment", ["detal"], Empty: true)])));
        var row = (await Search(new(Sort: [new("Code")])))[0];
        Assert.Equal(("hurt", 10.5m, new DateOnly(2026, 1, 2)), (OwnColumns.Cell(row.OwnValues, "Own:segment"), OwnColumns.Cell(row.OwnValues, "Own:prog"), OwnColumns.Cell(row.OwnValues, "Own:od_kiedy")));
        var filtered = new ContractorSearchRequest(VisibleColumns: columns, Filters: [new("Own:segment", ["detal"])]);
        Assert.Equal(new TableCountResponse(1, 4), await Ok<TableCountResponse>(clerk.PostAsJsonAsync(company + "/contractors/count", filtered, Web)));
        foreach (var (column, expected) in new[] { ("Own:segment", 3), ("Own:prog", 3), ("Own:od_kiedy", 2) })
        {
            var values = await Ok<TableColumnValuesResponse>(clerk.PostAsJsonAsync(company + "/contractors/column-values", new ContractorColumnValuesRequest(new(VisibleColumns: columns), column), Web));
            Assert.Equal((expected, 4), (values.Values.Length, values.Values.Sum(x => x.Count)));
        }
        // Pole nieznane instalacji nie jest kolumną.
        Assert.Equal(HttpStatusCode.BadRequest, (await clerk.PostAsJsonAsync(company + "/contractors/search", new ContractorSearchRequest(VisibleColumns: ["Code", "Own:brak"]), Web)).StatusCode);
    }

    // Pierwszy plik roku czeka na bazę plików, którą zakłada usługa Operations.
    private static async Task<JpkLedgerGenerated> Generate(HttpClient client, string route, JpkLedgerRequest request, PreservedSystemTransaction tx, TimeProvider clock)
    {
        using (var response = await client.PostAsJsonAsync(route, request, Web))
        {
            if (response.StatusCode == HttpStatusCode.Created) return (await response.Content.ReadFromJsonAsync<JpkLedgerGenerated>(Web))!;
            Assert.Contains("file_store_pending", await response.Content.ReadAsStringAsync());
        }
        await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
        return await Ok<JpkLedgerGenerated>(client.PostAsJsonAsync(route, request, Web));
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static async Task Refused(Task<HttpResponseMessage> call, HttpStatusCode status, string code)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Contains(code, text);
    }
}
