namespace Vatowiec.Operations;

// Pętla usługi: harmonogram kopii co kilka minut i przejmowanie kolejnych zleceń z bazy System.
// Osobny zakres DI na każde zlecenie.
public sealed class OperationsWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock,
    ILogger<OperationsWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Operations:PollSeconds", 5), 1, 300));
        var scheduleEvery = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Operations:ScheduleMinutes", 5), 1, 60));
        var nextSchedule = DateTimeOffset.MinValue;
        byte[]? tlsVersion = null;
        logger.LogInformation("VATowiec Operations Worker started");
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = false;
            try
            {
                var scheduleDue = clock.GetUtcNow() >= nextSchedule;
                if (OperatingSystem.IsWindows()) tlsVersion = await ReconcileServerTls(tlsVersion, scheduleDue, stoppingToken);
                if (scheduleDue)
                {
                    await using var scheduleScope = scopes.CreateAsyncScope();
                    await scheduleScope.ServiceProvider.GetRequiredService<BackupScheduler>().EnqueueDue(stoppingToken);
                    await scheduleScope.ServiceProvider.GetRequiredService<BackupImportScanner>().Scan(stoppingToken);
                    nextSchedule = clock.GetUtcNow() + scheduleEvery;
                    await SyncExchangeRates(stoppingToken);
                }
                await SyncKsef(stoppingToken);
                await SyncKsefLighthouse(stoppingToken);
                await SyncJpkGateway(stoppingToken);
                await SubmitJpk(stoppingToken);
                await using var scope = scopes.CreateAsyncScope();
                processed = await scope.ServiceProvider.GetRequiredService<CompanyOperationExecutor>().RunNext(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
                or Vatowiec.Core.Infrastructure.Operations.CompanyOperationException or Microsoft.EntityFrameworkCore.DbUpdateException)
            {
                // Brak bazy System lub chwilowa awaria SQL: bez treści błędu (może zawierać szczegóły serwera).
                logger.LogWarning("Operations queue unavailable ({ErrorType}); retrying", error.GetType().Name);
            }
            if (!processed)
            {
                try { await Task.Delay(idle, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    // ADR-048: kursy NBP w rytmie harmonogramu. Osobna obsługa błędów: awaria NBP lub brak migracji
    // nie wstrzymuje zleceń firm. Bez treści błędów (mogą zawierać szczegóły serwera).
    private async Task SyncExchangeRates(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.ExchangeRates.ExchangeRateSyncService>().RunIfDue(ct);
            if (result.Ran)
                logger.LogInformation("NBP exchange rates: {Added} added, {Skipped} unchanged, {Conflicts} conflicts, error {ErrorCode}",
                    result.Added, result.Skipped, result.Conflicts, result.ErrorCode ?? "none");
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
            or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            logger.LogWarning("NBP exchange rate sync unavailable ({ErrorType}); retrying", error.GetType().Name);
        }
    }

    // ADR-055: pobieranie z KSeF w każdym obiegu (tani odczyt harmonogramu w System; „Pobierz teraz” w kilka sekund).
    // Pierwszy obieg publikuje klucz publiczny tokenów, żeby API mogło zapisać token przed pierwszym pobraniem.
    // Osobna obsługa błędów: awaria KSeF, klucza lub brak migracji nie wstrzymuje zleceń firm.
    private bool ksefKeyPublished;
    private async Task SyncKsef(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (!ksefKeyPublished)
            {
                await scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.Integrations.KsefTokenKeyStore>().Publish(
                    scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.Persistence.SystemDbContext>(), clock, ct);
                ksefKeyPublished = true;
            }
            await scope.ServiceProvider.GetRequiredService<KsefSyncService>().RunDue(ct);
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
            or Microsoft.EntityFrameworkCore.DbUpdateException or System.Security.Cryptography.CryptographicException
            or System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("KSeF synchronization unavailable ({ErrorType}); retrying", error.GetType().Name);
        }
    }

    // ADR-068: Latarnia KSeF co kilka minut (tani odczyt stanu w System). Awaria MF lub brak migracji nie wstrzymuje zleceń.
    private async Task SyncKsefLighthouse(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.Integrations.KsefLighthouseSyncService>().RunIfDue(ct);
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
            or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            logger.LogWarning("KSeF lighthouse synchronization unavailable ({ErrorType}); retrying", error.GetType().Name);
        }
    }

    // ADR-074: status i UPO wysłanych deklaracji z bramki JPK. Awaria MF lub brak migracji nie wstrzymuje zleceń.
    private async Task SyncJpkGateway(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<JpkGatewaySyncService>().RunIfDue(ct);
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
            or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            logger.LogWarning("JPK gateway synchronization unavailable ({ErrorType}); retrying", error.GetType().Name);
        }
    }

    // ADR-076: wysyłka deklaracji do bramki JPK. Osobna obsługa błędów — awaria MF lub brak migracji nie wstrzymuje zleceń.
    private async Task SubmitJpk(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<JpkSubmissionService>().RunIfDue(ct);
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
            or Microsoft.EntityFrameworkCore.DbUpdateException or Vatowiec.Core.Infrastructure.Integrations.JpkGatewayException)
        {
            logger.LogWarning("JPK submission unavailable ({ErrorType}); retrying", error.GetType().Name);
        }
    }

    // ADR-047: certyfikat serwera — przy zmianie konfiguracji (rowversion) i w rytmie harmonogramu (odnowienie).
    // Osobna obsługa błędów: problem z certyfikatem lub brak migracji ADR-047 nie wstrzymuje zleceń firm.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task<byte[]?> ReconcileServerTls(byte[]? applied, bool scheduleDue, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var system = scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.Persistence.SystemDbContext>();
            var version = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
                system.ServerTlsConfigurations.Select(x => x.RowVersion), ct);
            if (version == null || (!scheduleDue && applied != null && version.AsSpan().SequenceEqual(applied))) return applied;
            await scope.ServiceProvider.GetRequiredService<ServerTls.ServerTlsReconciler>().Run(ct);
            return version;
        }
        catch (Exception error) when (error is Microsoft.Data.SqlClient.SqlException or InvalidOperationException
            or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            logger.LogWarning("Server TLS reconciliation unavailable ({ErrorType}); retrying", error.GetType().Name);
            return applied;
        }
    }
}
