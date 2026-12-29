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
using Vatowiec.Api.Endpoints;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-050: dokument pokazuje nazwę i adres strony na dzień wystawienia (lista i formularz),
// a import zakłada nowego kontrahenta z wersjami nazwy z dat dokumentów. Transakcja wycofywana.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class ContractorNameDocumentSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task Documents_ShowPartyNameAndAddressOnIssueDate_ImportCreatesNameVersions_AllRolledBack()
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
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-namedocs-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();

        // Kontrahent z dwiema nazwami i dwoma adresami rejestrowymi (zmiana od 2099-06-01).
        using var db = factory.Create("", A);
        var contractor = new Contractor("FIXTURE-NDOC-" + Guid.NewGuid().ToString("N")[..12], "Stara Nazwa", "PL");
        db.Contractors.Add(contractor); await db.SaveChangesAsync();
        db.ContractorNames.Add(new ContractorName(contractor.Id, new(2099, 6, 1), "Nowa Nazwa"));
        db.ContractorAddresses.AddRange(
            new ContractorAddress(contractor.Id, 1) { Street = "ul. Stara", BuildingNo = "1", PostalCode = "00-001", City = "Warszawa", CountryCode = "PL" },
            new ContractorAddress(contractor.Id, 1) { Street = "ul. Nowa", BuildingNo = "2", ApartmentNo = "3", PostalCode = "00-002", City = "Kraków", CountryCode = "PL", ValidFrom = new(2099, 6, 1), IsDefault = true });
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var march = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FX/NDOC/1", IssueDate = new(2099, 3, 10) };
        var july = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FX/NDOC/2", IssueDate = new(2099, 7, 1) };
        db.Documents.AddRange(march, july); await db.SaveChangesAsync();
        db.DocumentParties.AddRange(new DocumentParty { DocumentId = march.Id, PartyRoleId = 2, ContractorId = contractor.Id },
            new DocumentParty { DocumentId = july.Id, PartyRoleId = 2, ContractorId = contractor.Id });
        await db.SaveChangesAsync();

        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
        using var search = await client.PostAsJsonAsync($"/api/v1/companies/{A}/documents/search", new DocumentSearchRequest("FX/NDOC/", Limit: 10));
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        var rows = (await search.Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!;
        Assert.Equal(("Stara Nazwa", "Nowa Nazwa"), (rows.Single(x => x.Id == march.Id).CounterpartyName, rows.Single(x => x.Id == july.Id).CounterpartyName));

        // ADR-109: porcja listy — ta sama kolejność i dane, choć numery dokumentów i ich dane czytają osobne zapytania.
        using var second = await client.PostAsJsonAsync($"/api/v1/companies/{A}/documents/search",
            new DocumentSearchRequest("FX/NDOC/", Offset: 1, Limit: 1) { Sort = [new("CounterpartyName")] });
        Assert.Equal((march.Id, "Stara Nazwa", "Nowa Nazwa"), ((await second.Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!.Single() is { } one ? (one.Id, one.CounterpartyName, rows.Single(x => x.Id == july.Id).CounterpartyName) : default));
        // Strony wielu dokumentów naraz: każda na swój dzień.
        var together = await DocumentStore.PartyViews(db, [(contractor.Id, march.IssueDate), (contractor.Id, july.IssueDate), (-5, null)], default);
        Assert.Equal(("Stara Nazwa", "ul. Stara 1, 00-001 Warszawa, PL"), (together[(contractor.Id, march.IssueDate)].Name, together[(contractor.Id, march.IssueDate)].Address));
        Assert.Equal(("Nowa Nazwa", 2), (together[(contractor.Id, july.IssueDate)].Name, together.Count));

        var marchView = (await client.GetFromJsonAsync<DocumentResponse>($"/api/v1/companies/{A}/documents/{march.Id}", Web))!.PartyViews
            .Single(x => x.ContractorId == contractor.Id);
        var julyView = (await client.GetFromJsonAsync<DocumentResponse>($"/api/v1/companies/{A}/documents/{july.Id}", Web))!.PartyViews
            .Single(x => x.ContractorId == contractor.Id);
        Assert.Equal(("Stara Nazwa", "ul. Stara 1, 00-001 Warszawa, PL"), (marchView.Name, marchView.Address));
        Assert.Equal(("Nowa Nazwa", "ul. Nowa 2/3, 00-002 Kraków, PL"), (julyView.Name, julyView.Address));
        var julyDocument = (await client.GetFromJsonAsync<DocumentResponse>($"/api/v1/companies/{A}/documents/{july.Id}", Web))!;
        Assert.Contains(julyDocument.PartyViews, x => x.ContractorId == Contractor.OwnCompanyId); // autor — Twoja firma

        // Stabilizacja 2, A14 (decyzja właściciela 2026-12-12): rachunek dokumentu — aktualny numer z kartoteki; zmiana numeru
        // w kartotece (pismo kontrahenta o nowym rachunku) jest widoczna także na zapisanym wcześniej dokumencie. Nazwa kontrahenta — na dziś.
        var account = new ContractorBankAccount(contractor.Id, "PL11111111111111111111111111", "PLN") { BankName = "Bank X1" };
        db.ContractorBankAccounts.Add(account); await db.SaveChangesAsync();
        db.DocumentBankAccounts.Add(new DocumentBankAccount { DocumentId = july.Id, ContractorBankAccountId = account.Id }); await db.SaveChangesAsync();
        var shown = Assert.Single((await client.GetFromJsonAsync<DocumentResponse>($"/api/v1/companies/{A}/documents/{july.Id}", Web))!.BankAccountViews);
        Assert.Equal((account.Id, contractor.Id, "Stara Nazwa", "PL11111111111111111111111111", "Bank X1", "PLN"),
            (shown.ContractorBankAccountId, shown.ContractorId, shown.ContractorName, shown.AccountNumber, shown.BankName, shown.CurrencyCode));
        account.SetNumberAndCurrency("PL22222222222222222222222222", "PLN"); await db.SaveChangesAsync();
        Assert.Equal("PL22222222222222222222222222", Assert.Single((await client.GetFromJsonAsync<DocumentResponse>(
            $"/api/v1/companies/{A}/documents/{july.Id}", Web))!.BankAccountViews).AccountNumber);

        // ADR-061: okienka stron — dane niezapisanego wyboru (nazwa na dzień, kod i kraj z kartoteki).
        using var views = await client.PostAsJsonAsync($"/api/v1/companies/{A}/documents/party-views",
            new DocumentPartyViewsRequest([contractor.Id, Contractor.OwnCompanyId, -5], new(2099, 7, 1)));
        Assert.Equal(HttpStatusCode.OK, views.StatusCode);
        var boxes = (await views.Content.ReadFromJsonAsync<DocumentPartyView[]>(Web))!;
        Assert.Equal(2, boxes.Length);
        var box = boxes.Single(x => x.ContractorId == contractor.Id);
        Assert.Equal(("Nowa Nazwa", contractor.Code, "PL"), (box.Name, box.Code, box.CountryCode));
        using var tooMany = await client.PostAsJsonAsync($"/api/v1/companies/{A}/documents/party-views",
            new DocumentPartyViewsRequest([.. Enumerable.Range(1, 21)]));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);

        // Import: nowy kontrahent widziany pod dwiema nazwami — wersje od dat dokumentów.
        var index = await Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter.ContractorIndex.Load(db, default);
        var nip = "9" + Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture); // fikcyjny, spoza kartoteki
        index.For(("PL", nip, null), "Import Stara", new DateOnly(2099, 2, 1));
        var planned = index.For(("PL", nip, null), "Import Nowa", new DateOnly(2099, 5, 15))!;
        index.For(("PL", nip, null), "Import Nowa", new DateOnly(2099, 8, 1));
        Assert.Null(planned.ExistingId);
        var import = new VatRegisterImport { Period = 209902, FormCode = "TEST", FileName = "fixture", FileHash = new string('0', 64), ActorId = owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "fixture" };
        db.VatRegisterImports.Add(import); await db.SaveChangesAsync();
        await Vatowiec.Core.Infrastructure.Imports.VatRegisterImporter.CreateContractors(db, index.Planned, import.Id, false, owner.Id, Guid.NewGuid(), "fixture", "fixture", DateTimeOffset.UtcNow, default);
        await db.SaveChangesAsync();
        var names = await db.ContractorNames.Where(x => x.ContractorId == planned.Id).OrderBy(x => x.ValidFrom).Select(x => new { x.ValidFrom, x.Name }).ToListAsync();
        Assert.Equal(new[] { (ContractorName.Always, "Import Stara"), (new DateOnly(2099, 5, 15), "Import Nowa") }, names.Select(x => (x.ValidFrom, x.Name)));
        Assert.True(await db.ContractorChanges.AnyAsync(x => x.ContractorId == planned.Id && x.RecordType == "ContractorName"));
    }
}
