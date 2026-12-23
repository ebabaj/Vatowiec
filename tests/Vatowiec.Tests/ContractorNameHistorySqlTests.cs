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

// ADR-050: historia nazwy kontrahenta na zmigrowanej bazie developerskiej, w transakcji
// wycofywanej na końcu: kolumna wyliczana, nowy wpis z datą, podgląd i potwierdzenie dokumentów,
// poprawka wpisu, zmiana nazwy z formularza, idempotencja i konflikt daty.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class ContractorNameHistorySqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task NameHistory_ComputedName_ImpactConfirmation_Correction_Idempotence_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-names-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-names-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded);
        Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments |
            CompanyPermission.ViewContractors | CompanyPermission.EditContractors));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewContractors));
        await system.SaveChangesAsync();

        // Nowy kontrahent: pierwszy wpis „od zawsze”, nazwa w core.Contractors wyliczana z historii.
        using var db = factory.Create("", A);
        var contractor = new Contractor("FIXTURE-NAME-" + Guid.NewGuid().ToString("N")[..12], "Stara Nazwa Sp. z o.o.", "PL");
        db.Contractors.Add(contractor); await db.SaveChangesAsync();
        var entry = Assert.Single(await db.ContractorNames.Where(x => x.ContractorId == contractor.Id).ToListAsync());
        Assert.Equal((ContractorName.Always, "Stara Nazwa Sp. z o.o."), (entry.ValidFrom, entry.Name));
        Assert.Equal("Stara Nazwa Sp. z o.o.", await db.Contractors.Where(x => x.Id == contractor.Id).Select(x => x.Name).SingleAsync());
        var longName = new string('N', 500);
        contractor.Rename(longName); await db.SaveChangesAsync(); // 512 znaków mieści się po zmianie z 256
        Assert.Equal(longName, (await db.ContractorNames.AsNoTracking().SingleAsync(x => x.ContractorId == contractor.Id)).Name);
        contractor.Rename("Stara Nazwa Sp. z o.o."); await db.SaveChangesAsync();

        // Dwa dokumenty z kontrahentem jako nabywcą: przed i po dacie nowej nazwy (daty w przyszłości,
        // żeby nazwa „na dziś” się nie zmieniła).
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var march = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FX/NAME/1", IssueDate = new(2099, 3, 10) };
        var july = new Document { DocumentKindId = kinds["FS"], AuthorContractorId = Contractor.OwnCompanyId, Number = "FX/NAME/2", IssueDate = new(2099, 7, 1) };
        db.Documents.AddRange(march, july); await db.SaveChangesAsync();
        db.DocumentParties.AddRange(new DocumentParty { DocumentId = march.Id, PartyRoleId = 2, ContractorId = contractor.Id },
            new DocumentParty { DocumentId = july.Id, PartyRoleId = 2, ContractorId = contractor.Id });
        await db.SaveChangesAsync();
        var versionBefore = (await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == contractor.Id)).RowVersion;

        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
        var root = $"/api/v1/companies/{A}/contractors/{contractor.Id}/names";
        var list = (await client.GetFromJsonAsync<ContractorNameItem[]>(root, Web))!;
        Assert.True(Assert.Single(list).IsCurrent);

        // Podgląd: nowa nazwa od 2099-06-01 zmienia tylko dokument z lipca.
        using var impactResponse = await client.PostAsJsonAsync(root + "/impact", new ContractorNameImpactRequest(null, new(2099, 6, 1), "Nowa Nazwa S.A."));
        Assert.Equal(HttpStatusCode.OK, impactResponse.StatusCode);
        var impact = (await impactResponse.Content.ReadFromJsonAsync<ContractorNameImpactResponse>(Web))!;
        var changed = Assert.Single(impact.Documents);
        Assert.Equal((1, july.Id, "Stara Nazwa Sp. z o.o.", "Nowa Nazwa S.A."), (impact.Count, changed.DocumentId, changed.NameBefore, changed.NameAfter));

        // Bez potwierdzenia — odmowa z listą; z potwierdzeniem — zapis, historia zmian, nowa wersja kontrahenta.
        var operation = Guid.NewGuid();
        var request = new ContractorNameWriteRequest(new(2099, 6, 1), "Nowa Nazwa S.A.", OperationId: operation);
        using var refused = await client.PostAsJsonAsync(root, request);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("documents_affected", await refused.Content.ReadAsStringAsync());
        using var created = await client.PostAsJsonAsync(root, request with { ConfirmDocuments = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var added = (await created.Content.ReadFromJsonAsync<ContractorNameItem>(Web))!;
        Assert.False(added.IsCurrent);
        using var replay = await client.PostAsJsonAsync(root, request with { ConfirmDocuments = true });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(added.Id, (await replay.Content.ReadFromJsonAsync<ContractorNameItem>(Web))!.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(root, request with { Name = "Inna", ConfirmDocuments = true })).StatusCode);
        using var sameDate = await client.PostAsJsonAsync(root, new ContractorNameWriteRequest(new(2099, 6, 1), "Trzecia", OperationId: Guid.NewGuid(), ConfirmDocuments: true));
        Assert.Equal(HttpStatusCode.Conflict, sameDate.StatusCode);
        Assert.Contains("name_date_taken", await sameDate.Content.ReadAsStringAsync());
        Assert.Equal(2, await db.ContractorNames.CountAsync(x => x.ContractorId == contractor.Id));
        Assert.True(await db.ContractorChanges.AnyAsync(x => x.RecordType == "ContractorName" && x.RecordId == added.Id && x.ContractorId == contractor.Id));
        Assert.False((await db.Contractors.AsNoTracking().SingleAsync(x => x.Id == contractor.Id)).RowVersion.SequenceEqual(versionBefore));

        // Nazwa na dzień: dziś stara, w lipcu 2099 nowa (funkcja SQL i reguła w kodzie dają to samo).
        Assert.Equal("Stara Nazwa Sp. z o.o.", await db.Contractors.Where(x => x.Id == contractor.Id).Select(x => x.Name).SingleAsync());
        Assert.Equal("Nowa Nazwa S.A.", await NameOn(db, contractor.Id, new(2099, 7, 1)));
        Assert.Equal("Stara Nazwa Sp. z o.o.", await NameOn(db, contractor.Id, new(2099, 5, 31)));

        // ADR-092 §11.9: liczba dokumentów każdej nazwy i historia zmian kontrahenta po polsku.
        list = (await client.GetFromJsonAsync<ContractorNameItem[]>(root, Web))!;
        Assert.Equal([(new DateOnly(2099, 6, 1), 1), (ContractorNameItem.Always, 1)], list.OrderByDescending(x => x.ValidFrom).Select(x => (x.ValidFrom, x.Documents!.Value)));
        var changesPath = $"/api/v1/companies/{A}/contractors/{contractor.Id}/changes";
        var history = (await client.GetFromJsonAsync<ContractorChangesResponse>(changesPath, Web))!;
        var addedName = Assert.Single(history.Rows, x => x.Subject == "Historia nazwy" && x.Field == "Dodano");
        Assert.Equal(("Nowa Nazwa S.A., obowiązuje od: 01.06.2099", owner.UserName), (addedName.After, addedName.Actor));
        Assert.False(history.HasMore);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/companies/{A}/contractors/2000000000/changes")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(changesPath + "?limit=201")).StatusCode);

        // Poprawka pierwszego wpisu (literówka) dotyczy dokumentu z marca; zmiana z formularza
        // danych głównych poprawia wpis obowiązujący dziś, bez nowego wpisu.
        list = (await client.GetFromJsonAsync<ContractorNameItem[]>(root, Web))!;
        var oldest = list.Single(x => x.ValidFrom == ContractorNameItem.Always);
        var fix = new ContractorNameWriteRequest(ContractorNameItem.Always, "Stara Nazwa sp. z o.o.", oldest.RowVersion);
        using var fixRefused = await client.PutAsJsonAsync($"{root}/{oldest.Id}", fix);
        Assert.Equal(HttpStatusCode.Conflict, fixRefused.StatusCode);
        using var fixedResponse = await client.PutAsJsonAsync($"{root}/{oldest.Id}", fix with { ConfirmDocuments = true });
        Assert.Equal(HttpStatusCode.OK, fixedResponse.StatusCode);
        using var stale = await client.PutAsJsonAsync($"{root}/{oldest.Id}", fix with { Name = "Znowu", ConfirmDocuments = true });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("name_conflict", await stale.Content.ReadAsStringAsync());
        Assert.Equal("Stara Nazwa sp. z o.o.", await NameOn(db, contractor.Id, new(2099, 3, 10)));

        using var tracked = factory.Create("", A);
        var reloaded = await tracked.Contractors.SingleAsync(x => x.Id == contractor.Id);
        reloaded.Rename("Bieżąca Nazwa sp. z o.o."); await tracked.SaveChangesAsync();
        Assert.Equal(2, await db.ContractorNames.CountAsync(x => x.ContractorId == contractor.Id));
        Assert.Equal("Bieżąca Nazwa sp. z o.o.", await NameOn(db, contractor.Id, new(2099, 3, 10)));
        Assert.Equal("Nowa Nazwa S.A.", await NameOn(db, contractor.Id, new(2099, 7, 1)));

        // Czytelnik bez prawa edycji widzi historię, ale nie zapisuje.
        using var readerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(readerClient, reader.UserName!, password);
        Assert.Equal(2, (await readerClient.GetFromJsonAsync<ContractorNameItem[]>(root, Web))!.Length);
        Assert.Equal(HttpStatusCode.Forbidden, (await readerClient.PostAsJsonAsync(root,
            new ContractorNameWriteRequest(new(2099, 9, 1), "Odmowa", OperationId: Guid.NewGuid(), ConfirmDocuments: true))).StatusCode);
    }

    private static Task<string> NameOn(CompanyDbContext db, int contractorId, DateOnly day) =>
        db.Database.SqlQuery<string>($"SELECT core.ContractorNameOn({contractorId}, {day}) AS Value").SingleAsync();
}
