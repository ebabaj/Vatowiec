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

// ADR-082 §8: spis z natury przez API — założenie z idempotencją, lista z wartościami, zmiana pozycji z wersją, zamknięty
// okres PIT, walidacja (data spisu na koniec roku, towar obcy bez wyceny), wskaźnik kosztów ubocznych z księgi, usunięcie
// i audyt. Rok 2099 — poza danymi developerskimi; wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class KpirInventoryApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task InventoryCreateListUpdateDeleteAndIndex_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-inventory-owner-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-inventory-clerk-" + Guid.NewGuid().ToString("N") };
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

        var draft = new KpirInventoryDraft(new DateOnly(2099, 12, 31), KpirInventoryReasons.YearEnd, "  Firma Fikcyjna  ", "Jan Fikcyjny", Items:
        [
            new(KpirInventoryKinds.TradeGoods, "Śruba M6 ", "szt.", 1500m, 0.35m),
            new(KpirInventoryKinds.Materials, "Blacha stalowa", "kg", 12.5m, 7.99m, 9.10m, Notes: "zardzewiała"),
            new(KpirInventoryKinds.TradeGoods, "Maszyna klienta (towar obcy)", "szt.", 1m, IsForeign: true, ForeignOwner: "Klient Fikcyjny")
        ]);
        var create = new KpirInventoryWriteRequest(Guid.NewGuid(), null, draft);

        // Walidacja: spis na koniec roku tylko na 31 grudnia; towar obcy bez wyceny; bez prawa zapisu — 403.
        using (var wrongDate = await ownerClient.PostAsJsonAsync(root + "/kpir/inventories", create with { OperationId = Guid.NewGuid(), Inventory = draft with { Date = new(2099, 12, 30) } }, Web))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongDate.StatusCode);
            Assert.Contains("31 grudnia", await wrongDate.Content.ReadAsStringAsync());
        }
        var foreignPriced = draft with { Items = [draft.Items![2] with { UnitPrice = 10m }] };
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(root + "/kpir/inventories", create with { OperationId = Guid.NewGuid(), Inventory = foreignPriced }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PostAsJsonAsync(root + "/kpir/inventories", create, Web)).StatusCode);

        // Założenie, ponowienie tej samej operacji (ten sam spis), inna treść tej operacji — konflikt.
        KpirInventoryResponse saved;
        using (var created = await ownerClient.PostAsJsonAsync(root + "/kpir/inventories", create, Web))
        {
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
            saved = (await created.Content.ReadFromJsonAsync<KpirInventoryResponse>(Web))!;
        }
        Assert.Equal(("Firma Fikcyjna", "Śruba M6", 3), (saved.Inventory.OwnerName, saved.Inventory.Items![0].Name, saved.Inventory.Items.Length));
        Assert.Equal(525m + 99.88m, saved.Inventory.ItemsValue);
        using (var replay = await ownerClient.PostAsJsonAsync(root + "/kpir/inventories", create, Web))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(saved.Id, (await replay.Content.ReadFromJsonAsync<KpirInventoryResponse>(Web))!.Id);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(root + "/kpir/inventories", create with { Inventory = draft with { Notes = "inna" } }, Web)).StatusCode);
        Assert.Equal(1, await db.KpirInventories.CountAsync(x => x.Date == new DateOnly(2099, 12, 31)));
        Assert.Equal(new[] { 1, 2, 3 }, await db.KpirInventoryItems.Where(x => x.InventoryId == saved.Id).OrderBy(x => x.Ordinal).Select(x => x.Ordinal).ToArrayAsync());

        // Lista lat 2100: spis z 31.12.2099 jest spisem na początek roku 2100 (§20 ust. 2).
        var list = (await clerkClient.GetFromJsonAsync<KpirInventorySummary[]>(root + "/kpir/inventories?from=2100&to=2100", Web))!;
        var summary = Assert.Single(list, x => x.Id == saved.Id);
        Assert.Equal((3, 624.88m, 0m, 624.88m), (summary.ItemCount, summary.ItemsValue, summary.Reductions, summary.Total));
        Assert.Equal(saved.Id, KpirInventoryRules.Opening(2100, list)!.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await clerkClient.GetAsync(root + "/kpir/inventories?from=2100&to=2099")).StatusCode);
        Assert.Equal(saved.Id, (await clerkClient.GetFromJsonAsync<KpirInventoryResponse>(root + $"/kpir/inventories/{saved.Id}", Web))!.Id);

        // Zmiana: pozycje w całości (usunięta jedna, dodana nowa), pomniejszenie art. 22p; zamknięty okres PIT wstrzymuje zmianę.
        var changedDraft = saved.Inventory with
        {
            Reduction22p = 24.88m,
            Items = [saved.Inventory.Items[0] with { Quantity = 1400m }, new(KpirInventoryKinds.FinishedGoods, "Wyrób fikcyjny", "szt.", 2m, 50m)]
        };
        var update = new KpirInventoryWriteRequest(null, saved.RowVersion, changedDraft);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkClient.PutAsJsonAsync(root + $"/kpir/inventories/{saved.Id}", update, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync(root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [209912]), Web)).StatusCode);
        using (var locked = await ownerClient.PutAsJsonAsync(root + $"/kpir/inventories/{saved.Id}", update, Web))
            Assert.Contains(ClosedPeriodGuard.Code, await locked.Content.ReadAsStringAsync());
        using (var locked = await ownerClient.DeleteAsync(root + $"/kpir/inventories/{saved.Id}?rowVersion={Uri.EscapeDataString(saved.RowVersion)}"))
            Assert.Contains(ClosedPeriodGuard.Code, await locked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + "/tax-settings/closed-periods/PIT/209912")).StatusCode);
        KpirInventoryResponse updated;
        using (var changed = await ownerClient.PutAsJsonAsync(root + $"/kpir/inventories/{saved.Id}", update, Web))
        {
            Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync());
            updated = (await changed.Content.ReadFromJsonAsync<KpirInventoryResponse>(Web))!;
        }
        Assert.Equal((2, 490m + 100m, 24.88m, 565.12m), (updated.Inventory.Items!.Length, updated.Inventory.ItemsValue, updated.Inventory.Reductions, updated.Inventory.Total));
        Assert.NotEqual(saved.RowVersion, updated.RowVersion);
        Assert.Equal(new[] { 1, 2 }, await db.KpirInventoryItems.Where(x => x.InventoryId == saved.Id).OrderBy(x => x.Ordinal).Select(x => x.Ordinal).ToArrayAsync());
        using (var stale = await ownerClient.PutAsJsonAsync(root + $"/kpir/inventories/{saved.Id}", update, Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Contains("kpir_inventory_conflict", await stale.Content.ReadAsStringAsync());
        }

        // Pomniejszenie o koszty nieuregulowane — dopiero w spisach od 2026 r. (spis z 31.12.2025 odrzucony).
        var old = new KpirInventoryDraft(new DateOnly(2025, 12, 31), KpirInventoryReasons.YearEnd, ReductionUnpaid: 1m, Items: []);
        using (var tooEarly = await ownerClient.PostAsJsonAsync(root + "/kpir/inventories", new KpirInventoryWriteRequest(Guid.NewGuid(), null, old), Web))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooEarly.StatusCode);
            Assert.Contains("od 1 stycznia 2026", await tooEarly.Content.ReadAsStringAsync());
        }

        // Wskaźnik kosztów ubocznych: z księgi od stycznia do miesiąca spisu (rok 2099 bez wpisów — brak wskaźnika).
        var index = (await clerkClient.GetFromJsonAsync<KpirIncidentalIndex>(root + "/kpir/incidental-index?date=2099-12-31", Web))!;
        Assert.Equal((2099, 209912), (index.Year, index.ToPeriod));
        Assert.Equal(index.PurchaseGoods == 0 ? null : KpirInventoryRules.Rate(index.PurchaseGoods, index.IncidentalCosts), index.Rate);

        // Usunięcie z wersją (pozycje znikają razem ze spisem), audyt: założenie, zmiana, usunięcie.
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.DeleteAsync(root + $"/kpir/inventories/{saved.Id}?rowVersion=AAAAAAAAAAA=")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + $"/kpir/inventories/{saved.Id}?rowVersion={Uri.EscapeDataString(updated.RowVersion)}")).StatusCode);
        Assert.False(await db.KpirInventories.AnyAsync(x => x.Id == saved.Id));
        Assert.False(await db.KpirInventoryItems.AnyAsync(x => x.InventoryId == saved.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await clerkClient.GetAsync(root + $"/kpir/inventories/{saved.Id}")).StatusCode);
        Assert.Equal(3, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "KpirInventory"));
    }
}
