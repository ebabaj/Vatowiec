using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-084 §11.9: przychody firmy w roku wobec limitu ksiąg rachunkowych, a przy ryczałcie — także limitu ryczałtu. Limit w euro podaje zestaw reguł roku, a kurs
// jest średnim kursem NBP z pierwszego dnia roboczego października tego roku (art. 24a ust. 6 ustawy o PIT, art. 3 ust. 3 ustawy o rachunkowości, art. 4 ust. 2 ustawy
// o ryczałcie). To tylko informacja: o obowiązku decydują przychody w rozumieniu tych ustaw, a nie suma z programu.
public static class TurnoverLimits
{
    private const decimal Near = 80; // od tylu procent informacja staje się ostrzeżeniem
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static DateOnly RateDay(int year) => PolishHolidays.NextWorkingDay(new(year, 10, 1));

    // exact — kurs z października tego roku, earlier — z poprzedniego października (tylko do wielkości orientacyjnej).
    public static TurnoverLimit Build(string kind, int year, decimal revenue, TaxRuleSet? rules, PublishedRate? exact, PublishedRate? earlier, DateOnly today)
    {
        var books = kind == TurnoverLimitKinds.Books;
        var name = books ? "Limit ksiąg rachunkowych" : "Limit ryczałtu";
        var parameter = books ? TaxRuleNames.BooksLimit : TaxRuleNames.LumpSumLimit;
        var head = $"{name} na {year + 1} r.: przychody firmy w {year} r. — {Money(revenue)}";
        var hint = (books
            ? "Kwotę w euro określa art. 2 ust. 1 pkt 2 ustawy o rachunkowości, a obowiązek prowadzenia ksiąg — art. 24a ust. 4 ustawy o PIT: przychody w rozumieniu art. 14 za poprzedni rok równe limitowi albo wyższe. Ustawa o rachunkowości liczy go od przychodów netto ze sprzedaży."
            : "Art. 6 ust. 4 ustawy o ryczałcie: przychody z działalności w poprzednim roku (w spółce — wszystkich wspólników razem) nie mogą przekroczyć limitu.")
            + " Program bierze przychody tej firmy z księgi i ewidencji przychodów, więc to przybliżenie: nie zna przychodów z innej działalności wspólników ani różnic między tymi definicjami.";
        if (rules?.Constant(parameter) is not { } euro)
            return new(kind, year + 1, revenue, null, null, null, false, null, null, false,
                $"{head}. Limitu nie ma w regułach podatkowych na {year} r. (parametr {parameter}).", hint);
        var limit = $"{euro.ToString("#,##0", Polish)} euro";
        if ((exact ?? earlier) is not { Mid: { } rate } published)
            return new(kind, year + 1, revenue, euro, null, null, false, null, null, false,
                $"{head}. Limit to {limit}; " + (RateDay(year) >= today ? $"kurs przeliczenia z {RateDay(year):dd.MM.yyyy} nie jest jeszcze ogłoszony." : $"w programie nie ma kursu NBP z {RateDay(year):dd.MM.yyyy}, więc nie przelicza go na złote."), hint);
        var estimated = exact is null;
        var amount = decimal.Round(euro * rate, 2, MidpointRounding.AwayFromZero);
        var percent = decimal.Round(revenue / amount * 100, 1, MidpointRounding.ToZero);
        var reached = books ? revenue >= amount : revenue > amount;
        var source = $"{limit} × {rate.ToString("0.0000", Polish)}, kurs NBP z {published.EffectiveDate:dd.MM.yyyy}"
            + (estimated ? $" — orientacyjnie, o limicie zdecyduje kurs z {RateDay(year):dd.MM.yyyy}" : "");
        return new(kind, year + 1, revenue, euro, rate, published.EffectiveDate, estimated, amount, percent, reached || percent >= Near,
            $"{head}, czyli {percent.ToString("0.0", Polish)}% z {Money(amount)} ({source})."
            + (reached ? books ? $" Limit osiągnięty — sprawdź, czy od 1.01.{year + 1} trzeba prowadzić księgi rachunkowe." : $" Limit przekroczony — sprawdź, czy w {year + 1} r. można stosować ryczałt."
                : percent >= Near ? " Przychody zbliżają się do limitu." : ""), hint);
    }

    private static string Money(decimal value) => value.ToString("#,##0.00", Polish) + " zł";
}
