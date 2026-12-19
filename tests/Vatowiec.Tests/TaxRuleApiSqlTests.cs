using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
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

// ADR-086: reguły podatkowe przez API — odmowa bez roli administratora instalacji, kopia na następny rok, szkic z uwagami, konflikt wersji,
// przykład, który nie wychodzi, próbne przeliczenie, zatwierdzenie, zachodzące okresy, rozliczenie firmy według własnych reguł z własną daną,
// zastąpienie bez zmiany zapisanego rozliczenia, usunięcie i niezmienna historia. Rok 2028 (bez reguł programu); wszystko w transakcjach
// wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class TaxRuleApiSqlTests
{
    private const string Route = "/api/v1/installation/tax-rules";
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static async Task Refused(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Contains(code, text);
    }

    private static string V(string? rowVersion) => "?rowVersion=" + Uri.EscapeDataString(rowVersion!);

    [PreservedVatSqlFact]
    public async Task OwnRules_FromDraftToSettlement_AllRolledBack()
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
        // Zestawy dodane lokalnie przez właściciela — usunięte tylko w wycofywanej transakcji.
        await system.TaxRuleSets.ExecuteDeleteAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var administrator = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-rules-admin-" + Guid.NewGuid().ToString("N") };
        var accountant = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-rules-clerk-" + Guid.NewGuid().ToString("N") };
        foreach (var user in new[] { administrator, accountant }) Assert.True((await users.CreateAsync(user, password)).Succeeded);
        if (!await roles.RoleExistsAsync(InstallationRoles.Administrator))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(InstallationRoles.Administrator) { Id = Guid.NewGuid() })).Succeeded);
        Assert.True((await users.AddToRoleAsync(administrator, InstallationRoles.Administrator)).Succeeded);
        const CompanyPermission view = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments;
        system.CompanyAccesses.Add(new(accountant.Id, A, view | CompanyPermission.EditDocuments | CompanyPermission.ManageCompanyTaxSettings));
        await system.SaveChangesAsync();
        using var admin = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var clerk = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(admin, administrator.UserName!, password); await GusConfigurationSqlTests.Login(clerk, accountant.UserName!, password);
        Task<TaxRuleSetDetails> Save(TaxRuleSetDetails x, TaxRuleSet set) => Ok<TaxRuleSetDetails>(admin.PutAsJsonAsync($"{Route}/{x.Summary.Id}", new TaxRuleWriteRequest(set, x.RowVersion), Web));
        Task<HttpResponseMessage> Approve(TaxRuleSetDetails x) => admin.PostAsJsonAsync($"{Route}/{x.Summary.Id}/approve", new TaxRuleVersionRequest(x.RowVersion), Web);

        // Odczyt i zapis tylko dla administratora instalacji; zapis z tokenem CSRF.
        var nextYear = new TaxRuleCopyRequest(null, IncomeTaxForms.LumpSum, "RYC-2027-1", true);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync(Route, nextYear, Web)).StatusCode);
        admin.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        await Refused(admin.PostAsJsonAsync(Route, nextYear, Web), HttpStatusCode.BadRequest, "csrf_invalid");
        await GusConfigurationSqlTests.Csrf(admin);
        Task<TaxRuleSetSummary[]> List() => Ok<TaxRuleSetSummary[]>(admin.GetAsync(Route));
        Assert.Equal(TaxRuleDefaults.All.Length, (await List()).Length);
        Assert.Equal("RYC-2027-1", (await Ok<TaxRuleSetDetails>(admin.GetAsync(Route + $"/built-in?form={IncomeTaxForms.LumpSum}&version=RYC-2027-1"))).Set.Version);
        await Refused(admin.GetAsync(Route + $"/built-in?form={IncomeTaxForms.LumpSum}&version=RYC-1999"), HttpStatusCode.NotFound, "tax_rules_not_found");

        // Szkic na 2028 r.: kopia całego roku, potem zapis niepełnej treści z uwagą i konflikt wersji.
        var draft = await Ok<TaxRuleSetDetails>(admin.PostAsJsonAsync(Route, nextYear, Web));
        Assert.Equal((TaxRuleStatuses.Draft, 202801, 202812, (int?)null), (draft.Summary.Status, draft.Set.FromPeriod, draft.Set.ToPeriod, draft.Summary.ReplacesId));
        Assert.Contains("2028", draft.Set.Name);
        var rules = draft.Set with
        {
            Source = "Fikcyjna ustawa na potrzeby testu",
            OwnData = [new("ulga_rodzinna", "Ulga rodzinna na rok")],
            Steps = [.. draft.Set.Steps, new("Ulga rodzinna", TaxRuleActions.Deduct, "ulga_rodzinna", TaxRulePlaces.Tax, Limit: "podatek /")],
            Examples = [new("Ulga", 12, "przychod_12 = 10 000; ulga_rodzinna = 300", 901)]
        };
        var stale = draft;
        draft = await Save(draft, rules);
        Assert.Equal((TaxRuleSections.Steps, rules.Steps.Length, "Limit"), (Assert.Single(draft.Problems).Section, draft.Problems[0].Row, draft.Problems[0].Field));
        await Refused(admin.PutAsJsonAsync($"{Route}/{draft.Summary.Id}", new TaxRuleWriteRequest(rules, stale.RowVersion), Web), HttpStatusCode.Conflict, "tax_rules_stale");
        await Refused(Approve(draft), HttpStatusCode.Conflict, "tax_rules_invalid");

        // Przykład, który nie wychodzi, wstrzymuje zatwierdzenie; po poprawieniu 10 000 · 12% − 300 = 900.
        rules = rules with { Steps = [.. rules.Steps[..^1], rules.Steps[^1] with { Limit = "podatek / 2" }] };
        draft = await Save(draft, rules);
        Assert.Empty(draft.Problems);
        Assert.Equal(900m, Assert.Single(draft.Examples).Tax);
        await Refused(Approve(draft), HttpStatusCode.Conflict, "tax_rules_example");
        draft = await Save(draft, rules with { Examples = [rules.Examples[0] with { Tax = 900 }] });

        // Dane firmy: ryczałt od 2028 r., właściciel i 10 000 zł przychodu ze stawką 12% w styczniu.
        using var db = factory.Create("", A);
        await db.RevenueEntries.ExecuteDeleteAsync();
        await db.KpirEntries.Where(x => x.Period >= 202801 && x.Period <= 202812).ExecuteDeleteAsync();
        await db.SocialContributions.Where(x => x.PaidOn >= new DateOnly(2028, 1, 1) && x.PaidOn <= new DateOnly(2028, 12, 31)).ExecuteDeleteAsync();
        await db.ClosedPeriods.Where(x => x.Period >= 202801 && x.Period <= 202812).ExecuteDeleteAsync();
        await db.TaxYearSettings.ExecuteDeleteAsync();
        await db.ContractorContacts.Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).ExecuteDeleteAsync();
        var contact = new ContractorContact(0, "Fikcyjny") { FirstName = "Jan", PositionId = ContactPosition.OwnerId, TaxOfficeCode = "1210" };
        db.ContractorContacts.Add(contact);
        await db.SaveChangesAsync();
        var company = $"/api/v1/companies/{A}";
        var ryc = company + "/lump-sum";
        await Ok<CompanyTaxSettingsResponse>(clerk.PutAsJsonAsync(company + "/tax-settings/years/2028/1",
            new TaxYearSettingRequest(IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web));
        Task<LumpSumYearResponse> Year() => Ok<LumpSumYearResponse>(clerk.GetAsync(ryc + "/2028"));
        Assert.NotNull((await Year()).Problem); // szkic nie obowiązuje

        // Próbne przeliczenie wymaga dostępu do firmy i niczego nie zapisuje.
        var trial = new TaxRuleTrialRequest(A, 2028);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"{Route}/{draft.Summary.Id}/trial", trial, Web)).StatusCode);
        system.CompanyAccesses.Add(new(administrator.Id, A, view));
        await system.SaveChangesAsync();

        // Zatwierdzenie: zestaw obowiązuje od razu, nie da się go już zmienić, a drugi na te same okresy jest odrzucony.
        var approved = await Ok<TaxRuleSetDetails>(Approve(draft));
        Assert.Equal(TaxRuleStatuses.Approved, approved.Summary.Status);
        await Refused(admin.PutAsJsonAsync($"{Route}/{approved.Summary.Id}", new TaxRuleWriteRequest(rules, approved.RowVersion), Web), HttpStatusCode.Conflict, "tax_rules_approved");
        var second = await Ok<TaxRuleSetDetails>(admin.PostAsJsonAsync(Route, nextYear, Web));
        await Refused(Approve(second), HttpStatusCode.Conflict, "tax_rules_overlap");
        await Ok<IncomeTaxDeleted>(admin.DeleteAsync($"{Route}/{second.Summary.Id}" + V(second.RowVersion)));

        // Rozliczenie według własnych reguł: brak własnej danej wstrzymuje wynik, wpisana — odejmuje się od podatku.
        await Ok<LumpSumAdjustmentItem>(clerk.PostAsJsonAsync(ryc + "/adjustments", new IncomeTaxWriteRequest<LumpSumAdjustmentDraft>(
            new(contact.Id, 202801, LumpSumAdjustmentKinds.OtherRevenue, 10_000, 12), OperationId: Guid.NewGuid()), Web));
        var year = await Year();
        Assert.Null(year.Problem);
        Assert.Equal("WLASNE-" + approved.Summary.Id, year.RulesVersion);
        Assert.Contains(year.Periods[0].Values.Blocking, x => x.Contains("Ulga rodzinna"));
        var own = new TaxOwnValueDraft(contact.Id, 2028, null, "ulga_rodzinna", 300);
        var value = await Ok<TaxOwnValueItem>(clerk.PostAsJsonAsync($"{ryc}/{TaxOwnValueDraft.Path}", new IncomeTaxWriteRequest<TaxOwnValueDraft>(own, OperationId: Guid.NewGuid()), Web));
        await Refused(clerk.PostAsJsonAsync($"{ryc}/{TaxOwnValueDraft.Path}", new IncomeTaxWriteRequest<TaxOwnValueDraft>(own, OperationId: Guid.NewGuid()), Web), HttpStatusCode.Conflict, "income_tax_duplicate");
        year = await Year();
        Assert.Equal((900m, 300m), (year.Periods[0].Values.Due!.Value, TaxStepResult.TaxDeduction(year.Periods[0].Values.Steps)));
        Assert.Equal(value.Id, Assert.Single(year.Own).Id);
        var saved = await Ok<LumpSumSaved>(clerk.PostAsJsonAsync(ryc + "/calculations", new LumpSumSaveRequest(Guid.NewGuid(), contact.Id, 202801, year.Periods[0].Token), Web));

        // „Popraw”: szkic zastępuje zestaw dopiero po zatwierdzeniu; próba pokazuje wynik przed i po.
        var copy = await Ok<TaxRuleSetDetails>(admin.PostAsJsonAsync(Route, new TaxRuleCopyRequest(approved.Summary.Id), Web));
        Assert.Equal(approved.Summary.Id, copy.Summary.ReplacesId);
        copy = await Save(copy, copy.Set with
        {
            Steps = [.. copy.Set.Steps[..^1], copy.Set.Steps[^1] with { Limit = "100" }],
            Examples = [copy.Set.Examples[0] with { Tax = 1_100 }]
        });
        var compared = await Ok<TaxRuleTrialResponse>(admin.PostAsJsonAsync($"{Route}/{copy.Summary.Id}/trial", trial, Web));
        Assert.Null(compared.Problem);
        Assert.Equal((202801, 900m, 1_100m, 200m), (compared.Rows[0].Period, compared.Rows[0].TaxNow!.Value, compared.Rows[0].TaxNew!.Value, compared.Rows[0].Difference!.Value));
        Assert.Equal(900m, (await Year()).Periods[0].Values.Due);
        var replaced = await Ok<TaxRuleSetDetails>(Approve(copy));
        Assert.Equal(replaced.Summary.Id, Assert.Single(await List(), x => x.Id is not null).Id);
        year = await Year();
        Assert.Equal((1_100m, true), (year.Periods[0].Values.Due!.Value, year.Periods[0].ChangedAfterSave));

        // Zapisane rozliczenie ma kopię reguł, według których je policzono.
        var kept = await db.LumpSumCalculations.AsNoTracking().SingleAsync(x => x.Id == saved.Id);
        Assert.Equal((900m, "WLASNE-" + approved.Summary.Id), (kept.Due, kept.RulesVersion));
        Assert.Equal("podatek / 2", TaxRuleStore.Read(kept.RulesJson)!.Steps[^1].Limit);

        // Usunięcie: rok znów bez reguł.
        await Refused(admin.DeleteAsync($"{Route}/{replaced.Summary.Id}" + V(approved.RowVersion)), HttpStatusCode.Conflict, "tax_rules_stale");
        await Ok<IncomeTaxDeleted>(admin.DeleteAsync($"{Route}/{replaced.Summary.Id}" + V(replaced.RowVersion)));
        Assert.NotNull((await Year()).Problem);

        // Historia obowiązujących reguł; jej niezmienności pilnuje wyzwalacz (błąd unieważnia transakcję — na końcu).
        Assert.Equal(["Create", "Approve", "Create", "DeleteDraft", "Create", "Replace", "Approve", "Withdraw"],
            await system.TaxRuleSetChanges.AsNoTracking().Where(x => x.ActorId == administrator.Id).OrderBy(x => x.Id).Select(x => x.Operation).ToArrayAsync());
        var error = await Assert.ThrowsAsync<SqlException>(() => system.TaxRuleSetChanges.Where(x => x.ActorId == administrator.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Operation, "Inna")));
        Assert.True(SqlErrors.IsImmutableHistory(error), error.Message);
    }
}
