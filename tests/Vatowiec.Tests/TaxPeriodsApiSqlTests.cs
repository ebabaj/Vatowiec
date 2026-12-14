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

// ADR-081: forma opodatkowania w czasie, zamknięte okresy (blokada ewidencji VAT) i składki ZUS przez API — prawa, wersje,
// idempotencja, audyt. Miesiące 2099 — poza danymi developerskimi; wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class TaxPeriodsApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task TaxYearsClosedPeriodsAndContributions_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-taxperiods-owner-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-taxperiods-clerk-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(clerk, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments
            | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(clerk.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
        await system.SaveChangesAsync();
        using var ownerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var clerkClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password); await GusConfigurationSqlTests.Login(clerkClient, clerk.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);

        // Forma opodatkowania: zapis tylko z prawem parametrów podatkowych, wersja wiersza, usunięcie z wersją.
        var form = new TaxYearSettingRequest(IncomeTaxForms.Linear, AdvancePaymentModes.Monthly, VatStatuses.Active, "Fikcyjna uwaga");
        using (var denied = await clerkClient.PutAsJsonAsync(root + "/tax-settings/years/2099/3", form, Web))
            Assert.True(denied.StatusCode == HttpStatusCode.Forbidden, await denied.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + "/tax-settings/years/2099/13", form, Web)).StatusCode);
        CompanyTaxSettingsResponse settings;
        using (var saved = await ownerClient.PutAsJsonAsync(root + "/tax-settings/years/2099/3", form, Web))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            settings = (await saved.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!;
        }
        var year = Assert.Single(settings.TaxYears, x => x.Year == 2099);
        Assert.Equal((3, IncomeTaxForms.Linear, "Fikcyjna uwaga"), (year.FromMonth, year.IncomeTaxForm, year.Notes));
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(root + "/tax-settings/years/2099/3", form, Web)).StatusCode);
        using (var changed = await ownerClient.PutAsJsonAsync(root + "/tax-settings/years/2099/3", form with { IncomeTaxForm = IncomeTaxForms.Scale, RowVersion = year.RowVersion }, Web))
            year = Assert.Single((await changed.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!.TaxYears, x => x.Year == 2099);
        Assert.Equal(IncomeTaxForms.Scale, year.IncomeTaxForm);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.DeleteAsync(root + "/tax-settings/years/2099/3?rowVersion=AAAAAAAAAAA=")).StatusCode);
        using (var removed = await ownerClient.DeleteAsync(root + $"/tax-settings/years/2099/3?rowVersion={Uri.EscapeDataString(year.RowVersion)}"))
            Assert.DoesNotContain((await removed.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!.TaxYears, x => x.Year == 2099);

        // Ewidencja VAT: zamknięty grudzień 2099 wstrzymuje wpis, zmianę i wycofanie; zamknięcie i otwarcie tylko z prawem.
        var kr = (await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "KR")).Id;
        var rate = (await db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
        var fs = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS");
        var data = new DocumentData(new DocumentHeaderData(fs.Id, Number: "FIX-ADR081/" + Guid.NewGuid().ToString("N")[..8], IssueDate: new(2099, 12, 7),
                SaleDate: new(2099, 12, 7), AuthorContractorId: Contractor.OwnCompanyId),
            Lines: [new(LineNumber: 1, Name: "Usługa", VatCategoryId: kr, VatRateId: rate, NetAmount: 100, VatAmount: 23)],
            VatSummaries: [new(kr, rate, 100, 23)]);
        using var created = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        var register = root + $"/documents/{document.Id}/vat-register";
        var close = new ClosedPeriodsRequest(ClosedPeriodAreas.Vat, [209912], "Rozliczony");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", close, Web)).StatusCode);
        using (var closed = await ownerClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", close, Web))
            Assert.Contains((await closed.Content.ReadFromJsonAsync<CompanyTaxSettingsResponse>(Web))!.ClosedPeriods, x => x is { Area: "VAT", Period: 209912 });
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", close, Web)).StatusCode);
        Assert.Equal(1, await db.ClosedPeriods.CountAsync(x => x.Area == "VAT" && x.Period == 209912));

        var proposal = (await (await ownerClient.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web)).Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
        var save = new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries);
        using (var refused = await ownerClient.PostAsJsonAsync(register, save, Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(ClosedPeriodGuard.Code, await refused.Content.ReadAsStringAsync());
        }
        Assert.False(await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == document.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.DeleteAsync(root + "/tax-settings/closed-periods/VAT/209912")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + "/tax-settings/closed-periods/VAT/209912")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.DeleteAsync(root + "/tax-settings/closed-periods/VAT/209912")).StatusCode);
        VatDocumentRegister entered;
        using (var accepted = await ownerClient.PostAsJsonAsync(register, save, Web))
        {
            Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
            entered = (await accepted.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!;
        }
        var entry = Assert.Single(entered.Entries);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", close, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.DeleteAsync(root + $"/vat-register/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(entry.RowVersion)}")).StatusCode);
        var move = new VatEntryUpdateRequest(entry.RowVersion, 209911, entry.VatRegisterId, entry.SaleDate, entry.Amounts, entry.Markers);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(root + $"/vat-register/entries/{entry.Id}", move, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + "/tax-settings/closed-periods/VAT/209912")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + $"/vat-register/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(entry.RowVersion)}")).StatusCode);

        // Składki ZUS: odczyt z prawem do dokumentów, zapis z EditDocuments, idempotencja, wersja, zamknięty okres PIT wg daty zapłaty.
        var contribution = new SocialContributionRequest(209911, new DateOnly(2099, 12, 10), SocialContributionKinds.Health, 432.10m, "Fikcyjny Właściciel", null,
            OperationId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(root + "/social-contributions", contribution, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(root + "/social-contributions", contribution with { Amount = 1.234m }, Web)).StatusCode);
        SocialContributionResponse paid;
        using (var added = await ownerClient.PostAsJsonAsync(root + "/social-contributions", contribution, Web))
        {
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
            paid = (await added.Content.ReadFromJsonAsync<SocialContributionResponse>(Web))!;
        }
        using (var replay = await ownerClient.PostAsJsonAsync(root + "/social-contributions", contribution, Web))
            Assert.Equal(paid.Id, (await replay.Content.ReadFromJsonAsync<SocialContributionResponse>(Web))!.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(root + "/social-contributions", contribution with { Amount = 1m }, Web)).StatusCode);
        Assert.Contains((await clerkClient.GetFromJsonAsync<SocialContributionResponse[]>(root + "/social-contributions?year=2099", Web))!, x => x.Id == paid.Id);
        var update = contribution with { Amount = 500m, OperationId = null, RowVersion = paid.RowVersion };
        using (var changed = await ownerClient.PutAsJsonAsync(root + $"/social-contributions/{paid.Id}", update, Web))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            paid = (await changed.Content.ReadFromJsonAsync<SocialContributionResponse>(Web))!;
        }
        Assert.Equal(500m, paid.Amount);
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(root + $"/social-contributions/{paid.Id}", update, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [209912]), Web)).StatusCode);
        using (var locked = await ownerClient.DeleteAsync(root + $"/social-contributions/{paid.Id}?rowVersion={Uri.EscapeDataString(paid.RowVersion)}"))
            Assert.Contains(ClosedPeriodGuard.Code, await locked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + "/tax-settings/closed-periods/PIT/209912")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteAsync(root + $"/social-contributions/{paid.Id}?rowVersion={Uri.EscapeDataString(paid.RowVersion)}")).StatusCode);

        // Audyt: forma opodatkowania w historii parametrów, okresy i składki w historii dokumentów.
        Assert.Equal(3, await db.CompanyProfileChanges.CountAsync(x => x.ActorId == owner.Id && (x.BeforeJson.Contains("TaxYearSetting") || x.AfterJson.Contains("TaxYearSetting"))));
        var audit = await db.DocumentChanges.AsNoTracking().Where(x => x.ActorId == owner.Id).ToListAsync();
        Assert.Equal(6, audit.Count(x => x.RecordType == "ClosedPeriod"));
        Assert.Equal(3, audit.Count(x => x.RecordType == "SocialContribution"));
    }
}
