namespace Vatowiec.SharedContracts;

// ADR-100 §2: dni ustawowo wolne od pracy — jedyne miejsce w programie. Ustawa z 18.01.1951 r. o dniach wolnych od pracy, art. 1;
// Wigilia od 2025 r. (Dz.U. 2024 poz. 1965). Daty ruchome z Wielkanocy, więc lista nie kończy się na żadnym roku.
// Obliczenie Wielkanocy i listę świąt sprawdzono z programem eLiczydło (MIT) — licenses/THIRD-PARTY-NOTICES.md.
public static class PolishHolidays
{
    // Algorytm Meeusa/Butchera dla kalendarza gregoriańskiego.
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        var n = h + l - 7 * m + 114;
        return new(year, n / 31, n % 31 + 1);
    }

    public static bool IsHoliday(DateOnly day) => (day.Month, day.Day) switch
    {
        (1, 1) or (5, 1) or (5, 3) or (8, 15) or (11, 1) or (11, 11) or (12, 25) or (12, 26) => true,
        (1, 6) => day.Year >= 2011,
        (12, 24) => day.Year >= 2025,
        _ => (day.DayNumber - Easter(day.Year).DayNumber) is 0 or 1 or 49 or 60
    };

    public static bool IsWorkingDay(DateOnly day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(day);

    // Termin, który wypada w sobotę albo dzień wolny, kończy się następnego dnia po dniach wolnych (Ordynacja podatkowa art. 12 § 5).
    public static DateOnly NextWorkingDay(DateOnly day)
    {
        while (!IsWorkingDay(day)) day = day.AddDays(1);
        return day;
    }
}
