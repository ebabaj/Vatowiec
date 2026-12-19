using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-057 krok 5: podział list dokumentów na miesiące. From/To — miesiące RRRRMM (włącznie),
// DateKind — data, według której dzielimy: Issue (wystawienia), Operation (operacji gospodarczej;
// brak → data wystawienia), Received (wpływu). Dokumenty bez wybranej daty są w każdym miesiącu, na górze.
public sealed record TablePeriod(string DateKind, int From, int To);

public static class TablePeriods
{
    public const string Issue = "Issue", Operation = "Operation", Received = "Received";
    public static readonly string[] DateKinds = [Issue, Operation, Received];
    public const int MaxMonths = 120;
    // ADR-069 §8: ewidencja VAT dzieli się według miesiąca wiersza (okres VAT), nie daty dokumentu. Osobny rodzaj —
    // nie należy do DateKinds list dokumentów.
    public const string VatPeriod = "VatPeriod";
    // ADR-082 §5: księga przychodów i rozchodów — według miesiąca księgi wpisu.
    public const string KpirPeriod = "KpirPeriod";
    // ADR-085 §5: ewidencja przychodów — według miesiąca ewidencji wpisu.
    public const string RevenuePeriod = "RevenuePeriod";

    public static string KindLabel(string kind) => kind switch
    {
        Issue => "data wystawienia",
        Operation => "data operacji",
        Received => "data wpływu",
        VatPeriod or RevenuePeriod => "miesiąc ewidencji",
        KpirPeriod => "miesiąc księgi",
        _ => kind
    };

    public static bool ValidVat(TablePeriod? period) => period is not null && period.DateKind == VatPeriod &&
        ValidMonth(period.From) && ValidMonth(period.To) && period.From <= period.To && Months(period.From, period.To) <= MaxMonths;

    public static bool ValidMonth(int month) => month / 100 is >= 2000 and <= 9999 && month % 100 is >= 1 and <= 12;

    public static bool Valid(TablePeriod? period) => period == null ||
        DateKinds.Contains(period.DateKind, StringComparer.Ordinal) && ValidMonth(period.From) && ValidMonth(period.To) &&
        period.From <= period.To && Months(period.From, period.To) <= MaxMonths;

    public static int Months(int from, int to) => (to / 100 - from / 100) * 12 + to % 100 - from % 100 + 1;
    public static int Of(DateOnly date) => date.Year * 100 + date.Month;
    public static DateOnly First(int month) => new(month / 100, month % 100, 1);
    public static DateOnly Next(int month) => First(month).AddMonths(1);
    public static int Shift(int month, int delta) => Of(First(month).AddMonths(delta));

    // „grudzień 2026” — mianownik nazwy miesiąca.
    public static string MonthLabel(int month) =>
        CultureInfo.GetCultureInfo("pl-PL").DateTimeFormat.MonthNames[month % 100 - 1] + " " + (month / 100).ToString(CultureInfo.InvariantCulture);

    // Zwarty zapis okresu na pasku nad tabelą (uwaga właściciela 2026-12-12: „11 zamiast listopad”, zakres symbolicznie):
    // „11.2026”, „01–03.2026”, cały rok „2026”, pełne lata „2025–2026”, inaczej „11.2025–02.2026”.
    public static string ShortMonth(int month) =>
        (month % 100).ToString("00", CultureInfo.InvariantCulture) + "." + (month / 100).ToString(CultureInfo.InvariantCulture);

    public static string ShortLabel(int from, int to)
    {
        static string Year(int month) => (month / 100).ToString(CultureInfo.InvariantCulture);
        if (from == to) return ShortMonth(from);
        if (from % 100 == 1 && to % 100 == 12) return from / 100 == to / 100 ? Year(from) : Year(from) + "–" + Year(to);
        if (from / 100 == to / 100) return (from % 100).ToString("00", CultureInfo.InvariantCulture) + "–" + ShortMonth(to);
        return ShortMonth(from) + "–" + ShortMonth(to);
    }

    public static string Label(TablePeriod period) =>
        (period.From == period.To ? MonthLabel(period.From) : MonthLabel(period.From) + " – " + MonthLabel(period.To)) + " · " + KindLabel(period.DateKind);
}
