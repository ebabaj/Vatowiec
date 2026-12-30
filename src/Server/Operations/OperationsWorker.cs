namespace Vatowiec.Operations;

// Pętla usługi: harmonogram kopii co kilka minut i przejmowanie kolejnych zleceń z bazy System.
// Osobny zakres DI na każde zlecenie.
// Stabilizacja 2: każdy niezależny proces roboczy działa we własnej pętli i za własną granicą błędu (WorkerGuard):
// awaria albo zawieszenie jednej integracji (np. długi eksport KSeF, niedostępna bramka MF) nie wstrzymuje kolejki
// operacji firm (tworzenie, kopie, odtworzenie, usuwanie, bazy plików) ani pozostałych integracji. Pętla kończy się
// tylko przy zatrzymaniu usługi; gdyby zakończyła się inaczej (błąd programu poza granicą), usługa zatrzymuje się
// z kodem błędu, żeby menedżer usług Windows mógł ją uruchomić ponownie — nie zostaje „działający” host bez procesu.
public sealed class OperationsWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock,
    ILogger<OperationsWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Operations:PollSeconds", 5), 1, 300));
        var scheduleEvery = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Operations:ScheduleMinutes", 5), 1, 60));
        logger.LogInformation("VATowiec Operations Worker started");
        Task[] loops =
        [
            Loop("company operations", idle, CompanyOperationsLoop(scheduleEvery), stoppingToken),
            Loop("NBP exchange rates", scheduleEvery, Guarded("NBP exchange rate sync", SyncExchangeRates), stoppingToken),
            Loop("KSeF", idle, Guarded("KSeF synchronization", SyncKsef), stoppingToken),
            Loop("KSeF submissions", idle, KsefSubmissionLoop(), stoppingToken),
            Loop("SMS notifications", idle, SmsLoop(), stoppingToken),
            Loop("KSeF lighthouse", idle, Guarded("KSeF lighthouse synchronization", SyncKsefLighthouse), stoppingToken),
            Loop("JPK gateway", idle, JpkGatewayLoop(), stoppingToken)
        ];
        var ended = await Task.WhenAny(loops);
        if (!stoppingToken.IsCancellationRequested)
        {
            // Pętla nie powinna kończyć się przed zatrzymaniem usługi — zatrzymujemy usługę z kodem błędu.
            logger.LogCritical("Operations worker loop ended unexpectedly; stopping the service for restart");
            Environment.ExitCode = 1;
            await ended;
            throw new InvalidOperationException("Pętla usługi Operations zakończyła się przed zatrzymaniem usługi.");
        }
        await Task.WhenAll(loops);
    }

    // Jeden krok pętli zwraca true, gdy wykonał pracę i warto od razu sprawdzić kolejną (bez czekania).
    private async Task Loop(string name, TimeSpan idle, Func<CancellationToken, Task<bool>> step, CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (!await step(stoppingToken)) await Task.Delay(idle, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        logger.LogInformation("Operations loop {Loop} stopped", name);
    }

    private Func<CancellationToken, Task<bool>> Guarded(string name, Func<CancellationToken, Task> work, TimeSpan? maxDelay = null)
    {
        var guard = NewGuard(name, maxDelay);
        return async ct => { await guard.Run(work, ct); return false; };
    }

    private WorkerGuard NewGuard(string name, TimeSpan? maxDelay = null) =>
        new(name, clock, logger, TimeSpan.FromSeconds(30), maxDelay ?? TimeSpan.FromMinutes(15));

    // Kolejka operacji firm, harmonogram kopii i certyfikat serwera — każdy krok z własną granicą błędu.
    // Kolejka ma krótką przerwę po błędzie (najwyżej minuta): API czeka na nią przy pierwszym pliku roku (ADR-073).
    private Func<CancellationToken, Task<bool>> CompanyOperationsLoop(TimeSpan scheduleEvery)
    {
        var tlsGuard = NewGuard("Server TLS reconciliation");
        var scheduleGuard = NewGuard("Backup schedule");
        var queueGuard = NewGuard("Company operations queue", TimeSpan.FromMinutes(1));
        var nextSchedule = DateTimeOffset.MinValue;
        return async ct =>
        {
            var scheduleDue = clock.GetUtcNow() >= nextSchedule;
            await tlsGuard.Run(token => ServerTlsStep(scheduleDue, token), ct);
            if (scheduleDue && await scheduleGuard.Run(async token =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<BackupScheduler>().EnqueueDue(token);
                    await scope.ServiceProvider.GetRequiredService<BackupImportScanner>().Scan(token);
                }, ct))
                nextSchedule = clock.GetUtcNow() + scheduleEvery;
            var processed = false;
            await queueGuard.Run(async token =>
            {
                await using var scope = scopes.CreateAsyncScope();
                processed = await scope.ServiceProvider.GetRequiredService<CompanyOperationExecutor>().RunNext(token);
            }, ct);
            return processed;
        };
    }

    // ADR-074/076: status i UPO wysłanych deklaracji (co JpkGateway:Minutes) oraz wysyłka (co JpkGateway:SubmissionSeconds),
    // z odstępami liczonymi tutaj (bez stanu statycznego w usługach o zakresie żądania).
    private Func<CancellationToken, Task<bool>> JpkGatewayLoop()
    {
        var statusGuard = NewGuard("JPK gateway status");
        var submitGuard = NewGuard("JPK submission");
        DateTimeOffset nextStatus = DateTimeOffset.MinValue, nextSubmit = DateTimeOffset.MinValue;
        return async ct =>
        {
            if (clock.GetUtcNow() >= nextStatus)
                await statusGuard.Run(async token =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<JpkGatewaySyncService>();
                    nextStatus = clock.GetUtcNow() + service.Interval;
                    await service.Run(token);
                }, ct);
            if (clock.GetUtcNow() >= nextSubmit)
                await submitGuard.Run(async token =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<JpkSubmissionService>();
                    nextSubmit = clock.GetUtcNow() + service.Interval;
                    await service.Run(token);
                }, ct);
            return false;
        };
    }

    // ADR-099 §4: wysyłka faktur w osobnej pętli — długie pobieranie z KSeF jej nie wstrzymuje.
    private Func<CancellationToken, Task<bool>> KsefSubmissionLoop()
    {
        var guard = NewGuard("KSeF submissions", TimeSpan.FromMinutes(5));
        var next = DateTimeOffset.MinValue;
        return async ct =>
        {
            if (clock.GetUtcNow() >= next)
                await guard.Run(async token =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<KsefSubmissionService>();
                    next = clock.GetUtcNow() + service.Interval;
                    await service.Run(token);
                }, ct);
            return false;
        };
    }

    // ADR-105: SMS-y o podatkach w osobnej pętli — awaria SMS-fly nie wstrzymuje pozostałych zadań.
    private Func<CancellationToken, Task<bool>> SmsLoop()
    {
        var guard = NewGuard("SMS notifications", TimeSpan.FromMinutes(5));
        var next = DateTimeOffset.MinValue;
        return async ct =>
        {
            if (clock.GetUtcNow() >= next)
                await guard.Run(async token =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<SmsNotificationService>();
                    next = clock.GetUtcNow() + service.Interval;
                    await service.Run(token);
                }, ct);
            return false;
        };
    }

    // ADR-048: kursy NBP w rytmie harmonogramu. Osobna pętla: awaria NBP lub brak migracji nie wstrzymuje zleceń firm.
    private async Task SyncExchangeRates(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.ExchangeRates.ExchangeRateSyncService>().RunIfDue(ct);
        if (result.Ran)
            logger.LogInformation("NBP exchange rates: {Added} added, {Skipped} unchanged, {Conflicts} conflicts, error {ErrorCode}",
                result.Added, result.Skipped, result.Conflicts, result.ErrorCode ?? "none");
    }

    // ADR-055: pobieranie z KSeF w każdym obiegu (tani odczyt harmonogramu w System; „Pobierz teraz” w kilka sekund).
    // Pierwszy obieg publikuje klucz publiczny tokenów, żeby API mogło zapisać token przed pierwszym pobraniem.
    private bool ksefKeyPublished;
    private async Task SyncKsef(CancellationToken ct)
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

    // ADR-068: Latarnia KSeF co kilka minut (tani odczyt stanu w System).
    private async Task SyncKsefLighthouse(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.Integrations.KsefLighthouseSyncService>().RunIfDue(ct);
    }

    private byte[]? tlsVersion;
    private async Task ServerTlsStep(bool scheduleDue, CancellationToken ct)
    {
        // Na jednym komputerze nie ma adresu HTTPS: klient łączy się prywatnym kanałem Windows (ADR-039/091).
        if (OperatingSystem.IsWindows() && PersonalHosting.Target(configuration) is null) tlsVersion = await ReconcileServerTls(tlsVersion, scheduleDue, ct);
    }

    // ADR-047: certyfikat serwera — przy zmianie konfiguracji (rowversion) i w rytmie harmonogramu (odnowienie).
    // Problem z certyfikatem lub brak migracji ADR-047 nie wstrzymuje zleceń firm (osobna granica błędu).
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task<byte[]?> ReconcileServerTls(byte[]? applied, bool scheduleDue, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var system = scope.ServiceProvider.GetRequiredService<Vatowiec.Core.Infrastructure.Persistence.SystemDbContext>();
        var version = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            system.ServerTlsConfigurations.Select(x => x.RowVersion), ct);
        if (version == null || (!scheduleDue && applied != null && version.AsSpan().SequenceEqual(applied))) return applied;
        await scope.ServiceProvider.GetRequiredService<ServerTls.ServerTlsReconciler>().Run(ct);
        return version;
    }
}
