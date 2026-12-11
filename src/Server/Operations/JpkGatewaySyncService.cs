using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;

namespace Vatowiec.Operations;

// ADR-074: status wysyłki i UPO z bramki JPK. Co JpkGateway:Minutes (1–60, domyślnie 2) usługa przechodzi przez czynne
// firmy i pyta metodą Status o deklaracje z numerem referencyjnym, bez UPO i bez kodu końcowego (po dobie od wysłania —
// co godzinę). Środowisko bramki: zapisane przy wysyłce z Vatowca (ADR-076), dla numerów wpisanych ręcznie —
// JpkGateway:Environment (Production — numery referencyjne z prawdziwych wysyłek).
// Awaria bramki lub jednej firmy nie wstrzymuje pozostałych; w logu tylko identyfikatory, bez treści UPO.
public sealed class JpkGatewaySyncService(SystemDbContext system, OperationsConnections connections, IJpkGatewayClient client,
    TimeProvider clock, IConfiguration configuration, ILogger<JpkGatewaySyncService> logger)
{
    // Stały identyfikator aktora „bramka JPK” w historii zmian deklaracji (nie jest kontem użytkownika).
    public static readonly Guid ActorId = new("6f1d5f0a-74a0-4c1b-9a74-0a7f4a5e0742");
    public const string ActorName = "VATowiec — bramka JPK (MF)";

    public Func<CompanyDatabaseRegistration, CompanyDbContext>? CompanyFactory { get; init; }
    public string Environment => configuration["JpkGateway:Environment"] ?? JpkGatewayEnvironments.Production;
    public TimeSpan Interval => TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("JpkGateway:Minutes", 2), 1, 60));

    private static DateTimeOffset nextRun = DateTimeOffset.MinValue;

    public async Task<int> RunIfDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now < nextRun) return 0;
        nextRun = now + Interval;
        return await Run(ct);
    }

    public async Task<int> Run(CancellationToken ct)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (issuer == Guid.Empty) return 0;
        var companies = await system.Companies.AsNoTracking().Where(x => x.IsActive).Select(x => x.Id).ToArrayAsync(ct);
        var checkedCount = 0;
        foreach (var companyId in companies)
        {
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (registration is null) continue;
            try { checkedCount += await RunCompany(registration, issuer, ct); }
            catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException or DbUpdateException)
            {
                // Np. baza firmy sprzed migracji ADR-072/074 albo chwilowo niedostępna.
                logger.LogWarning("JPK gateway check for company {CompanyId} unavailable ({ErrorType})", companyId, error.GetType().Name);
                system.ChangeTracker.Clear();
            }
        }
        return checkedCount;
    }

    public async Task<int> RunCompany(CompanyDatabaseRegistration registration, Guid issuer, CancellationToken ct)
    {
        await using var db = CompanyFactory?.Invoke(registration) ?? new CompanyDbContext(
            new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer(connections.Company(registration)).Options,
            new CompanyContext(registration.CompanyId));
        var pending = await DeclarationService.GatewayPending(db, clock.GetUtcNow(), Interval, ct);
        if (pending.Length == 0) return 0;
        var service = new DeclarationService(db, new CompanyFileStorage(db, system, registration.CompanyId, clock), clock);
        var actor = new DeclarationActor(ActorId, issuer, ActorName, "jpk-gateway-" + Guid.NewGuid().ToString("N")[..12]);
        var done = 0;
        foreach (var declaration in pending)
        {
            JpkGatewayStatus status;
            try { status = await client.Status(declaration.GatewayEnvironment ?? Environment, declaration.ReferenceNumber!, ct); }
            catch (JpkGatewayException)
            {
                // Bramka niedostępna — bez zapisu; kolejna próba w następnym obiegu.
                logger.LogWarning("JPK gateway unavailable for company {CompanyId}, declaration {DeclarationId}", registration.CompanyId, declaration.Id);
                return done;
            }
            try
            {
                if (await service.ApplyGateway(declaration.Id, declaration.ReferenceNumber!, status, actor, ct)) done++;
                logger.LogInformation("JPK gateway status {Code} for company {CompanyId}, declaration {DeclarationId}", status.Code, registration.CompanyId, declaration.Id);
            }
            catch (FileStorePendingException)
            {
                logger.LogInformation("JPK gateway: file store for company {CompanyId} is being created; UPO will be saved later", registration.CompanyId);
            }
            catch (FileStoreUnavailableException)
            {
                logger.LogWarning("JPK gateway: file store for company {CompanyId} unavailable; UPO not saved", registration.CompanyId);
            }
        }
        return done;
    }
}
