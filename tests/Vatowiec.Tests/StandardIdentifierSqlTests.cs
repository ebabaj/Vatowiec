using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Registries;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class StandardIdentifierSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");
    private const string Pesel = "00000000017"; // Synthetic checksum fixture, impossible birth date; no person.

    [PreservedVatSqlFact]
    public async Task ApiIdentifiersPermissionsWarningsConflictsAuditIsolationAndRollback_NoReset()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var second = await PreservedSystemTransaction.Open("Vatowiec_Company_B_Dev");
        var failure = new FailAudit();
        var contexts = new FixtureContexts(first, second, failure);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(contexts);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-identifiers-owner-" + Guid.NewGuid().ToString("N") };
        var ordinary = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-identifiers-editor-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(ordinary, password)).Succeeded);
        var protectedAccess = new CompanyAccess(owner.Id, A, (CompanyPermission)767);
        system.CompanyAccesses.Add(protectedAccess);
        system.CompanyAccesses.Add(new(owner.Id, B, (CompanyPermission)767));
        var access = new CompanyAccess(ordinary.Id, A, (CompanyPermission)255); system.CompanyAccesses.Add(access);
        await system.SaveChangesAsync();
        using var admin = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var editor = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(admin, owner.UserName!, password); await GusConfigurationSqlTests.Login(editor, ordinary.UserName!, password);
        var route = $"/api/v1/companies/{A}/contractors";
        var draft = new ContractorWriteRequest(0, "fixture-standard-" + Guid.NewGuid().ToString("N"), "Fikcyjny test identyfikatorów", "PL", true,
            OperationId: Guid.NewGuid(), Regon: "000.000-023", Krs: "0000000023", Bdo: "000000023", Pesel: Pesel);
        using (var denied = await editor.PostAsJsonAsync(route, draft))
        { Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode); Assert.DoesNotContain(Pesel, await denied.Content.ReadAsStringAsync()); }
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync(route + "/identifiers/validate", draft)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync(route, draft with { AcceptWarning = true, Pesel = "" })).StatusCode);
        admin.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(route, draft)).StatusCode);
        await GusConfigurationSqlTests.Csrf(admin);
        using var created = await admin.PostAsJsonAsync(route, draft); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var row = (await created.Content.ReadFromJsonAsync<ContractorResponse>())!;
        Assert.Equal("000000023", row.Regon); Assert.Equal(draft.Krs, row.Krs); Assert.Equal(Pesel, row.Pesel); Assert.True(row.Id > 0);
        using var db = contexts.Create("", A);
        Assert.Equal(1, await db.ContractorChanges.CountAsync(x => x.ContractorId == row.Id));
        protectedAccess.ChangePermissions((CompanyPermission)255); await system.SaveChangesAsync();
        using (var revokedReplay = await admin.PostAsJsonAsync(route, draft))
        { Assert.Equal(HttpStatusCode.Forbidden, revokedReplay.StatusCode); Assert.DoesNotContain(Pesel, await revokedReplay.Content.ReadAsStringAsync()); }
        protectedAccess.ChangePermissions((CompanyPermission)767); await system.SaveChangesAsync();
        var audit = await db.ContractorChanges.SingleAsync(x => x.ContractorId == row.Id);
        Assert.Equal(Pesel, JsonDocument.Parse(audit.AfterJson).RootElement.GetProperty("Pesel").GetString());
        Assert.Equal(owner.Id, audit.ActorId); Assert.NotEqual(Guid.Empty, audit.ActorIssuerId); Assert.Equal(owner.UserName, audit.ActorName);
        Assert.Equal(5, audit.SnapshotVersion); // ADR-069 §7.3: znacznik VatByReceipt w migawce.
        using var replay = await admin.PostAsJsonAsync(route, draft);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode); Assert.Equal(row.Id, (await replay.Content.ReadFromJsonAsync<ContractorResponse>())!.Id);
        Assert.Equal(1, await db.ContractorChanges.CountAsync(x => x.ContractorId == row.Id));
        foreach (var uri in new[] { route, route + "/" + row.Id })
        { var text = await editor.GetStringAsync(uri); Assert.DoesNotContain(Pesel, text); Assert.DoesNotContain("\"pesel\"", text); }
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync($"/api/v1/companies/{B}/contractors/{row.Id}")).StatusCode);
        var toEdit = draft with { Id = row.Id, OperationId = null, RowVersion = row.RowVersion, Pesel = null, Name = "Fikcyjna zmiana bez dostępu do PESEL" };
        using var saved = await editor.PutAsJsonAsync(route + "/" + row.Id, toEdit); Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.DoesNotContain(Pesel, await saved.Content.ReadAsStringAsync());
        var updated = (await admin.GetFromJsonAsync<ContractorResponse>(route + "/" + row.Id))!;
        Assert.Equal(Pesel, updated.Pesel); Assert.Equal(toEdit.Name, updated.Name);
        // ADR-092 §11.9: historia zmian na karcie pokazuje PESEL tylko z prawem do niego; zdarzenie próbne cofamy, żeby nie zmieniło liczby zmian.
        var historyPath = $"{route}/{row.Id}/changes";
        await using var sample = await db.Database.BeginTransactionAsync();
        db.ContractorChanges.Add(new(row.Id, audit.ActorId, audit.ActorIssuerId, audit.ActorName, DateTimeOffset.UtcNow, "fixture-pesel", audit.AfterJson,
            audit.AfterJson.Replace(Pesel, "00000000000", StringComparison.Ordinal))); await db.SaveChangesAsync();
        Assert.Contains(Pesel, await admin.GetStringAsync(historyPath));
        var limited = await editor.GetStringAsync(historyPath);
        Assert.DoesNotContain(Pesel, limited); Assert.DoesNotContain("\"field\":\"PESEL\"", limited); Assert.Contains("Dodano", limited);
        await sample.RollbackAsync(); db.ChangeTracker.Clear();
        using var conflict = await editor.PutAsJsonAsync(route + "/" + row.Id, toEdit);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode); Assert.DoesNotContain(Pesel, await conflict.Content.ReadAsStringAsync());
        var found = (await (await admin.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(Pesel))).Content.ReadFromJsonAsync<ContractorResponse[]>())!;
        Assert.Contains(found, x => x.Id == row.Id);
        var hidden = (await (await editor.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(Pesel))).Content.ReadFromJsonAsync<ContractorResponse[]>())!;
        Assert.DoesNotContain(hidden, x => x.Id == row.Id);
        // ADR-057: sortowanie po PESEL tylko z prawem; nieznana kolumna sortowania jest odrzucana.
        using (var sortByPesel = await editor.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(VisibleColumns: ["Code"], Sort: [new("Pesel")])))
            Assert.Equal(HttpStatusCode.BadRequest, sortByPesel.StatusCode);
        using (var unknownSort = await admin.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(VisibleColumns: ["Code"], Sort: [new("Name]; DROP TABLE x")])))
            Assert.Equal(HttpStatusCode.BadRequest, unknownSort.StatusCode);
        var sortedByPesel = (await (await admin.PostAsJsonAsync(route + "/search",
            new ContractorSearchRequest(VisibleColumns: ["Code"], Sort: [new("Pesel", true), new("Name")], Limit: 201))).Content.ReadFromJsonAsync<ContractorResponse[]>())!;
        Assert.Contains(sortedByPesel, x => x.Id == row.Id);
        // ADR-057 krok 3: autofiltr i lista wartości PESEL tylko z prawem.
        using (var filterByPesel = await editor.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(VisibleColumns: ["Code"], Filters: [new("Pesel", [Pesel])])))
            Assert.Equal(HttpStatusCode.BadRequest, filterByPesel.StatusCode);
        using (var peselValues = await editor.PostAsJsonAsync(route + "/column-values", new ContractorColumnValuesRequest(new(VisibleColumns: ["Code"]), "Pesel")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, peselValues.StatusCode); Assert.DoesNotContain(Pesel, await peselValues.Content.ReadAsStringAsync());
        }
        var filtered = (await (await admin.PostAsJsonAsync(route + "/search",
            new ContractorSearchRequest(VisibleColumns: ["Code"], Filters: [new("Pesel", [Pesel])]))).Content.ReadFromJsonAsync<ContractorResponse[]>())!;
        Assert.Equal(row.Id, Assert.Single(filtered).Id);
        var values = (await (await admin.PostAsJsonAsync(route + "/column-values",
            new ContractorColumnValuesRequest(new(VisibleColumns: ["Code"]), "Pesel", Pesel))).Content.ReadFromJsonAsync<TableColumnValuesResponse>())!;
        Assert.Equal((Pesel, 1), (values.Values.Single().Value!, values.Values.Single().Count));
        using (var bad = await admin.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(VisibleColumns: ["Code"], Filters: [new("CreatedAtUtc", ["x"])])))
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        foreach (var number in new[] { draft.Regon, draft.Krs, draft.Bdo })
        {
            var matches = (await (await editor.PostAsJsonAsync(route + "/search", new ContractorSearchRequest(number))).Content.ReadFromJsonAsync<ContractorResponse[]>())!;
            Assert.Contains(matches, x => x.Id == row.Id);
        }
        var invalid = draft with { Code = "fixture-warning-" + Guid.NewGuid().ToString("N"), OperationId = Guid.NewGuid(), Regon = "000000024", Pesel = null };
        using var warning = await editor.PostAsJsonAsync(route, invalid); Assert.Equal((HttpStatusCode)422, warning.StatusCode);
        var preview = (await editor.PostAsJsonAsync(route + "/identifiers/validate", invalid)).Content;
        var assessment = (await preview.ReadFromJsonAsync<IdentifierPreview>())!;
        Assert.True(assessment.NeedsWarning); Assert.Contains(assessment.Checks, x => x.Field == "Regon" && x.Status == "Invalid");
        Assert.Equal((HttpStatusCode)422, (await editor.PostAsJsonAsync(route, invalid with { AcceptWarning = true, WarningHash = "stale-rule-version" })).StatusCode);
        access.ChangePermissions(CompanyPermission.ViewContractors | CompanyPermission.EditContractors); await system.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync(route, invalid with { AcceptWarning = true, WarningHash = assessment.WarningHash })).StatusCode);
        access.ChangePermissions((CompanyPermission)255); await system.SaveChangesAsync();
        using var accepted = await editor.PostAsJsonAsync(route, invalid with { AcceptWarning = true, WarningHash = assessment.WarningHash });
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var acceptedRow = (await accepted.Content.ReadFromJsonAsync<ContractorResponse>())!;
        var warningAudit = await db.ContractorChanges.SingleAsync(x => x.ContractorId == acceptedRow.Id);
        Assert.Contains(StandardIdentifiers.Version, warningAudit.WarningJson); Assert.Contains("000000024", warningAudit.WarningJson);
        // Fail the audit after the first SaveChanges has already inserted the contractor.
        var count = await db.Contractors.CountAsync(); failure.Next = true;
        using var failed = await editor.PostAsJsonAsync(route, invalid with { Regon = null, Code = "fixture-failed-" + Guid.NewGuid().ToString("N"), OperationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode); Assert.Equal(count, await db.Contractors.CountAsync());
        Assert.False(await db.Contractors.AnyAsync(x => x.Code!.StartsWith("fixture-failed-")));
        // Changing another field preserves the protected value; its history remains complete.
        var history = await db.ContractorChanges.Where(x => x.ContractorId == row.Id).ToArrayAsync();
        Assert.Equal(2, history.Length);
        var updateAudit = Assert.Single(history, x => x.BeforeJson != null);
        Assert.Contains(Pesel, updateAudit.BeforeJson); Assert.Contains(Pesel, updateAudit.AfterJson);
        var bRoute = $"/api/v1/companies/{B}/contractors";
        using var inB = await admin.PostAsJsonAsync(bRoute, draft with { Pesel = null }); Assert.Equal(HttpStatusCode.Created, inB.StatusCode);
        var bRow = (await inB.Content.ReadFromJsonAsync<ContractorResponse>())!; Assert.Equal(B, bRow.CompanyId); Assert.Null(bRow.Pesel);
        // Clear PESEL explicitly by an authorized editor, without changing ParentId.
        using var cleared = await admin.PutAsJsonAsync(route + "/" + row.Id, toEdit with { RowVersion = updated.RowVersion, Pesel = null });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Null((await admin.GetFromJsonAsync<ContractorResponse>(route + "/" + row.Id))!.Pesel);
        access.ChangePermissions(CompanyPermission.ViewContractors); await system.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync(route, invalid)).StatusCode);
        // A durable operation saved by the previous release still replays after an additive upgrade.
        var legacyRequest = draft with { Code = "fixture-legacy-" + Guid.NewGuid().ToString("N"), OperationId = Guid.NewGuid(), Regon = null, Krs = null, Bdo = null, Pesel = null };
        var legacyRow = new Contractor(legacyRequest.Code, legacyRequest.Name, "PL"); db.Contractors.Add(legacyRow); await db.SaveChangesAsync();
        var legacySnapshot = JsonSerializer.Serialize(new { legacyRow.Code, legacyRow.Name, legacyRow.TaxId, legacyRow.VatEuId, legacyRow.KsefIdWew, legacyRow.ParentId, legacyRow.CountryCode, legacyRow.IsActive });
        var legacyResponse = new ContractorResponse(legacyRow.Id, A, legacyRow.Code, legacyRow.Name, "PL", RowVersion: Convert.ToBase64String(legacyRow.RowVersion));
        db.ContractorChanges.Add(new(legacyRow.Id, owner.Id, audit.ActorIssuerId, owner.UserName!, DateTimeOffset.UtcNow, "legacy-fixture", null, legacySnapshot));
        db.IdempotentOperations.Add(new(legacyRequest.OperationId!.Value, owner.Id, audit.ActorIssuerId,
            Vatowiec.Core.Infrastructure.Contractors.IdentifierChecks.Hash(legacySnapshot), legacyRow.Id, JsonSerializer.Serialize(legacyResponse, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await db.SaveChangesAsync();
        using var oldReplay = await admin.PostAsJsonAsync(route, legacyRequest); Assert.Equal(HttpStatusCode.OK, oldReplay.StatusCode);
        Assert.Equal(legacyRow.Id, (await oldReplay.Content.ReadFromJsonAsync<ContractorResponse>())!.Id);
        Assert.Equal(1, await db.ContractorChanges.CountAsync(x => x.ContractorId == legacyRow.Id));

        // ADR-057 krok 4: zapis komórki (PATCH pola) przez HTTP — prawa, PESEL, konflikt pola, ostrzeżenie.
        using var cellCreated = await admin.PostAsJsonAsync(route, draft with { Code = "fixture-cell-" + Guid.NewGuid().ToString("N"), OperationId = Guid.NewGuid() });
        var cellRow = (await cellCreated.Content.ReadFromJsonAsync<ContractorResponse>())!;
        var fields = route + "/" + cellRow.Id + "/fields";
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Name", "X", cellRow.Name, cellRow.RowVersion))).StatusCode);
        access.ChangePermissions((CompanyPermission)255); await system.SaveChangesAsync();
        using (var peselCell = await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Pesel", null, null, cellRow.RowVersion)))
        { Assert.Equal(HttpStatusCode.Forbidden, peselCell.StatusCode); Assert.DoesNotContain(Pesel, await peselCell.Content.ReadAsStringAsync()); }
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("CreatedAtUtc", "2026-01-01", null, cellRow.RowVersion))).StatusCode);
        using (var cell = await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Name", "Fikcyjna nazwa z komórki", cellRow.Name, cellRow.RowVersion)))
        {
            Assert.Equal(HttpStatusCode.OK, cell.StatusCode);
            var text = await cell.Content.ReadAsStringAsync(); Assert.DoesNotContain(Pesel, text);
            var body = JsonSerializer.Deserialize<ContractorFieldWriteResponse>(text, JsonSerializerOptions.Web)!;
            Assert.Equal("Fikcyjna nazwa z komórki", body.Contractor.Name); Assert.Null(body.Warning);
        }
        // Stara wersja wiersza, inne pole — zapis przechodzi (konflikt tylko na poziomie pola).
        Assert.Equal(HttpStatusCode.OK, (await admin.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Krs", "0000000099", draft.Krs, cellRow.RowVersion))).StatusCode);
        // Stara wersja, to samo pole zmienione przez kogoś innego — 409 z wartością serwera i autorem.
        using (var clash = await admin.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Name", "Inna nazwa", cellRow.Name, cellRow.RowVersion)))
        {
            Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
            var conflictBody = JsonDocument.Parse(await clash.Content.ReadAsStringAsync()).RootElement.GetProperty("fieldConflict");
            Assert.Equal("Fikcyjna nazwa z komórki", conflictBody.GetProperty("server").GetString());
            Assert.Equal(ordinary.UserName, conflictBody.GetProperty("changedBy").GetString());
        }
        // Ponowienie zapisu z tą samą wartością (np. po utracie odpowiedzi) — bez nowego wpisu audytu.
        var cellHistory = await db.ContractorChanges.CountAsync(x => x.ContractorId == cellRow.Id);
        Assert.Equal(3, cellHistory);
        Assert.Equal(HttpStatusCode.OK, (await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Name", "Fikcyjna nazwa z komórki", cellRow.Name, cellRow.RowVersion))).StatusCode);
        Assert.Equal(cellHistory, await db.ContractorChanges.CountAsync(x => x.ContractorId == cellRow.Id));
        var fresh = (await admin.GetFromJsonAsync<ContractorResponse>(route + "/" + cellRow.Id))!;
        Assert.Equal(Pesel, fresh.Pesel); Assert.Equal("0000000099", fresh.Krs);
        // Ostrzeżenie (zła suma REGON): bez AcceptWarnings odmowa, z prawem zapis od razu i wpis w audycie.
        access.ChangePermissions(CompanyPermission.ViewContractors | CompanyPermission.EditContractors); await system.SaveChangesAsync();
        using (var denied = await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Regon", "000000024", fresh.Regon, fresh.RowVersion)))
        { Assert.Equal((HttpStatusCode)422, denied.StatusCode); Assert.Contains("field_warning_denied", await denied.Content.ReadAsStringAsync()); }
        access.ChangePermissions((CompanyPermission)255); await system.SaveChangesAsync();
        using (var warned = await editor.PatchAsJsonAsync(fields, new ContractorFieldWriteRequest("Regon", "000000024", fresh.Regon, fresh.RowVersion)))
        {
            Assert.Equal(HttpStatusCode.OK, warned.StatusCode);
            var body = (await warned.Content.ReadFromJsonAsync<ContractorFieldWriteResponse>())!;
            Assert.Contains("REGON", body.Warning); Assert.Equal("000000024", body.Contractor.Regon);
        }
        var cellAudit = await db.ContractorChanges.Where(x => x.ContractorId == cellRow.Id).OrderByDescending(x => x.OccurredAtUtc).FirstAsync();
        Assert.Contains("\"cell\":\"Regon\"", cellAudit.WarningJson); Assert.Equal(ordinary.UserName, cellAudit.ActorName);
        Assert.Contains(Pesel, cellAudit.AfterJson); // PESEL zachowany przy zapisie innego pola przez osobę bez prawa
    }

    [PreservedVatSqlFact]
    public async Task PhysicalColumnsAreNullableTextInBothCompanies()
    {
        foreach (var database in new[] { "Vatowiec_Company_A_Dev", "Vatowiec_Company_B_Dev" })
        {
            await using var transaction = await PreservedSystemTransaction.Open(database);
            await using var company = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(database.Contains("_A_", StringComparison.Ordinal) ? A : B));
            var columns = await company.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sys.columns WHERE object_id=OBJECT_ID('core.Contractors') AND name IN ('Regon','Krs','Bdo','Pesel') AND is_nullable=1 AND TYPE_NAME(user_type_id)='nvarchar' AND max_length=200").ToArrayAsync();
            Assert.Equal(4, Assert.Single(columns));
        }
    }
    private sealed class FixtureContexts(PreservedSystemTransaction a, PreservedSystemTransaction b, FailAudit failure) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) => new(
            new DbContextOptionsBuilder<CompanyDbContext>((companyId == A ? a : b).CompanyOptions).AddInterceptors(failure).Options, new CompanyContext(companyId));
    }
    private sealed class FailAudit : SaveChangesInterceptor
    {
        public bool Next { get; set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Next && eventData.Context!.ChangeTracker.Entries<ContractorChange>().Any(x => x.State == EntityState.Added))
            { Next = false; throw new DbUpdateException("Synthetic audit failure; no sensitive data"); }
            return ValueTask.FromResult(result);
        }
    }
}
