namespace Vatowiec.SharedContracts;

public sealed record SmsLength(int Characters, int Parts, bool IsUnicode);

// ADR-105 §2: treść SMS — liczba części i pisownia bez polskich liter. Jedyne miejsce tych reguł (podgląd w kliencie i zapis na serwerze).
public static class SmsText
{
    public const int MaxLength = 1000;

    // Alfabet GSM-7 (3GPP TS 23.038); znak spoza niego zmienia kodowanie całej wiadomości na Unicode.
    private const string Basic = "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";
    private const string Extended = "^{}\\[]~|€"; // po dwie pozycje
    private const string Polish = "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ", Plain = "acelnoszzACELNOSZZ";

    public static SmsLength Measure(string text)
    {
        if (text.Length == 0) return new(0, 0, false);
        var positions = 0;
        foreach (var c in text)
        {
            if (Basic.Contains(c, StringComparison.Ordinal)) positions++;
            else if (Extended.Contains(c, StringComparison.Ordinal)) positions += 2;
            else return new(text.Length, Parts(text.Length, 70, 67), true);
        }
        return new(positions, Parts(positions, 160, 153), false);
    }

    private static int Parts(int length, int single, int part) => length <= single ? 1 : (length + part - 1) / part;

    public static string WithoutPolishLetters(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++) span[i] = Polish.IndexOf(source[i]) is >= 0 and var at ? Plain[at] : source[i];
    });

    // Twarda i wąska spacja (separator tysięcy) wymuszają droższe kodowanie; pozostałe znaki sterujące nie należą do SMS-a.
    public static string Clean(string? text) => string.Concat((text ?? "").ReplaceLineEndings("\n").Select(c => c is '\t' || char.IsWhiteSpace(c) && c != '\n' ? ' ' : c).Where(c => c == '\n' || !char.IsControl(c))).Trim();
}
