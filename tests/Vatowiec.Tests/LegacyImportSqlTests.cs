using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// ADR-080: import ze starego VATowca na fikcyjnej firmie (własna baza firmy i baza plików roku, usuwane po teście).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class LegacyImportSqlTests
{
    [ProvisioningSqlFact]
    public async Task ScanAcceptAndReadBack()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var password = "Fixture!1a-" + Guid.NewGuid().ToString("N");
        var admin = await Account(scope.ServiceProvider, true, password);
        var reader = await Account(scope.ServiceProvider, false, password);
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation provision;
        await using (var db = tx.Context())
            (provision, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna import " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);
        var fileStore = CompanyDatabaseNames.FileStore(provision.DatabaseName, (short)PolishTime.Today(clock).Year);
        try
        {
            await using (var db = tx.Context())
            {
                Assert.True(await Executor(db, clock, "worker").RunNext(default));
                // Sama edycja dokumentów nie wystarcza — import zakłada też kontrahentów.
                db.CompanyAccesses.Add(new(reader.Id, provision.CompanyId, CompanyPermission.ViewProfile | CompanyPermission.ViewContractors | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments));
                await db.SaveChangesAsync();
            }
            CompanyDbContext Company() => new(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(Local + ";Database=" + provision.DatabaseName).Options, new CompanyContext(provision.CompanyId));
            using var client = Client(app); await GusConfigurationSqlTests.Login(client, admin.UserName!, password);
            using var asReader = Client(app); await GusConfigurationSqlTests.Login(asReader, reader.UserName!, password);
            var route = $"/api/v1/companies/{provision.CompanyId:D}/legacy-import";
            static LegacyPackageRequest Package(LegacyFixture x) => new("FIKCYJNA", Convert.ToBase64String(x.Zip()));
            var request = Package(LegacyFixture.Company());

            // Firma bez NIP w Vatowcu i dane innej firmy — wstrzymane; nic nie jest zapisane.
            var scan = await Ok<LegacyScan>(client.PostAsJsonAsync(route + "/scan", request));
            Assert.Contains("nie ma NIP w Vatowcu", Assert.Single(scan.Findings, x => x.Kind == LegacyFindingKinds.Blocking).Text, StringComparison.Ordinal);
            await Execute(provision.DatabaseName, "UPDATE core.Contractors SET TaxId = '1234563218' WHERE Id = 0");
            scan = await Ok<LegacyScan>(client.PostAsJsonAsync(route + "/scan", Package(LegacyFixture.Company("9999999999"))));
            Assert.Contains("innej firmy", Assert.Single(scan.Findings, x => x.Kind == LegacyFindingKinds.Blocking).Text, StringComparison.Ordinal);
            await Fails(client.PostAsJsonAsync(route, Package(LegacyFixture.Company("9999999999"))), HttpStatusCode.Conflict, "legacy_package_blocked");
            await Fails(client.PostAsJsonAsync(route + "/scan", new LegacyPackageRequest("FIKCYJNA", "AAAA")), HttpStatusCode.BadRequest, "legacy_package_invalid");
            await Fails(client.PostAsJsonAsync(route + "/scan", new LegacyPackageRequest(" ", request.ContentBase64)), HttpStatusCode.BadRequest, "validation_failed");
            await Fails(asReader.PostAsJsonAsync(route + "/scan", request), HttpStatusCode.Forbidden);

            scan = await Ok<LegacyScan>(client.PostAsJsonAsync(route + "/scan", request));
            Assert.Equal((false, (int?)null, 2023), (scan.IsBlocked, scan.BatchId, scan.Years.Single().Year));
            Assert.Empty(await Ok<LegacyBatch[]>(client.GetAsync(route)));

            // Baza plików roku powstaje w usłudze Operations, potem to samo żądanie zapisuje paczkę raz.
            await Fails(client.PostAsJsonAsync(route, request), HttpStatusCode.Conflict, "file_store_pending");
            await using (var db = tx.Context()) Assert.True(await Executor(db, clock, "worker").RunNext(default));
            var batch = await Ok<LegacyBatch>(client.PostAsJsonAsync(route, request), HttpStatusCode.Created);
            Assert.Equal((LegacyBatchStates.Open, "FIKCYJNA", admin.UserName), (batch.State, batch.SourceName, batch.ActorName));
            Assert.Equal(batch.Id, (await Ok<LegacyBatch>(client.PostAsJsonAsync(route, request))).Id);
            Assert.Equal(batch, Assert.Single(await Ok<LegacyBatch[]>(client.GetAsync(route))));
            var stored = await Ok<LegacyScan>(client.GetAsync($"{route}/{batch.Id}/scan"));
            Assert.Equal((batch.Id, scan.ContentSha256, scan.Findings.Length), (stored.BatchId!.Value, stored.ContentSha256, stored.Findings.Length));
            await Fails(client.GetAsync($"{route}/{batch.Id + 1}/scan"), HttpStatusCode.NotFound, "legacy_batch_not_found");
            await using (var db = Company())
            {
                Assert.Equal((1, 0, 1), (await db.LegacyImportBatches.CountAsync(), await db.Documents.CountAsync(), await db.Contractors.CountAsync()));
                Assert.Equal(1, await db.DocumentChanges.CountAsync(x => x.RecordType == "LegacyImportBatch" && x.RecordId == batch.Id));
            }
        }
        finally
        {
            await DeclarationSqlTests.DropFileStore(fileStore, provision.CompanyId);
            await DropOwned(provision);
        }
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await call;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task Fails(Task<HttpResponseMessage> call, HttpStatusCode expected, string? code = null)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {text}");
        if (code is not null) Assert.Contains($"\"{code}\"", text, StringComparison.Ordinal);
    }
}
