using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Operations;
using static Vatowiec.Tests.CompanyProvisioningSqlTests;

namespace Vatowiec.Tests;

// Stabilizacja 2 (docs/stabilizacja-etap-2.md, scenariusze 9 i 10): zlecenie, które wielokrotnie przerwało działanie
// usługi (awaria procesu w trakcie, dzierżawa wygasła bez wyniku), nie jest przejmowane w nieskończoność — po
// wyczerpaniu automatycznych prób przechodzi do stanu „wymaga wyjaśnienia” z kodem operation_interrupted.
// Tylko wiersze w Vatowiec_System w transakcji wycofywanej na końcu; żadna baza firmy nie powstaje (bez wykonania etapów).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class Stabilization2SqlTests
{
    [ProvisioningSqlFact]
    public async Task OperationInterruptedRepeatedly_StopsAtReconciliationInsteadOfLooping()
    {
        await using var tx = await PreservedSystemTransaction.Open(); using var app = App(tx);
        using var scope = app.Services.CreateScope();
        var admin = await Account(scope.ServiceProvider, true, "Fixture!1a-" + Guid.NewGuid().ToString("N"));
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        CompanyOperation operation;
        await using (var db = tx.Context())
            (operation, _) = await new CompanyOperationRequests(db, clock).RequestProvision(new(admin.Id, admin.UserName!),
                Guid.NewGuid(), "Firma fikcyjna przerwana " + Guid.NewGuid().ToString("N")[..8], "LocalWindows", Server, default);

        // Każde przejęcie kończy się „awarią procesu”: brak wyniku, dzierżawa wygasa.
        for (var attempt = 1; attempt <= CompanyOperation.MaxAutomaticAttempts; attempt++)
        {
            await using (var db = tx.Context())
                Assert.Equal(attempt, (await Executor(db, clock, "crashed-worker-" + attempt).Claim(default))?.Attempt);
            clock.Advance(CompanyOperationExecutor.Lease + TimeSpan.FromSeconds(1));
        }
        await using (var db = tx.Context())
            Assert.Null(await Executor(db, clock, "next-worker").Claim(default));
        await using (var db = tx.Context())
        {
            var state = await db.CompanyOperations.AsNoTracking().SingleAsync(x => x.Id == operation.Id);
            Assert.Equal((CompanyOperationStatuses.NeedsReconciliation, "operation_interrupted", (string?)null),
                (state.Status, state.LastErrorCode, state.LeaseOwner));
            var actions = await db.CompanyOperationEvents.AsNoTracking().Where(x => x.OperationId == operation.Id).OrderBy(x => x.Id).Select(x => x.Action).ToArrayAsync();
            Assert.Equal("NeedsReconciliation", actions[^1]);
            Assert.False(await DatabaseExists(operation.DatabaseName));
            // Kolejne obiegi już go nie przejmują — czeka na decyzję administratora (ponów albo anuluj).
            clock.Advance(TimeSpan.FromHours(1));
            Assert.Null(await Executor(db, clock, "next-worker").Claim(default));
        }
    }

    // Scenariusze 7 i 8 (przegląd §6.1 A2): prawdziwe wyjątki SQL Server — blokada operacji (THROW 51002 jak
    // CompanyWriteLock) to 409 „spróbuj za chwilę”, przekroczony czas zapytania to 503 „wynik niepewny, sprawdź stan”.
    // Tylko zapytania bez zmian w bazie (THROW, WAITFOR) na bazie testowej runnera.
    [SqlServerFact]
    public async Task ApiMapsLockAndTimeoutSqlErrorsToHonestResults()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__VatowiecSystemTest");
        Assert.False(string.IsNullOrWhiteSpace(value), "Wymagana konfiguracja ConnectionStrings__VatowiecSystemTest.");
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(value);
        await connection.OpenAsync();
        async Task<Microsoft.Data.SqlClient.SqlException> Fail(string sql, int timeout = 30)
        {
            await using var command = connection.CreateCommand();
            (command.CommandText, command.CommandTimeout) = (sql, timeout);
            return await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => command.ExecuteNonQueryAsync());
        }
        var company = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        company.Request.Path = "/api/v1/companies/" + Guid.NewGuid() + "/vat-register/entries";

        var busy = Vatowiec.Api.Hosting.ApiPipeline.SqlFailure(company, await Fail("THROW 51002, N'Nie uzyskano blokady operacji.', 1;"));
        Assert.Equal(409, busy.Status);
        Assert.Contains("operation_busy", System.Text.Json.JsonSerializer.Serialize(busy.Body));

        var timeout = await Fail("WAITFOR DELAY '00:00:05';", timeout: 1);
        Assert.Equal(-2, timeout.Number);
        var slow = Vatowiec.Api.Hosting.ApiPipeline.SqlFailure(company, timeout);
        Assert.Equal(503, slow.Status);
        var text = System.Text.Json.JsonSerializer.Serialize(slow.Body);
        Assert.Contains("database_timeout", text);
        Assert.DoesNotContain("WAITFOR", text); // bez treści zapytania i błędu SQL

        // Inny błąd w ścieżce firmy — niedostępność bazy firmy, nie „baza systemowa”.
        var other = Vatowiec.Api.Hosting.ApiPipeline.SqlFailure(company, await Fail("SELECT * FROM dbo.TabelaKtorejNieMa;"));
        Assert.Equal(503, other.Status);
        Assert.Contains("company_database_unavailable", System.Text.Json.JsonSerializer.Serialize(other.Body));
    }
}
