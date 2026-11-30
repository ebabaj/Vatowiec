using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Registries;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-051: import rejestru VAT z fikcyjnego pliku JPK na zmigrowanej bazie developerskiej,
// w transakcji wycofywanej na końcu. GUS zastępuje atrapa w trybie produkcyjnym.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class VatRegisterImportSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class FakeGus : IRegistryAdapters
    {
        public readonly ManualResetEventSlim Gate = new(false);
        public string EnvironmentFor(string operation) { Gate.Wait(TimeSpan.FromSeconds(30)); return "Production"; }
        public Task<RegistryReply> Execute(string operation, string? nip, string? vat, string? account, DateOnly date, CancellationToken cancellationToken) =>
            Task.FromResult(nip == JpkVatTests.PlBuyerNip
                ? new RegistryReply("Production", "Information", "Completed", null, "GUS: dane fikcyjne.", null,
                    new RegistryData(Name: "FIKCYJNY NABYWCA SPÓŁKA Z O.O.", Regon: "123456785", Street: "ul. Fikcyjna", BuildingNo: "1", ApartmentNo: "2",
                        PostalCode: "00-001", City: "Miasto testowe", CountryCode: "PL"), "fake-gus")
                : new RegistryReply("Production", "Negative", "Completed", null, "GUS: nie znaleziono.", null, new RegistryData(), "fake-gus"));
    }

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static VatImportRequest Request(string xml, bool gus = false, Guid? operation = null) =>
        new("JPK_V7M_fikcyjny.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)), gus, operation ?? Guid.NewGuid());

    [PreservedVatSqlFact]
    public async Task Import_CreatesDocumentsContractorsAndRegister_ReplacesPeriod_EnrichesFromGus_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        var gus = new FakeGus();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
                services.RemoveAll<IRegistryAdapters>(); services.AddScoped<IRegistryAdapters>(_ => gus);
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-jpk-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-jpk-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
            CompanyPermission.ViewContractors | CompanyPermission.EditContractors | CompanyPermission.VerifyRegistries));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();

        using var db = factory.Create("", A);
        // NIP firmy z profilu albo z kontrahenta 0; fikcyjna firma A go nie ma, więc wpisujemy go w transakcji testu.
        var own = await db.Contractors.SingleAsync(x => x.Id == Contractor.OwnCompanyId);
        var companyNip = await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() ?? own.TaxId;
        if (companyNip is null) { companyNip = "5260001246"; own.SetIdentifiers(companyNip, own.VatEuId, own.KsefIdWew); await db.SaveChangesAsync(); }
        companyNip = new string(companyNip.Where(char.IsAsciiDigit).ToArray());
        var xml = JpkVatTests.Sample(companyNip);
        var contractorsBefore = await db.Contractors.CountAsync();

        using var admin = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var read = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var root = $"/api/v1/companies/{A}/vat-register/imports";
        await GusConfigurationSqlTests.Login(admin, owner.UserName!, password); await GusConfigurationSqlTests.Login(read, reader.UserName!, password);
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(root + "/preview", Request(xml))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await read.GetAsync(root)).StatusCode);

        // Podgląd: 5 dokumentów (faktura importu usług jest w obu rejestrach), 4 nowych kontrahentów, 2 z polskim NIP.
        using var previewed = await admin.PostAsJsonAsync(root + "/preview", Request(xml));
        Assert.Equal(HttpStatusCode.OK, previewed.StatusCode);
        var preview = (await previewed.Content.ReadFromJsonAsync<VatImportPreview>(Web))!;
        Assert.Equal((209910, 4, 2, 5, 0, 4, 2, 0), (preview.Period, preview.SaleRows, preview.PurchaseRows, preview.NewDocuments,
            preview.ExistingDocuments, preview.NewContractors, preview.GusCandidates, preview.ReplacedEntries));
        using var badSum = await admin.PostAsJsonAsync(root + "/preview", Request(JpkVatTests.Sample(companyNip, saleTax: "1.00")));
        Assert.Equal(HttpStatusCode.BadRequest, badSum.StatusCode);
        // Komunikat musi dać się odczytać klientowi: „errors” jest u niego słownikiem walidacji.
        using var rejection = JsonDocument.Parse(await badSum.Content.ReadAsStringAsync());
        Assert.Contains("sumą kontrolną", rejection.RootElement.GetProperty("message").GetString());
        Assert.False(rejection.RootElement.TryGetProperty("errors", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(root + "/preview", Request(JpkVatTests.Sample(companyNip == "1111111111" ? "2222222222" : "1111111111")))).StatusCode);

        // Import z uzupełnianiem z GUS; atrapa GUS czeka, aż żądanie skończy pracę na wspólnym połączeniu testu.
        var operation = Guid.NewGuid();
        using var imported = await admin.PostAsJsonAsync(root, Request(xml, gus: true, operation: operation));
        Assert.Equal(HttpStatusCode.Created, imported.StatusCode);
        var import = (await imported.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((5, 4, true), (import.DocumentsCreated, import.ContractorsCreated, import.EnrichFromGus));
        Assert.Equal((2, 2), (import.Gus.Pending, import.Gus.Skipped));
        var queue = app.Services.GetRequiredService<VatRegisterGusQueue>();
        gus.Gate.Set();
        for (var i = 0; i < 300 && queue.IsRunning(A, import.Id); i++) await Task.Delay(100);
        Assert.False(queue.IsRunning(A, import.Id)); Assert.Null(queue.StopReason(A, import.Id));

        Assert.Equal(contractorsBefore + 4, await db.Contractors.CountAsync());
        var buyer = await db.Contractors.SingleAsync(x => x.TaxId == JpkVatTests.PlBuyerNip && x.CountryCode == "PL");
        Assert.Equal(("FIKCYJNY NABYWCA SPÓŁKA Z O.O.", "123456785", "PL" + JpkVatTests.PlBuyerNip), (buyer.Name, buyer.Regon, buyer.Code));
        var address = await db.ContractorAddresses.SingleAsync(x => x.ContractorId == buyer.Id);
        Assert.Equal((1, "ul. Fikcyjna", "Miasto testowe", true), (address.AddressTypeId, address.Street, address.City, address.IsDefault));
        Assert.True(await db.ExternalVerifications.AnyAsync(x => x.ContractorId == buyer.Id && x.Source == "GUS"));
        Assert.True(await db.ContractorChanges.AnyAsync(x => x.ContractorId == buyer.Id && x.RecordType == "ContractorAddress"));
        var supplier = await db.Contractors.SingleAsync(x => x.TaxId == JpkVatTests.PlSupplierNip && x.CountryCode == "PL");
        Assert.Equal("Fikcyjny Dostawca", supplier.Name);
        Assert.Equal(VatRegisterGusStatus.NotFound, (await db.VatRegisterImportContractors.SingleAsync(x => x.ContractorId == supplier.Id)).GusStatus);
        Assert.Equal("DE123456789", (await db.Contractors.SingleAsync(x => x.Name == "Fiktive GmbH")).VatEuId);

        // Dokumenty: sprzedaż ze stopką, korekta FKS, faktura importu usług jako zakup z dwoma wierszami rejestru.
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Id, x => x.Symbol);
        var sale = await db.Documents.SingleAsync(x => x.KsefNumber == "1234563218-20991005-ABCDEF123456-01");
        Assert.Equal(("FS", Contractor.OwnCompanyId, new DateOnly(2099, 10, 4)), (kinds[sale.DocumentKindId], sale.AuthorContractorId!.Value, sale.SaleDate!.Value));
        var summary = await db.DocumentVatSummaries.SingleAsync(x => x.DocumentId == sale.Id);
        Assert.Equal((1000m, 230m), (summary.NetAmount!.Value, summary.VatAmount!.Value));
        Assert.Equal(new[] { (1, Contractor.OwnCompanyId), (2, buyer.Id) },
            (await db.DocumentParties.Where(x => x.DocumentId == sale.Id).OrderBy(x => x.PartyRoleId).ToListAsync()).Select(x => (x.PartyRoleId, x.ContractorId)));
        Assert.Equal("FKS", kinds[(await db.Documents.SingleAsync(x => x.Number == "FKS 1/10/2099")).DocumentKindId]);
        var ie = await db.Contractors.SingleAsync(x => x.VatEuId == "IE1234567T");
        var service = await db.Documents.SingleAsync(x => x.Number == "INV-77" && x.AuthorContractorId == ie.Id);
        Assert.Equal("FZ", kinds[service.DocumentKindId]);
        Assert.False(await db.DocumentVatSummaries.AnyAsync(x => x.DocumentId == service.Id));
        var entries = (await read.GetFromJsonAsync<VatRegisterEntryItem[]>($"/api/v1/companies/{A}/documents/{service.Id}/vat-register", Web))!;
        Assert.Equal(new[] { "Purchase", "Sale" }, entries.Select(x => x.Register));
        Assert.Equal(new[] { "K_29", "K_30" }, entries[1].Amounts.Select(x => x.Field));
        Assert.Contains("BFK", entries[0].Markers);
        Assert.True(await db.DocumentChanges.AnyAsync(x => x.RecordType == "Document" && x.RecordId == service.Id && x.Operation == "Create"));
        var bought = await db.Documents.SingleAsync(x => x.Number == "FV/9/2099");
        Assert.Equal(new DateOnly(2099, 10, 3), bought.ReceivedDate);

        // Ponowienie tej samej operacji zwraca ten sam wynik; ponowny import okresu zastępuje wiersze rejestru.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(root, Request(xml, gus: true, operation: operation))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(root, Request(xml, operation: operation))).StatusCode);
        using var again = await admin.PostAsJsonAsync(root, Request(xml));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        var second = (await again.Content.ReadFromJsonAsync<VatImportItem>(Web))!;
        Assert.Equal((0, 0), (second.DocumentsCreated, second.ContractorsCreated));
        Assert.Equal(6, await db.VatRegisterEntries.CountAsync(x => x.Period == 209910));
        Assert.Equal(second.Id, (await db.VatRegisterImports.SingleAsync(x => x.Id == import.Id)).ReplacedByImportId);
        Assert.False(await db.VatRegisterEntries.AnyAsync(x => x.ImportId == import.Id));
        var list = (await read.GetFromJsonAsync<VatImportItem[]>(root, Web))!;
        Assert.Equal(second.Id, list[0].Id); Assert.Equal(1, list.Single(x => x.Id == import.Id).Gus.Done);

        // Usunięcie dokumentu usuwa jego wiersze rejestru.
        var version = Uri.EscapeDataString(Convert.ToBase64String((await db.Documents.AsNoTracking().SingleAsync(x => x.Id == sale.Id)).RowVersion));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/companies/{A}/documents/{sale.Id}?rowVersion={version}")).StatusCode);
        Assert.False(await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == sale.Id));
    }

    // Lokalna próba wydajności na prawdziwym pliku właściciela (poza repozytorium), wycofywana:
    // VATOWIEC_JPK_SAMPLE=ścieżka. Fikcyjna firma A nie ma NIP, więc zgodność NIP jest tylko ostrzeżeniem.
    [PreservedVatSqlFact]
    public async Task OptionalLocalSample_ImportsWithinRolledBackTransaction()
    {
        var path = Environment.GetEnvironmentVariable("VATOWIEC_JPK_SAMPLE");
        if (string.IsNullOrWhiteSpace(path)) return;
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var db = factory.Create("", A);
        if (await db.CompanyProfiles.Select(x => x.Nip).SingleOrDefaultAsync() is not null) return;
        var bytes = await File.ReadAllBytesAsync(path);
        var parsed = JpkVatParser.Parse(new MemoryStream(bytes));
        Assert.Empty(parsed.Errors);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (plan, errors) = await new Vatowiec.Api.Endpoints.VatRegisterImporter(db).Analyze(parsed.File!, bytes, default);
        Assert.Empty(errors);
        var import = await new Vatowiec.Api.Endpoints.VatRegisterImporter(db).Execute(plan!, Path.GetFileName(path), false, Guid.NewGuid(), Guid.NewGuid(), "fixture-jpk-sample",
            "fixture-jpk-sample", DateTimeOffset.UtcNow, default);
        Assert.Equal(parsed.File!.Sales.Count + parsed.File.Purchases.Count, await db.VatRegisterEntries.CountAsync(x => x.ImportId == import.Id));
        Console.WriteLine($"JPK sample: {import.DocumentsCreated} dokumentów, {import.ContractorsCreated} kontrahentów, {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(2));
    }
}
