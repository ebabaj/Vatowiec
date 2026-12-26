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

// ADR-067: parametry podatkowe firmy (prawo albo administrator instalacji, wersja, audyt), słowniki kartoteki
// (stałe pozycje, unikalne nazwy, używane pozycje), jeden kontakt „Dla JPK” i dopisywanie TP do dokumentu
// sprzedaży. Wszystko w transakcjach wycofywanych na końcu (jak DocumentApiSqlTests).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class TaxProfileSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [PreservedVatSqlFact]
    public async Task TaxSettingsDictionariesJpkContactAndRelatedParty_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-tax-owner-" + Guid.NewGuid().ToString("N") };
        var other = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-tax-other-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(other, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewContractors | CompanyPermission.EditContractors
            | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(other.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();
        Assert.Equal(400, await system.TaxOffices.CountAsync());

        using var ownerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var otherClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var root = $"/api/v1/companies/{A}";
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password); await GusConfigurationSqlTests.Login(otherClient, other.UserName!, password);

        // Słownik urzędów (System) dla zalogowanych.
        var offices = (await otherClient.GetFromJsonAsync<TaxOfficeResponse[]>("/api/v1/tax-offices", Web))!;
        Assert.Equal("URZĄD SKARBOWY KRAKÓW-PODGÓRZE", offices.Single(x => x.Code == "1210").Name);

        // Parametry podatkowe: bez prawa — tylko odczyt; z prawem — zapis z wersją i audytem.
        var seen = (await otherClient.GetFromJsonAsync<CompanyTaxSettingsResponse>(root + "/tax-settings", Web))!;
        Assert.False(seen.CanEdit);
        var request = new CompanyTaxSettingsRequest("1210", "1210", JpkVatForms.Monthly, seen.RowVersion);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherClient.PutAsJsonAsync(root + "/tax-settings", request, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync($"/api/v1/companies/{B}/tax-settings")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/tax-settings", request with { VatTaxOfficeCode = "9999" }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/tax-settings", request with { JpkVatForm = "Weekly" }, Web)).StatusCode);
        using (var saved = await ownerClient.PutAsJsonAsync(root + "/tax-settings", request, Web))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var after = (await saved.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!;
            Assert.Equal("URZĄD SKARBOWY KRAKÓW-PODGÓRZE", after.VatTaxOfficeName);
            Assert.Equal(JpkVatForms.Monthly, after.JpkVatForm);
            Assert.True(after.CanEdit);
            seen = after;
        }
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(root + "/tax-settings", request, Web)).StatusCode);
        using var db = factory.Create("", A);
        var audit = await db.CompanyProfileChanges.AsNoTracking().Where(x => x.ActorId == owner.Id).ToArrayAsync();
        var change = Assert.Single(audit);
        Assert.Contains("\"VatTaxOfficeCode\":\"1210\"", change.AfterJson);
        Assert.Equal(owner.UserName, change.ActorName);
        // Nieaktywny urząd — tylko po potwierdzeniu.
        await central.Context().Database.ExecuteSqlRawAsync("UPDATE [ref].[TaxOffices] SET [IsActive] = 0 WHERE [Code] = '0202'");
        var inactive = new CompanyTaxSettingsRequest("0202", null, JpkVatForms.Quarterly, seen.RowVersion);
        Assert.Equal((HttpStatusCode)422, (await ownerClient.PutAsJsonAsync(root + "/tax-settings", inactive, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(root + "/tax-settings", inactive with { AcceptWarning = true }, Web)).StatusCode);
        // ADR-079 §13: ustawienia dokumentów (precyzja ilości i ceny, ukryte pola nagłówka) — ten sam profil firmy, prawo,
        // wersja i audyt co parametry podatkowe. Bez prawa — tylko odczyt.
        var documentSettings = (await otherClient.GetFromJsonAsync<CompanyDocumentSettingsResponse>(root + "/document-settings", Web))!;
        Assert.Equal((2, 2), (documentSettings.QuantityDecimals, documentSettings.PriceDecimals));
        Assert.Empty(documentSettings.HiddenFields); Assert.False(documentSettings.CanEdit);
        // ADR-092 §11.24: domyślna stawka przy zakupie to na początku 23%.
        Assert.Equal(documentSettings.VatRates.Single(x => x.Code == "23").Id, documentSettings.DefaultPurchaseVatRateId);
        var eight = documentSettings.VatRates.Single(x => x.Code == "8").Id;
        var documentRequest = new CompanyDocumentSettingsRequest(4, 6, ["InternalNumber", "DueDate"], documentSettings.RowVersion, eight);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherClient.PutAsJsonAsync(root + "/document-settings", documentRequest, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync($"/api/v1/companies/{B}/document-settings")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/document-settings", documentRequest with { QuantityDecimals = 7 }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/document-settings", documentRequest with { PriceDecimals = 9 }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/document-settings", documentRequest with { DefaultPurchaseVatRateId = int.MaxValue }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/document-settings", documentRequest with { HiddenFields = ["KsefNumber"] }, Web)).StatusCode);
        using (var savedDocuments = await ownerClient.PutAsJsonAsync(root + "/document-settings", documentRequest, Web))
        {
            Assert.Equal(HttpStatusCode.OK, savedDocuments.StatusCode);
            var after = (await savedDocuments.Content.ReadFromJsonAsync<CompanyDocumentSettingsResponse>(Web))!;
            Assert.Equal((4, 6, eight), (after.QuantityDecimals, after.PriceDecimals, after.DefaultPurchaseVatRateId));
            Assert.Equal(["DueDate", "InternalNumber"], after.HiddenFields.Order());
            Assert.True(after.CanEdit);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(root + "/document-settings", documentRequest, Web)).StatusCode);
        Assert.Contains(await db.CompanyProfileChanges.AsNoTracking().Where(x => x.ActorId == owner.Id).Select(x => x.AfterJson).ToArrayAsync(),
            x => x.Contains("\"DocumentQuantityDecimals\":4", StringComparison.Ordinal));
        // Administrator instalacji z dostępem do firmy zmienia parametry bez osobnego prawa.
        Assert.True((await users.AddToRoleAsync(other, InstallationRoles.Administrator)).Succeeded);
        var asAdmin = (await otherClient.GetFromJsonAsync<CompanyTaxSettingsResponse>(root + "/tax-settings", Web))!;
        Assert.True(asAdmin.CanEdit);
        Assert.Equal(HttpStatusCode.OK, (await otherClient.PutAsJsonAsync(root + "/tax-settings",
            new CompanyTaxSettingsRequest("1210", null, JpkVatForms.NotApplicable, asAdmin.RowVersion), Web)).StatusCode);

        // Słowniki kartoteki: stałe pozycje, nazwy unikalne bez względu na wielkość liter, używanej nie usuwamy.
        var positions = (await otherClient.GetFromJsonAsync<ContractorDictionaryItemResponse[]>(root + "/contractor-dictionaries/contact-positions", Web))!;
        Assert.Contains(positions, x => x.Id == ContactPosition.OwnerId && x.Code == ContactPosition.OwnerCode && x.Name == "Właściciel");
        Assert.Contains(positions, x => x.Id == ContactPosition.JpkContactId && x.Name == "Dla JPK");
        var forms = (await otherClient.GetFromJsonAsync<ContractorDictionaryItemResponse[]>(root + "/contractor-dictionaries/legal-forms", Web))!;
        Assert.Equal("Osoba fizyczna", forms.Single(x => x.Id == LegalForm.NaturalPersonId).Name);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync(root + "/contractor-dictionaries/nieznany")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherClient.PostAsJsonAsync(root + "/contractor-dictionaries/contact-positions",
            new ContractorDictionaryCreateRequest(Guid.NewGuid(), "Prezes"), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(root + "/contractor-dictionaries/contact-positions",
            new ContractorDictionaryCreateRequest(Guid.NewGuid(), " WŁAŚCICIEL "), Web)).StatusCode);
        var operation = Guid.NewGuid();
        using var added = await ownerClient.PostAsJsonAsync(root + "/contractor-dictionaries/contact-positions", new ContractorDictionaryCreateRequest(operation, "Fikcyjna księgowa"), Web);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var accountant = (await added.Content.ReadFromJsonAsync<ContractorDictionaryItemResponse>(Web))!;
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(root + "/contractor-dictionaries/contact-positions",
            new ContractorDictionaryCreateRequest(operation, "Fikcyjna księgowa"), Web)).StatusCode); // ponowienie
        var owners = positions.Single(x => x.Id == ContactPosition.OwnerId);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + $"/contractor-dictionaries/contact-positions/{owners.Id}",
            new ContractorDictionaryUpdateRequest(owners.Name, false, owners.RowVersion), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Delete(ownerClient, root + $"/contractor-dictionaries/contact-positions/{owners.Id}", owners.RowVersion)).StatusCode);

        // Kontakty: stanowisko ze słownika, jeden kontakt „Dla JPK” na kontrahenta.
        var buyer = new Contractor("fixture-tp-" + Guid.NewGuid().ToString("N")[..20], "Fikcyjny podmiot powiązany", "PL");
        buyer.SetTaxProfile(true, forms.Single(x => x.Name == "Sp. z o.o.").Id);
        db.Contractors.Add(buyer); await db.SaveChangesAsync();
        var contacts = root + $"/contractors/{buyer.Id}/contacts";
        DetailWriteRequest Contact(string name, int? position) => new(0, new DetailValues
        {
            Name = name,
            FirstName = "Jan",
            PositionId = position,
            Email = "jpk@example.com",
            BirthDate = new DateOnly(1980, 2, 3)
        }, OperationId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsJsonAsync(contacts, Contact("Fikcyjny", ContactPosition.JpkContactId), Web)).StatusCode);
        using (var duplicate = await ownerClient.PostAsJsonAsync(contacts, Contact("Drugi", ContactPosition.JpkContactId), Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Contains("jpk_contact_exists", await duplicate.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(contacts, Contact("Zły", 999_999), Web)).StatusCode);
        using (var used = await ownerClient.PostAsJsonAsync(contacts, Contact("Księgowa", accountant.Id), Web))
            Assert.Equal(HttpStatusCode.Created, used.StatusCode);
        var accountantNow = (await ownerClient.GetFromJsonAsync<ContractorDictionaryItemResponse[]>(root + "/contractor-dictionaries/contact-positions", Web))!
            .Single(x => x.Id == accountant.Id);
        Assert.True(accountantNow.InUse);
        Assert.Equal(HttpStatusCode.Conflict, (await Delete(ownerClient, root + $"/contractor-dictionaries/contact-positions/{accountant.Id}", accountantNow.RowVersion)).StatusCode);
        var stored = await db.ContractorContacts.AsNoTracking().SingleAsync(x => x.ContractorId == buyer.Id && x.PositionId == ContactPosition.JpkContactId);
        Assert.Equal("Jan", stored.FirstName); Assert.Equal(new DateOnly(1980, 2, 3), stored.BirthDate);

        // ADR-084 §5.1: kontakt „Właściciel” — urząd skarbowy i udziały od miesiąca zapisywane z kontaktem (wersja, audyt).
        var partner = Contact("Wspólnik", ContactPosition.OwnerId);
        partner = partner with { Data = partner.Data with { TaxId = "PL 111-111-11-11", TaxOfficeCode = "1210", OwnerTerms = [new(202701, 1, 2), new(202601, 1, 3, IncomeTaxForms.Linear, AdvancePaymentModes.Quarterly)] } };
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(contacts, partner with { Data = partner.Data with { TaxOfficeCode = "9999" } }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(contacts, partner with { Data = partner.Data with { OwnerTerms = [new(202601, 4, 3)] } }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(contacts, partner with { Data = partner.Data with { OwnerTerms = [new(202601, 1, 3), new(202601, 1, 2)] } }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(contacts, partner with { Data = partner.Data with { TaxId = "1111111112" } }, Web)).StatusCode); // zła cyfra kontrolna
        using var partnerAdded = await ownerClient.PostAsJsonAsync(contacts, partner, Web);
        Assert.Equal(HttpStatusCode.Created, partnerAdded.StatusCode);
        var saved1 = (await partnerAdded.Content.ReadFromJsonAsync<DetailResponse>(Web))!;
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(contacts, partner, Web)).StatusCode); // ponowienie tej samej operacji
        db.ChangeTracker.Clear();
        var read = (await ownerClient.GetFromJsonAsync<DetailResponse>(contacts + $"/{saved1.Id}", Web))!;
        Assert.Equal(("1210", "1111111111"), (read.Data.TaxOfficeCode, read.Data.TaxId));
        Assert.Equal([new(202601, 1, 3, IncomeTaxForms.Linear, AdvancePaymentModes.Quarterly), new(202701, 1, 2)], read.Data.OwnerTerms!);
        // Zmiana samego udziału podnosi wersję kontaktu; zapis na starej wersji to konflikt.
        var changedTerms = read.Data with { OwnerTerms = [new(202601, 1, 4), new(202801, 0, 1)] };
        using (var update = await ownerClient.PutAsJsonAsync(contacts + $"/{read.Id}", new DetailWriteRequest(read.Id, changedTerms, read.RowVersion), Web))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            var after = (await update.Content.ReadFromJsonAsync<DetailResponse>(Web))!;
            Assert.NotEqual(read.RowVersion, after.RowVersion);
            Assert.Equal(changedTerms.OwnerTerms!, after.Data.OwnerTerms!);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(contacts + $"/{read.Id}", new DetailWriteRequest(read.Id, read.Data, read.RowVersion), Web)).StatusCode);
        db.ChangeTracker.Clear();
        var partnerAudit = await db.ContractorChanges.AsNoTracking().Where(x => x.RecordType == "ContractorContact" && x.RecordId == read.Id).ToListAsync();
        Assert.Equal(2, partnerAudit.Count);
        var termsChange = partnerAudit.Single(x => x.BeforeJson is not null);
        Assert.Contains("202701", termsChange.BeforeJson); Assert.Contains("202801", termsChange.AfterJson); Assert.DoesNotContain("202701", termsChange.AfterJson);
        // Wyczyszczenie pól właściciela usuwa wpisy.
        var last = (await ownerClient.GetFromJsonAsync<DetailResponse>(contacts + $"/{read.Id}", Web))!;
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(contacts + $"/{read.Id}", new DetailWriteRequest(read.Id, last.Data with { OwnerTerms = null, TaxOfficeCode = null }, last.RowVersion), Web)).StatusCode);
        Assert.Null((await ownerClient.GetFromJsonAsync<DetailResponse>(contacts + $"/{read.Id}", Web))!.Data.OwnerTerms);

        // TP: sprzedaż do podmiotu powiązanego dostaje opis TP; jawne „0” zostaje; zakup bez zmian.
        var lookups = (await ownerClient.GetFromJsonAsync<DocumentLookups>(root + "/document-lookups", Web))!;
        var roles = lookups.PartyRoles.ToDictionary(x => x.Code, x => x.Id);
        var tp = lookups.DescriptionKinds.Single(x => x.Code == "TP").Id;
        var fs = lookups.Kinds.Single(x => x.Symbol == "FS").Id; var fz = lookups.Kinds.Single(x => x.Symbol == "FZ").Id;
        var sale = new DocumentData(new DocumentHeaderData(fs, Number: "FIX-TP/1", IssueDate: new(2026, 12, 1)),
            Parties: [new(roles["Seller"], Contractor.OwnCompanyId), new(roles["Buyer"], buyer.Id)]);
        using var created = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(sale, OperationId: Guid.NewGuid()), Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        var marker = Assert.Single(document.Data.Descriptions!);
        Assert.Equal(tp, marker.DescriptionKindId); Assert.Equal("1", marker.Value); Assert.Null(marker.LineIndex);
        // Ponowny zapis wczytanego dokumentu nie dopisuje drugiego TP.
        using (var again = await ownerClient.PutAsJsonAsync(root + $"/documents/{document.Id}", new DocumentWriteRequest(document.Data, document.RowVersion), Web))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Single((await again.Content.ReadFromJsonAsync<DocumentResponse>(Web))!.Data.Descriptions!);
        }
        var notRelated = sale with { Header = sale.Header with { Number = "FIX-TP/2" }, Descriptions = [new(tp, Value: "0")] };
        var kept = (await (await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(notRelated, OperationId: Guid.NewGuid()), Web))
            .Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        Assert.Equal("0", Assert.Single(kept.Data.Descriptions!).Value);
        var purchase = new DocumentData(new DocumentHeaderData(fz, Number: "FIX-TP/3", AuthorContractorId: buyer.Id),
            Parties: [new(roles["Seller"], buyer.Id), new(roles["Buyer"], Contractor.OwnCompanyId)]);
        var bought = (await (await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(purchase, OperationId: Guid.NewGuid()), Web))
            .Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        Assert.Empty(bought.Data.Descriptions ?? []);

        // Komórki kartoteki: TP i forma działalności (po nazwie ze słownika).
        var row = (await ownerClient.GetFromJsonAsync<ContractorResponse>(root + $"/contractors/{buyer.Id}", Web))!;
        Assert.True(row.IsRelatedParty); Assert.Equal("Sp. z o.o.", row.LegalFormName);
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, string url, string rowVersion) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, url) { Content = JsonContent.Create(new ContractorDictionaryDeleteRequest(rowVersion)) });

    private sealed class Contexts(PreservedSystemTransaction a, PreservedSystemTransaction b) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>((companyId == A ? a : b).CompanyOptions).Options, new CompanyContext(companyId));
    }
}
