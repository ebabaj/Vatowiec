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
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-083: szablony wydruków przez API — lista, odczyt, podgląd, zapis z wersją (błąd składni i próbnego wypełnienia
// odrzucony, konflikt wersji), przywrócenie domyślnego, niezmienna historia, odmowa bez roli administratora instalacji;
// wydruk księgi i ewidencji VAT (rok 2099) i arkusza spisu według szablonu instalacji. Wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class PrintTemplateApiSqlTests
{
    private const string Route = "/api/v1/installation/print-templates";
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task TemplatesEditPreviewResetAuditAndPrints_AllRolledBack()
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
        // Szablony zmienione lokalnie przez właściciela — usunięte tylko w wycofywanej transakcji.
        system.PrintTemplates.RemoveRange(await system.PrintTemplates.ToArrayAsync());
        await system.SaveChangesAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var admin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-print-admin-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-print-clerk-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(admin, password)).Succeeded); Assert.True((await users.CreateAsync(clerk, password)).Succeeded);
        if (!await roles.RoleExistsAsync(InstallationRoles.Administrator))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(InstallationRoles.Administrator) { Id = Guid.NewGuid() })).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, InstallationRoles.Administrator)).Succeeded);
        system.CompanyAccesses.Add(new(clerk.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
        await system.SaveChangesAsync();
        using var adminClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var clerkClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(adminClient, admin.UserName!, password); await GusConfigurationSqlTests.Login(clerkClient, clerk.UserName!, password);

        // Bez roli administratora instalacji — odmowa (także odczytu).
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PutAsJsonAsync(Route + "/kpir", new PrintTemplateWriteRequest("<p>x</p>", null), Web)).StatusCode);

        var list = (await adminClient.GetFromJsonAsync<PrintTemplateSummary[]>(Route, Web))!;
        Assert.Equal([PrintKindCodes.AssetAcceptance, PrintKindCodes.AssetDisposal, PrintKindCodes.AssetEquipment, PrintKindCodes.AssetPlan, PrintKindCodes.AssetRegister, PrintKindCodes.AssetStatement,
            PrintKindCodes.AssetYear, PrintKindCodes.IncomeTax, PrintKindCodes.JpkLedger, PrintKindCodes.Kpir, PrintKindCodes.KpirInventory, PrintKindCodes.LumpSum, PrintKindCodes.RevenueRecords, PrintKindCodes.VatRecords, PrintKindCodes.VatRegister], list.Select(x => x.Code).Order().ToArray());
        Assert.All(list, x => Assert.False(x.IsCustomized));
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync(Route + "/nie-ma")).StatusCode);
        var kpir = (await adminClient.GetFromJsonAsync<PrintTemplateResponse>(Route + "/kpir", Web))!;
        Assert.Equal(kpir.DefaultContent, kpir.Content);
        Assert.Contains("ksiega.wpisy", kpir.Variables);

        // Podgląd treści niezapisanej na danych przykładowych; błąd składni — opis po polsku.
        using (var preview = await adminClient.PostAsJsonAsync(Route + "/kpir/preview", new PrintTemplatePreviewRequest("<p>{{ firma.nazwa | upcase }}</p>"), Web))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            Assert.Contains("JAN PRZYKŁADOWY", await preview.Content.ReadAsStringAsync());
        }
        using (var broken = await adminClient.PostAsJsonAsync(Route + "/kpir/preview", new PrintTemplatePreviewRequest("{% for w in ksiega.wpisy %}"), Web))
        {
            Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
            Assert.Contains("print_template_invalid", await broken.Content.ReadAsStringAsync());
        }

        // Zapis: bez CSRF odrzucony, błąd składni odrzucony, potem zapis z historią.
        const string custom = "<p>KSIĘGA {{ firma.nazwa }} | {{ ksiega.okres }} | wpisów: {{ ksiega.liczba_wpisow }}</p>";
        adminClient.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PutAsJsonAsync(Route + "/kpir", new PrintTemplateWriteRequest(custom, null), Web)).StatusCode);
        await GusConfigurationSqlTests.Csrf(adminClient);
        using (var invalid = await adminClient.PutAsJsonAsync(Route + "/kpir", new PrintTemplateWriteRequest("{% if %}", null), Web))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Contains("Szablonu nie zapisano", await invalid.Content.ReadAsStringAsync());
        }
        PrintTemplateResponse saved;
        using (var put = await adminClient.PutAsJsonAsync(Route + "/kpir", new PrintTemplateWriteRequest(custom.Replace("\n", "\r\n"), null), Web))
        {
            Assert.True(put.StatusCode == HttpStatusCode.OK, await put.Content.ReadAsStringAsync());
            saved = (await put.Content.ReadFromJsonAsync<PrintTemplateResponse>(Web))!;
        }
        Assert.True(saved.IsCustomized);
        Assert.Equal(custom, saved.Content);
        Assert.NotNull(saved.RowVersion);
        // Drugi administrator z nieaktualną wersją (albo bez wersji) — konflikt, bez nadpisania.
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PutAsJsonAsync(Route + "/kpir", new PrintTemplateWriteRequest("<p>inny</p>", null), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PutAsJsonAsync(Route + "/kpir", new PrintTemplateWriteRequest("<p>inny</p>", Convert.ToBase64String(new byte[8])), Web)).StatusCode);
        Assert.True((await adminClient.GetFromJsonAsync<PrintTemplateSummary[]>(Route, Web))!.Single(x => x.Code == PrintKindCodes.Kpir).IsCustomized);

        // Wydruk księgi firmy według szablonu instalacji (rok 2099 — pusta księga), tylko miesiące jednego roku.
        var root = $"/api/v1/companies/{A}";
        using (var book = await clerkClient.GetAsync(root + "/kpir/print?from=209901&to=209912"))
        {
            Assert.True(book.StatusCode == HttpStatusCode.OK, await book.Content.ReadAsStringAsync());
            Assert.Equal("text/html", book.Content.Headers.ContentType?.MediaType);
            var html = await book.Content.ReadAsStringAsync();
            Assert.StartsWith("<p>KSIĘGA ", html);
            Assert.Contains("| wpisów: 0", html);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await clerkClient.GetAsync(root + "/kpir/print?from=209812&to=209901")).StatusCode);

        // Przywrócenie domyślnego: nieaktualna wersja — konflikt; potem wydruk znów ze wzoru programu.
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.DeleteAsync(Route + "/kpir?rowVersion=" + Uri.EscapeDataString(Convert.ToBase64String(new byte[8])))).StatusCode);
        using (var reset = await adminClient.DeleteAsync(Route + "/kpir?rowVersion=" + Uri.EscapeDataString(saved.RowVersion!)))
        {
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            var restored = (await reset.Content.ReadFromJsonAsync<PrintTemplateResponse>(Web))!;
            Assert.False(restored.IsCustomized);
            Assert.Equal(restored.DefaultContent, restored.Content);
        }
        Assert.Contains("PODATKOWA KSIĘGA PRZYCHODÓW I ROZCHODÓW", await clerkClient.GetStringAsync(root + "/kpir/print?from=209901&to=209901"));

        // ADR-111 §8: stopka — tylko administrator, z CSRF; działa w wydruku firmy i w podglądzie, powtórzony zapis nie dodaje historii.
        var print = root + "/kpir/print?from=209901&to=209901";
        Assert.True((await adminClient.GetFromJsonAsync<PrintFooterSetting>(Route + "/footer", Web))!.Show);
        Assert.Contains("Wydruk z programu", await clerkClient.GetStringAsync(print));
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PutAsJsonAsync(Route + "/footer", new PrintFooterSetting(false), Web)).StatusCode);
        adminClient.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PutAsJsonAsync(Route + "/footer", new PrintFooterSetting(false), Web)).StatusCode);
        await GusConfigurationSqlTests.Csrf(adminClient);
        foreach (var _ in new[] { 1, 2 })
            using (var off = await adminClient.PutAsJsonAsync(Route + "/footer", new PrintFooterSetting(false), Web))
                Assert.True(off.StatusCode == HttpStatusCode.OK, await off.Content.ReadAsStringAsync());
        Assert.False((await adminClient.GetFromJsonAsync<PrintFooterSetting>(Route + "/footer", Web))!.Show);
        var plain = await clerkClient.GetStringAsync(print);
        Assert.DoesNotContain("Wydruk z programu", plain);
        Assert.Contains("Strona 1 z", plain);
        using (var preview = await adminClient.PostAsJsonAsync(Route + "/kpir/preview", new PrintTemplatePreviewRequest(kpir.DefaultContent), Web))
            Assert.DoesNotContain("Wydruk z programu", await preview.Content.ReadAsStringAsync());
        Assert.DoesNotContain((await adminClient.GetFromJsonAsync<PrintTemplateSummary[]>(Route, Web))!, x => x.IsCustomized);
        // ADR-111 §9: osobno nazwa programu oraz data i godzina; zapis jednego pola nie rusza drugiego.
        async Task<PrintFooterSetting> Footer(PrintFooterSetting value)
        {
            using var saved = await adminClient.PutAsJsonAsync(Route + "/footer", value, Web);
            Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            return (await saved.Content.ReadFromJsonAsync<PrintFooterSetting>(Web))!;
        }
        Assert.Equal(new(true, true, false), await Footer(new(true, Program: true)));
        var named = await clerkClient.GetStringAsync(print);
        Assert.Contains("Wydruk z programu VATowiec<", named); Assert.DoesNotContain("Data wydruku", named);
        Assert.Equal(new(true, true, true), await Footer(new(true, Date: true)));
        Assert.Equal(new(true, false, true), await Footer(new(false, Program: false)));
        var dated = await clerkClient.GetStringAsync(print);
        Assert.Contains("Data wydruku: ", dated); Assert.DoesNotContain("Wydruk z programu", dated);
        // Zapis klienta 0.2.7 (samo Show) dotyczy obu pól.
        Assert.Equal(new(true, true, true), await Footer(new(true)));
        Assert.Contains("Wydruk z programu", await clerkClient.GetStringAsync(print));
        var footer = await system.PrintTemplateChanges.AsNoTracking().Where(x => x.ActorId == admin.Id && x.Code == PrintFooter.Code).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal([(null, "nie"), ("nie", "bez-daty"), ("bez-daty", null), (null, "bez-programu"), ("bez-programu", null)], footer.Select(x => (x.BeforeContent, x.AfterContent)));

        // Historia: zapis i przywrócenie z treścią przed i po oraz trwałym wykonawcą; wyzwalacz chroni ją przed zmianą.
        var history = await system.PrintTemplateChanges.AsNoTracking().Where(x => x.ActorId == admin.Id && x.Code != PrintFooter.Code).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, history.Length);
        Assert.Equal((null, custom), (history[0].BeforeContent, history[0].AfterContent));
        Assert.Equal((custom, null), (history[1].BeforeContent, history[1].AfterContent));
        Assert.All(history, x => Assert.Equal(PrintKindCodes.Kpir, x.Code));
        Assert.Equal(1, await system.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE name = N'TR_PrintTemplateChanges_Immutable'").SingleAsync());

        // Wydruk ewidencji VAT z kryteriami ekranu (rok 2099 — pusta ewidencja); nieprawidłowe kryteria — 400.
        var vat = new VatEntrySearchRequest(VatRegisterSides.Purchase, null, new TablePeriod(TablePeriods.VatPeriod, 209901, 209902));
        using (var register = await clerkClient.PostAsJsonAsync(root + "/vat-register/entries/print", vat, Web))
        {
            Assert.True(register.StatusCode == HttpStatusCode.OK, await register.Content.ReadAsStringAsync());
            var html = await register.Content.ReadAsStringAsync();
            Assert.Contains("Ewidencja zakupu VAT — styczeń 2099 – luty 2099", html);
            Assert.Contains("Brak wierszy ewidencji", html);
        }
        Assert.Equal(HttpStatusCode.BadRequest,
            (await clerkClient.PostAsJsonAsync(root + "/vat-register/entries/print", vat with { Register = "Inna" }, Web)).StatusCode);

        // Cała ewidencja VAT (sprzedaż, zakup, podsumowanie pól deklaracji); nieprawidłowy okres — 400.
        using (var records = await clerkClient.GetAsync(root + "/vat-register/print?from=209901&to=209902"))
        {
            Assert.True(records.StatusCode == HttpStatusCode.OK, await records.Content.ReadAsStringAsync());
            var html = await records.Content.ReadAsStringAsync();
            Assert.Contains("Ewidencja sprzedaży VAT — styczeń 2099 – luty 2099", html);
            Assert.Contains("Ewidencja zakupu VAT — styczeń 2099 – luty 2099", html);
            Assert.Contains("Podsumowanie ewidencji VAT", html);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await clerkClient.GetAsync(root + "/vat-register/print?from=209913")).StatusCode);

        // Arkusz spisu z formularza (bez zapisu) — szablon domyślny, kodowanie tekstu użytkownika.
        var draft = new KpirInventoryDraft(new DateOnly(2099, 12, 31), KpirInventoryReasons.YearEnd, "Firma <Fikcyjna>", "Jan Fikcyjny",
            Items: [new(KpirInventoryKinds.TradeGoods, "Towar fikcyjny", "szt.", 2m, 10m)]);
        using (var sheet = await clerkClient.PostAsJsonAsync(root + "/kpir/inventories/print", draft, Web))
        {
            Assert.True(sheet.StatusCode == HttpStatusCode.OK, await sheet.Content.ReadAsStringAsync());
            var html = await sheet.Content.ReadAsStringAsync();
            Assert.Contains("Firma &lt;Fikcyjna&gt;", html);
            Assert.Contains("Spis zakończono na pozycji 1.", html);
            Assert.Contains("20,00", html);
        }
    }
}
