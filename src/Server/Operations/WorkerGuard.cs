using System.Diagnostics;

namespace Vatowiec.Operations;

// Stabilizacja 2: granica błędu jednego procesu roboczego usługi Operations (kursy NBP, KSeF, Latarnia, bramka JPK,
// kolejka operacji firm). Wyjątek nie kończy usługi ani pozostałych procesów; po błędzie przerwa rośnie od firstDelay
// (podwajana do maxDelay), po udanym przebiegu wraca do zera — bez ciasnej pętli ponowień.
// Anulowanie przy zatrzymaniu usługi nie jest błędem i przechodzi dalej (koniec pętli).
// W logu tylko rodzaj wyjątku i miejsce w kodzie VATowca, bez treści: komunikaty SQL i HTTP mogą zawierać szczegóły
// serwera, dane podatników albo adresy z podpisem SAS.
public sealed class WorkerGuard(string name, TimeProvider clock, ILogger logger, TimeSpan firstDelay, TimeSpan maxDelay)
{
    public string Name => name;
    public int Failures { get; private set; }
    public DateTimeOffset NextAttemptAtUtc { get; private set; } = DateTimeOffset.MinValue;
    public bool IsWaiting => clock.GetUtcNow() < NextAttemptAtUtc;

    // true — przebieg zakończony bez wyjątku; false — przerwa po błędzie trwa albo przebieg zakończył się błędem.
    public async Task<bool> Run(Func<CancellationToken, Task> work, CancellationToken stoppingToken)
    {
        if (IsWaiting) return false;
        try
        {
            await work(stoppingToken);
            if (Failures > 0) logger.LogInformation("{Worker} recovered after {Failures} failed attempt(s)", name, Failures);
            Failures = 0;
            NextAttemptAtUtc = DateTimeOffset.MinValue;
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            Failures++;
            var delay = Delay(Failures);
            NextAttemptAtUtc = clock.GetUtcNow() + delay;
            logger.Log(IsExpected(error) ? LogLevel.Warning : LogLevel.Error,
                "{Worker} failed ({ErrorType} at {Location}); attempt {Failures}, next attempt in {Delay}",
                name, Describe(error), Location(error), Failures, delay);
            return false;
        }
    }

    public TimeSpan Delay(int failures)
    {
        var ticks = firstDelay.Ticks * Math.Pow(2, Math.Clamp(failures - 1, 0, 30));
        return ticks >= maxDelay.Ticks ? maxDelay : TimeSpan.FromTicks((long)ticks);
    }

    // Awarie przewidywalne (baza, sieć, usługa zewnętrzna) — ostrzeżenie; pozostałe (błąd danych lub programu) — błąd.
    public static bool IsExpected(Exception error) => error is Microsoft.Data.SqlClient.SqlException
        or Microsoft.EntityFrameworkCore.DbUpdateException or HttpRequestException or TimeoutException or IOException
        or OperationCanceledException or Vatowiec.Core.Infrastructure.Integrations.KsefException
        or Vatowiec.Core.Infrastructure.Integrations.JpkGatewayException
        or Vatowiec.Core.Infrastructure.Integrations.KsefLighthouseException;

    // Rodzaj wyjątku (i wewnętrznego) — bez komunikatu.
    public static string Describe(Exception error) =>
        error.InnerException is { } inner ? $"{error.GetType().Name} <- {inner.GetType().Name}" : error.GetType().Name;

    // Pierwsza metoda VATowca na stosie wyjątku (bez parametrów i ścieżek plików).
    public static string Location(Exception error)
    {
        var frames = new StackTrace(error, false).GetFrames();
        var method = frames.Select(x => x.GetMethod()).FirstOrDefault(x => x?.DeclaringType?.FullName?.StartsWith("Vatowiec", StringComparison.Ordinal) == true)
            ?? frames.Select(x => x.GetMethod()).FirstOrDefault(x => x is not null);
        if (method is null) return "unknown";
        var (type, member) = (method.DeclaringType, method.Name);
        // Typy generowane przez kompilator: maszyna stanów „<Nazwa>d__N.MoveNext” i klasa domknięcia „<>c__DisplayClass”
        // — pokazujemy typ zewnętrzny i nazwę metody źródłowej (także dla wyrażenia lambda „<Nazwa>b__N”).
        while (type is { IsNested: true, Name: var nested } && nested.StartsWith('<'))
        {
            if (member == "MoveNext" && nested.IndexOf('>') is > 1 and var end) member = nested[1..end];
            type = type.DeclaringType;
        }
        if (member.StartsWith('<') && member.IndexOf('>') is > 1 and var close) member = member[1..close];
        return $"{type?.Name}.{member}";
    }
}
