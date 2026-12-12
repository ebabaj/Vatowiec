using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Tests;

// Stabilizacja 3 (przegląd §5.3): numer 51002 rzuca zarówno CompanyWriteLock (blokada — „spróbuj za chwilę”),
// jak i wyzwalacze niezmiennej historii w bazie firmy (np. audit.ExternalVerifications). Odrzucenie zmiany historii
// nie może wyglądać dla użytkownika jak zajęta blokada. Tylko THROW na bazie testowej runnera, bez zmian w bazie.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class Stabilization3SqlTests
{
    [SqlServerFact]
    public async Task LockAndImmutableHistoryWithTheSameNumberAreDistinguished()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__VatowiecSystemTest");
        Assert.False(string.IsNullOrWhiteSpace(value), "Wymagana konfiguracja ConnectionStrings__VatowiecSystemTest.");
        await using var connection = new SqlConnection(value);
        await connection.OpenAsync();
        async Task<SqlException> Fail(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        }
        var company = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        company.Request.Path = "/api/v1/companies/" + Guid.NewGuid() + "/declarations";

        var companyLock = await Fail("THROW 51002, N'Nie uzyskano blokady operacji.', 1;");
        var hierarchyLock = await Fail("THROW 51002, 'Hierarchy lock unavailable.', 1;");
        var systemLock = await Fail("THROW 51000, 'Configuration lock unavailable', 1;");
        Assert.True(SqlErrors.IsCompanyLockUnavailable(companyLock));
        Assert.True(SqlErrors.IsCompanyLockUnavailable(hierarchyLock));
        Assert.True(SqlErrors.IsLockUnavailable(systemLock));
        Assert.False(SqlErrors.IsCompanyLockUnavailable(systemLock));
        Assert.Equal(409, Vatowiec.Api.Hosting.ApiPipeline.SqlFailure(company, companyLock).Status);

        foreach (var sql in new[]
        {
            "THROW 51002, N'Historia weryfikacji jest niezmienna.', 1;",
            "THROW 51002, N'Historia dokumentów jest niezmienna.', 1;",
            "THROW 51000, 'User administration history is immutable', 1;"
        })
        {
            var immutable = await Fail(sql);
            Assert.True(SqlErrors.IsImmutableHistory(immutable));
            Assert.False(SqlErrors.IsLockUnavailable(immutable));
            Assert.False(SqlErrors.IsCompanyLockUnavailable(immutable));
            var mapped = Vatowiec.Api.Hosting.ApiPipeline.SqlFailure(company, immutable);
            Assert.Equal(503, mapped.Status);
            var text = System.Text.Json.JsonSerializer.Serialize(mapped.Body);
            Assert.DoesNotContain("operation_busy", text);
            Assert.DoesNotContain("niezmienn", text); // bez treści błędu SQL
        }
    }

    // SqlAppLock (wspólna implementacja sp_getapplock): drugi chętny na zajęty zasób dostaje THROW z numerem
    // blokady, rozpoznawany jako „zajęte”; zwolnienie następuje z końcem transakcji pierwszego.
    [SqlServerFact]
    public async Task SqlAppLockThrowsRecognisedLockErrorWhenResourceIsTaken()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__VatowiecSystemTest");
        Assert.False(string.IsNullOrWhiteSpace(value), "Wymagana konfiguracja ConnectionStrings__VatowiecSystemTest.");
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder().UseSqlServer(value).Options;
        var resource = "Stabilization3:" + Guid.NewGuid().ToString("N");
        await using var first = new Microsoft.EntityFrameworkCore.DbContext(options);
        await using var second = new Microsoft.EntityFrameworkCore.DbContext(options);
        await using var held = await first.Database.BeginTransactionAsync();
        await SqlAppLock.Acquire(first.Database, resource, SqlErrors.CompanyLockUnavailable, "Nie uzyskano blokady operacji.", 1000);

        await using (var waiting = await second.Database.BeginTransactionAsync())
        {
            var busy = await Assert.ThrowsAsync<SqlException>(() =>
                SqlAppLock.Acquire(second.Database, resource, SqlErrors.CompanyLockUnavailable, "Nie uzyskano blokady operacji.", 200));
            Assert.Equal(SqlErrors.CompanyLockUnavailable, busy.Number);
            Assert.True(SqlErrors.IsCompanyLockUnavailable(busy));
            var system = await Assert.ThrowsAsync<SqlException>(() =>
                SqlAppLock.AcquireOperation(second.Database, resource, "Configuration lock unavailable", 200));
            Assert.Equal(SqlErrors.SystemLockUnavailable, system.Number);
            Assert.True(SqlErrors.IsLockUnavailable(system));
        }

        await held.RollbackAsync();
        await using var free = await second.Database.BeginTransactionAsync();
        await SqlAppLock.AcquireOperation(second.Database, resource, "Configuration lock unavailable", 1000);
        await free.RollbackAsync();
    }
}
