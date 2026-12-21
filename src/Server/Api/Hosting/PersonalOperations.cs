using System.Diagnostics;
using System.Text.Json;

namespace Vatowiec.Api.Hosting;

// ADR-091: na jednym komputerze usługa Operations nie jest usługą Windows, tylko procesem potomnym lokalnego API
// (kopie, zakładanie firm, KSeF, kursy NBP, wysyłka JPK). Dostaje konfigurację pierwszym wierszem standardowego wejścia;
// zamknięcie tego wejścia — także po awarii API — jest dla niej poleceniem zakończenia pracy.
public sealed class PersonalOperations(Dictionary<string, string?> configuration, ILogger logger) : IAsyncDisposable
{
    private readonly CancellationTokenSource stopping = new();
    private Task running = Task.CompletedTask;

    public static string? FindExecutable()
    {
        // ADR-091 §9: Server\Vatowiec.Api.exe i Operations\Vatowiec.Operations.exe obok siebie, wspólne biblioteki w lib\.
        if (Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } server &&
            Path.GetFullPath(Path.Combine(server, "..", "Operations", "Vatowiec.Operations.exe")) is var candidate && File.Exists(candidate))
            return candidate;
#if DEBUG
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
            {
                var built = Path.Combine(directory.FullName, "src", "Server", "Operations", "bin", "Debug", "net10.0", "Vatowiec.Operations.exe");
                return File.Exists(built) ? built : null;
            }
#endif
        return null;
    }

    public void Start()
    {
        if (FindExecutable() is { } executable) running = Task.Run(() => Supervise(executable));
        else logger.LogError("VATowiec Operations executable is missing; background operations are unavailable");
    }

    // Jak menedżer usług Windows w sieci: po nieoczekiwanym zakończeniu ponowny start z rosnącą przerwą, najwyżej 5 minut.
    private async Task Supervise(string executable)
    {
        var delay = TimeSpan.FromSeconds(5);
        while (!stopping.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try { await Run(executable); }
            catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            { logger.LogError("VATowiec Operations could not run ({ErrorType})", error.GetType().Name); }
            if (stopping.IsCancellationRequested) return;
            delay = DateTime.UtcNow - started > TimeSpan.FromMinutes(10) ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 300));
            try { await Task.Delay(delay, stopping.Token); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Run(string executable)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--personal-worker");
        start.Environment["DOTNET_ENVIRONMENT"] = "Personal";
        using var process = Process.Start(start) ?? throw new IOException("Operations not started.");
        // Wyjście jest odczytywane i pomijane (pełny bufor zatrzymałby proces); błędy operacji są w bazie programu.
        process.OutputDataReceived += (_, _) => { }; process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        try
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(configuration));
            await process.StandardInput.FlushAsync();
            await process.WaitForExitAsync(stopping.Token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            try { process.StandardInput.Close(); } catch (IOException) { }
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25)); }
            catch (TimeoutException)
            {
                // Wyłącznie własny proces potomny. Przerwaną operację wznowi następne uruchomienie (etapy i znaczniki baz).
                logger.LogWarning("VATowiec Operations did not stop in time");
                try { process.Kill(); await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception error) when (error is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
            }
        }
    }

    public void RequestStop() { try { stopping.Cancel(); } catch (ObjectDisposedException) { } }
    public async ValueTask DisposeAsync() { RequestStop(); await running; stopping.Dispose(); }
}
