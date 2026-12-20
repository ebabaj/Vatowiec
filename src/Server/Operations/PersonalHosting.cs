using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Operations;

// ADR-091: praca na jednym komputerze. Proces uruchamia lokalne API i podaje konfigurację pierwszym wierszem standardowego
// wejścia. Koniec wejścia (zamknięcie programu albo awaria API) kończy usługę tak samo jak zatrzymanie usługi Windows.
public static class PersonalHosting
{
    public static bool Matches(string[] args) => args is ["--personal-worker"];

    public static HostApplicationBuilder CreateBuilder(TextReader input)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(input.ReadLine() ?? "") ?? [];
        if (values.GetValueOrDefault("Vatowiec:Edition") != PersonalDatabaseTarget.Edition)
            throw new InvalidOperationException("Brak konfiguracji lokalnej instalacji.");
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = PersonalDatabaseTarget.Edition
        });
        // Wyłącznie konfiguracja od lokalnego API — bez plików i zmiennych środowiska instalacji sieciowej.
        ((IConfigurationBuilder)builder.Configuration).Sources.Clear();
        builder.Configuration.AddInMemoryCollection(values);
        builder.Configuration.AddInMemoryCollection([new("Logging:LogLevel:Microsoft.EntityFrameworkCore", "Warning")]);
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(20));
        if (builder.Configuration.GetValue("Operations:Offline", false))
            builder.Services.ConfigureHttpClientDefaults(http => http.AddHttpMessageHandler(() => new OfflineHandler()));
        builder.Services.AddSingleton(input);
        builder.Services.AddHostedService<OwnerWatcher>();
        return builder;
    }

    public static PersonalDatabaseTarget? Target(IConfiguration configuration) =>
        configuration["Vatowiec:Edition"] == PersonalDatabaseTarget.Edition
            ? new PersonalDatabaseTarget(Guid.Parse(configuration["Personal:InstallationId"]!)) : null;

    private sealed class OfflineHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("Próbna instalacja nie łączy się z usługami zewnętrznymi.");
    }

    private sealed class OwnerWatcher(TextReader input, IHostApplicationLifetime lifetime, IServiceScopeFactory scopes, TimeProvider clock,
        ILogger<OwnerWatcher> logger) : IHostedService
    {
        // Rusza przed OperationsWorker (kolejność rejestracji).
        public async Task StartAsync(CancellationToken ct)
        {
            _ = Task.Factory.StartNew(() =>
            {
                try { while (input.ReadLine() is not null) { } } catch (IOException) { }
                lifetime.StopApplication();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            // Jeden wykonawca na instalację (blokada katalogu danych), więc operacja „w toku” przy starcie na pewno została
            // przerwana: nie czekamy na koniec jej dzierżawy (do 2 godzin), przejmuje ją ten proces od ostatniego etapu.
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
                var now = clock.GetUtcNow();
                await system.CompanyOperations.Where(x => x.Status == CompanyOperationStatuses.Running && x.LeaseExpiresAtUtc > now)
                    .ExecuteUpdateAsync(x => x.SetProperty(y => y.LeaseExpiresAtUtc, now.AddSeconds(-1)), ct);
            }
            catch (Microsoft.Data.SqlClient.SqlException error) { logger.LogWarning("Interrupted operations not released (SQL {Number})", error.Number); }
        }
        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
