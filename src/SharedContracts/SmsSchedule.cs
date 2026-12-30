namespace Vatowiec.SharedContracts;

public static class SmsPlanModes
{
    public const string Now = "Now", BeforeDeadline = "BeforeDeadline", At = "At";
}

// ADR-105 §11: kiedy SMS ma wyjść. Jedyne miejsce tych reguł — panel liczy nimi propozycję, a serwer sprawdza to, co dostał. Godziny są polskie (PolishTime).
public static class SmsSchedule
{
    public const int DefaultDays = 2, MaxDays = 30;
    public static readonly TimeOnly DefaultTime = new(9, 0);
    // Zapas na potwierdzenie i przekazanie do SMS-fly; dalej niż rok serwis nie planuje (tu z zapasem na różnicę zegarów).
    public static readonly TimeSpan MinAhead = TimeSpan.FromMinutes(5), MinAheadOnServer = TimeSpan.FromMinutes(1), MaxAhead = TimeSpan.FromDays(360);

    // Dni robocze przed terminem; 0 — w dniu terminu.
    public static DateOnly WorkingDaysBefore(DateOnly deadline, int days)
    {
        while (days > 0) if (PolishHolidays.IsWorkingDay(deadline = deadline.AddDays(-1))) days--;
        return deadline;
    }

    public static (DateTimeOffset? At, string? Problem) Moment(DateOnly day, TimeOnly time, DateTimeOffset now)
    {
        var local = day.ToDateTime(new TimeOnly(time.Hour, time.Minute));
        if (PolishTime.IsAmbiguous(local)) return (null, $"Godziny {time:HH:mm} dnia {day:dd.MM.yyyy} nie da się ustalić, bo wtedy zmienia się czas. Wybierz inną.");
        var at = PolishTime.FromLocal(local).ToUniversalTime();
        return Problem(at, now, MinAhead) is { } problem ? (null, problem) : (at, null);
    }

    public static string? Problem(DateTimeOffset at, DateTimeOffset now, TimeSpan ahead) =>
        at < now + ahead ? $"{PolishTime.Local(at):dd.MM.yyyy HH:mm} już minęło albo zaraz minie. Wybierz późniejszą chwilę albo „Wyślij teraz”."
        : at > now + MaxAhead ? "SMS można zaplanować najwyżej na rok naprzód."
        : at.Ticks % TimeSpan.TicksPerMinute != 0 ? "Podaj pełną minutę wysłania." : null;
}
