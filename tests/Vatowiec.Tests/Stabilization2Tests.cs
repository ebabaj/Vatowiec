using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Operations;

namespace Vatowiec.Tests;

// Stabilizacja 2 (docs/stabilizacja-etap-2.md): odporność usługi Operations i integracji na awarie —
// granica błędu procesu roboczego, izolacja pętli, uszkodzone odpowiedzi KSeF, odrzucenie zapytania przez bramkę MF.
// Wyłącznie atrapy, bez sieci i bez bazy.
public sealed class Stabilization2Tests
{
    private static readonly DateTimeOffset Start = new(2099, 5, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task WorkerGuard_WaitsWithBackoffAfterFailure_AndRecovers()
    {
        var clock = new Clock { Now = Start };
        var log = new TestLog();
        var guard = new WorkerGuard("Test worker", clock, log, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(15));
        var calls = 0;

        Assert.False(await guard.Run(_ => { calls++; throw new InvalidOperationException("tajne dane podatnika"); }, default));
        Assert.Equal((1, 1), (calls, guard.Failures));
        Assert.Equal(Start.AddSeconds(30), guard.NextAttemptAtUtc);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("InvalidOperationException", entry.Text);
        Assert.Contains("Stabilization2Tests", entry.Text); // miejsce w kodzie VATowca
        Assert.DoesNotContain("tajne", entry.Text); // bez treści wyjątku (mogą być dane podatnika)

        // W czasie przerwy praca nie jest wywoływana (bez ciasnej pętli ponowień).
        clock.Now = Start.AddSeconds(29);
        Assert.False(await guard.Run(_ => { calls++; return Task.CompletedTask; }, default));
        Assert.Equal(1, calls);

        // Kolejny błąd przewidywalny (sieć) — ostrzeżenie i dwukrotnie dłuższa przerwa.
        clock.Now = Start.AddSeconds(30);
        Assert.False(await guard.Run(_ => throw new HttpRequestException(), default));
        Assert.Equal((2, Start.AddSeconds(90)), (guard.Failures, guard.NextAttemptAtUtc));
        Assert.Equal(LogLevel.Warning, log.Entries[^1].Level);

        clock.Now = Start.AddMinutes(2);
        Assert.True(await guard.Run(_ => { calls++; return Task.CompletedTask; }, default));
        Assert.Equal((2, 0, false), (calls, guard.Failures, guard.IsWaiting));
        Assert.Contains("recovered", log.Entries[^1].Text);

        Assert.Equal([30, 60, 120, 240, 480, 900, 900], Enumerable.Range(1, 7).Select(x => (int)guard.Delay(x).TotalSeconds));
    }

    [Fact]
    public async Task WorkerGuard_StopRethrows_ButTimeoutIsAFailure()
    {
        var clock = new Clock { Now = Start };
        var guard = new WorkerGuard("Test worker", clock, new TestLog(), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1));
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();
        // Zatrzymanie usługi — wyjątek przechodzi dalej i nie jest liczony jako awaria.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => guard.Run(ct => Task.FromCanceled(ct), stopping.Token));
        Assert.Equal(0, guard.Failures);
        // Przekroczenie czasu (anulowanie innym tokenem) — awaria z przerwą, usługa działa dalej.
        Assert.False(await guard.Run(_ => throw new TaskCanceledException(), default));
        Assert.Equal(1, guard.Failures);
    }

    // Scenariusze 17 i 18: błąd jednego procesu roboczego nie zatrzymuje pozostałych; zatrzymanie usługi kończy
    // wszystkie pętle bez błędów i bez ponowień. Kontener bez usług — każdy krok kończy się wyjątkiem.
    [Fact]
    public async Task OperationsWorker_KeepsEveryLoopRunningAfterFailures_AndStopsGracefully()
    {
        var log = new TestLog();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Operations:PollSeconds"] = "1" }).Build();
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var worker = new OperationsWorker(provider.GetRequiredService<IServiceScopeFactory>(), configuration, TimeProvider.System, log);
        string[] workers = ["Backup schedule", "Company operations queue", "NBP exchange rate sync", "KSeF synchronization",
            "KSeF lighthouse synchronization", "JPK gateway status", "JPK submission", "KSeF submissions", "SMS notifications"];
        if (OperatingSystem.IsWindows()) workers = [.. workers, "Server TLS reconciliation"];

        await worker.StartAsync(default);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && !workers.All(name => log.Entries.Any(x => x.Text.StartsWith(name + " failed", StringComparison.Ordinal))))
            await Task.Delay(50);
        Assert.All(workers, name => Assert.Contains(log.Entries, x => x.Text.StartsWith(name + " failed", StringComparison.Ordinal)));
        Assert.False(worker.ExecuteTask!.IsCompleted); // usługa działa dalej mimo awarii wszystkich kroków

        var failures = log.Entries.Count(x => x.Text.Contains(" failed (", StringComparison.Ordinal));
        await worker.StopAsync(default);
        await worker.ExecuteTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(TaskStatus.RanToCompletion, worker.ExecuteTask.Status);
        Assert.Equal(7, log.Entries.Count(x => x.Text.StartsWith("Operations loop ", StringComparison.Ordinal) && x.Text.EndsWith(" stopped", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Entries, x => x.Level == LogLevel.Critical);
        // Przerwa po błędzie (30 s) — w czasie testu żaden krok nie był ponawiany w kółko.
        Assert.Equal(workers.Length, failures);
    }

    // Scenariusz 1: uszkodzona paczka (nie ZIP) — zgłoszony błąd paczki, nie nieobsłużony wyjątek.
    [Fact]
    public async Task KsefClient_CorruptZipIsAPackageError()
    {
        var mf = new KsefTests.FakeKsef { PlainOverride = Encoding.ASCII.GetBytes("to nie jest archiwum zip, tylko zwykły tekst") };
        mf.Invoices.Add((KsefTests.Metadata("5555555555-20990105-0123456789AB-01", "FV 1/2099"), "<Faktura>1</Faktura>"u8.ToArray()));
        await using var provider = KsefTests.Services(mf);
        var client = provider.GetRequiredService<IKsefClient>();
        var session = await client.Authenticate(KsefEnvironments.Test, KsefTests.CompanyNip, "token-fikcyjny", default);
        var error = await Assert.ThrowsAsync<KsefException>(() => client.Export(session, KsefRoles.Seller, Start.AddDays(-3), null, default));
        Assert.Equal(("ksef_package_invalid", true), (error.Code, error.Retryable));
    }

    [Fact]
    public async Task KsefClient_UndecryptablePartIsAPackageError()
    {
        var mf = new KsefTests.FakeKsef { PartOverride = [1, 2, 3, 4, 5] };
        mf.Invoices.Add((KsefTests.Metadata("5555555555-20990105-0123456789AB-01", "FV 1/2099"), "<Faktura>1</Faktura>"u8.ToArray()));
        await using var provider = KsefTests.Services(mf);
        var client = provider.GetRequiredService<IKsefClient>();
        var session = await client.Authenticate(KsefEnvironments.Test, KsefTests.CompanyNip, "token-fikcyjny", default);
        var error = await Assert.ThrowsAsync<KsefException>(() => client.Export(session, KsefRoles.Seller, Start.AddDays(-3), null, default));
        Assert.Equal("ksef_package_decrypt", error.Code);
    }

    // Scenariusz 2: odpowiedź KSeF bez wymaganych pól albo nie w formacie JSON.
    [Theory]
    [InlineData("/v2/auth/token/redeem", "{}")]
    [InlineData("/v2/auth/token/redeem", """{"accessToken":{"token":17}}""")]
    [InlineData("/v2/auth/challenge", """{"challenge":"X"}""")]
    [InlineData("/v2/auth/challenge", "<html>przerwa techniczna</html>")]
    public async Task KsefClient_MalformedResponseIsAResponseError(string path, string body)
    {
        var mf = new KsefTests.FakeKsef
        {
            Override = p => p == path ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") } : null
        };
        await using var provider = KsefTests.Services(mf);
        var error = await Assert.ThrowsAsync<KsefException>(() => provider.GetRequiredService<IKsefClient>().Authenticate(KsefEnvironments.Test, KsefTests.CompanyNip, "token-fikcyjny", default));
        Assert.Equal("ksef_response", error.Code);
    }

    [Fact]
    public void KsefSync_FailureMapsEveryErrorToACodeWithoutExceptionText()
    {
        Assert.Equal("ksef_auth_450", KsefSyncService.Failure(new KsefException("ksef_auth_450", "Token poza okresem ważności")).Code);
        Assert.Equal("ksef_network", KsefSyncService.Failure(new HttpRequestException("host.mf")).Code);
        Assert.Equal("ksef_timeout", KsefSyncService.Failure(new TaskCanceledException()).Code);
        Assert.Equal("ksef_package_invalid", KsefSyncService.Failure(new InvalidDataException()).Code);
        Assert.Equal("ksef_package_decrypt", KsefSyncService.Failure(new CryptographicException()).Code);
        Assert.Equal("ksef_response_invalid", KsefSyncService.Failure(new JsonException()).Code);
        var unexpected = KsefSyncService.Failure(new InvalidOperationException("C:\\ścieżka\\serwera i dane"));
        Assert.Equal("ksef_unexpected", unexpected.Code);
        Assert.DoesNotContain("ścieżka", unexpected.Text);
        Assert.Contains("InvalidOperationException", unexpected.Text);
    }

    [Fact]
    public void CompanyOperation_UnexpectedErrorsHaveStableCodes()
    {
        Assert.Equal("operation_data_invalid", CompanyOperationExecutor.UnexpectedCode(new JsonException()));
        Assert.Equal("operation_data_invalid", CompanyOperationExecutor.UnexpectedCode(new InvalidDataException()));
        Assert.Equal("operation_crypto_failed", CompanyOperationExecutor.UnexpectedCode(new CryptographicException()));
        Assert.Equal("operation_unexpected_error", CompanyOperationExecutor.UnexpectedCode(new NullReferenceException()));
    }

    // Scenariusz 6: uszkodzony manifest kopii — błąd operacji do wyjaśnienia, nie awaria usługi.
    [Fact]
    public async Task BackupManifest_CorruptJsonIsAnOperationFailure()
    {
        var path = Path.Combine(Path.GetTempPath(), "VatowiecStab2_" + Guid.NewGuid().ToString("N") + ".manifest.json");
        try
        {
            await File.WriteAllTextAsync(path, "{ \"CompanyId\": ");
            var error = await Assert.ThrowsAsync<OperationFailure>(() => CompanyOperationExecutor.ReadManifest(path, default));
            Assert.Equal(("backup_manifest_invalid", true), (error.Code, error.Reconcile));
        }
        finally { File.Delete(path); }
    }

    // Scenariusz 3: bramka odrzuca zapytanie o jeden numer (HTTP 400) — błąd tego dokumentu, nie niedostępność bramki.
    [Fact]
    public async Task JpkGatewayStatus_400IsRejectionOfThisReference_5xxAndTimeoutAreUnavailability()
    {
        var rejecting = new JpkGatewayClient(new ProductionRegistryTests.Factory(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        { Content = new StringContent("""{"Message":"Nieprawidłowy numer referencyjny"}""") }));
        var rejected = await Assert.ThrowsAsync<JpkGatewayRejectedException>(() => rejecting.Status(JpkGatewayEnvironments.Production, "abc", default));
        Assert.Contains("HTTP 400", rejected.Message);
        Assert.Contains("Nieprawidłowy numer referencyjny", rejected.Message);

        var failing = new JpkGatewayClient(new ProductionRegistryTests.Factory(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        await Assert.ThrowsAsync<JpkGatewayException>(() => failing.Status(JpkGatewayEnvironments.Production, "abc", default));
        var timeout = new JpkGatewayClient(new ProductionRegistryTests.Factory(_ => throw new TaskCanceledException()));
        await Assert.ThrowsAsync<JpkGatewayException>(() => timeout.Status(JpkGatewayEnvironments.Production, "abc", default));
    }

    // Lighthouse: korzeń odpowiedzi inny niż obiekt — błąd Latarni (zapisany), nie nieobsłużony wyjątek.
    [Theory]
    [InlineData("[]")]
    [InlineData("\"FAILURE\"")]
    public async Task KsefLighthouseClient_NonObjectRootIsALighthouseError(string body)
    {
        using var odd = new DataPortTests.Stub(_ => new(HttpStatusCode.OK) { Content = new StringContent(body) });
        await Assert.ThrowsAsync<KsefLighthouseException>(() => new KsefLighthouseClient(new DataPortTests.FreshFactory(odd)).Fetch(KsefLighthouseEnvironments.Production, default));
    }

    // Przegląd §5.1 A9/A10: kod błędu bez tekstu w kliencie — opis z serwera; bez opisu — neutralny tekst (nie „kartoteka
    // kontrahentów”, nie „pozycja już istnieje”); błąd 500 — nigdy treść odpowiedzi serwera.
    [Theory]
    [InlineData(409, """{"code":"vat_entry_stale","message":"Wiersz ewidencji zmienił się. Odśwież rejestr."}""", "Wiersz ewidencji zmienił się. Odśwież rejestr.")]
    [InlineData(400, """{"code":"vat_register_period","message":"Nieprawidłowy miesiąc."}""", "Nieprawidłowy miesiąc.")]
    [InlineData(403, "", "Brak uprawnień do tej operacji w wybranej firmie.")]
    [InlineData(409, "", "Dane zmieniły się albo operacja koliduje z innym zapisem. Odśwież widok i sprawdź stan przed ponowieniem.")]
    [InlineData(500, """{"code":"x","message":"System.InvalidOperationException w C:\\serwer"}""", "API nie może wykonać operacji. Spróbuj ponownie.")]
    [InlineData(401, """{"code":"session","message":"tekst serwera"}""", "Sesja wygasła lub została unieważniona. Zaloguj się ponownie.")]
    public async Task ApiClient_UsesServerMessageForUnknownCodes_AndNeutralFallbacks(int status, string body, string expected)
    {
        using var client = new Vatowiec.Desktop.Services.VatowiecApiClient(new HttpClient(new Reply(_ =>
            new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }))
        { BaseAddress = new("https://localhost") });
        var error = await Assert.ThrowsAsync<Vatowiec.Desktop.Services.ApiException>(() => client.Currencies(Guid.NewGuid()));
        Assert.Equal((status, expected), (error.StatusCode, error.Message));
    }

    // Scenariusz 13 i pkt 4.3: odświeżanie postępu w tle — przejściowe błędy (przekroczony czas, nieczytelna odpowiedź)
    // są ponawiane z rosnącą przerwą i opisane, po powrocie połączenia odświeżanie działa dalej.
    [Fact]
    public async Task BackgroundPolling_RetriesTransientErrorsWithBackoff_AndReportsRecovery()
    {
        var messages = new List<string>();
        var delays = new List<TimeSpan>();
        var steps = 0;
        var running = true;
        await Vatowiec.Desktop.ViewModels.BackgroundPolling.Run(() => false, () => running, TimeSpan.FromSeconds(3), () =>
        {
            steps++;
            if (steps == 1) throw new TaskCanceledException();
            if (steps == 2) throw new JsonException();
            if (steps == 4) running = false;
            return Task.CompletedTask;
        }, messages.Add, "test", delay: d => { delays.Add(d); return Task.CompletedTask; });
        Assert.Equal(4, steps);
        Assert.Equal([3, 6, 12, 3], delays.Select(x => (int)x.TotalSeconds));
        Assert.Contains("nie odpowiedział", messages[0]);
        Assert.Contains("nieczytelną", messages[1]);
        Assert.Contains("wróciło", messages[2]);
    }

    [Fact]
    public async Task BackgroundPolling_StopsWithMessage_OnSessionLossPermanentErrorAndExhaustedRetries()
    {
        static Task NoDelay(TimeSpan _) => Task.CompletedTask;
        var messages = new List<string>();
        var lost = 0;
        await Vatowiec.Desktop.ViewModels.BackgroundPolling.Run(() => false, () => true, TimeSpan.FromSeconds(3),
            () => throw new Vatowiec.Desktop.Services.ApiException(401, "Sesja wygasła."), messages.Add, "test", () => lost++, NoDelay);
        Assert.Equal(1, lost);
        Assert.Contains("Sesja wygasła", Assert.Single(messages));

        messages.Clear();
        await Vatowiec.Desktop.ViewModels.BackgroundPolling.Run(() => false, () => true, TimeSpan.FromSeconds(3),
            () => throw new Vatowiec.Desktop.Services.ApiException(403, "Brak prawa do dokumentów."), messages.Add, "test", delay: NoDelay);
        Assert.Contains("Brak prawa do dokumentów", Assert.Single(messages));

        messages.Clear();
        var calls = 0;
        await Vatowiec.Desktop.ViewModels.BackgroundPolling.Run(() => false, () => true, TimeSpan.FromSeconds(3),
            () => { calls++; throw new HttpRequestException(); }, messages.Add, "test", delay: NoDelay);
        Assert.Equal(Vatowiec.Desktop.ViewModels.BackgroundPolling.MaxFailures, calls);
        Assert.Contains("po 5 próbach", messages[^1]);

        // Zamknięcie ekranu w trakcie żądania — koniec bez komunikatu (żaden błąd nie trafia do zamkniętego ekranu).
        messages.Clear();
        var closed = false;
        await Vatowiec.Desktop.ViewModels.BackgroundPolling.Run(() => closed, () => true, TimeSpan.FromSeconds(3),
            () => { closed = true; throw new ObjectDisposedException("api"); }, messages.Add, "test", delay: NoDelay);
        Assert.Empty(messages);
        Assert.Equal(TimeSpan.FromSeconds(60), Vatowiec.Desktop.ViewModels.BackgroundPolling.Delay(TimeSpan.FromSeconds(3), 9));
    }

    private sealed class Reply(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }

    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class TestLog : ILogger<OperationsWorker>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Text)> entries = new();
        public IReadOnlyList<(LogLevel Level, string Text)> Entries => [.. entries];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
