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
        LegacyFixture Data() => LegacyFixture.Company().Set("KPK", 0, "RM", "2018.01").Set("RVK", 0, "RM", "2018.01").Set("RVK", 0, "OPIS", "Sprzedaż opodatkowana").Set("KD", 0, "LP", "4").Set("DK", 1, "MIASTO", "Nowe Miasto").Set("DK", 1, "KONTO", "61 1090 1014 0000 0712 1981 2874").Set("DK", 1, "TEL", "600 100 200")
            .Add("DKA", ("DST_KLI", "0001"), ("NAZWA", "Dawna Łódź"), ("MIASTO", "Stare Miasto"))
            .Add("DKA", ("DST_KLI", "0001"), ("DATAOD", "2022.03.01"), ("NAZWA", "Żółta Łódź"), ("NAZWA_CD", "spółka z o.o."), ("MIASTO", "Nowe Miasto"))
            .Document("A00001", "2019.04.10", "FS", "FS/1/2019", "0001", "S", "S1", "N", 10.00m, 2.30m).Set("KD", 2, "ZAPLATA", "przelew").Set("KD", 0, "ZAPLATA", "przedpłata")
            .Add("PVAT", ("ROK", "2023"), ("OKR", "M"), ("MSC", "05"), ("NALEZNY", "230.00"), ("ZAKUP_VAT", "46.00"))
            .Add("PVAT", ("ROK", "2023"), ("OKR", "M"), ("MSC", "06"), ("PRZENIES", "12.34"))
            .Add("KTLG", ("KOD_TU", "P1"), ("NAZWA", "Krzesło fikcyjne"), ("KOD", "KRZ-1"), ("KTU", "T"), ("JM", "szt"), ("SV", "23"), ("JPK_VAT", "GTU_12"))
            .Add("KTLG", ("KOD_TU", "P2"), ("NAZWA", "Usługa fikcyjna"), ("KTU", "U"), ("JM", "usł"), ("SV", "17"))
            .Add("KTLG", ("KOD_TU", "P3"), ("NAZWA", "! NIEZNANY TOWAR"))
            .Add("KTLG", ("KOD_TU", "P4"), ("NAZWA", "Stół fikcyjny"), ("KTU", "T"), ("SV", "8"));
        var request = Package(Data());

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
        Assert.Equal((false, (int?)null, 2023), (scan.IsBlocked, scan.BatchId, scan.Years[^1].Year));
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
        await Products(client, asReader, $"{route}/{batch.Id}/products", Company);
        await Documents(client, asReader, $"{route}/{batch.Id}", Company);
        await Ledger(client, asReader, $"{route}/{batch.Id}", Company);
        await Again(client, route, async vat => await Ok<LegacyBatch>(client.PostAsJsonAsync(route, Package(Data().Set("RV", 0, "VAT", vat).Set("RVV", 0, "VAT", vat))), HttpStatusCode.Created), Company);
        await Assets(client, asReader, route, batch.Id, async data => await Ok<LegacyBatch>(client.PostAsJsonAsync(route, Package(data)), HttpStatusCode.Created), Data, Company);
        await Closing(client, asReader, route, Company);
        await Rollback(client, asReader, route, Company);
    });

    // §10.15 i ADR-089 §12: cel i miejsce trafiają do pól własnych wskazanych przez użytkownika — także w dokumentach przeniesionych wcześniej. Dalej ta sama
    // firma sprawdza pola własne dokumentu, jego pozycji i towaru: szukanie, filtr, sortowanie, zapis treści dokumentu, cofnięcie i wycofanie importu.
    [ProvisioningSqlFact]
    public Task PurposeAndPlace_GoToOwnFields_AndFollowTheirRecords() => InCompany(async x =>
    {
        var client = x.Client;
        var company = x.Route[..x.Route.LastIndexOf('/')];
        await Execute(x.DatabaseName, "UPDATE core.Contractors SET TaxId = '1234563218' WHERE Id = 0");
        var data = LegacyFixture.Company().Set("RVK", 0, "OPIS", "Sprzedaż opodatkowana").Set("KD", 0, "CEL", "Remont biura").Set("KD", 1, "CEL", "Serwis").Set("KD", 1, "MIEJSCE", "Hala 2").Set("DK", 1, "CEL", "Targi")
            .Add("KTLG", ("KOD_TU", "P1"), ("NAZWA", "Usługa A"), ("JM", "szt")).Add("KTLG", ("KOD_TU", "P2"), ("NAZWA", "Usługa B"), ("JM", "szt"))
            .Add("RVP", ("NR_DOK", "S00001"), ("LP", "1"), ("KOD_TU", "P1"), ("IL", "1"), ("CENA", "400.00"), ("NETTO", "400.00"), ("KAT_RV", "N"), ("SV", "23"), ("MIEJSCE", "Biuro"))
            .Add("RVP", ("NR_DOK", "S00001"), ("LP", "2"), ("KOD_TU", "P2"), ("IL", "1"), ("CENA", "600.00"), ("NETTO", "600.00"), ("KAT_RV", "N"), ("SV", "23"), ("MIEJSCE", "Magazyn"));
        async Task<OwnFieldItem> Define(string place, string name, string label, string kind) =>
            await Ok<OwnFieldItem>(client.PostAsJsonAsync("/api/v1/installation/own-fields", new OwnFieldWriteRequest(new(place, name, label, kind), true, null)));
        await Define(OwnFieldPlaces.Document, "cel", "Cel", OwnFieldKinds.Text);
        await Define(OwnFieldPlaces.Document, "budzet", "Budżet", OwnFieldKinds.Amount);
        await Define(OwnFieldPlaces.DocumentLine, "miejsce", "Miejsce", OwnFieldKinds.Text);
        await Define(OwnFieldPlaces.Contractor, "cel_wyjazdu", "Cel wyjazdu", OwnFieldKinds.Text);
        await Define(OwnFieldPlaces.Product, "regal", "Regał", OwnFieldKinds.Text);
        await Define(OwnFieldPlaces.VatEntry, "sprawa", "Sprawa", OwnFieldKinds.Text);

        var request = new LegacyPackageRequest("FIKCYJNA", Convert.ToBase64String(data.Zip()));
        await Fails(client.PostAsJsonAsync(x.Route, request), HttpStatusCode.Conflict, "file_store_pending");
        Assert.True(await x.Worker());
        var root = $"{x.Route}/{(await Ok<LegacyBatch>(client.PostAsJsonAsync(x.Route, request), HttpStatusCode.Created)).Id}";
        var view = await Ok<LegacyMappingView>(client.GetAsync(root + "/mappings"));
        Assert.All(view.Rows.Where(r => r.Kind != LegacyMappingKinds.OwnField), r => Assert.True(r.Proposal is not null, $"{r.Kind} {r.Key}: {r.Remark}"));
        var own = view.Rows.Where(r => r.Kind == LegacyMappingKinds.OwnField).ToDictionary(r => r.Key);
        Assert.Equal(["DK.CEL", "KD.CEL", "KD.MIEJSCE", "RVP.MIEJSCE"], own.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((new LegacyTarget(OwnField: "cel"), new LegacyTarget(OwnField: "miejsce")), (own["KD.CEL"].Proposal, own["RVP.MIEJSCE"].Proposal)); // ta sama nazwa — propozycja
        Assert.Null(own["KD.MIEJSCE"].Proposal); Assert.Null(own["DK.CEL"].Proposal);
        LegacyMappingWrite Write(string key, string? field) => new(LegacyMappingKinds.OwnField, key, new(OwnField: field), own[key].RowVersion);
        await Fails(client.PutAsJsonAsync(root + "/mappings", new[] { Write("KD.CEL", "budzet") }), HttpStatusCode.BadRequest, "validation_failed"); // pole kwoty
        await Fails(client.PutAsJsonAsync(root + "/mappings", new[] { Write("KD.CEL", "miejsce") }), HttpStatusCode.BadRequest, "validation_failed"); // pole pozycji
        await Ok<LegacyMappingView>(client.PutAsJsonAsync(root + "/mappings", view.Rows.Where(r => r.Kind != LegacyMappingKinds.OwnField).Select(r => new LegacyMappingWrite(r.Kind, r.Key, r.Proposal!, r.RowVersion))
            .Concat([Write("RVP.MIEJSCE", "miejsce"), Write("KD.MIEJSCE", null)]).ToArray()));

        var contractors = await Ok<LegacyContractorView>(client.GetAsync(root + "/contractors"));
        Assert.Equal(2, (await Ok<LegacyContractorMoved>(client.PostAsJsonAsync(root + "/contractors", new LegacyContractorMove(contractors.PlanToken)))).Created);
        // Brak decyzji o celu nie wstrzymuje dokumentów — jest uwaga.
        var plan = await Ok<LegacyDocumentView>(client.GetAsync(root + "/documents"));
        Assert.All(plan.Rows, r => Assert.Equal(LegacyDocumentStates.Ready, r.State));
        Assert.Contains("nie ma jeszcze", plan.Rows.Single(r => r.Key == "S00001").Remark, StringComparison.Ordinal);
        var moved = await Ok<LegacyDocumentMoved>(client.PostAsJsonAsync(root + "/documents", new LegacyDocumentMove(plan.PlanToken)));
        Assert.Equal(2, moved.Created);
        var (sale, purchase) = (moved.View.Rows.Single(r => r.Key == "S00001").DocumentId!.Value, moved.View.Rows.Single(r => r.Key == "Z00001").DocumentId!.Value);

        async Task<DocumentResponse> Read(int id) => await Ok<DocumentResponse>(client.GetAsync($"{company}/documents/{id}"));
        static string? Text(OwnRecordValue[]? values, int line) => values?.SingleOrDefault(v => v.RecordId == line)?.Value.Text;
        var document = await Read(sale);
        Assert.Equal(["Biuro", "Magazyn"], document.LineIds.Select(id => Text(document.LineOwnValues, id)));
        Assert.True(document.OwnValues is null or { Length: 0 });

        // Pole wskazane później uzupełnia przeniesione rekordy, ale nie zastępuje tego, co wpisał użytkownik.
        await Ok<OwnFieldsResponse>(client.PutAsJsonAsync($"{company}/own-fields/{OwnFieldPlaces.Document}/{purchase}", new OwnValuesRequest([new("cel", null, new("cel", Text: "Mój wpis"))])));
        own = (await Ok<LegacyMappingView>(client.GetAsync(root + "/mappings"))).Rows.Where(r => r.Kind == LegacyMappingKinds.OwnField).ToDictionary(r => r.Key);
        Assert.Equal(2, (await Ok<LegacyMappingView>(client.PutAsJsonAsync(root + "/mappings", new[] { Write("KD.CEL", "cel"), Write("DK.CEL", "cel_wyjazdu") }))).Filled);
        Assert.Equal(("Remont biura", "Mój wpis"), ((await Read(sale)).OwnValues!.Single().Text, (await Read(purchase)).OwnValues!.Single().Text));
        await using (var db = x.Company())
        {
            var contractor = await db.Contractors.Where(c => c.Code == "ŁÓDŹ").Select(c => c.Id).SingleAsync();
            Assert.Equal("Targi", (await db.OwnFieldValues.SingleAsync(v => v.ContractorId == contractor)).Text);
            Assert.Equal(2, await db.DocumentChanges.CountAsync(c => c.RecordType == "OwnFields:Document" && c.CorrelationId.StartsWith("legacy-") && c.RecordId == sale || c.RecordType == "OwnFields:Contractor" && c.RecordId == contractor));
        }

        // Lista dokumentów: szukanie, filtr, sortowanie, wartości filtru i kolumna w odpowiedzi.
        await Ok<OwnFieldsResponse>(client.PutAsJsonAsync($"{company}/own-fields/{OwnFieldPlaces.Document}/{sale}", new OwnValuesRequest([new("budzet", null, new("budzet", Amount: 1500.5m))])));
        async Task<int[]> Find(DocumentSearchRequest value) => [.. (await Ok<DocumentListItem[]>(client.PostAsJsonAsync(company + "/documents/search", value))).Select(r => r.Id)];
        Assert.Equal([sale], await Find(new("remont")));
        Assert.Equal([sale], await Find(new("magazyn"))); // także pole pozycji
        Assert.Equal([purchase], await Find(new(Filters: [new("Own:cel", ["Mój wpis"])])));
        Assert.Equal([sale], await Find(new(Filters: [new("Own:budzet", From: "1000", To: "2000")])));
        Assert.Equal([purchase], await Find(new(Filters: [new("Own:budzet", Empty: true)])));
        Assert.Equal([purchase, sale], await Find(new(Sort: [new("Own:cel", false)])));
        Assert.Equal([sale, purchase], await Find(new(Sort: [new("Own:cel", true)])));
        var values = await Ok<TableColumnValuesResponse>(client.PostAsJsonAsync(company + "/documents/column-values", new DocumentColumnValuesRequest(new(), "Own:cel")));
        Assert.Equal(["Mój wpis", "Remont biura"], values.Values.Select(v => v.Value));

        // Zapis komórki pozycji zakłada pozycje od nowa — pola własne zostają przy swoich pozycjach; cofnięcie też.
        document = await Read(sale);
        var patched = await Ok<DocumentFieldsResponse>(client.PatchAsJsonAsync($"{company}/documents/{sale}/fields",
            new DocumentFieldsRequest(Guid.NewGuid(), [new("Line.Name", "Usługa po zmianie", document.Data.Lines![0].Name, 1)], RowVersion: document.RowVersion)));
        var after = await Read(sale);
        Assert.Equal(("Usługa po zmianie", "Biuro", "Magazyn"), (after.Data.Lines![0].Name, Text(after.LineOwnValues, after.LineIds[0]), Text(after.LineOwnValues, after.LineIds[1])));
        await Ok<DocumentFieldsResponse>(client.PatchAsJsonAsync($"{company}/documents/{sale}/fields", new DocumentFieldsRequest(Guid.NewGuid(), patched.Undo!.Changes, RestoreChangeId: patched.Undo.RestoreChangeId, RowVersion: after.RowVersion)));
        after = await Read(sale);
        Assert.Equal(("Usługa A", "Biuro", "Magazyn"), (after.Data.Lines![0].Name, Text(after.LineOwnValues, after.LineIds[0]), Text(after.LineOwnValues, after.LineIds[1])));

        // Formularz: kolejność pozycji odwrócona i nowa pozycja z tą samą nazwą — decyduje wskazana pozycja źródłowa, nie nazwa ani numer.
        var lines = after.Data.Lines!;
        await Ok<DocumentResponse>(client.PutAsJsonAsync($"{company}/documents/{sale}", new DocumentWriteRequest(after.Data with { Lines = [lines[1] with { LineNumber = 1 }, lines[1] with { LineNumber = 2 }, lines[0] with { LineNumber = 3 }] }, after.RowVersion)
        { LineSources = [after.LineIds[1], null, after.LineIds[0]] }));
        after = await Read(sale);
        Assert.Equal(["Magazyn", null, "Biuro"], after.LineIds.Select(id => Text(after.LineOwnValues, id)));
        // Usunięta pozycja: wartość znika razem z nią, a w historii dokumentu zostaje.
        await Ok<DocumentResponse>(client.PutAsJsonAsync($"{company}/documents/{sale}", new DocumentWriteRequest(after.Data with { Lines = after.Data.Lines![..1] }, after.RowVersion) { LineSources = [after.LineIds[0]] }));
        after = await Read(sale);
        Assert.Equal("Magazyn", Assert.Single(after.LineOwnValues!).Value.Text);
        await using (var db = x.Company())
            Assert.Contains(await db.DocumentChanges.Where(c => c.RecordType == "OwnFields:DocumentLine" && c.RecordId == sale && c.AfterJson == null).Select(c => c.BeforeJson).ToListAsync(), json => json!.Contains("Biuro", StringComparison.Ordinal));

        // Towar: pole własne w tabeli kartoteki.
        var products = await Ok<DocumentDictionaryRow[]>(client.PostAsJsonAsync(company + "/document-dictionaries/Products/search", new DocumentDictionarySearchRequest()));
        if (products.Length == 0)
            products = [await Ok<DocumentDictionaryRow>(client.PostAsJsonAsync(company + "/document-dictionaries/Products", new DocumentDictionaryWriteRequest(new() { ["Name"] = "Krzesło fikcyjne", ["ProductType"] = "Goods", ["IsActive"] = "true" }, OperationId: Guid.NewGuid())), HttpStatusCode.Created)];
        await Ok<OwnFieldsResponse>(client.PutAsJsonAsync($"{company}/own-fields/{OwnFieldPlaces.Product}/{products[0].Id}", new OwnValuesRequest([new("regal", null, new("regal", Text: "A-12"))])));
        foreach (var search in new DocumentDictionarySearchRequest[] { new("a-12"), new(Filters: [new("Own:regal", ["A-12"])]), new(Sort: [new("Own:regal", true)]) })
            Assert.Equal("A-12", (await Ok<DocumentDictionaryRow[]>(client.PostAsJsonAsync(company + "/document-dictionaries/Products/search", search)))[0].OwnValues!.Single().Text);

        // Wiersz ewidencji VAT: filtr, sortowanie i suma według pola własnego.
        int entry;
        await using (var db = x.Company()) entry = await db.VatRegisterEntries.Where(e => e.DocumentId == sale).Select(e => e.Id).SingleAsync();
        await Ok<OwnFieldsResponse>(client.PutAsJsonAsync($"{company}/own-fields/{OwnFieldPlaces.VatEntry}/{entry}", new OwnValuesRequest([new("sprawa", null, new("sprawa", Text: "S/12"))])));
        var entries = new VatEntrySearchRequest(VatRegisterKind.Sale, null, new(TablePeriods.VatPeriod, 202301, 202312));
        foreach (var search in new[] { entries with { Filters = [new("Own:sprawa", ["S/12"])] }, entries with { Sort = [new("Own:sprawa", true)] } })
            Assert.Equal((entry, "S/12"), (await Ok<VatEntryTableItem[]>(client.PostAsJsonAsync(company + "/vat-register/entries/search", search))).Select(e => (e.Id, e.OwnValues?.Single().Text)).Single());
        Assert.Equal(0, (await Ok<VatEntryTotals>(client.PostAsJsonAsync(company + "/vat-register/entries/totals", entries with { Filters = [new("Own:sprawa", ["inna"])] }))).Rows);

        // Wycofanie: dokument z polem własnym wpisanym przez użytkownika zostaje; wartości z samego importu nie przeszkadzają.
        var rollback = await Ok<LegacyRollbackView>(client.GetAsync(x.Route + "/rollback"));
        Assert.Equal(0, rollback.Documents);
        Assert.Contains(rollback.Kept, k => k.Label.Contains("ABC/7", StringComparison.Ordinal));
    });

    // §10.11: wycofanie usuwa to, co założył import i czego nikt w Vatowcu nie zmienił. Dokument zmieniony po przeniesieniu zostaje w całości, kontrahenci
    // zostają, zamknięte miesiące otwierają się tylko za zgodą, a dane da się przenieść jeszcze raz.
    private static async Task Rollback(HttpClient client, HttpClient reader, string root, Func<CompanyDbContext> company)
    {
        var route = root + "/rollback";
        await Fails(reader.GetAsync(route), HttpStatusCode.Forbidden);
        int touched;
        (int Documents, int Vat, int Ledger, int Assets, int Contractors) before;
        await using (var db = company())
        {
            var created = await db.LegacyRecordLinks.Where(x => x.SourceTable == "KD" && x.IsCreated).Select(x => x.TargetId).ToListAsync();
            touched = await db.Documents.Where(x => created.Contains(x.Id) && db.VatRegisterEntries.Any(e => e.DocumentId == x.Id)).OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
            // Zmiana w Vatowcu po przeniesieniu — wpis historii spoza importu, jak przy zapisie formularza.
            db.DocumentChanges.Add(new DocumentChange("Document", touched, Guid.NewGuid(), Guid.NewGuid(), "fikcyjny", DateTimeOffset.UtcNow, "edycja-w-vatowcu", "{}", "{}"));
            await db.SaveChangesAsync();
            before = (await db.Documents.CountAsync(), await db.VatRegisterEntries.CountAsync(), await db.KpirEntries.CountAsync() + await db.RevenueEntries.CountAsync(),
                await db.Assets.CountAsync(), await db.Contractors.CountAsync());
        }
        var view = await Ok<LegacyRollbackView>(client.GetAsync(route));
        Assert.True(view is { Documents: > 0, VatEntries: > 0, Contractors: > 0, Products: 2 } && view.LedgerEntries + view.RevenueEntries > 0, $"{view}");
        Assert.Contains(view.Kept, k => k.Reason == LegacyRollback.Touched);
        Assert.NotEmpty(view.ClosedPeriods);
        await Fails(reader.PostAsJsonAsync(route, new LegacyRollbackRequest(view.PlanToken, true)), HttpStatusCode.Forbidden);
        await Fails(client.PostAsJsonAsync(route, new LegacyRollbackRequest("stary", true)), HttpStatusCode.Conflict, "legacy_plan_stale");
        await Fails(client.PostAsJsonAsync(route, new LegacyRollbackRequest(view.PlanToken, false)), HttpStatusCode.Conflict, "confirmation_required");
        Assert.Equal(view.PlanToken, (await Ok<LegacyRollbackView>(client.PostAsJsonAsync(route, new LegacyRollbackRequest(view.PlanToken, true)))).PlanToken);

        await using (var db = company())
        {
            Assert.Equal((before.Documents - view.Documents, before.Vat - view.VatEntries, before.Ledger - view.LedgerEntries - view.RevenueEntries, before.Assets - view.Assets, before.Contractors),
                (await db.Documents.CountAsync(), await db.VatRegisterEntries.CountAsync(), await db.KpirEntries.CountAsync() + await db.RevenueEntries.CountAsync(), await db.Assets.CountAsync(),
                    await db.Contractors.CountAsync()));
            Assert.True(await db.Documents.AnyAsync(x => x.Id == touched) && await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == touched));
            Assert.False(await db.LegacyRecordLinks.AnyAsync(x => x.SourceTable == "KTLG"));
            Assert.Equal(2, await db.DocumentChanges.CountAsync(x => x.RecordType == "Products" && x.AfterJson == null && x.CorrelationId.StartsWith("legacy-")));
            var periods = view.ClosedPeriods.Select(x => x.Area + x.Period).ToArray();
            Assert.DoesNotContain(await db.ClosedPeriods.Select(x => x.Area + x.Period).ToListAsync(), periods.Contains);
            Assert.Equal(view.ClosedPeriods.Length, await db.DocumentChanges.CountAsync(x => x.RecordType == "ClosedPeriod" && x.AfterJson == null && x.CorrelationId.StartsWith("legacy-")));
            Assert.Equal(view.Documents, await db.DocumentChanges.CountAsync(x => x.RecordType == "Document" && x.AfterJson == null && x.CorrelationId.StartsWith("legacy-")));
            var links = await db.LegacyRecordLinks.Where(x => x.SourceTable == "KD" && x.IsCreated).Select(x => x.TargetId).ToListAsync();
            Assert.Contains(touched, links);
            Assert.True(await db.Documents.CountAsync(x => links.Contains(x.Id)) == links.Count, "Powiązania wskazują tylko dokumenty, które zostały.");
            Assert.All(await db.LegacyImportBatches.ToListAsync(), x => Assert.Equal(LegacyImportBatch.Open, x.State));
        }
        // Zostało tylko to, czego wycofanie nie usuwa.
        var again = await Ok<LegacyRollbackView>(client.GetAsync(route));
        Assert.True(again.IsEmpty);
        await Fails(client.PostAsJsonAsync(route, new LegacyRollbackRequest(again.PlanToken, true)), HttpStatusCode.Conflict, "legacy_nothing_ready");

        // Usunięte dokumenty wracają jako gotowe i przenoszą się jeszcze raz.
        var documents = $"{root}/{(await Ok<LegacyBatch[]>(client.GetAsync(root)))[0].Id}/documents";
        var plan = await Ok<LegacyDocumentView>(client.GetAsync(documents));
        Assert.Contains(plan.Rows, x => x.State == LegacyDocumentStates.Ready);
        var moved = await Ok<LegacyDocumentMoved>(client.PostAsJsonAsync(documents, new LegacyDocumentMove(plan.PlanToken)));
        Assert.True(moved.Created > 0, $"{moved.Created}");
    }

    // Zgodny miesiąc zamyka się od razu, z różnicą dopiero z wyjaśnieniem; zakończony import wstrzymuje kroki do wznowienia.
    private static async Task Closing(HttpClient client, HttpClient reader, string root, Func<CompanyDbContext> company)
    {
        var route = $"{root}/{(await Ok<LegacyBatch[]>(client.GetAsync(root)))[0].Id}";
        await Fails(reader.GetAsync(route + "/closing"), HttpStatusCode.Forbidden);
        var view = await Ok<LegacyClosingView>(client.GetAsync(route + "/closing"));
        static LegacyClosingMonth Month(LegacyClosingRow x) => new(x.Area, x.Period);
        var proposed = view.Rows.First(x => x.State == LegacyClosingStates.Proposed);
        var differs = view.Rows.First(x => x.State == LegacyClosingStates.Differs);
        await Fails(client.PostAsJsonAsync(route + "/closing", new LegacyClosingRequest("stary", [Month(proposed)])), HttpStatusCode.Conflict, "legacy_plan_stale");
        await Fails(client.PostAsJsonAsync(route + "/closing", new LegacyClosingRequest(view.PlanToken, [Month(proposed), Month(differs)])), HttpStatusCode.BadRequest, "validation_failed");
        view = await Ok<LegacyClosingView>(client.PostAsJsonAsync(route + "/closing", new LegacyClosingRequest(view.PlanToken, [Month(proposed)])));
        view = await Ok<LegacyClosingView>(client.PostAsJsonAsync(route + "/closing", new LegacyClosingRequest(view.PlanToken, [Month(differs)], "wyjaśnione")));
        Assert.Equal((LegacyClosingStates.Closed, "Import ze starego VATowca: wyjaśnione"), (view.Rows.Single(x => Month(x) == Month(differs)).State, view.Rows.Single(x => Month(x) == Month(differs)).Notes));
        await using (var db = company())
        {
            var closed = await db.ClosedPeriods.Where(x => x.Notes!.StartsWith("Import ze starego")).Select(x => x.Id).ToListAsync();
            Assert.Equal((2, 2), (closed.Count, await db.DocumentChanges.CountAsync(x => x.RecordType == "ClosedPeriod" && closed.Contains(x.RecordId) && x.CorrelationId.StartsWith("legacy-"))));
        }

        view = await Ok<LegacyClosingView>(client.PostAsJsonAsync(route + "/completion", new LegacyCompletion(view.PlanToken, true)));
        Assert.True(view.IsCompleted);
        Assert.All(await Ok<LegacyBatch[]>(client.GetAsync(root)), x => Assert.Equal(LegacyBatchStates.Completed, x.State));
        foreach (var step in new[] { "contractors", "documents", "ledger", "assets" })
            await Fails(client.PostAsJsonAsync($"{route}/{step}", new { planToken = "x" }), HttpStatusCode.Conflict, "legacy_import_completed");
        Assert.False((await Ok<LegacyClosingView>(client.PostAsJsonAsync(route + "/completion", new LegacyCompletion(view.PlanToken, false)))).IsCompleted);
    }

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
                await SampleStep3(x, $"{x.Route}/{batch.Id}", report);
                await SampleStep4(x, $"{x.Route}/{batch.Id}", report);
                await SampleStep5(x, $"{x.Route}/{batch.Id}", report);
                var closing = await Ok<LegacyClosingView>(x.Client.GetAsync($"{x.Route}/{batch.Id}/closing"));
                report.Add("zakończenie: " + Counts(closing.Rows.Select(r => $"{r.Area} {r.State}")) + "; zostało: " + string.Join(", ", closing.OpenWork.Select(o => $"{o.Step} {o.Count}")));
            });
        if (Environment.GetEnvironmentVariable("VATOWIEC_LEGACY_REPORT") is { Length: > 0 } path) await File.WriteAllLinesAsync(path, report);
    }

    private static string Counts(IEnumerable<string> values) => string.Join(", ", values.GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));
    // Uwagi bez numerów i nazw — do raportu trafiają tylko liczby.
    private static string Anonymous(string? text) => System.Text.RegularExpressions.Regex.Replace(text ?? "", @"[A-Z]*\d[\w/.\-]*|„[^”]*”", "#");

    private static async Task SampleStep3(Setup x, string route, List<string> report)
    {
        var view = await Ok<LegacyDocumentView>(x.Client.GetAsync(route + "/documents"));
        report.Add("dokumenty: " + Counts(view.Rows.Select(d => d.State)));
        report.Add("czekają, bo: " + Counts(view.Rows.Where(d => d.State is LegacyDocumentStates.Waiting or LegacyDocumentStates.Decision).Select(d => Anonymous(d.Remark))));
        report.Add("uwagi gotowych: " + Counts(view.Rows.Where(d => d.State == LegacyDocumentStates.Ready && d.Remark is not null).Select(d => Anonymous(d.Remark))));
        var ready = view.Rows.Count(d => d.State == LegacyDocumentStates.Ready);
        var (created, portions, slowest, started) = (0, 0, 0.0, DateTime.UtcNow);
        while (view.Rows.Any(d => d.State == LegacyDocumentStates.Ready))
        {
            var one = DateTime.UtcNow;
            var moved = await Ok<LegacyDocumentMoved>(x.Client.PostAsJsonAsync(route + "/documents", new LegacyDocumentMove(view.PlanToken)));
            (created, portions, slowest, view) = (created + moved.Created, portions + 1, Math.Max(slowest, (DateTime.UtcNow - one).TotalSeconds), moved.View);
        }
        Assert.Equal(ready, created);
        await using var db = x.Company();
        Assert.Equal(created, await db.Documents.CountAsync());
        report.Add($"przeniesione: {created} w {portions} porcjach, najdłuższa {slowest:0.0} s, razem {(DateTime.UtcNow - started).TotalSeconds:0.0} s; pozycje {await db.DocumentLines.CountAsync()}, wiersze ewidencji {await db.VatRegisterEntries.CountAsync()}, "
            + $"do wglądu {await db.VatRegisterEntries.CountAsync(e => e.ExclusionReason == VatEntryExclusion.Archive)}, relacje {await db.DocumentRelations.CountAsync()}, rozliczenia VAT {await db.LegacyVatSettlements.CountAsync()}");
        var check = await Ok<LegacyVatCheck>(x.Client.GetAsync(route + "/vat-check"));
        report.Add($"uzgodnienie VAT: zgodne {check.Rows.Count(r => r.IsEqual)}, różne {check.Rows.Count(r => !r.IsEqual)}; podatek inny niż w rozliczeniu {check.Rows.Count(r => r.OldTax is { } tax && Math.Abs(tax - r.OldVat) >= 1)}; nadwyżka {(check.CarryPeriod is null ? "brak" : "jest")}");
        report.Add("różne, bo: " + Counts(check.Rows.Where(r => !r.IsEqual).Select(r => Anonymous(r.Remark))));
    }

    private static async Task SampleStep4(Setup x, string route, List<string> report)
    {
        var view = await Ok<LegacyLedgerView>(x.Client.GetAsync(route + "/ledger"));
        report.Add("formy: " + string.Join(", ", view.Forms.Select(f => $"{f.Period} {f.Form ?? "nieznana"}")));
        if (view.HasMissingForms) view = await Ok<LegacyLedgerView>(x.Client.PostAsJsonAsync(route + "/ledger/forms", new LegacyLedgerMove(view.PlanToken)));
        report.Add("księga: " + Counts(view.Rows.Select(r => $"{r.State} {r.Target}")));
        report.Add("czekają, bo: " + Counts(view.Rows.Where(r => r.State == LegacyLedgerStates.Waiting).Select(r => Anonymous(r.Remark))));
        report.Add("poza księgą, bo: " + Counts(view.Rows.Where(r => r.State == LegacyLedgerStates.Skipped).Select(r => Anonymous(r.Remark))));
        var ready = view.Rows.Count(r => r.State == LegacyLedgerStates.Ready);
        var (created, portions, slowest, started) = (0, 0, 0.0, DateTime.UtcNow);
        while (view.Rows.Any(r => r.State == LegacyLedgerStates.Ready))
        {
            var one = DateTime.UtcNow;
            var moved = await Ok<LegacyLedgerMoved>(x.Client.PostAsJsonAsync(route + "/ledger", new LegacyLedgerMove(view.PlanToken)));
            (created, portions, slowest, view) = (created + moved.Created, portions + 1, Math.Max(slowest, (DateTime.UtcNow - one).TotalSeconds), moved.View);
        }
        Assert.Equal(ready, created);
        await using var db = x.Company();
        report.Add($"wpisy: {created} w {portions} porcjach, najdłuższa {slowest:0.0} s, razem {(DateTime.UtcNow - started).TotalSeconds:0.0} s; księga {await db.KpirEntries.CountAsync()} (bez Lp. {await db.KpirEntries.CountAsync(e => e.LegacyNumber == 0)}), "
            + $"ewidencja przychodów {await db.RevenueEntries.CountAsync()} (bez Lp. {await db.RevenueEntries.CountAsync(e => e.LegacyNumber == 0)}), spisy {await db.KpirInventories.CountAsync()}");
        var check = await Ok<LegacyTaxCheck>(x.Client.GetAsync(route + "/tax-check"));
        report.Add($"uzgodnienie podatku: zgodne {check.Rows.Count(r => r.IsEqual)}, różne {check.Rows.Count(r => !r.IsEqual)}, z rozliczeniem {check.Rows.Count(r => r.Settlement is not null)}");
        report.Add("uwagi uzgodnienia: " + Counts(check.Rows.Where(r => r.Remark is not null).Select(r => Anonymous(r.Remark))));
    }

    private static async Task SampleStep5(Setup x, string route, List<string> report)
    {
        var view = await Ok<LegacyAssetView>(x.Client.GetAsync(route + "/assets"));
        report.Add("środki: " + Counts(view.Rows.Select(r => $"{r.State} {r.Status}")));
        report.Add("uwagi środków: " + Counts(view.Rows.Where(r => r.Remark is not null).Select(r => Anonymous(r.Remark))));
        if (view.Rows.All(r => r.State != LegacyLedgerStates.Ready)) return;
        var moved = await Ok<LegacyAssetMoved>(x.Client.PostAsJsonAsync(route + "/assets", new LegacyAssetMove(view.PlanToken)));
        await using var db = x.Company();
        var service = new AssetService(db, TimeProvider.System, new TaxRuleBook([]));
        foreach (var card in await service.ReadAll(default))
            report.Add($"karta: odpisy {card.Data.Openings!.Length}, z dokumentem {card.WriteOffs.Count(w => w.DocumentId is not null)}, suma {card.Data.Openings.Sum(o => o.Amount)}, koszt {card.Data.Openings.Sum(o => o.Cost)}, metoda {card.Data.Terms!.FirstOrDefault()?.Method ?? "brak"}, "
                + $"plan: następny {card.Plan.Rows.FirstOrDefault(r => !r.Booked)?.Period}, ostatni {card.Plan.LastPeriod}, netto na końcu {card.Plan.Rows.LastOrDefault()?.Net}, różnica {card.Plan.Difference}/{card.Plan.CostDifference}");
        Assert.All(moved.View.Rows.Where(r => r.AssetId is not null), r => Assert.Equal(LegacyLedgerStates.Moved, r.State));
    }

    private static async Task SampleStep2(Setup x, string route, List<string> report)
    {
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
        Assert.Contains("S00001", kind.Records);
        Assert.Contains(kind.Examples, x => x.Key == "S00001" && x.Date is not null);
        Assert.NotNull(kind.Proposal!.DocumentKindId);
        var category = view.Rows.Single(x => x.Kind == LegacyMappingKinds.Category && x.Key.StartsWith("S1", StringComparison.Ordinal));
        var country = view.Rows.Single(x => x.Kind == LegacyMappingKinds.Country);
        LegacyMappingWrite Write(LegacyMappingRow x, LegacyTarget target) => new(x.Kind, x.Key, target, x.RowVersion);
        await Fails(client.PutAsJsonAsync(route, new[] { Write(country, new(CountryCode: "Polska")) }), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(client.PutAsJsonAsync(route, new[] { Write(kind, new(DocumentKindId: 99999)) }), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(client.PutAsJsonAsync(route, new[] { new LegacyMappingWrite(LegacyMappingKinds.Category, "X|0", new(), null) }), HttpStatusCode.Conflict, "legacy_mapping_unknown");
        // Jeden błędny odpowiednik wycofuje cały zapis, także nowy rodzaj dokumentu.
        await Fails(client.PutAsJsonAsync(route, new[] { Write(kind, new(NewSymbol: "STARY")), Write(country, new()) }), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(client.PutAsJsonAsync(route, new[] { Write(view.Rows.Single(x => x.Key == "FZ|Z"), new(NewSymbol: "ZAK", IsReceiptInvoice: true)) }), HttpStatusCode.BadRequest, "validation_failed"); // tylko sprzedaż
        var writes = new[] { Write(kind, new(NewSymbol: "stary", IsReceiptInvoice: true)), Write(category, new()), Write(country, new(CountryCode: "pl")) };
        view = await Ok<LegacyMappingView>(client.PutAsJsonAsync(route, writes));
        Assert.Equal(3, view.Rows.Count(x => x.IsApproved));
        var saved = view.Rows.Single(x => x.Key == category.Key);
        Assert.Equal((new LegacyTarget(), (LegacyTarget?)null), (saved.Target, saved.Proposal)); // świadomie bez ujęcia w księdze
        await using (var db = company())
        {
            var created = await db.DocumentKinds.SingleAsync(x => x.Symbol == "STARY");
            Assert.Equal(("Sale", new LegacyTarget(created.Id, IsReceiptInvoice: true)), (created.Direction, view.Rows.Single(x => x.Key == "FS|S").Target));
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
        // Rok początkowy obowiązuje już w słownikach i kontrahentach: bez dokumentów w zakresie zostaje sama własna firma.
        var batches = route[..^"/contractors".Length];
        await Ok<LegacyDocumentView>(client.PutAsJsonAsync(batches + "/start-year", new LegacyStartYear(2100)));
        Assert.Equal("0000", Assert.Single((await Ok<LegacyContractorView>(client.GetAsync(route))).Rows).Key);
        Assert.Empty((await Ok<LegacyMappingView>(client.GetAsync(batches + "/mappings"))).Rows);
        Assert.Equal(2100, (await Ok<LegacyBatch[]>(client.GetAsync(batches[..batches.LastIndexOf('/')]))).Max(x => x.StartYear));
        await Fails(client.PostAsJsonAsync(route, new LegacyContractorMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");
        await Ok<LegacyDocumentView>(client.PutAsJsonAsync(batches + "/start-year", new LegacyStartYear(null)));
        Assert.Equal(view.PlanToken, (await Ok<LegacyContractorView>(client.GetAsync(route))).PlanToken);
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

        // „Nie przenoś”: zapis, skutek dla dokumentów, cofnięcie — wszystko z historią zmian.
        var chosen = view.Rows[1].Choice;
        view = await Ok<LegacyContractorView>(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", new("Skip"))])));
        Assert.Equal((LegacyContractorStates.Skipped, "Nie przenoś", true), (view.Rows[1].State, view.Rows[1].TargetText, view.Rows[1].Documents > 0));
        Assert.Contains("będą czekać", view.Rows[1].Remark, StringComparison.Ordinal);
        var documents = await Ok<LegacyDocumentView>(client.GetAsync(route[..^"contractors".Length] + "documents"));
        Assert.Contains("Kontrahent 0001 ma decyzję „nie przenoś”", documents.Rows.Single(x => x.Key == "S00001").Remark, StringComparison.Ordinal);
        view = await Ok<LegacyContractorView>(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", null)])));
        Assert.Equal((LegacyContractorStates.Decision, false), (view.Rows[1].State, view.Rows[1].IsDecided));
        view = await Ok<LegacyContractorView>(client.PutAsJsonAsync(route + "/decisions", new LegacyContractorDecisions(view.PlanToken, [new("0001", chosen)])));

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

    // §10.12: towary i usługi — przenoszą się tylko wskazane, „do decyzji” dopiero z treścią zatwierdzoną przez użytkownika; wpis zastępczy pominięty.
    private static async Task Products(HttpClient client, HttpClient reader, string route, Func<CompanyDbContext> company)
    {
        await Fails(reader.GetAsync(route), HttpStatusCode.Forbidden);
        var view = await Ok<LegacyProductView>(client.GetAsync(route));
        Assert.Equal(["P1", "P2", "P4"], view.Rows.Select(x => x.Key));
        Assert.Equal([LegacyProductStates.Ready, LegacyProductStates.Decision, LegacyProductStates.Ready], view.Rows.Select(x => x.State));
        Assert.Equal(LegacyProductFields.VatRate, Assert.Single(view.Rows[1].Questions).Field);
        int rate8, gtu12;
        await using (var db = company())
        {
            rate8 = await db.VatRates.Where(x => x.Code == "8").Select(x => x.Id).SingleAsync();
            gtu12 = await db.GtuCodes.Where(x => x.Code == "GTU_12").Select(x => x.Id).SingleAsync();
        }
        Assert.Equal(("Goods", gtu12), (view.Rows[0].Proposal.Type, view.Rows[0].Proposal.GtuCodeId));
        await Fails(reader.PostAsJsonAsync(route, new LegacyProductMove(view.PlanToken, [new("P1")])), HttpStatusCode.Forbidden);
        await Fails(client.PostAsJsonAsync(route, new LegacyProductMove("stary", [new("P1")])), HttpStatusCode.Conflict, "legacy_plan_stale");
        await Fails(client.PostAsJsonAsync(route, new LegacyProductMove(view.PlanToken, [])), HttpStatusCode.BadRequest, "validation_failed");
        await Fails(client.PostAsJsonAsync(route, new LegacyProductMove(view.PlanToken, [new("P2")])), HttpStatusCode.Conflict, "legacy_nothing_ready"); // bez zatwierdzenia czeka
        await Fails(client.PostAsJsonAsync(route, new LegacyProductMove(view.PlanToken, [new("P2", view.Rows[1].Proposal with { VatRateId = 9999 })])), HttpStatusCode.BadRequest, "validation_failed");

        // Zaznaczone: gotowa P1 i zatwierdzona P2; P4 nie jest zaznaczona — zostaje.
        var moved = await Ok<LegacyProductMoved>(client.PostAsJsonAsync(route, new LegacyProductMove(view.PlanToken,
            [new("P1"), new("P2", view.Rows[1].Proposal with { Name = "Usługa fikcyjna — poprawiona", VatRateId = rate8 })])));
        Assert.Equal(2, moved.Created);
        Assert.Equal([LegacyProductStates.Moved, LegacyProductStates.Moved, LegacyProductStates.Ready], moved.View.Rows.Select(x => x.State));
        await Fails(client.PostAsJsonAsync(route, new LegacyProductMove(view.PlanToken, [new("P4")])), HttpStatusCode.Conflict, "legacy_plan_stale");
        await using (var db = company())
        {
            var products = await db.Products.OrderBy(x => x.Id).ToListAsync();
            Assert.Equal([("KRZ-1", "Krzesło fikcyjne", "Goods", "szt", gtu12), (null, "Usługa fikcyjna — poprawiona", "Service", "usł", (int?)null)],
                products.TakeLast(2).Select(x => (x.Code, x.Name, x.ProductType, x.Unit, x.GtuCodeId)));
            Assert.Equal(rate8, products[^1].VatRateId);
            var ids = products.TakeLast(2).Select(x => x.Id).ToArray();
            Assert.Equal(2, await db.DocumentChanges.CountAsync(x => x.RecordType == "Products" && ids.Contains(x.RecordId) && x.BeforeJson == null && x.CorrelationId.StartsWith("legacy-")));
            Assert.Equal(ids, await db.LegacyRecordLinks.Where(x => x.SourceTable == "KTLG" && x.IsCreated).OrderBy(x => x.TargetId).Select(x => x.TargetId).ToListAsync());
        }
    }

    // Krok 3: słowniki VAT, rok początkowy, dokument obecny już w Vatowcu, przeniesienie z ewidencją i uzgodnienie VAT.
    private static async Task Documents(HttpClient client, HttpClient reader, string root, Func<CompanyDbContext> company)
    {
        var route = root + "/documents";
        await Fails(reader.GetAsync(route), HttpStatusCode.Forbidden);
        var view = await Ok<LegacyDocumentView>(client.GetAsync(route));
        Assert.Equal(["A00001", "S00001", "Z00001"], view.Rows.Select(x => x.Key));
        Assert.All(view.Rows, x => Assert.Equal((LegacyDocumentStates.Waiting, true), (x.State, x.Remark!.Contains("„Słowniki”", StringComparison.Ordinal))));
        await Fails(client.PostAsJsonAsync(route, new LegacyDocumentMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_nothing_ready");
        var mappings = await Ok<LegacyMappingView>(client.GetAsync(root + "/mappings"));
        await Ok<LegacyMappingView>(client.PutAsJsonAsync(root + "/mappings", mappings.Rows.Where(x => !x.IsApproved).Select(x => new LegacyMappingWrite(x.Kind, x.Key, x.Proposal!, x.RowVersion)).ToArray()));
        await Fails(client.PostAsJsonAsync(route, new LegacyDocumentMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");

        // Rok początkowy ogranicza zakres i daje się cofnąć.
        await Fails(client.PutAsJsonAsync(root + "/start-year", new LegacyStartYear(99)), HttpStatusCode.BadRequest, "validation_failed");
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(root + "/start-year", new LegacyStartYear(2020)));
        Assert.Equal([LegacyDocumentStates.Outside, LegacyDocumentStates.Ready, LegacyDocumentStates.Ready], view.Rows.Select(x => x.State));
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(root + "/start-year", new LegacyStartYear(null)));
        Assert.All(view.Rows, x => Assert.Equal(LegacyDocumentStates.Ready, x.State));

        int existing;
        await using (var db = company())
        {
            var document = new Document
            {
                DocumentKindId = await db.DocumentKinds.Where(x => x.Direction == DocumentDirection.Purchase).OrderBy(x => x.Id).Select(x => x.Id).FirstAsync(),
                Number = "abc / 7",
                IssueDate = new(2023, 5, 12),
                AuthorContractorId = await db.Contractors.Where(x => x.Code == "DOSTAWCA").Select(x => x.Id).SingleAsync()
            };
            db.Documents.Add(document);
            await db.SaveChangesAsync();
            existing = document.Id;
        }
        view = await Ok<LegacyDocumentView>(client.GetAsync(route));
        var link = new LegacyDocumentChoice(LegacyDocumentActions.Link, existing);
        Assert.Equal([LegacyDocumentStates.Ready, LegacyDocumentStates.Ready, LegacyDocumentStates.Decision], view.Rows.Select(x => x.State));
        Assert.Equal(link, view.Rows[2].Proposal);
        await Fails(client.PutAsJsonAsync(route + "/decisions", new LegacyDocumentDecisions(view.PlanToken, [new("Z00001", new(LegacyDocumentActions.Link, existing + 1))])), HttpStatusCode.BadRequest, "validation_failed");
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(route + "/decisions", new LegacyDocumentDecisions(view.PlanToken, [new("Z00001", link)])));
        Assert.Equal((LegacyDocumentStates.Ready, true), (view.Rows[2].State, view.Rows[2].IsDecided));

        // Pełny zapis dokumentu ze starego programu.
        var source = await Ok<LegacySourceRecord>(client.GetAsync(route + "/source?key=S00001"));
        Assert.Equal(("S00001", true), (source.Key, source.Sections.Any(x => x.Rows.Length > 0)));
        await Fails(client.GetAsync(route + "/source?key=BRAK"), HttpStatusCode.NotFound, "legacy_document_not_found");
        await Fails(reader.GetAsync(route + "/source?key=S00001"), HttpStatusCode.Forbidden);
        // „Nie przenoś” zatrzymuje też wpis księgi, a uzgodnienie VAT podaje powód różnicy.
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(route + "/decisions", new LegacyDocumentDecisions(view.PlanToken, [new("Z00001", new(LegacyDocumentActions.Skip))])));
        Assert.Equal((LegacyDocumentStates.Skipped, "Nie przenoś"), (view.Rows[2].State, view.Rows[2].TargetText));
        Assert.Equal(LegacyLedgerStates.Omitted, (await Ok<LegacyLedgerView>(client.GetAsync(root + "/ledger"))).Rows.Single(x => x.Key == "Z00001").State);
        Assert.Contains((await Ok<LegacyVatCheck>(client.GetAsync(root + "/vat-check"))).Rows, x => x.Remark?.Contains("„nie przenoś”: 1", StringComparison.Ordinal) == true);
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(route + "/decisions", new LegacyDocumentDecisions(view.PlanToken, [new("Z00001", null)])));
        Assert.Equal((LegacyDocumentStates.Decision, false), (view.Rows[2].State, view.Rows[2].IsDecided));
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(route + "/decisions", new LegacyDocumentDecisions(view.PlanToken, [new("Z00001", link)])));

        var moved = await Ok<LegacyDocumentMoved>(client.PostAsJsonAsync(route, new LegacyDocumentMove(view.PlanToken)));
        Assert.Equal((2, 1, 0, 0), (moved.Created, moved.Linked, moved.Replaced, moved.Left));
        Assert.All(moved.View.Rows, x => Assert.Equal(LegacyDocumentStates.Moved, x.State));
        Assert.Equal(existing, moved.View.Rows[2].DocumentId);
        await Fails(client.PostAsJsonAsync(route, new LegacyDocumentMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");
        var check = await Ok<LegacyVatCheck>(client.GetAsync(root + "/vat-check"));
        Assert.Equal((202306, 12.34m), (check.CarryPeriod, check.CarryForward));
        Assert.Equal([(201904, VatRegisterKind.Sale, null, 2.3m), (202305, VatRegisterKind.Sale, 230m, 230m), (202305, VatRegisterKind.Purchase, 46m, 46m)], check.Rows.Select(x => (x.Period, x.Register, x.OldTax, x.NewVat)));
        Assert.All(check.Rows, x => Assert.Equal((true, (string?)null), (x.IsEqual, x.Remark)));
        await using (var db = company())
        {
            Assert.Equal((3, 3, 2), (await db.Documents.CountAsync(), await db.VatRegisterEntries.CountAsync(), await db.LegacyVatSettlements.CountAsync()));
            Assert.Empty(await db.DocumentParties.Where(x => x.DocumentId == existing).ToListAsync()); // treść istniejącego dokumentu bez zmian
            var sale = moved.View.Rows[1].DocumentId!.Value;
            Assert.Equal(1230m, (await db.Documents.SingleAsync(x => x.Id == sale)).TotalAmount);
            // ADR-049 §7.3: forma zapłaty bez terminu ma własny wiersz; nazwa spoza słownika zostaje w uwagach.
            var older = moved.View.Rows[0].DocumentId!.Value;
            Assert.Equal((DocumentPaymentKind.Method, "TRANSFER"), await db.DocumentPayments.Where(x => x.DocumentId == older).Select(x => ValueTuple.Create(x.PaymentKind, x.PaymentMethodCode!)).SingleAsync());
            Assert.False(await db.DocumentPayments.AnyAsync(x => x.DocumentId == sale));
            Assert.Contains("przedpłata", (await db.Documents.SingleAsync(x => x.Id == sale)).Notes);
            var entry = await db.VatRegisterEntries.SingleAsync(x => x.DocumentId == sale);
            Assert.Equal((202305, VatEntryEventKind.Imported, true), (entry.Period, entry.EventKind, entry.ExportToJpk));
            // Rodzaj zatwierdzony jako faktury do paragonów: oznaczenie FP ma dokument i wiersz ewidencji.
            Assert.Equal([JpkV7Fields.InvoiceToReceipt], await db.VatRegisterMarkers.Where(x => x.EntryId == entry.Id).Select(x => x.Code).ToListAsync());
            Assert.Equal(20, (await db.DocumentDescriptions.SingleAsync(x => x.DocumentId == sale)).DescriptionKindId);
            Assert.Equal([("K_19", 1000m), ("K_20", 230m)], (await db.VatRegisterAmounts.Where(x => x.EntryId == entry.Id).OrderBy(x => x.Field).ToListAsync()).Select(x => (x.Field, x.Amount)));
            Assert.StartsWith("legacy-", (await db.DocumentChanges.SingleAsync(x => x.RecordType == "Document" && x.RecordId == sale)).CorrelationId, StringComparison.Ordinal);
            Assert.False(await db.LegacyDocumentDecisions.AnyAsync());
        }

        // Rejestry VAT: miesiąc sprzed JPK_V7 ma kwoty według stawek — także w sortowaniu, filtrze i sumach.
        var companyRoute = root[..root.IndexOf("/legacy-import", StringComparison.Ordinal)];
        var search = new VatEntrySearchRequest(VatRegisterKind.Sale, null, new(TablePeriods.VatPeriod, 201901, 202312), Sort: [new(VatEntryTable.RateNet, true)]);
        var entries = await Ok<VatEntryTableItem[]>(client.PostAsJsonAsync(companyRoute + "/vat-register/entries/search", search));
        Assert.Equal([(1000m, 230m, 230m, true), (10m, 2.3m, 0m, false)], entries.Select(x => (x.RateNet!.Value, x.RateVat!.Value, x.TaxTotal, x.ExportToJpk)));
        var totals = await Ok<VatEntryTotals>(client.PostAsJsonAsync(companyRoute + "/vat-register/entries/totals", search with { Period = new(TablePeriods.VatPeriod, 201904, 201904) }));
        Assert.Equal((1, 0, 10m, 2.3m), (totals.Rows, totals.JpkRows, totals.RateNet, totals.RateVat));
        foreach (var column in new[] { VatEntryTable.RateNet, VatEntryTable.RateVat, "ExclusionReason" })
            await Ok<TableColumnValuesResponse>(client.PostAsJsonAsync(companyRoute + "/vat-register/entries/column-values", new VatEntryColumnValuesRequest(search, column)));
        // Pierwsza deklaracja po przejściu: nadwyżka z ostatniego rozliczenia starego programu.
        await using (var db = company()) await db.CompanyProfiles.ExecuteUpdateAsync(s => s.SetProperty(x => x.JpkVatForm, JpkVatForm.Monthly));
        var preview = await Ok<JpkVatPreviewResponse>(client.PostAsJsonAsync(companyRoute + "/jpk-vat/preview", new JpkVatFileRequest(202307, true, true, null, false)));
        Assert.Equal(("nadwyżka ze starego VATowca (2023-06)", 12L), (preview.SuggestedInputSource, preview.SuggestedInput.PreviousSurplus!.Value));
    }

    // Krok 4: forma opodatkowania, kategorie, przeniesienie księgi z dawną Lp., zmiana i wycofanie wpisu w Vatowcu, uzgodnienie podatku.
    private static async Task Ledger(HttpClient client, HttpClient reader, string root, Func<CompanyDbContext> company)
    {
        var route = root + "/ledger";
        await Fails(reader.GetAsync(route), HttpStatusCode.Forbidden);
        Task<LegacyLedgerView> View() => Ok<LegacyLedgerView>(client.GetAsync(route));
        async Task Category(string field)
        {
            int id;
            await using (var db = company()) id = await db.AccountingCategories.Where(x => x.KpirField == field && x.Code.StartsWith("KPIR-")).Select(x => x.Id).SingleAsync();
            var row = (await Ok<LegacyMappingView>(client.GetAsync(root + "/mappings"))).Rows.Single(x => x.Kind == LegacyMappingKinds.Category && x.Key.StartsWith("S1", StringComparison.Ordinal));
            await Ok<LegacyMappingView>(client.PutAsJsonAsync(root + "/mappings", new[] { new LegacyMappingWrite(row.Kind, row.Key, new(AccountingCategoryId: id), row.RowVersion) }));
        }

        var view = await View();
        Assert.Equal([("A00001", LegacyLedgerStates.Skipped), ("S00001", LegacyLedgerStates.Skipped), ("Z00001", LegacyLedgerStates.Waiting)], view.Rows.Select(x => (x.Key, x.State)));
        Assert.Equal(new LegacyTaxForm(202301, IncomeTaxForms.Scale, IncomeTaxForms.Label(IncomeTaxForms.Scale), null), Assert.Single(view.Forms));
        await Fails(client.PostAsJsonAsync(route, new LegacyLedgerMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_nothing_ready");
        await Category(IncomeTaxRules.SalesRevenue);
        await Fails(client.PostAsJsonAsync(route + "/forms", new LegacyLedgerMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");
        view = await Ok<LegacyLedgerView>(client.PostAsJsonAsync(route + "/forms", new LegacyLedgerMove((await View()).PlanToken)));
        // Roku 2019 stary program nie rozliczał — formę podaje użytkownik.
        Assert.Equal([LegacyLedgerStates.Waiting, LegacyLedgerStates.Ready, LegacyLedgerStates.Ready], view.Rows.Select(x => x.State));
        await Fails(client.PostAsJsonAsync(route + "/forms", new LegacyLedgerMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_nothing_ready");
        await using (var db = company())
        {
            var setting = await db.TaxYearSettings.SingleAsync();
            Assert.Equal((202301, IncomeTaxForms.Scale), (setting.Period, setting.IncomeTaxForm));
            Assert.StartsWith("legacy-", (await db.CompanyProfileChanges.OrderByDescending(x => x.OccurredAtUtc).FirstAsync()).CorrelationId, StringComparison.Ordinal);
            db.TaxYearSettings.Add(new() { Year = 2019, IncomeTaxForm = IncomeTaxForms.Linear });
            await db.SaveChangesAsync();
        }

        view = await View();
        Assert.All(view.Rows, x => Assert.Equal((LegacyLedgerStates.Ready, LegacyLedgerTargets.Kpir), (x.State, x.Target)));
        var moved = await Ok<LegacyLedgerMoved>(client.PostAsJsonAsync(route, new LegacyLedgerMove(view.PlanToken)));
        Assert.Equal((3, 0, 0), (moved.Created, moved.Replaced, moved.Left));
        Assert.All(moved.View.Rows, x => Assert.Equal(LegacyLedgerStates.Moved, x.State));
        await Fails(client.PostAsJsonAsync(route, new LegacyLedgerMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");
        var check = await Ok<LegacyTaxCheck>(client.GetAsync(root + "/tax-check"));
        Assert.Equal([(201904, 10m, 0m), (202305, 1000m, 200m)], check.Rows.Select(x => (x.Period, x.NewRevenue, x.NewCost)));
        Assert.All(check.Rows, x => Assert.True(x.IsEqual, x.Remark));

        var actor = new VatEntryActor(Guid.NewGuid(), Guid.NewGuid(), "test", "zwykła zmiana");
        await using (var db = company())
        {
            var ledger = new KpirEntryService(db, TimeProvider.System);
            var month = await ledger.Month(202305, null, default);
            var (sale, cost) = (month.Entries[0], month.Entries[1]);
            Assert.Equal((4, 0, 1000m, 200m), (sale.Lp, cost.Lp, sale.Entry.SalesRevenue!.Value, cost.Entry.OtherExpenses!.Value));
            Assert.Equal(("Żółta Łódź spółka z o.o.", "PL", new DateOnly(2023, 5, 10)), (sale.Entry.CounterpartyName, sale.Entry.CounterpartyCountryCode, sale.Entry.EventDate!.Value));
            Assert.All(await db.DocumentChanges.Where(x => x.RecordType == "KpirEntry").ToListAsync(), x => Assert.StartsWith("legacy-", x.CorrelationId, StringComparison.Ordinal));
            Assert.Equal(4, (await ledger.Update(sale.Id, new(sale.RowVersion, sale.Entry with { Description = "Poprawiony opis" }), actor, default)).Lp);
            await ledger.Withdraw(cost.Id, cost.RowVersion, actor, default);
        }

        // Inna kategoria: wpis nietknięty odświeża się, zmieniony w Vatowcu i wycofany czekają na decyzję.
        await Category(IncomeTaxRules.OtherRevenue);
        view = await View();
        Assert.Equal([LegacyLedgerStates.Ready, LegacyLedgerStates.Changed, LegacyLedgerStates.Withdrawn], view.Rows.Select(x => x.State));
        Assert.All(view.Rows, x => Assert.True(x.CanUseOld));
        moved = await Ok<LegacyLedgerMoved>(client.PostAsJsonAsync(route, new LegacyLedgerMove(view.PlanToken)));
        Assert.Equal((0, 1), (moved.Created, moved.Replaced));
        await Fails(client.PostAsJsonAsync(route + "/resolve", new LegacyLedgerResolve(moved.View.PlanToken, "A00001", true)), HttpStatusCode.Conflict, "legacy_plan_stale");
        view = await Ok<LegacyLedgerView>(client.PostAsJsonAsync(route + "/resolve", new LegacyLedgerResolve(moved.View.PlanToken, "S00001", false)));
        Assert.Equal(LegacyLedgerStates.Moved, view.Rows[1].State);
        view = await Ok<LegacyLedgerView>(client.PostAsJsonAsync(route + "/resolve", new LegacyLedgerResolve(view.PlanToken, "Z00001", true)));
        Assert.All(view.Rows, x => Assert.Equal(LegacyLedgerStates.Moved, x.State));
        await using (var db = company())
        {
            var entries = await db.KpirEntries.OrderBy(x => x.Period).ThenBy(x => x.SalesRevenue == null).ToListAsync();
            Assert.Equal([(10m, null, null), (null, 1000m, null), (null, null, 200m)], entries.Select(x => (x.OtherRevenue, x.SalesRevenue, x.OtherExpenses)));
            Assert.Equal("Poprawiony opis", entries[1].Description);
            Assert.Equal(0, await db.LegacyRecordLinks.CountAsync(x => x.TargetType == "KpirEntry" && !db.KpirEntries.Any(e => e.Id == x.TargetId)));
        }
    }

    // Krok 5: karta z wykonanymi odpisami bez drugiego kosztu, nowe odpisy, wykreślenie z wyborem rodzaju i karta usunięta w Vatowcu.
    private static async Task Assets(HttpClient client, HttpClient reader, string root, int first, Func<LegacyFixture, Task<LegacyBatch>> accept, Func<LegacyFixture> data, Func<CompanyDbContext> company)
    {
        await Fails(reader.GetAsync($"{root}/{first}/assets"), HttpStatusCode.Forbidden);
        Assert.Empty((await Ok<LegacyAssetView>(client.GetAsync($"{root}/{first}/assets"))).Rows);
        LegacyFixture With(int done, string end = "")
        {
            var x = data().Add("ST", ("NR_ST", "001"), ("NR_INW", "7"), ("OPIS", "Frezarka fikcyjna"), ("KRST", "412"), ("DATA", "2023.05.12"), ("STAWKA", "10.00"), ("WAR_POCZ", "12000.00"), ("PODSTAWA", "12000.00"),
                ("MIEJSCE", "Hala"), ("NR_DOK", "Z00001"), ("DATA_LIK", end), ("PRZYCZ_LIK", end.Length > 0 ? "sprzedana" : ""));
            for (var i = 0; i < 4; i++)
            {
                var month = $"2023.{6 + i:00}";
                if (i < done) x.Add("KD", ("NR_DOK", $"M0000{i}"), ("DATA", month + ".28"), ("RD", "PK"), ("NDK", $"AM/{6 + i}"), ("DST_KLI", "0000"), ("OPIS_ZG", "Amortyzacja"), ("KWOTA", "-100.00"), ("D_WYST", month + ".28"), ("ZK", "K"))
                    .Add("KP", ("NR_DOK", $"M0000{i}"), ("KAT_KP", "K1"), ("KWOTA", "-100.00"), ("RMD", month));
                x.Add("STP", ("NR_ST", "001"), ("RM", month), ("PODSTAWA", "12000.00"), ("STAWKA", "10.00"), ("ODPIS", "100.00"), ("NR_DOK", i < done ? $"M0000{i}" : ""));
            }
            return x;
        }
        async Task<string> Batch(LegacyFixture x) => $"{root}/{(await accept(x)).Id}/assets";
        Task<LegacyAssetView> View(string route) => Ok<LegacyAssetView>(client.GetAsync(route));
        async Task MoveDocuments(string route)
        {
            var documents = route.Replace("/assets", "/documents", StringComparison.Ordinal);
            var mappings = route.Replace("/assets", "/mappings", StringComparison.Ordinal);
            var rows = (await Ok<LegacyMappingView>(client.GetAsync(mappings))).Rows.Where(m => !m.IsApproved).ToArray();
            if (rows.Length > 0)
            {
                int kind;
                await using (var db = company()) kind = await db.DocumentKinds.Where(k => k.Symbol == "PK").Select(k => k.Id).SingleAsync();
                await Ok<LegacyMappingView>(client.PutAsJsonAsync(mappings, rows.Select(m => new LegacyMappingWrite(m.Kind, m.Key, m.Proposal ?? new(DocumentKindId: kind), m.RowVersion)).ToArray()));
            }
            var view = await Ok<LegacyDocumentView>(client.GetAsync(documents));
            await Ok<LegacyDocumentMoved>(client.PostAsJsonAsync(documents, new LegacyDocumentMove(view.PlanToken)));
        }

        var route = await Batch(With(2));
        var view = await View(route);
        Assert.Equal(LegacyLedgerStates.Waiting, Assert.Single(view.Rows).State);
        Assert.Contains("Najpierw przenieś dokumenty", view.Rows[0].Remark, StringComparison.Ordinal);
        await Fails(client.PostAsJsonAsync(route, new LegacyAssetMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_nothing_ready");
        await MoveDocuments(route);
        await Fails(client.PostAsJsonAsync(route, new LegacyAssetMove(view.PlanToken)), HttpStatusCode.Conflict, "legacy_plan_stale");
        view = await View(route);
        Assert.Equal((LegacyLedgerStates.Ready, 2, 200m, 200m, 202307), (view.Rows[0].State, view.Rows[0].WriteOffs, view.Rows[0].Written, view.Rows[0].WrittenCost, view.Rows[0].LastPeriod!.Value));
        int entries;
        await using (var db = company()) entries = await db.KpirEntries.CountAsync();
        var moved = await Ok<LegacyAssetMoved>(client.PostAsJsonAsync(route, new LegacyAssetMove(view.PlanToken)));
        Assert.Equal((1, 0, LegacyLedgerStates.Moved), (moved.Created, moved.Replaced, moved.View.Rows[0].State));
        var id = moved.View.Rows[0].AssetId!.Value;
        var actor = new VatEntryActor(Guid.NewGuid(), Guid.NewGuid(), "test", "zwykła zmiana");
        await using (var db = company())
        {
            Assert.Equal((entries, 0), (await db.KpirEntries.CountAsync(), await db.AssetStatements.CountAsync())); // bez drugiego kosztu
            var service = new AssetService(db, TimeProvider.System, new TaxRuleBook([]));
            var card = await service.Read(id, default);
            Assert.Equal(("7", "412", new DateOnly(2023, 5, 12), "abc / 7", "Hala"), (card.Data.InventoryNumber, card.Data.Symbol, card.Data.EnteredOn!.Value, card.Data.DocumentNumber, card.Data.Place));
            Assert.Equal((DepreciationMethods.Linear, 10m), (Assert.Single(card.Data.Terms!).Method, card.Data.Terms![0].Rate!.Value));
            Assert.All(card.WriteOffs, w => Assert.NotNull(w.DocumentId));
            Assert.Equal((202308, 100m, 0m), (card.Plan.Rows.First(r => !r.Booked).Period, card.Plan.Monthly!.Value, card.Plan.Difference));
            // Zmiana na karcie nie gubi dokumentów odpisów.
            card = await service.Save(id, new(card.Data with { Person = "Jan Fikcyjny", Openings = [card.Data.Openings![0], card.Data.Openings[1] with { Cost = 90m }] }, card.RowVersion, AcceptWarnings: true), actor, default);
            Assert.All(card.WriteOffs, w => Assert.NotNull(w.DocumentId));
            card = await service.Save(id, new(card.Data with { Openings = [card.Data.Openings![0], card.Data.Openings[1] with { Cost = 100m }] }, card.RowVersion, AcceptWarnings: true), actor, default);
        }

        // Nowy odpis w starym programie dopisuje się do karty, zmienionej tymczasem w Vatowcu.
        route = await Batch(With(3));
        await MoveDocuments(route);
        view = await View(route);
        Assert.Equal((LegacyLedgerStates.Ready, 3), (view.Rows[0].State, view.Rows[0].WriteOffs));
        moved = await Ok<LegacyAssetMoved>(client.PostAsJsonAsync(route, new LegacyAssetMove(view.PlanToken)));
        Assert.Equal((0, 1, id), (moved.Created, moved.Replaced, moved.View.Rows[0].AssetId!.Value));
        await using (var db = company())
        {
            Assert.Equal((3, "Jan Fikcyjny"), (await db.AssetWriteOffs.CountAsync(w => w.AssetId == id && w.DocumentId != null), (await db.Assets.SingleAsync()).Person));
            var service = new AssetService(db, TimeProvider.System, new TaxRuleBook([]));
            await service.Delete(id, (await service.Read(id, default)).RowVersion, actor, default);
        }

        // Karta usunięta w Vatowcu nie wraca sama; wykreślenie wymaga rodzaju wybranego przez użytkownika.
        route = await Batch(With(3, "2023.08.30"));
        view = await View(route);
        Assert.Equal((LegacyLedgerStates.Withdrawn, true, true), (view.Rows[0].State, view.Rows[0].NeedsEndKind, view.Rows[0].CanUseOld));
        await Fails(client.PostAsJsonAsync(route + "/resolve", new LegacyAssetResolve(view.PlanToken, "001", true)), HttpStatusCode.BadRequest, "validation_failed");
        view = await Ok<LegacyAssetView>(client.PostAsJsonAsync(route + "/resolve", new LegacyAssetResolve(view.PlanToken, "001", true, AssetEventKinds.Sale)));
        Assert.Equal(LegacyLedgerStates.Moved, view.Rows[0].State);
        await using (var db = company())
        {
            var end = await db.AssetEvents.SingleAsync();
            Assert.Equal((AssetEventKinds.Sale, new DateOnly(2023, 8, 30), true), (end.Kind, end.Date, end.ResidualExcluded));
            Assert.Contains("sprzedana", end.Notes, StringComparison.Ordinal);
        }
    }

    // Dalsza praca w starym programie: nowsza paczka odświeża dokument, a zmieniony w obu programach czeka na wybór.
    private static async Task Again(HttpClient client, string root, Func<string, Task<LegacyBatch>> accept, Func<CompanyDbContext> company)
    {
        var route = $"{root}/{(await accept("231.00")).Id}/documents";
        var view = await Ok<LegacyDocumentView>(client.GetAsync(route));
        Assert.Equal([LegacyDocumentStates.Moved, LegacyDocumentStates.Ready, LegacyDocumentStates.Moved], view.Rows.Select(x => x.State));
        Assert.Equal(LegacyDocumentActions.Replace, view.Rows[1].Choice!.Action);
        var id = view.Rows[1].DocumentId!.Value;
        var moved = await Ok<LegacyDocumentMoved>(client.PostAsJsonAsync(route, new LegacyDocumentMove(view.PlanToken)));
        Assert.Equal((0, 0, 1, id), (moved.Created, moved.Linked, moved.Replaced, moved.View.Rows[1].DocumentId));
        async Task<decimal> Tax()
        {
            await using var db = company();
            var entry = await db.VatRegisterEntries.SingleAsync(x => x.DocumentId == id);
            return await db.VatRegisterAmounts.Where(x => x.EntryId == entry.Id && x.Field == "K_20").Select(x => x.Amount).SingleAsync();
        }
        Assert.Equal(231m, await Tax());
        await using (var db = company())
        {
            Assert.Equal((3, 1), (await db.Documents.CountAsync(), await db.DocumentVatSummaries.CountAsync(x => x.DocumentId == id)));
            await db.VatRegisterEntries.Where(x => x.DocumentId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ManualChangedAtUtc, DateTimeOffset.UtcNow));
        }

        route = $"{root}/{(await accept("232.00")).Id}/documents";
        view = await Ok<LegacyDocumentView>(client.GetAsync(route));
        Assert.Equal((LegacyDocumentStates.Changed, (LegacyDocumentChoice?)null), (view.Rows[1].State, view.Rows[1].Proposal));
        view = await Ok<LegacyDocumentView>(client.PutAsJsonAsync(route + "/decisions", new LegacyDocumentDecisions(view.PlanToken, [new("S00001", new(LegacyDocumentActions.Keep))])));
        moved = await Ok<LegacyDocumentMoved>(client.PostAsJsonAsync(route, new LegacyDocumentMove(view.PlanToken)));
        Assert.Equal((0, 0, 0, LegacyDocumentStates.Moved), (moved.Created, moved.Linked, moved.Replaced, moved.View.Rows[1].State));
        Assert.Equal(231m, await Tax());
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
