using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-049: API dokumentów i słowników na zmigrowanych bazach developerskich, w całości
// w transakcji wycofywanej na końcu (jak ContractorFinanceSqlTests).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [PreservedVatSqlFact]
    public async Task DocumentsAndDictionaries_PermissionsNumberingVersionsIdempotenceAuditAndReferences_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var second = await PreservedSystemTransaction.Open("Vatowiec_Company_B_Dev");
        var factory = new Contexts(first, second);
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
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-documents-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-documents-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();
        Assert.Throws<ArgumentException>(() => CompanyPermissionCatalog.Validate(CompanyPermission.ViewProfile | CompanyPermission.EditDocuments));

        using var db = factory.Create("", A);
        var seller = new Contractor("fixture-doc-" + Guid.NewGuid().ToString("N")[..20], "Fikcyjny dostawca dokumentów", "PL");
        db.Contractors.Add(seller); await db.SaveChangesAsync();
        var account = new ContractorBankAccount(seller.Id, "PL61109010140000071219812874"); db.ContractorBankAccounts.Add(account); await db.SaveChangesAsync();
        Assert.True(await db.Contractors.AnyAsync(x => x.Id == Contractor.OwnCompanyId));

        using var admin = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var read = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var root = $"/api/v1/companies/{A}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(root + "/document-lookups")).StatusCode);
        await GusConfigurationSqlTests.Login(admin, owner.UserName!, password); await GusConfigurationSqlTests.Login(read, reader.UserName!, password);
        Assert.Equal(HttpStatusCode.Forbidden, (await read.GetAsync($"/api/v1/companies/{B}/document-lookups")).StatusCode);
        // ADR-057 krok 6b: układ listy użytkowników tylko dla administratora instalacji; importy JPK — z prawem do dokumentów.
        Assert.Equal(HttpStatusCode.Forbidden, (await read.GetAsync(root + "/table-views/Users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await read.GetAsync(root + "/table-views/VatImports")).StatusCode);
        Assert.True((await users.AddToRoleAsync(owner, InstallationRoles.Administrator)).Succeeded);
        var userView = (await admin.GetFromJsonAsync<TableViewResponse>(root + "/table-views/Users", Web))!;
        Assert.Contains("DisplayName", userView.VisibleColumns); Assert.Equal("Factory", userView.Source);

        // Słowniki: definicje, lista, seria numeracji i przypisanie jej do rodzaju FZ.
        var lookups = (await read.GetFromJsonAsync<DocumentLookups>(root + "/document-lookups", Web))!;
        Assert.True(lookups.Kinds.Length >= 29); Assert.Contains(lookups.PaymentMethods, x => x.Code == "MOBILE" && x.FaPaymentForm == 7);
        var definitions = (await read.GetFromJsonAsync<DocumentDictionaryDefinition[]>(root + "/document-dictionaries", Web))!;
        Assert.Equal(15, definitions.Length);
        Assert.Equal(HttpStatusCode.NotFound, (await read.GetAsync(root + "/document-dictionaries/Nieznany")).StatusCode);
        var series = new DocumentDictionaryWriteRequest(new()
        {
            ["Code"] = "FIXRZ",
            ["Name"] = "Rejestr zakupów",
            ["Pattern"] = "RZ/{RRRR}/{NR:3}",
            ["ResetPeriod"] = "Year",
            ["DateSource"] = "ReceivedDate",
            ["IsActive"] = "true"
        }, OperationId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(root + "/document-dictionaries/NumberingSeries", series)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(root + "/document-dictionaries/NumberingSeries",
            series with { Values = new(series.Values) { ["ResetPeriod"] = "Weekly" } })).StatusCode);
        using var seriesCreated = await admin.PostAsJsonAsync(root + "/document-dictionaries/NumberingSeries", series);
        Assert.Equal(HttpStatusCode.Created, seriesCreated.StatusCode);
        var seriesRow = (await seriesCreated.Content.ReadFromJsonAsync<DocumentDictionaryRow>(Web))!;
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(root + "/document-dictionaries/NumberingSeries", series)).StatusCode); // ponowienie
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(root + "/document-dictionaries/NumberingSeries", series with { OperationId = Guid.NewGuid() })).StatusCode);
        var kinds = (await read.GetFromJsonAsync<DocumentDictionaryRow[]>(root + "/document-dictionaries/DocumentKinds?text=FZ", Web))!;
        // ADR-057 krok 6: tabela słownika — filtr etykiety kierunku, lista wartości, odrzucenie nieznanej kolumny.
        using (var table = await read.PostAsJsonAsync(root + "/document-dictionaries/DocumentKinds/search",
            new DocumentDictionarySearchRequest(Filters: [new("Direction", ["Zakup"])], Sort: [new("Symbol")]), Web))
            Assert.All((await table.Content.ReadFromJsonAsync<DocumentDictionaryRow[]>(Web))!, x => Assert.Equal("Purchase", x.Values["Direction"]));
        using (var directions = await read.PostAsJsonAsync(root + "/document-dictionaries/DocumentKinds/column-values",
            new DocumentDictionaryColumnValuesRequest(new(), "Direction"), Web))
            Assert.Contains((await directions.Content.ReadFromJsonAsync<TableColumnValuesResponse>(Web))!.Values, x => x.Value == "Sprzedaż");
        Assert.Equal(HttpStatusCode.BadRequest, (await read.PostAsJsonAsync(root + "/document-dictionaries/DocumentKinds/search",
            new DocumentDictionarySearchRequest(Sort: [new("RowVersion")]), Web)).StatusCode);
        var tagged = Guid.NewGuid().ToString("N")[..8];
        using (var added = await admin.PostAsJsonAsync(root + "/document-dictionaries/Products",
            new DocumentDictionaryWriteRequest(new() { ["Name"] = "FX usługa " + tagged, ["IsActive"] = "true" }, OperationId: Guid.NewGuid()), Web))
            Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        // ADR-092 §11.26: szukanie towaru o dokładnie takiej nazwie (ProductSearch.Named).
        foreach (var (name, expected) in new[] { ("FX usługa " + tagged, 1), ("FX usługa", 0) })
            using (var named = await read.PostAsJsonAsync(root + "/document-dictionaries/Products/search",
                new DocumentDictionarySearchRequest(name, Limit: 100, Filters: [new("IsActive", ["true"]), new("Name", [name])]), Web))
                Assert.Equal(expected, (await named.Content.ReadFromJsonAsync<DocumentDictionaryRow[]>(Web))!.Length);
        var fz = kinds.Single(x => x.Values["Symbol"] == "FZ");
        var fzValues = new Dictionary<string, string?>(fz.Values) { ["NumberingSeriesId"] = seriesRow.Id.ToString() };
        using var kindSaved = await admin.PutAsJsonAsync(root + $"/document-dictionaries/DocumentKinds/{fz.Id}", new DocumentDictionaryWriteRequest(fzValues, fz.RowVersion));
        Assert.Equal(HttpStatusCode.OK, kindSaved.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(root + $"/document-dictionaries/DocumentKinds/{fz.Id}", new DocumentDictionaryWriteRequest(fzValues, fz.RowVersion))).StatusCode);

        // Dokument zakupu z pozycjami, stopką, stronami (firma = kontrahent 0), opisem pozycji, kursem, płatnością i rachunkiem.
        var roles = lookups.PartyRoles.ToDictionary(x => x.Code, x => x.Id);
        var kr = lookups.VatCategories.Single(x => x.Code == "KR").Id; var rate23 = lookups.VatRates.Single(x => x.Code == "23").Id;
        var data = new DocumentData(
            new DocumentHeaderData(fz.Id, CurrencyCode: "PLN", AuthorContractorId: seller.Id, IssueDate: new(2026, 11, 10), Number: "fv 7/ 2026",
                ReceivedDate: new(2026, 11, 15), TotalAmount: 123m, Description: "Energia elektryczna — listopad"),
            Lines: [new(1, Name: "Energia", NetAmount: 60m, VatAmount: 13.8m, VatCategoryId: kr, VatRateId: rate23), new(2, Name: "Opłata stała", NetAmount: 40m, VatAmount: 9.2m)],
            VatSummaries: [new(kr, rate23, 100m, 22m)],
            Parties: [new(roles["Seller"], seller.Id), new(roles["Buyer"], Contractor.OwnCompanyId)],
            Descriptions: [new(lookups.DescriptionKinds.Single(x => x.Code == "DESC").Id, LineIndex: 1, Key: "Licznik", Value: "A-17")],
            BankAccounts: [new(account.Id)],
            Payments: [new("DUE", new(2026, 11, 30), 123m), new("METHOD", PaymentMethodCode: "TRANSFER")],
            Settlements: [new("TO_PAY", 123m)],
            ExchangeRates: [new(lookups.ExchangeRateKinds.Single(x => x.Code == "LINE").Id, 1m, LineIndex: 0, RateDate: new(2026, 11, 9), RateTable: "218/A/NBP/2026")]);
        var create = new DocumentWriteRequest(data, OperationId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(root + "/documents", create, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(root + "/documents",
            create with { Data = data with { Descriptions = [new(1, LineIndex: 5)] } }, Web)).StatusCode);
        using var created = await admin.PostAsJsonAsync(root + "/documents", create, Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        Assert.Equal("RZ/2026/001", document.Data.Header.InternalNumber);
        Assert.Equal("FV7/2026", document.NumberNormalized);
        Assert.Equal(1, Assert.Single(document.Data.Descriptions!).LineIndex);
        Assert.Equal(0, Assert.Single(document.Data.ExchangeRates!).LineIndex);
        var replay = (await (await admin.PostAsJsonAsync(root + "/documents", create, Web)).Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        Assert.Equal(document.Id, replay.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(root + "/documents", create with { Data = data with { Header = data.Header with { Number = "inny" } } }, Web)).StatusCode);

        // Lista z kontrahentem (sprzedawca dla zakupu) i filtrem.
        var list = (await (await read.PostAsJsonAsync(root + "/documents/search", new DocumentSearchRequest("Energia elektryczna", Direction: "Purchase"), Web))
            .Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!;
        var item = Assert.Single(list, x => x.Id == document.Id);
        Assert.Equal(seller.Name, item.CounterpartyName); Assert.Equal("FZ", item.KindSymbol);
        // ADR-057 krok 5: miesiąc wystawienia, lista wartości autofiltru i odrzucenie nieznanej kolumny sortowania.
        var month = new DocumentSearchRequest("Energia elektryczna", Direction: "Purchase", Period: new(TablePeriods.Issue, 202611, 202611));
        Assert.Contains((await (await read.PostAsJsonAsync(root + "/documents/search", month, Web)).Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!, x => x.Id == document.Id);
        Assert.DoesNotContain((await (await read.PostAsJsonAsync(root + "/documents/search", month with { Period = new(TablePeriods.Issue, 202612, 202612) }, Web))
            .Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!, x => x.Id == document.Id);
        var numbers = (await (await read.PostAsJsonAsync(root + "/documents/column-values", new DocumentColumnValuesRequest(month, "Number"), Web))
            .Content.ReadFromJsonAsync<TableColumnValuesResponse>(Web))!;
        Assert.Contains(numbers.Values, x => x.Value == item.Number);
        Assert.Equal(HttpStatusCode.BadRequest, (await read.PostAsJsonAsync(root + "/documents/search", month with { Sort = [new("RowVersion")] }, Web)).StatusCode);
        // ADR-079 §9: liczba na pasek stanu — pasujące do kryteriów z wszystkich dokumentów miesiąca; dodatkowe kolumny w wierszu listy.
        var count = (await (await read.PostAsJsonAsync(root + "/documents/count", month, Web)).Content.ReadFromJsonAsync<TableCountResponse>(Web))!;
        Assert.True(count.Matching >= 1 && count.Total >= count.Matching);
        // ADR-079 §10: liczba kontrahentów i wpisów słownika na pasek stanu — pasujące do kryteriów z wszystkich.
        var contractorCount = (await (await read.PostAsJsonAsync(root + "/contractors/count", new ContractorSearchRequest(seller.Code, VisibleColumns: ["Code", "Name"], IncludeOutside: true), Web))
            .Content.ReadFromJsonAsync<TableCountResponse>(Web))!;
        Assert.True(contractorCount.Matching == 1 && contractorCount.Total > 1, $"{contractorCount}");
        var kindCount = (await (await read.PostAsJsonAsync(root + "/document-dictionaries/DocumentKinds/count", new DocumentDictionarySearchRequest("FZ"), Web))
            .Content.ReadFromJsonAsync<TableCountResponse>(Web))!;
        Assert.True(kindCount.Matching >= 1 && kindCount.Total >= 29 && kindCount.Total > kindCount.Matching, $"{kindCount}");
        Assert.Equal("Zakup", item.DirectionName); Assert.NotNull(item.LineCount); Assert.Equal(seller.Code, item.CounterpartyCode);

        // Edycja: stara wersja odrzucona, poprawna zastępuje tabele zależne i zmienia wersję.
        var edited = data with { Lines = [data.Lines![0]], Descriptions = [], Header = data.Header with { InternalNumber = document.Data.Header.InternalNumber, Notes = "sprawdzone" } };
        using var updated = await admin.PutAsJsonAsync(root + $"/documents/{document.Id}", new DocumentWriteRequest(edited, document.RowVersion), Web);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var afterEdit = (await updated.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        Assert.Single(afterEdit.Data.Lines!); Assert.Empty(afterEdit.Data.Descriptions!); Assert.NotEqual(document.RowVersion, afterEdit.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(root + $"/documents/{document.Id}", new DocumentWriteRequest(edited, document.RowVersion), Web)).StatusCode);

        // Korekta wskazuje dokument pierwotny; pierwotnego nie da się usunąć, dopóki istnieje korekta.
        var cor = lookups.RelationKinds.Single(x => x.Code == "COR").Id;
        var correction = new DocumentWriteRequest(new(new(lookups.Kinds.Single(x => x.Symbol == "FKZ").Id, Number: "KOR 1/2026"),
            Relations: [new(cor, document.Id, CorrectionReason: "Błędna stawka", CorrectionEffect: 2)]), OperationId: Guid.NewGuid());
        var correctionDoc = (await (await admin.PostAsJsonAsync(root + "/documents", correction, Web)).Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(root + $"/documents/{document.Id}?rowVersion={Uri.EscapeDataString(afterEdit.RowVersion)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(root + $"/documents/{correctionDoc.Id}?rowVersion={Uri.EscapeDataString(correctionDoc.RowVersion)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(root + $"/documents/{document.Id}?rowVersion={Uri.EscapeDataString(afterEdit.RowVersion)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await read.GetAsync(root + $"/documents/{document.Id}")).StatusCode);

        // Historia zmian zostaje po usunięciu dokumentu.
        var history = await db.DocumentChanges.AsNoTracking().Where(x => x.RecordType == "Document" && x.RecordId == document.Id)
            .OrderBy(x => x.OccurredAtUtc).Select(x => x.Operation).ToArrayAsync();
        Assert.Equal(new[] { "Create", "Update", "Delete" }, history);
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "NumberingSeries" && x.RecordId == seriesRow.Id));

        // ADR-092 §11.25: wpis używany i wpis programu zostają, z powodem; nieużywany znika po jednym pytaniu, ze śladem w historii.
        async Task<DocumentDictionaryRow> Entry(string name, int id) => (await read.GetFromJsonAsync<DocumentDictionaryRow[]>(root + $"/document-dictionaries/{name}", Web))!.Single(x => x.Id == id);
        async Task<(HttpStatusCode Status, string Text)> Remove(HttpClient client, string name, DocumentDictionaryRow row, string? agreement = null)
        {
            using var response = await client.DeleteAsync(root + $"/document-dictionaries/{name}/{row.Id}?rowVersion={Uri.EscapeDataString(row.RowVersion)}" + (agreement is null ? "" : $"&agreement={agreement}"));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }
        static string Read(string json, string name) => System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty(name).GetString()!;
        var used = await Remove(admin, "NumberingSeries", await Entry("NumberingSeries", seriesRow.Id));
        Assert.Equal((HttpStatusCode.Conflict, "dictionary_item_used"), (used.Status, Read(used.Text, "code")));
        Assert.Contains("rodzaje dokumentów: FZ; nadane numery ewidencyjne", Read(used.Text, "message"));
        var system1 = await Remove(admin, "DocumentKinds", await Entry("DocumentKinds", fz.Id));
        Assert.Equal((HttpStatusCode.Conflict, "dictionary_item_system"), (system1.Status, Read(system1.Text, "code")));
        using var spare = await admin.PostAsJsonAsync(root + "/document-dictionaries/NumberingSeries", new DocumentDictionaryWriteRequest(new(series.Values) { ["Code"] = "FIXWOLNA" }, OperationId: Guid.NewGuid()));
        var spareRow = (await spare.Content.ReadFromJsonAsync<DocumentDictionaryRow>(Web))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(read, "NumberingSeries", spareRow)).Status);
        Assert.Equal("dictionary_conflict", Read((await Remove(admin, "NumberingSeries", spareRow with { RowVersion = seriesRow.RowVersion })).Text, "code"));
        var question = await Remove(admin, "NumberingSeries", spareRow);
        Assert.Equal((HttpStatusCode.Conflict, "confirmation_required"), (question.Status, Read(question.Text, "code")));
        var token = System.Text.Json.JsonDocument.Parse(question.Text).RootElement.GetProperty("confirmation").GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await Remove(admin, "NumberingSeries", spareRow, token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Remove(admin, "NumberingSeries", spareRow, token)).Status);
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "NumberingSeries" && x.RecordId == spareRow.Id && x.Operation == "Delete" && x.AfterJson == null));
        // Rodzaj dokumentu założony przez użytkownika można usunąć, choć słownik należy do programu.
        using var ownKind = await admin.PostAsJsonAsync(root + "/document-dictionaries/DocumentKinds", new DocumentDictionaryWriteRequest(new(fz.Values) { ["Symbol"] = "FIXKIND" }, OperationId: Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Created, ownKind.StatusCode);
        // ADR-092 §11.33: kopia rodzaju ma wszystkie jego wartości, a symbol musi być inny.
        var copied = (await ownKind.Content.ReadFromJsonAsync<DocumentDictionaryRow>(Web))!;
        Assert.Equal(new(fz.Values) { ["Symbol"] = "FIXKIND" }, copied.Values);
        using (var taken = await admin.PostAsJsonAsync(root + "/document-dictionaries/DocumentKinds", new DocumentDictionaryWriteRequest(new(fz.Values), OperationId: Guid.NewGuid())))
        {
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
            Assert.Contains("dictionary_key_exists", await taken.Content.ReadAsStringAsync());
        }
        Assert.Contains("confirmation_required", (await Remove(admin, "DocumentKinds", copied)).Text);

        // Odwołanie do nieistniejącego rodzaju dokumentu → 400.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(root + "/documents",
            new DocumentWriteRequest(new(new(999_999)), OperationId: Guid.NewGuid()), Web)).StatusCode);
    }

    private sealed class Contexts(PreservedSystemTransaction a, PreservedSystemTransaction b) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>((companyId == A ? a : b).CompanyOptions).Options, new CompanyContext(companyId));
    }
}
