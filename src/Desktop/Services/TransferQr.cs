using System.Globalization;

namespace Vatowiec.Desktop.Services;

// ADR-101: treść kodu QR przelewu według rekomendacji Związku Banków Polskich dotyczącej kodu 2D (wersja 1.0 z grudnia 2013 r., pkt 2.1–2.3):
// identyfikator odbiorcy | kraj | rachunek | kwota w groszach | nazwa | tytuł | trzy pola zapasowe. Zapis przejęty z eLiczydła (MIT).
public static class TransferQr
{
    private const int NameLimit = 20, TitleLimit = 32;

    // Null — kodu nie da się zrobić uczciwie: bez kwoty bank poprosiłby o wpisanie dowolnej, a tytułu nie wolno uciąć.
    public static string? Text(string? account, decimal? amount, string? recipient, string? title)
    {
        if (account is not { Length: 26 } || !account.All(char.IsAsciiDigit) || amount is not > 0 || decimal.Round(amount.Value, 2) != amount
            || string.IsNullOrWhiteSpace(title) || title.Length > TitleLimit || Name(recipient) is not { Length: > 0 } name || !IsAllowed(name) || !IsAllowed(title)) return null;
        return $"|PL|{account}|{(amount.Value * 100).ToString("000000", CultureInfo.InvariantCulture)}|{name}|{title}|||";
    }

    // Nazwa jest tylko opisem (odbiorcę wskazuje rachunek), więc wolno ją skrócić — do pełnego wyrazu.
    public static string Name(string? recipient)
    {
        var words = (recipient ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = "";
        foreach (var word in words)
        {
            var longer = name.Length == 0 ? word : name + " " + word;
            if (longer.Length > NameLimit) break;
            name = longer;
        }
        return name.Length == 0 && words.Length > 0 ? words[0][..NameLimit] : name;
    }

    private static bool IsAllowed(string text) => text.All(x => char.IsAsciiLetterOrDigit(x) || " ,./\\-@#&*_ąćęłńóśźżĄĆĘŁŃÓŚŹŻ".Contains(x));
}
