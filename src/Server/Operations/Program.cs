using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.ExchangeRates;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Registries;

namespace Vatowiec.Operations;

// ADR-044: VATowiec Operations Worker. Działa jako usługa Windows albo w konsoli (dotnet run).
// Używa własnych połączeń z prawami tworzenia baz i migracji; zwykłe API ich nie otrzymuje.
public static class OperationsProgram
{
    public static async Task Main(string[] args)
    {
        if (ServerTls.ServerTlsCommand.Matches(args))
        {
            // ADR-047: lokalna komenda administracyjna zamiast uruchomienia usługi.
            // Konfiguracja jak usługi: appsettings z katalogu programu, niezależnie od bieżącego katalogu konsoli.
            var commandHost = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                Args = [],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            });
            Environment.ExitCode = OperatingSystem.IsWindows() ? await ServerTls.ServerTlsCommand.Run(args, commandHost.Configuration) : 5;
            return;
        }
        var local = PersonalHosting.Matches(args); // ADR-091: praca na jednym komputerze
        var builder = local ? PersonalHosting.CreateBuilder(Console.In) : Host.CreateApplicationBuilder(args);
        if (!local) builder.Services.AddWindowsService(options => options.ServiceName = "VATowiec Operations");

        var systemConnection = builder.Configuration.GetConnectionString("VatowiecSystem");
        DatabaseConnectionPolicy.ValidateSystem(systemConnection, builder.Environment.IsDevelopment(), personal: PersonalHosting.Target(builder.Configuration));
        if (string.IsNullOrWhiteSpace(systemConnection))
            throw new InvalidOperationException("Brak ConnectionStrings:VatowiecSystem dla procesu operacji technicznych.");

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddDbContext<SystemDbContext>(options => options.UseSqlServer(systemConnection));
        builder.Services.AddSingleton(new OperationsWorkerIdentity($"{Environment.MachineName}/{Environment.ProcessId}"));
        builder.Services.AddSingleton<OperationsConnections>();
        builder.Services.AddSingleton<BackupStorage>();
        builder.Services.AddScoped<Vatowiec.Core.Infrastructure.Operations.CompanyBackupService>();
        builder.Services.AddScoped<BackupScheduler>();
        builder.Services.AddScoped<BackupImportScanner>();
        builder.Services.AddScoped<CompanyOperationExecutor>();
        // ADR-048: codzienne pobieranie kursów NBP do wspólnej bazy System (czas polski).
        builder.Services.AddNbpClient();
        builder.Services.AddSingleton(new ExchangeRateScheduleOptions(
            DailyHour: Math.Clamp(builder.Configuration.GetValue("Operations:ExchangeRates:DailyHour", 13), 0, 23),
            LastHour: Math.Clamp(builder.Configuration.GetValue("Operations:ExchangeRates:LastHour", 16), 0, 23)));
        builder.Services.AddScoped(provider => new ExchangeRateSyncService(provider.GetRequiredService<SystemDbContext>(),
            provider.GetRequiredService<INbpClient>(), provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ExchangeRateScheduleOptions>()));
        // ADR-055: pobieranie faktur z KSeF do skrzynki firmy; klucz tokenów tylko w tej usłudze.
        builder.Services.AddKsef();
        builder.Services.AddKsefLighthouse(); // ADR-068: Latarnia KSeF (MF)
        builder.Services.AddJpkGateway(); // ADR-074: status wysyłki i UPO z bramki JPK (MF)
        builder.Services.AddScoped<JpkGatewaySyncService>();
        builder.Services.AddScoped<JpkSubmissionService>(); // ADR-076: wysyłka deklaracji
        builder.Services.AddSingleton<KsefTokenKeyStore>();
        builder.Services.AddScoped<KsefSyncService>();
        builder.Services.AddScoped<KsefSubmissionService>(); // ADR-099 §4: wysyłka faktur
        builder.Services.AddSmsFly(); // ADR-105: SMS-y o podatkach
        builder.Services.AddScoped<SmsNotificationService>();
        if (OperatingSystem.IsWindows() && !local)
        {
            builder.Services.AddSingleton(Vatowiec.Core.Infrastructure.ServerTls.ServerTlsPaths.From(builder.Configuration));
            builder.Services.AddSingleton<ServerTls.ServerTlsStore>();
            builder.Services.AddScoped<ServerTls.ServerTlsReconciler>();
        }
        // Stabilizacja 2: błędy procesów roboczych obsługują granice w OperationsWorker (WorkerGuard). Gdyby mimo to
        // zakończyła się pętla usługi, zatrzymujemy usługę (z kodem błędu) zamiast udawać, że działa — menedżer usług
        // Windows może ją wtedy uruchomić ponownie. Nie zmieniaj na Ignore.
        builder.Services.Configure<HostOptions>(options => options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.StopHost);
        builder.Services.AddHostedService<OperationsWorker>();

        await builder.Build().RunAsync();
    }
}
