using System.Globalization;
using System.Text;

namespace Vatowiec.SharedContracts;

// Znaki formuł zapisanych jak w polskim Excelu — wspólne dla reguł podatkowych (TaxFormula, ADR-086) i plików JPK (JpkFormula, ADR-089).
// Extended: teksty w cudzysłowie i kropki w nazwach, np. wpis.data.
internal static class FormulaLexer
{
    public enum Kind { Number, Text, Name, Function, Operator, Open, Close, Separator, End }

    public readonly record struct Token(Kind Kind, string Text, decimal Number, int Position);

    public static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

    public static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    public static List<Token> Tokens(string text, string[] functions, bool extended = false)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var at = i + 1;
            if (char.IsWhiteSpace(c) || c is '\u00a0' or '\u202f') { i++; continue; }
            if (char.IsAsciiDigit(c)) { tokens.Add(Number(text, ref i)); continue; }
            if (IsNameStart(c))
            {
                var start = i;
                while (i < text.Length && (IsNamePart(text[i]) || (extended && text[i] == '.' && i + 1 < text.Length && IsNamePart(text[i + 1])))) i++;
                var word = text[start..i];
                var upper = word.ToUpper(CultureInfo.GetCultureInfo("pl-PL"));
                tokens.Add(functions.Contains(upper) ? new(Kind.Function, upper switch { "JEZELI" => "JEŻELI", "ZLACZ" => "ZŁĄCZ", "SLOWNIK" => "SŁOWNIK", _ => upper }, 0, at)
                    : new(Kind.Name, TaxFormula.Normalize(word), 0, at));
                continue;
            }
            if (extended && c is '"' or '\u201e' or '\u201d')
            {
                var end = text.IndexOfAny(['"', '\u201d'], i + 1);
                if (end < 0) throw new TaxFormulaException("Brakuje cudzysłowu zamykającego tekst.", at);
                tokens.Add(new(Kind.Text, text[(i + 1)..end], 0, at));
                i = end + 1;
                continue;
            }
            switch (c)
            {
                case '(': tokens.Add(new(Kind.Open, "(", 0, at)); break;
                case ')': tokens.Add(new(Kind.Close, ")", 0, at)); break;
                case ';': tokens.Add(new(Kind.Separator, ";", 0, at)); break;
                case '+' or '*' or '/' or '=': tokens.Add(new(Kind.Operator, c.ToString(), 0, at)); break;
                case '-' or '\u2212' or '\u2013': tokens.Add(new(Kind.Operator, "-", 0, at)); break;
                case '<' or '>':
                    var next = i + 1 < text.Length ? text[i + 1] : ' ';
                    var two = next == '=' || (c == '<' && next == '>');
                    tokens.Add(new(Kind.Operator, two ? $"{c}{next}" : c.ToString(), 0, at));
                    if (two) i++;
                    break;
                case ',': throw new TaxFormulaException("Przecinek oddziela tylko grosze; argumenty funkcji rozdziela średnik.", at);
                case '.': throw new TaxFormulaException("Kropka jest niedozwolona — ułamek zapisz z przecinkiem, np. 7,75.", at);
                case '%': throw new TaxFormulaException("Znak % stoi zaraz za liczbą, np. 50%.", at);
                default: throw new TaxFormulaException($"Niezrozumiały znak „{c}”.", at);
            }
            i++;
        }
        tokens.Add(new(Kind.End, "", 0, text.Length + 1));
        return tokens;
    }

    // „100 000”, „7,75”, „50%”. Odstęp należy do liczby tylko przed pełną grupą trzech cyfr.
    private static Token Number(string text, ref int i)
    {
        var at = i + 1;
        var digits = new StringBuilder();
        bool Digit(int index) => index < text.Length && char.IsAsciiDigit(text[index]);
        while (Digit(i)) digits.Append(text[i++]);
        if (digits.Length <= 3)
            while (i < text.Length && text[i] is ' ' or '\u00a0' or '\u202f' && Digit(i + 1) && Digit(i + 2) && Digit(i + 3) && !Digit(i + 4))
            {
                digits.Append(text, i + 1, 3);
                i += 4;
            }
        if (i < text.Length && text[i] == '.') throw new TaxFormulaException("Kropka jest niedozwolona — ułamek zapisz z przecinkiem, np. 7,75.", i + 1);
        if (i < text.Length && text[i] == ',')
        {
            if (!Digit(i + 1)) throw new TaxFormulaException("Przecinek oddziela tylko grosze; argumenty funkcji rozdziela średnik.", i + 1);
            digits.Append('.');
            i++;
            while (Digit(i)) digits.Append(text[i++]);
        }
        if (i < text.Length && IsNameStart(text[i])) throw new TaxFormulaException("Po liczbie brakuje działania, np. znaku *.", i + 1);
        if (digits.Length > 24 || !decimal.TryParse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            throw new TaxFormulaException("Za długa liczba.", at);
        if (i < text.Length && text[i] == '%') { value /= 100; i++; }
        return new(Kind.Number, digits.ToString(), value, at);
    }
}
