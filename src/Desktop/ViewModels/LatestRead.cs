namespace Vatowiec.Desktop.ViewModels;

// Odczyt listy według wyboru użytkownika (okres, widok, właściciel, filtry). Okno pomija działanie rozpoczęte w trakcie innego, więc zmiana
// miesiąca podczas odczytu zostawiała nowy miesiąc nad wierszami poprzedniego. Tutaj odczyt powtarza się, aż pokaże to, co jest wybrane,
// a odczyt pominięty z powodu innego działania czeka na jego koniec, choćby trwało długo — inaczej zostałby nowy wybór nad starymi wierszami.
// Czekanie kończy abandoned: zamknięte okno albo inna firma. Nieudanego odczytu nie ponawiamy — błąd pokazuje okno.
public sealed class LatestRead(Func<Func<Task>, Task> run, Func<object?> criteria, Func<Task> read, Func<bool>? abandoned = null, Func<TimeSpan, Task>? delay = null)
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(50), LongStep = TimeSpan.FromMilliseconds(500);
    private const int QuickSteps = 1200; // minuta, potem rzadziej
    private object? shown;
    private bool waiting;

    public async Task Run()
    {
        if (await Try() || waiting) return;
        waiting = true;
        try
        {
            for (var i = 0; ; i++)
            {
                await (delay ?? Task.Delay)(i < QuickSteps ? Step : LongStep);
                if (abandoned?.Invoke() == true) return;
                if (shown is not null && Equals(shown, criteria()) || await Try()) return;
            }
        }
        finally { waiting = false; }
    }

    // Czy odczyt się rozpoczął (false — okno było zajęte).
    private async Task<bool> Try()
    {
        var started = false;
        await run(async () =>
        {
            started = true;
            object? asked;
            do
            {
                shown = null;
                asked = criteria();
                await read();
            }
            while (!Equals(asked, criteria()));
            shown = asked;
        });
        return started;
    }
}
