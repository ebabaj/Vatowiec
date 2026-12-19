using System.Globalization;
using System.Text;

namespace Vatowiec.SharedContracts;

// ADR-086 §4: formuły reguł podatkowych zapisane jak w polskim Excelu. Liczą na decimal, bez bazy, plików, sieci i pętli. Błąd wstrzymuje
// wynik i wskazuje miejsce w formule; formuła nigdy nie daje zera zamiast błędu.
public sealed class TaxFormulaException(string message, int? position = null) : Exception(message)
{
    // Miejsce w tekście formuły liczone od 1.
    public int? Position { get; } = position;
    public string Text => Position is { } p ? $"{Message} (znak {p})" : Message;
}

// Wartości nazw użytych w formule. Kwoty obejmują miesiące from–to roku; parametr albo wielkość roczna miesięcy nie zależą od zakresu.
public interface ITaxFormulaValues
{
    decimal Value(string name, int from, int to);
}

public sealed class TaxFormula
{
    public const int MaxLength = 1000;
    private const int MaxDepth = 40;

    public static readonly (string Name, string Description)[] Functions =
    [
        ("MIN(a; b; …)", "najmniejsza z wartości"),
        ("MAX(a; b; …)", "największa z wartości"),
        ("JEŻELI(warunek; gdy tak; gdy nie)", "wybór jednej z dwóch wartości"),
        ("ORAZ(warunek; warunek; …)", "prawda, gdy spełnione są wszystkie warunki"),
        ("LUB(warunek; warunek; …)", "prawda, gdy spełniony jest co najmniej jeden warunek"),
        ("NIE(warunek)", "odwrotność warunku"),
        ("ZAOKR(kwota; miejsca)", "zaokrąglenie do podanej liczby miejsc po przecinku"),
        ("SUMA(kwota; od miesiąca; do miesiąca)", "suma kwot miesięcy, np. SUMA(zdrowotna; 1; 6)")
    ];

    private enum Kind { Number, Name, Function, Operator, Open, Close, Separator, End }

    private readonly record struct Token(Kind Kind, string Text, decimal Number, int Position);

    // Wartość logiczna to liczba 1 albo 0; zgodność typów sprawdza parser.
    private abstract record Node(bool Logical, int Position);
    private sealed record Constant(decimal Value, int At) : Node(false, At);
    private sealed record Reference(string Name, int At) : Node(false, At);
    private sealed record Binary(string Operator, Node Left, Node Right, bool IsLogical, int At) : Node(IsLogical, At);
    private sealed record Call(string Function, Node[] Arguments, bool IsLogical, int At) : Node(IsLogical, At);

    private readonly Node _root;

    private TaxFormula(string text, Node root, string[] names) => (Text, _root, Names) = (text, root, names);

    public string Text { get; }

    // Nazwy danych i parametrów użyte w formule (małymi literami).
    public string[] Names { get; }

    public bool IsCondition => _root.Logical;

    public static bool IsName(string? name) => name is { Length: > 0 and <= 64 } && IsNameStart(name[0]) && name.All(IsNamePart) && name == Normalize(name)
        && !FunctionNames.Contains(name.ToUpperInvariant());

    public static string Normalize(string name) => name.Trim().ToLower(CultureInfo.GetCultureInfo("pl-PL"));

    private static readonly string[] FunctionNames = ["MIN", "MAX", "JEŻELI", "JEZELI", "ORAZ", "LUB", "NIE", "ZAOKR", "SUMA"];

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    // Formuła kwoty albo — condition — warunku.
    public static TaxFormula Parse(string? text, bool condition = false)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new TaxFormulaException("Formuła jest pusta.");
        if (text.Length > MaxLength) throw new TaxFormulaException($"Formuła ma najwyżej {MaxLength} znaków.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var parser = new Parser(Tokens(text), names);
        var root = parser.Formula();
        if (root.Logical != condition)
            throw new TaxFormulaException(condition ? "To ma być warunek, np. przychod > 100 000." : "To jest warunek, a nie kwota — użyj JEŻELI(warunek; kwota; kwota).", root.Position);
        return new(text.Trim(), root, [.. names]);
    }

    private static List<Token> Tokens(string text)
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
                while (i < text.Length && IsNamePart(text[i])) i++;
                var word = text[start..i];
                var upper = word.ToUpper(CultureInfo.GetCultureInfo("pl-PL"));
                tokens.Add(FunctionNames.Contains(upper) ? new(Kind.Function, upper == "JEZELI" ? "JEŻELI" : upper, 0, at) : new(Kind.Name, Normalize(word), 0, at));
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

    private sealed class Parser(List<Token> tokens, HashSet<string> names)
    {
        private int _index, _depth;

        private Token Current => tokens[_index];

        private bool Take(Kind kind, string? text = null)
        {
            if (Current.Kind != kind || (text is not null && Current.Text != text)) return false;
            _index++;
            return true;
        }

        public Node Formula()
        {
            var node = Comparison();
            if (Current.Kind == Kind.Close) throw new TaxFormulaException("Za dużo nawiasów zamykających.", Current.Position);
            if (Current.Kind != Kind.End) throw new TaxFormulaException("W tym miejscu brakuje działania, np. + albo *.", Current.Position);
            return node;
        }

        private static Node Amount(Node node) => node.Logical ? throw new TaxFormulaException("W tym miejscu ma być kwota, a jest warunek.", node.Position) : node;

        private Node Comparison()
        {
            if (++_depth > MaxDepth) throw new TaxFormulaException("Formuła jest zbyt zagnieżdżona.", Current.Position);
            var left = Sum();
            if (Current is { Kind: Kind.Operator, Text: "=" or "<>" or "<" or "<=" or ">" or ">=" } token)
            {
                _index++;
                left = new Binary(token.Text, Amount(left), Amount(Sum()), true, token.Position);
            }
            _depth--;
            return left;
        }

        private Node Sum()
        {
            var left = Product();
            while (Current is { Kind: Kind.Operator, Text: "+" or "-" } token)
            {
                _index++;
                left = new Binary(token.Text, Amount(left), Amount(Product()), false, token.Position);
            }
            return left;
        }

        private Node Product()
        {
            var left = Unary();
            while (Current is { Kind: Kind.Operator, Text: "*" or "/" } token)
            {
                _index++;
                left = new Binary(token.Text, Amount(left), Amount(Unary()), false, token.Position);
            }
            return left;
        }

        private Node Unary()
        {
            var token = Current;
            if (!Take(Kind.Operator, "-")) return Primary();
            if (++_depth > MaxDepth) throw new TaxFormulaException("Formuła jest zbyt zagnieżdżona.", token.Position);
            var node = new Binary("-", new Constant(0, token.Position), Amount(Unary()), false, token.Position);
            _depth--;
            return node;
        }

        private Node Primary()
        {
            var token = Current;
            _index++;
            switch (token.Kind)
            {
                case Kind.Number: return new Constant(token.Number, token.Position);
                case Kind.Name:
                    if (Current.Kind == Kind.Open)
                        throw new TaxFormulaException($"Nie ma funkcji „{token.Text}”. Dostępne: MIN, MAX, JEŻELI, ORAZ, LUB, NIE, ZAOKR, SUMA.", token.Position);
                    names.Add(token.Text);
                    return new Reference(token.Text, token.Position);
                case Kind.Open:
                    var node = Comparison();
                    if (!Take(Kind.Close)) throw new TaxFormulaException("Brakuje nawiasu zamykającego.", Current.Position);
                    return node;
                case Kind.Function: return Function(token);
                case Kind.End: throw new TaxFormulaException("Formuła urywa się w połowie działania.", token.Position);
                default: throw new TaxFormulaException("W tym miejscu ma być liczba, nazwa albo nawias.", token.Position);
            }
        }

        private Node Function(Token token)
        {
            if (!Take(Kind.Open)) throw new TaxFormulaException($"Po nazwie {token.Text} ma być nawias.", Current.Position);
            var arguments = new List<Node>();
            do arguments.Add(Comparison()); while (Take(Kind.Separator));
            if (!Take(Kind.Close))
                throw new TaxFormulaException(Current.Kind == Kind.End ? "Brakuje nawiasu zamykającego." : "Argumenty funkcji rozdziela średnik.", Current.Position);
            void Count(int min, int max, string usage)
            {
                if (arguments.Count < min || arguments.Count > max) throw new TaxFormulaException($"Użycie: {usage}.", token.Position);
            }
            void Condition(Node node)
            {
                if (!node.Logical) throw new TaxFormulaException("W tym miejscu ma być warunek, np. przychod > 100 000.", node.Position);
            }
            var logical = false;
            switch (token.Text)
            {
                case "MIN" or "MAX":
                    Count(1, 20, token.Text + "(a; b)");
                    arguments.ForEach(x => Amount(x));
                    break;
                case "ORAZ" or "LUB":
                    Count(1, 20, token.Text + "(warunek; warunek)");
                    arguments.ForEach(Condition);
                    logical = true;
                    break;
                case "NIE":
                    Count(1, 1, "NIE(warunek)");
                    Condition(arguments[0]);
                    logical = true;
                    break;
                case "ZAOKR":
                    Count(2, 2, "ZAOKR(kwota; miejsca)");
                    arguments.ForEach(x => Amount(x));
                    break;
                case "SUMA":
                    Count(3, 3, "SUMA(kwota; od miesiąca; do miesiąca)");
                    arguments.ForEach(x => Amount(x));
                    break;
                default:
                    Count(3, 3, "JEŻELI(warunek; gdy tak; gdy nie)");
                    Condition(arguments[0]);
                    if (arguments[1].Logical != arguments[2].Logical) throw new TaxFormulaException("Obie wartości JEŻELI mają być kwotami.", arguments[2].Position);
                    logical = arguments[1].Logical;
                    break;
            }
            return new Call(token.Text, [.. arguments], logical, token.Position);
        }
    }

    // Wynik dla miesięcy from–to roku (1–12).
    public decimal Evaluate(ITaxFormulaValues values, int from, int to)
    {
        try { return Evaluate(_root, values, from, to); }
        catch (OverflowException) { throw new TaxFormulaException("Wynik formuły jest za duży."); }
    }

    public bool IsTrue(ITaxFormulaValues values, int from, int to) => Evaluate(values, from, to) != 0;

    private static decimal Evaluate(Node node, ITaxFormulaValues values, int from, int to)
    {
        switch (node)
        {
            case Constant x: return x.Value;
            case Reference x:
                try { return values.Value(x.Name, from, to); }
                catch (TaxFormulaException e) when (e.Position is null) { throw new TaxFormulaException(e.Message, x.Position); }
            case Binary x:
                var (left, right) = (Evaluate(x.Left, values, from, to), Evaluate(x.Right, values, from, to));
                return x.Operator switch
                {
                    "+" => left + right,
                    "-" => left - right,
                    "*" => left * right,
                    "/" => right == 0 ? throw new TaxFormulaException("Dzielenie przez zero.", x.Position) : left / right,
                    "=" => left == right ? 1 : 0,
                    "<>" => left != right ? 1 : 0,
                    "<" => left < right ? 1 : 0,
                    "<=" => left <= right ? 1 : 0,
                    ">" => left > right ? 1 : 0,
                    _ => left >= right ? 1 : 0
                };
            case Call { Function: "JEŻELI" } x: return Evaluate(Evaluate(x.Arguments[0], values, from, to) != 0 ? x.Arguments[1] : x.Arguments[2], values, from, to);
            case Call { Function: "SUMA" } x:
                var (first, last) = (Month(x.Arguments[1], values, from, to), Month(x.Arguments[2], values, from, to));
                decimal sum = 0;
                for (var month = Math.Max(first, from); month <= Math.Min(last, to); month++) sum += Evaluate(x.Arguments[0], values, month, month);
                return sum;
            case Call x:
                var items = Array.ConvertAll(x.Arguments, a => Evaluate(a, values, from, to));
                return x.Function switch
                {
                    "MIN" => items.Min(),
                    "MAX" => items.Max(),
                    "ORAZ" => items.All(v => v != 0) ? 1 : 0,
                    "LUB" => items.Any(v => v != 0) ? 1 : 0,
                    "NIE" => items[0] == 0 ? 1 : 0,
                    _ => items[1] is >= 0 and <= 8 && decimal.Truncate(items[1]) == items[1] ? decimal.Round(items[0], (int)items[1], MidpointRounding.AwayFromZero)
                        : throw new TaxFormulaException("ZAOKR: liczba miejsc od 0 do 8.", x.Position)
                };
            default: throw new InvalidOperationException();
        }
    }

    private static int Month(Node node, ITaxFormulaValues values, int from, int to)
    {
        var value = Evaluate(node, values, from, to);
        return value is >= 1 and <= 12 && decimal.Truncate(value) == value ? (int)value : throw new TaxFormulaException("SUMA: miesiąc to liczba od 1 do 12.", node.Position);
    }
}
