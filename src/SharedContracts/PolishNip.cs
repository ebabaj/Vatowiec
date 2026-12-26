namespace Vatowiec.SharedContracts;

// NIP: zapis bez kresek, spacji i prefiksu PL oraz cyfra kontrolna. Jedyne miejsce tego rachunku (serwer i klient); algorytm — ADR-021.
public static class PolishNip
{
    private static readonly int[] Weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];

    // Pusty tekst — null; zapis, którego nie da się sprowadzić do cyfr, zostaje bez zmian i nie przejdzie kontroli.
    public static string? Digits(string? value)
    {
        var text = string.Concat((value ?? "").Where(x => x != '-' && !char.IsWhiteSpace(x))).ToUpperInvariant();
        if (text.StartsWith("PL", StringComparison.Ordinal)) text = text[2..];
        return text.Length == 0 ? null : text;
    }

    public static bool IsValid(string? value)
    {
        if (value is not { Length: 10 } || !value.All(char.IsAsciiDigit)) return false;
        var sum = Weights.Select((weight, i) => (value[i] - '0') * weight).Sum() % 11;
        return sum != 10 && sum == value[9] - '0';
    }
}
