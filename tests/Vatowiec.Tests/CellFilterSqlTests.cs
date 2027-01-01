using System.Globalization;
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
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-079 §19: „Filtruj według tej wartości” w tabelach czytanych porcjami. Filtr ułożony z komórki klienta musi na serwerze zwrócić wiersz,
// z którego powstał, i tylko wiersze z tą samą wartością — dla każdej kolumny. Dane fikcyjne w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class CellFilterSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task EveryCellOfServerTables_FindsItsOwnRow_AndOnlyTheSameValue()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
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
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-cellfilter-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        system.CompanyAccesses.Add(new(user.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();
        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(client, user.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        async Task<T> Post<T>(string path, object value, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var response = await client.PostAsJsonAsync(root + path, value, Web);
            Assert.True(response.StatusCode == expected, path + ": " + await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>(Web))!;
        }

        using var db = factory.Create("", A);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var kr = (await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "KR")).Id;
        var rate = (await db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var gtu = await db.GtuCodes.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).Take(2).ToArrayAsync();
        var parent = new Contractor("FXCF0" + tag, "Grupa fikcyjna", "PL");
        db.Contractors.Add(parent); await db.SaveChangesAsync();
        var buyer = new Contractor("FXCF1" + tag, "Nabywca „Ąę” 100% [x]_", "PL", taxId: "FX-" + tag, parentId: parent.Id);
        db.Contractors.Add(buyer); await db.SaveChangesAsync();
        db.ContractorAddresses.Add(new(buyer.Id, 1) { Name = "Siedziba", Street = "Fikcyjna", BuildingNo = "1", City = "Testowo", PostalCode = "00-001", CountryCode = "PL", ValidFrom = new(2000, 1, 1) });
        await db.SaveChangesAsync();

        async Task<DocumentResponse> Create(string number, decimal net, string? notes)
        {
            var gross = Math.Round(net * 1.23m, 2);
            var data = new DocumentData(new DocumentHeaderData(kinds["FS"], Number: number, IssueDate: new(2099, 10, 5), SaleDate: new(2099, 10, 4), AuthorContractorId: Contractor.OwnCompanyId,
                    CurrencyCode: "PLN", TotalAmount: gross, Notes: notes, Description: "Opis " + net.ToString(CultureInfo.InvariantCulture)),
                Lines: [new(LineNumber: 1, Name: "Usługa " + number, VatCategoryId: kr, VatRateId: rate, Quantity: 2.50m, Unit: "h", UnitPriceNet: net / 2.5m, NetAmount: net, VatAmount: gross - net, GtuCodeId: gtu[0]),
                    new(LineNumber: 2, Name: "Druga", VatCategoryId: kr, VatRateId: rate, GtuCodeId: gtu[1])],
                VatSummaries: [new(kr, rate, net, gross - net)], Parties: [new(1, Contractor.OwnCompanyId), new(2, buyer.Id)]);
            return await Post<DocumentResponse>("/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), HttpStatusCode.Created);
        }
        var long300 = "Uwaga " + tag + " " + new string('x', 300); // dłuższa niż dawny limit wartości filtru
        DocumentResponse[] documents = [await Create("FXCF/1/" + tag, 100m, long300), await Create("FXCF/2/" + tag, 50.5m, null)];
        foreach (var document in documents)
        {
            var register = $"/documents/{document.Id}/vat-register";
            var proposal = await Post<VatEntryProposal>(register + "/proposal", new VatEntryProposalRequest());
            await Post<JsonElement>(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries), HttpStatusCode.Created);
        }
        // Wiersz ewidencji bez podstaw (jak z importu JPK) i dokument bez pozycji, stopki i kontrahenta.
        await db.VatRegisterEntryBases.Where(b => db.VatRegisterEntries.Any(e => e.Id == b.EntryId && e.DocumentId == documents[1].Id)).ExecuteDeleteAsync();
        documents = [.. documents, await Post<DocumentResponse>("/documents", new DocumentWriteRequest(new DocumentData(new DocumentHeaderData(kinds["FZ"], Number: "FXCF/3/" + tag,
            IssueDate: new(2099, 10, 6))), OperationId: Guid.NewGuid()), HttpStatusCode.Created)];
        // Tuż przed i tuż po północy czasu polskiego: w UTC ten sam dzień, w tabeli dwa różne.
        await db.Documents.Where(x => x.Id == documents[0].Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAtUtc, new DateTimeOffset(2026, 7, 1, 21, 59, 0, TimeSpan.Zero)));
        await db.Documents.Where(x => x.Id == documents[1].Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAtUtc, new DateTimeOffset(2026, 7, 1, 22, 1, 0, TimeSpan.Zero)));
        var inbox = new KsefDownload { Status = KsefDownloadStatus.Done, RequestedAtUtc = DateTimeOffset.UtcNow };
        db.KsefDownloads.Add(inbox); await db.SaveChangesAsync();
        db.KsefInvoices.AddRange(
            new KsefInvoice
            {
                KsefNumber = "FXCF-1-" + tag,
                Role = KsefRoles.Buyer,
                InvoiceNumber = "FV/1",
                InvoiceType = "Vat",
                IssueDate = new(2099, 10, 1),
                SellerName = "Dostawca 1",
                AcquisitionAtUtc = new(2099, 10, 1, 22, 30, 0, TimeSpan.Zero),
                NetAmount = 100m,
                VatAmount = 23m,
                GrossAmount = 123m,
                Currency = "PLN",
                DownloadId = inbox.Id
            },
            new KsefInvoice { KsefNumber = "FXCF-2-" + tag, Role = KsefRoles.Buyer, IssueDate = new(2099, 10, 2), DownloadId = inbox.Id });
        await db.SaveChangesAsync();

        var problems = new List<string>();
        // Dla każdej kolumny i wiersza: wynik filtru zawiera ten wiersz, a pozostałe mają w tej kolumnie to samo.
        async Task Check<T>(string table, TableColumn[] columns, Func<TableFilter[], Task<T[]>> search, Func<T, object> cells, Func<T, int> id, Func<T, bool> mine)
        {
            var rows = (await search([])).Where(mine).Take(3).ToArray();
            Assert.NotEmpty(rows);
            foreach (var column in columns.Where(c => c.Searchable))
                foreach (var filter in rows.Select(r => (Row: r, Filter: TableFilters.For(column, TableCells.Cell(cells(r), column.Id)))).DistinctBy(x => JsonSerializer.Serialize(x.Filter)))
                {
                    if (!TableFilters.Valid([filter.Filter], columns)) { problems.Add($"{table}.{column.Id}: niepoprawny filtr"); continue; }
                    var found = await search([filter.Filter]);
                    var expected = TableFilters.Canonical(TableCells.Cell(cells(filter.Row), column.Id));
                    if (found.Length < 201 && found.All(x => id(x) != id(filter.Row))) problems.Add($"{table}.{column.Id}: brak własnego wiersza („{expected}”)");
                    foreach (var other in found)
                        if (!TableFilters.Matches(filter.Filter, column, Day(TableCells.Cell(cells(other), column.Id))) &&
                            string.Compare(expected, TableFilters.Canonical(TableCells.Cell(cells(other), column.Id)), CultureInfo.GetCultureInfo("pl-PL"), CompareOptions.IgnoreCase) != 0)
                        { problems.Add($"{table}.{column.Id}: obcy wiersz („{expected}”)"); break; }
                }
        }
        static object? Day(object? value) => value is DateTimeOffset moment ? PolishTime.Date(moment) : value;

        var month = new TablePeriod(TablePeriods.Issue, 209910, 209910);
        await Check("Documents", TableCatalog.Documents.Columns, f => Post<DocumentListItem[]>("/documents/search", new DocumentSearchRequest(Limit: 201, Period: month, Filters: f)),
            x => x, x => x.Id, x => documents.Any(d => d.Id == x.Id));
        var created = await Post<DocumentListItem[]>("/documents/search", new DocumentSearchRequest(tag, Limit: 201, Period: month, Filters: [new("CreatedAtUtc", From: "2026-07-02", To: "2026-07-02")]));
        Assert.Equal(documents[1].Id, Assert.Single(created).Id); // 2 lipca 0:01 w Polsce, w UTC jeszcze 1 lipca

        var entries = await Post<VatEntryTableItem[]>("/vat-register/entries/search", new VatEntrySearchRequest("Sale", null, new(TablePeriods.VatPeriod, 209910, 209910)));
        Assert.Contains(entries, x => x.Markers.Length == 2); // kilka oznaczeń w jednej komórce
        await Check("VatSaleEntries", VatEntryTable.Definition(VatEntryTable.SaleTableId, true).Columns,
            f => Post<VatEntryTableItem[]>("/vat-register/entries/search", new VatEntrySearchRequest("Sale", null, new(TablePeriods.VatPeriod, 209910, 209910), Limit: 201, Filters: f)),
            x => new VatEntryTableRowView(x), x => x.Id, x => documents.Any(d => d.Id == x.DocumentId));

        await Check("KsefInvoices", TableCatalog.KsefInvoices.Columns, f => Post<KsefInvoiceItem[]>("/ksef/invoices/search", new KsefInvoiceSearchRequest(KsefRoles.Buyer, month, Limit: 201, Filters: f)),
            x => x, x => x.Id, x => x.KsefNumber.EndsWith(tag, StringComparison.Ordinal));

        var contractorColumns = TableCatalog.Contractors.Available([]);
        await Check("Contractors", contractorColumns, f => Post<ContractorResponse[]>("/contractors/search",
            new ContractorSearchRequest(Limit: 201, VisibleColumns: [.. contractorColumns.Select(c => c.Id)], Filters: f)), x => x, x => x.Id, x => x.Id == buyer.Id || x.Id == parent.Id);
        // Wyszukiwanie tekstem widocznym w kolumnie daty (czas polski, jak w tabeli).
        await db.Contractors.Where(x => x.Id == buyer.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAtUtc, new DateTimeOffset(2026, 7, 1, 22, 1, 0, TimeSpan.Zero)));
        Assert.Contains(await Post<ContractorResponse[]>("/contractors/search", new ContractorSearchRequest("02.07.2026 00:01", Limit: 201, VisibleColumns: ["CreatedAtUtc"])), x => x.Id == buyer.Id);

        foreach (var definition in DocumentDictionaries.All)
        {
            var labels = new Dictionary<string, Dictionary<int, string?>>();
            foreach (var reference in definition.Columns.Where(x => x.Reference != null).Select(x => x.Reference!).Distinct())
            {
                var code = DocumentDictionaries.CodeColumn(DocumentDictionaries.Find(reference)!);
                labels[reference] = (await client.GetFromJsonAsync<DocumentDictionaryRow[]>(root + "/document-dictionaries/" + reference, Web))!.ToDictionary(x => x.Id,
                    x => DocumentDictionaries.ReferenceLabel(code is null ? null : x.Values.GetValueOrDefault(code), x.Values.GetValueOrDefault("Name")));
            }
            var path = $"/document-dictionaries/{definition.Name}/search";
            if ((await Post<DocumentDictionaryRow[]>(path, new DocumentDictionarySearchRequest())).Length == 0) continue;
            await Check(definition.Name, TableCatalog.Find(TableCatalog.DictionaryId(definition.Name))!.Columns,
                f => Post<DocumentDictionaryRow[]>(path, new DocumentDictionarySearchRequest(Limit: 201, Filters: f)), x => new DictionaryTableRow(definition, x, labels), x => x.Id, _ => true);
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
