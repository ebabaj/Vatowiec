using System.Text.Json;
using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// Stabilizacja 2 (pkt 4.3): odświeżanie postępu w tle (pobieranie z KSeF i FakturaXL, uzupełnianie z GUS).
// Każdy błąd jest rozpoznany i opisany — odpytywanie nie kończy się po cichu, a ekran nie zostaje w stanie „trwa…”
// bez informacji. Błąd przejściowy (sieć, przekroczony czas, nieczytelna odpowiedź, 5xx) — ponowienie z rosnącą
// przerwą, po MaxFailures próbach koniec z komunikatem; wygasła sesja i brak uprawnień — koniec od razu (bez
// automatycznego logowania, ADR-054). Zamknięcie ekranu albo koniec operacji kończy odpytywanie bez komunikatu.
// Zlecona operacja na serwerze trwa dalej niezależnie od odpytywania — stan pokazuje ponowne odświeżenie widoku.
public static class BackgroundPolling
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(60);

    public static async Task Run(Func<bool> closed, Func<bool> running, TimeSpan interval, Func<Task> step, Action<string> report, string what,
        Action? sessionLost = null, Func<TimeSpan, Task>? delay = null)
    {
        delay ??= Task.Delay;
        var failures = 0;
        while (!closed() && running())
        {
            await delay(Delay(interval, failures));
            if (closed()) return;
            try
            {
                await step();
                if (failures > 0) report($"Połączenie z serwerem wróciło — odświeżanie ({what}) działa dalej.");
                failures = 0;
            }
            catch (Exception) when (closed()) { return; } // ekran zamknięty (albo sesja zakończona) w trakcie
            catch (ApiException error) when (error.StatusCode == 401)
            {
                report($"Sesja wygasła lub została unieważniona — odświeżanie ({what}) zatrzymane. Zaloguj się ponownie; " +
                    "zlecona operacja na serwerze trwa dalej.");
                sessionLost?.Invoke();
                return;
            }
            catch (Exception error) when (IsTransient(error) && ++failures < MaxFailures)
            {
                report($"Nie udało się odświeżyć stanu ({what}): {Reason(error)} Ponowię za {Delay(interval, failures).TotalSeconds:0} s.");
            }
            catch (Exception error)
            {
                report(Stopped(error, what));
                return;
            }
        }
    }

    public static TimeSpan Delay(TimeSpan interval, int failures)
    {
        if (failures == 0) return interval;
        var seconds = interval.TotalSeconds * Math.Pow(2, Math.Min(failures, 10));
        return seconds >= MaxDelay.TotalSeconds ? MaxDelay : TimeSpan.FromSeconds(seconds);
    }

    // Błędy, po których warto spróbować ponownie: połączenie, czas, odpowiedź nieczytelna, chwilowa niedostępność API.
    public static bool IsTransient(Exception error) => error is HttpRequestException or TimeoutException or OperationCanceledException
        or JsonException or IOException || error is ApiException { StatusCode: >= 500 or 429 };

    private static string Reason(Exception error) => error switch
    {
        ApiException api => api.Message,
        OperationCanceledException or TimeoutException => "serwer nie odpowiedział w oczekiwanym czasie.",
        JsonException => "serwer zwrócił nieczytelną odpowiedź.",
        _ => "brak połączenia z serwerem."
    };

    public static string Stopped(Exception error, string what) => error switch
    {
        ApiException { StatusCode: 403 } api => $"Odświeżanie ({what}) zatrzymane: {api.Message}",
        _ when IsTransient(error) => $"Nie udało się odświeżyć stanu ({what}) po {MaxFailures} próbach — {Reason(error)} " +
            "Operacja na serwerze może trwać dalej; odśwież widok, gdy połączenie wróci.",
        ApiException api => $"Odświeżanie ({what}) zatrzymane: {api.Message} Operacja na serwerze może trwać dalej; odśwież widok.",
        _ => $"Odświeżanie ({what}) zatrzymane z powodu nieoczekiwanego błędu ({error.GetType().Name}). " +
            "Operacja na serwerze może trwać dalej; odśwież widok."
    };
}
