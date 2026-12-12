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

    // Stabilizacja 2 (przegląd §5.1 A3): bramka niedostępna (500, inny kod HTTP, sieć, czas) kończy pytania do tego
    // środowiska w bieżącym obiegu — we wszystkich firmach; odmowa dla jednego numeru (400) albo nieczytelna odpowiedź
    // dla jednej deklaracji jest zapisywana przy tej deklaracji, a obieg idzie dalej (bez głodzenia pozostałych).
    public async Task<int> Run(CancellationToken ct)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        if (issuer == Guid.Empty) return 0;
        var companies = await system.Companies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct);
        var unavailable = new HashSet<string>(StringComparer.Ordinal);
        var checkedCount = 0;
        foreach (var companyId in companies)
        {
            var registration = await system.CompanyDatabases.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (registration is null) continue;
            try { checkedCount += await RunCompany(registration, issuer, ct, unavailable); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                // Np. baza firmy sprzed migracji ADR-072/074 albo chwilowo niedostępna — pozostałe firmy dalej.
                logger.Log(WorkerGuard.IsExpected(error) || error is InvalidOperationException ? LogLevel.Warning : LogLevel.Error,
                    "JPK gateway check for company {CompanyId} unavailable ({ErrorType} at {Location})", companyId,
                    WorkerGuard.Describe(error), WorkerGuard.Location(error));
                system.ChangeTracker.Clear();
            }
        }
        return checkedCount;
    }

    public async Task<int> RunCompany(CompanyDatabaseRegistration registration, Guid issuer, CancellationToken ct, ISet<string>? unavailable = null)
    {
        unavailable ??= new HashSet<string>(StringComparer.Ordinal);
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
            var environment = declaration.GatewayEnvironment ?? Environment;
            if (unavailable.Contains(environment)) continue;
            JpkGatewayStatus status;
            try { status = await client.Status(environment, declaration.ReferenceNumber!, ct); }
            catch (JpkGatewayRejectedException error)
            {
                // Odmowa dotyczy tego numeru — zapis próby przy deklaracji, kolejne deklaracje dalej.
                if (await service.GatewayProblem(declaration.Id, declaration.ReferenceNumber!, error.Message, actor, ct)) done++;
                logger.LogWarning("JPK gateway rejected status query for company {CompanyId}, declaration {DeclarationId}", registration.CompanyId, declaration.Id);
                db.ChangeTracker.Clear();
                continue;
            }
            catch (JpkGatewayException)
            {
                // Bramka niedostępna — bez zapisu; to środowisko pomijamy do końca obiegu, kolejna próba w następnym.
                unavailable.Add(environment);
                logger.LogWarning("JPK gateway ({Environment}) unavailable for company {CompanyId}, declaration {DeclarationId}",
                    environment, registration.CompanyId, declaration.Id);
                continue;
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
            catch (Exception error) when (error is not (OperationCanceledException or Microsoft.Data.SqlClient.SqlException or DbUpdateException))
            {
                // Odpowiedzi nie dało się zapisać (np. nieczytelne UPO) — próba zapisana przy deklaracji, kolejne deklaracje dalej.
                // Awaria bazy firmy (SQL) przerywa firmę — obsługuje ją Run.
                logger.LogError("JPK gateway response for company {CompanyId}, declaration {DeclarationId} not saved ({ErrorType} at {Location})",
                    registration.CompanyId, declaration.Id, WorkerGuard.Describe(error), WorkerGuard.Location(error));
                db.ChangeTracker.Clear();
                await service.GatewayProblem(declaration.Id, declaration.ReferenceNumber!,
                    $"Bramka MF odpowiedziała kodem {status.Code}, ale odpowiedzi nie zapisano (błąd programu {error.GetType().Name}). Sprawdzenie zostanie powtórzone.", actor, ct);
            }
            db.ChangeTracker.Clear();
        }
        return done;
    }
}
