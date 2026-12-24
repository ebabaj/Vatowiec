using System.Globalization;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// Decyzja właściciela 2026-12-24 (ADR-055 §12, ADR-053): import uznaje fakturę o tym samym wystawcy i numerze za tę samą dopiero przy zgodnej
// dacie wystawienia i kwocie. Przy różnicy zakłada osobny dokument z opisem w „Wymaga uwagi”. Danych, których dokument nie ma (np. kwoty
// po imporcie JPK), nie da się porównać, więc same w sobie nie są różnicą — inaczej każda taka faktura byłaby zdublowana.
public static class SameInvoice
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    // Footer — suma netto i VAT stopki dokumentu: kwota, gdy nagłówek jej nie ma. Tylko przy korekcie wystarcza zgodność jednej z nich, bo
    // nagłówek może mieć kwotę po zmianie, a stopka różnicę; przy zwykłej fakturze zgodna stopka nie zakrywa innej kwoty nagłówka.
    public static string? Difference(DateOnly? date, decimal? total, decimal? footer, string? currency, DateOnly? newDate, decimal? newTotal, string? newCurrency, bool correction)
    {
        var parts = new List<string>();
        if (date is { } d && newDate is { } n && d != n) parts.Add($"data {d:dd.MM.yyyy} zamiast {n:dd.MM.yyyy}");
        // Stopka z importu JPK jest w złotych, a dokument nie ma waluty — kwoty faktury walutowej nie da się z nią porównać.
        if (total is null && currency is null && newCurrency is not (null or "PLN")) footer = null;
        if (newTotal is { } amount && (total ?? footer) is { } known && known != amount && !(correction && footer == amount))
            parts.Add($"kwota {known.ToString("N2", Polish)} zamiast {amount.ToString("N2", Polish)}");
        if (currency is not null && newCurrency is not null && currency != newCurrency) parts.Add($"waluta {currency} zamiast {newCurrency}");
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    // Dokument wpisany ręcznie często nie ma wystawcy (pole nieobowiązkowe, ADR-049). Rozpoznajemy go wtedy po sprzedawcy, ale wystawcy nie
    // wpisujemy sami: przy samofakturowaniu wystawia nabywca. Sprzedaż bez stron to sprzedaż własnej firmy. author — wystawca szukanej faktury.
    public static bool Unsigned(int? documentAuthor, int? documentSeller, string? direction, int? author) =>
        documentAuthor is null && author is { } expected && (documentSeller ?? (direction == DocumentDirection.Sale ? Contractor.OwnCompanyId : null)) == expected;

    public static string Attention(IReadOnlyList<string> differences) =>
        $"W dokumentach jest już dokument tego wystawcy o tym samym numerze, ale z innymi danymi ({string.Join("; ", differences.Take(3))}). Zapisano osobny dokument — sprawdź, czy to nie duplikat.";
}
