using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class CompanyResolutionException(string code, bool forbidden = false) : Exception(code)
{
    public string Code { get; } = code;
    public bool Forbidden { get; } = forbidden;
}

// Wynik należy do jednej operacji; nie jest współdzielony między żądaniami/użytkownikami.
public sealed class AuthorizedCompanyDatabase(CompanyDbContext context, CompanyPermission permissions) : IAsyncDisposable
{
    public CompanyDbContext Context { get; } = context;
    public CompanyPermission Permissions { get; } = permissions;
    public ValueTask DisposeAsync() => Context.DisposeAsync();
}

public interface ICompanyDatabaseContextFactory
{
    CompanyDbContext Create(string connectionString, Guid companyId);
}
public sealed class CompanyDatabaseContextFactory : ICompanyDatabaseContextFactory
{
    public CompanyDbContext Create(string connectionString, Guid companyId) => For(connectionString, companyId);

    // Jedno miejsce budowy kontekstu bazy firmy z gotowego połączenia (API i usługa Operations); połączenie i jego
    // politykę wyznacza wywołujący (resolver API, OperationsConnections). Stabilizacja 3, przegląd §6.1.
    public static CompanyDbContext For(string connectionString, Guid companyId) => new(
        new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(connectionString).Options, new CompanyContext(companyId));
}

public sealed class CompanyDatabaseResolver(SystemDbContext system, IConfiguration configuration, ILogger<CompanyDatabaseResolver> logger,
    ICompanyDatabaseContextFactory? contexts = null, CompanySchemaVerificationCache? schemas = null)
{
    private readonly CompanySchemaVerificationCache schemaCache = schemas ?? new();

    public async Task<AuthorizedCompanyDatabase> Resolve(Guid userId, Guid companyId,
        CompanyPermission required, bool isDevelopment, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || companyId == Guid.Empty || required == CompanyPermission.None)
            throw new CompanyResolutionException("company_access_denied", true);

        CompanyDbContext? context = null;
        try
        {
            var access = await system.CompanyAccesses.AsNoTracking().SingleOrDefaultAsync(
                x => x.UserId == userId && x.CompanyId == companyId, cancellationToken);
            if (access is null || (access.Permissions & required) != required ||
                !await system.Companies.AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken))
                throw new CompanyResolutionException("company_access_denied", true);
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(
                x => x.CompanyId == companyId, cancellationToken);
            if (registration is null) throw new CompanyResolutionException("company_unavailable");
            var profile = configuration[$"CompanyConnections:{registration.ConnectionProfileKey}"];
            if (string.IsNullOrWhiteSpace(profile)) throw new CompanyResolutionException("company_unavailable");
            var connection = new SqlConnectionStringBuilder(profile);
            if (!string.Equals(connection.DataSource, registration.ServerName, StringComparison.OrdinalIgnoreCase))
                throw new CompanyResolutionException("company_unavailable");
            connection.InitialCatalog = registration.DatabaseName;
            DatabaseConnectionPolicy.ValidateCompany(connection.ConnectionString, isDevelopment,
                configuration["Vatowiec:Edition"] == PersonalPrototypeDatabase.Edition,
                configuration["Vatowiec:Edition"] == PersonalDatabaseTarget.Edition
                    ? new PersonalDatabaseTarget(Guid.Parse(configuration["Personal:InstallationId"]!)) : null);
            context = (contexts ?? new CompanyDatabaseContextFactory()).Create(connection.ConnectionString, companyId);
            var identity = await context.CompanyProfiles.IgnoreQueryFilters().AsNoTracking()
                .Select(x => new { x.CompanyId }).SingleOrDefaultAsync(cancellationToken);
            if (identity is null || identity.CompanyId != companyId)
                throw new CompanyResolutionException("company_identity_mismatch");
            // Historia migracji jest odpytywana co najwyżej raz na CompanySchemaVerificationCache.Lifetime
            // dla danej bazy; profil firmy powyżej jest sprawdzany przy każdym żądaniu (ADR-046).
            if (!schemaCache.IsVerified(connection.DataSource, registration.DatabaseName, companyId))
            {
                var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).Order().ToArray();
                if (!applied.SequenceEqual(context.Database.GetMigrations().Order()))
                {
                    schemaCache.Forget(connection.DataSource, registration.DatabaseName, companyId);
                    throw new CompanyResolutionException("company_schema_incompatible");
                }
                schemaCache.MarkVerified(connection.DataSource, registration.DatabaseName, companyId);
            }
            return new AuthorizedCompanyDatabase(context, access.Permissions);
        }
        catch (Exception error) when (error is SqlException or InvalidOperationException or ArgumentException or CompanyResolutionException)
        {
            logger.LogWarning("Company operation denied: user {UserId}, company {CompanyId}, reason {Reason}",
                userId, companyId, error is CompanyResolutionException reason ? reason.Code : "company_unavailable");
            if (context is not null) await context.DisposeAsync();
            if (error is CompanyResolutionException) throw;
            throw new CompanyResolutionException("company_unavailable");
        }
        catch
        {
            if (context is not null) await context.DisposeAsync();
            throw;
        }
    }
}
