namespace Vatowiec.SharedContracts;

// ADR-066: domyślny rachunek do zapłaty — aktywny rachunek domyślny sprzedawcy w walucie dokumentu. Dla PLN i dokumentu bez
// waluty: domyślny rachunek PLN, a gdy go nie ma — domyślny rachunek bez waluty; dla innej waluty tylko rachunek tej waluty.
// Jedno miejsce tej reguły: formularz dokumentu (napis) i plik FA(3)/wizualizacja PDF przelewu bez wybranego rachunku.
public static class BankAccountDefaults
{
    // Forma płatności FA(3) „przelew” (słownik form płatności, kolumna „forma FA(3)”).
    public const byte TransferForm = 6;

    // null — brak domyślnego rachunku dla waluty albo kilka pasujących (wtedy program nie wybiera).
    public static T? Choose<T>(IEnumerable<T> accounts, Func<T, bool> isActiveDefault, Func<T, string?> currency, string? documentCurrency)
        where T : class
    {
        var code = string.IsNullOrWhiteSpace(documentCurrency) ? "PLN" : documentCurrency.Trim();
        var active = accounts.Where(isActiveDefault).ToArray();
        return Only(active.Where(x => string.Equals(currency(x), code, StringComparison.OrdinalIgnoreCase)))
            ?? (string.Equals(code, "PLN", StringComparison.OrdinalIgnoreCase) ? Only(active.Where(x => string.IsNullOrWhiteSpace(currency(x)))) : null);

        static T? Only(IEnumerable<T> found) => found.Take(2).ToArray() is [var single] ? single : null;
    }
}
