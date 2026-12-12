namespace Vatowiec.SharedContracts;

// Czas urzędowy w Polsce (Europe/Warsaw: CET/CEST) — jedyne miejsce wyboru strefy (stabilizacja 3). Niezależny od strefy
// komputera, na którym działa serwer albo klient: chwila (DateTimeOffset, zwykle UTC z TimeProvider) zamieniana jest
// na polski czas lokalny albo dzień kalendarzowy w Polsce. Daty dokumentów (DateOnly) nie mają godziny ani strefy
// i nie przechodzą przez tę klasę; znacznik ze źródła zewnętrznego z przesunięciem UTC to chwila, bez niego — według
// zasad danego formatu (ADR-069 §7.10: czas polski tylko tam, gdzie tak ustalono).
public static class PolishTime
{
    public const string IanaId = "Europe/Warsaw", WindowsId = "Central European Standard Time";

    // Linux/macOS i Windows z ICU znają identyfikator IANA; Windows bez ICU (tryb NLS) — tylko identyfikator Windows.
    public static TimeZoneInfo Zone { get; } = Find();

    private static TimeZoneInfo Find()
    {
        foreach (var id in OperatingSystem.IsWindows() ? new[] { WindowsId, IanaId } : [IanaId, WindowsId])
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        throw new TimeZoneNotFoundException("Brak strefy czasowej Polski (Europe/Warsaw) w systemie.");
    }

    // Chwila jako czas lokalny w Polsce (z przesunięciem +01:00 albo +02:00).
    public static DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    // Dzień kalendarzowy w Polsce, w którym wypada chwila (np. „dziś” kartoteki, data otrzymania z KSeF).
    public static DateOnly Date(DateTimeOffset instant) => DateOnly.FromDateTime(Local(instant).DateTime);

    public static DateOnly Today(TimeProvider clock) => Date(clock.GetUtcNow());

    // Czas lokalny w Polsce bez przesunięcia (wpis użytkownika, sama data) jako chwila z polskim przesunięciem.
    // Godzina nieistniejąca albo podwójna (zmiana czasu) nie jest jednoznaczna — wywołujący musi ją odrzucić (IsAmbiguous).
    public static DateTimeOffset FromLocal(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone.GetUtcOffset(local));

    public static bool IsAmbiguous(DateTime local) => Zone.IsInvalidTime(local) || Zone.IsAmbiguousTime(local);

    // Północ dnia w Polsce jako chwila UTC.
    public static DateTimeOffset StartOfDay(DateOnly day) => FromLocal(day.ToDateTime(TimeOnly.MinValue)).ToUniversalTime();
}
