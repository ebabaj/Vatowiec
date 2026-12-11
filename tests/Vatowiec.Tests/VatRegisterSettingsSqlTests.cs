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

// ADR-069 krok 1: słownik „Rejestry VAT” (rejestry startowe, blokada zmiany rodzaju rejestru z wierszami ewidencji,
// domyślne rejestry rodzajów dokumentów), mapa JPK_V7(3) z migracji, łączenie części w JPK i współczynnik z art. 90
// w parametrach firmy. Wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class VatRegisterSettingsSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task RegistersMappingsMergeAndProportions_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatreg-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatreg-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments
            | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
        await system.SaveChangesAsync();
        using var ownerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var readerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password); await GusConfigurationSqlTests.Login(readerClient, reader.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);

        // Rejestry startowe i mapa JPK_V7(3) z migracji.
        var registers = (await readerClient.GetFromJsonAsync<DocumentDictionaryRow[]>(root + "/document-dictionaries/VatRegisters", Web))!;
        Assert.Equal(("Sale", "Purchase", "50.00", "0.00"), (registers.Single(x => x.Id == VatRegister.SaleId).Values["Kind"],
            registers.Single(x => x.Id == VatRegister.PurchaseId).Values["Kind"], registers.Single(x => x.Id == VatRegister.CarId).Values["DeductionPercent"],
            registers.Single(x => x.Id == VatRegister.NoDeductionId).Values["DeductionPercent"]));
        var map = await db.VatFaMappings.AsNoTracking().Where(x => x.SchemaVersion == JpkV7Fields.SchemaVersion).ToListAsync();
        Assert.Equal(23, map.Count);
        var categories = await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code);
        var rc = Assert.Single(map, x => categories[x.VatCategoryId] == "RC");
        Assert.Equal(("K_10", "K_31", "K_32"), (rc.NetField, rc.BuyerNetField, rc.BuyerVatField));
        Assert.Contains(map, x => categories[x.VatCategoryId] == "IM_SERV_EU" && x.BuyerNetField == "K_29");
        Assert.Contains(map, x => categories[x.VatCategoryId] == "OSS" && x.OutsideJpk);
        Assert.Contains(map, x => x.NetField == JpkV7Fields.SaleMargin && x.AnnotationField == "MR_T");
        var fz = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FZ");
        Assert.Equal((VatRegister.SaleId, VatRegister.PurchaseId, "BFK"), (fz.DefaultSaleVatRegisterId, fz.DefaultPurchaseVatRegisterId, fz.JpkNoKsefMarker));

        // Nowy rejestr: tylko z prawem edycji dokumentów; rodzaj rejestru z wierszami ewidencji jest zablokowany.
        var fuel = new DocumentDictionaryWriteRequest(new()
        {
            ["Code"] = "FIX_PALIWO",
            ["Name"] = "Fikcyjne paliwo",
            ["Kind"] = "Purchase",
            ["DeductionPercent"] = "50",
            ["IsActive"] = "true"
        }, OperationId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await readerClient.PostAsJsonAsync(root + "/document-dictionaries/VatRegisters", fuel, Web)).StatusCode);
        using var created = await ownerClient.PostAsJsonAsync(root + "/document-dictionaries/VatRegisters", fuel, Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var register = (await created.Content.ReadFromJsonAsync<DocumentDictionaryRow>(Web))!;
        using (var empty = await ownerClient.PutAsJsonAsync(root + $"/document-dictionaries/VatRegisters/{register.Id}",
            new DocumentDictionaryWriteRequest(new(register.Values) { ["Kind"] = "Sale", ["DeductionPercent"] = null }, register.RowVersion), Web))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode); // bez wierszy rodzaj można poprawić
            register = (await empty.Content.ReadFromJsonAsync<DocumentDictionaryRow>(Web))!;
        }
        var document = new Document { DocumentKindId = fz.Id, Number = "FIX-ADR069/1", IssueDate = new DateOnly(2099, 10, 1) };
        db.Documents.Add(document); await db.SaveChangesAsync();
        db.VatRegisterEntries.Add(new VatRegisterEntry
        {
            DocumentId = document.Id,
            Register = VatRegisterKind.Sale,
            Period = 209910,
            VatRegisterId = register.Id,
            SaleDate = new DateOnly(2099, 10, 1),
            EventKind = VatEntryEventKind.Regular
        });
        await db.SaveChangesAsync();
        using (var locked = await ownerClient.PutAsJsonAsync(root + $"/document-dictionaries/VatRegisters/{register.Id}",
            new DocumentDictionaryWriteRequest(new(register.Values) { ["Kind"] = "Purchase" }, register.RowVersion), Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
            Assert.Contains("vat_register_kind_locked", await locked.Content.ReadAsStringAsync());
        }
        // Rejestr sprzedaży nie może być domyślnym rejestrem zakupu rodzaju dokumentu.
        var kindRow = (await ownerClient.GetFromJsonAsync<DocumentDictionaryRow[]>(root + "/document-dictionaries/DocumentKinds?text=FZ", Web))!.Single(x => x.Id == fz.Id);
        using (var wrong = await ownerClient.PutAsJsonAsync(root + $"/document-dictionaries/DocumentKinds/{fz.Id}",
            new DocumentDictionaryWriteRequest(new(kindRow.Values) { ["DefaultPurchaseVatRegisterId"] = register.Id.ToString() }, kindRow.RowVersion), Web))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Contains("DefaultPurchaseVatRegisterId", await wrong.Content.ReadAsStringAsync());
        }

        // Parametry: łączenie części dokumentu w JPK (domyślnie tak) i współczynnik z art. 90 według lat.
        var settings = (await ownerClient.GetFromJsonAsync<CompanyTaxSettingsResponse>(root + "/tax-settings", Web))!;
        Assert.True(settings.JpkMergeEntryParts);
        using (var saved = await ownerClient.PutAsJsonAsync(root + "/tax-settings", new CompanyTaxSettingsRequest(settings.VatTaxOfficeCode,
            settings.IncomeTaxOfficeCode, settings.JpkVatForm, settings.RowVersion, AcceptWarning: true, JpkMergeEntryParts: false), Web))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.False((await saved.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!.JpkMergeEntryParts);
        }
        Assert.False((await db.CompanyProfiles.AsNoTracking().SingleAsync()).JpkMergeEntryParts);
        var proportion = root + "/tax-settings/proportions/2099";
        Assert.Equal(HttpStatusCode.Forbidden, (await readerClient.PutAsJsonAsync(proportion, new VatDeductionProportionRequest(80m, null, null), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(proportion, new VatDeductionProportionRequest(100.5m, null, null), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/tax-settings/proportions/1999", new VatDeductionProportionRequest(80m, null, null), Web)).StatusCode);
        VatDeductionProportionResponse stored;
        using (var added = await ownerClient.PutAsJsonAsync(proportion, new VatDeductionProportionRequest(80m, null, " Fikcyjna proporcja "), Web))
        {
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
            stored = (await added.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!.Proportions.Single(x => x.Year == 2099);
        }
        Assert.Equal((80m, (decimal?)null, "Fikcyjna proporcja"), (stored.PreliminaryPercent!.Value, stored.FinalPercent, stored.Notes));
        // Nowy rok bez wersji, gdy już istnieje — konflikt; zmiana z nieaktualną wersją — konflikt.
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(proportion, new VatDeductionProportionRequest(70m, null, null), Web)).StatusCode);
        using (var changed = await ownerClient.PutAsJsonAsync(proportion, new VatDeductionProportionRequest(80m, 76.5m, null, stored.RowVersion), Web))
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(proportion, new VatDeductionProportionRequest(80m, 77m, null, stored.RowVersion), Web)).StatusCode);
        var row = await db.VatDeductionProportions.AsNoTracking().SingleAsync(x => x.Year == 2099);
        Assert.Equal((80m, 76.5m), (row.PreliminaryPercent!.Value, row.FinalPercent!.Value));
        var audit = await db.CompanyProfileChanges.AsNoTracking().Where(x => x.ActorId == owner.Id).ToListAsync();
        Assert.Equal(3, audit.Count); // łączenie części, dodanie roku, współczynnik ostateczny
        Assert.Contains(audit, x => x.BeforeJson == "{}" && x.AfterJson.Contains("\"Year\":2099"));
        Assert.Contains(audit, x => x.AfterJson.Contains("\"JpkMergeEntryParts\":false"));
    }
}
