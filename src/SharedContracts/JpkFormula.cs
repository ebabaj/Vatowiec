using System.Globalization;
using static Vatowiec.SharedContracts.FormulaLexer;

namespace Vatowiec.SharedContracts;

// Rodzaj danej w definicji pliku JPK (ADR-089).
public enum JpkValueKind { Number, Text, Date, Condition }

// Nazwy dostępne w miejscu formuły: dane pojedyncze, dane bieżącego wiersza i źródła wierszy. null — nie ma takiej nazwy.
public interface IJpkFormulaNames
{
    JpkValueKind? Kind(string name);
    IJpkFormulaNames? Source(string code);
    bool HasDictionary(string name);
}

// Wartości nazw: decimal, string, DateOnly, bool albo null (danej nie ma).
public interface IJpkFormulaValues
{
    object? Value(string name);
    IEnumerable<IJpkFormulaValues> Rows(string source);
    // Pozycja słowniczka zamiany; null — nie ma takiej pozycji.
    string? Translate(string dictionary, string value);
}

// ADR-089 §5: formuły pól pliku JPK — zapis jak w TaxFormula, a do tego teksty, daty, słowniczki i sumy po wierszach. Rodzaje wartości
// sprawdza Parse, więc zatwierdzona definicja nie pomyli kwoty z datą. Brak danej to wartość pusta: w dodawaniu pustego składnika się nie
// liczy, w każdym innym działaniu wynik też jest pusty. Formuła nigdy nie zamienia braku na zero ani na tekst.
public sealed class JpkFormula
{
    public const int MaxLength = 1000;
    private const int MaxDepth = 40;

    public static readonly (string Name, string Description)[] Functions =
    [
        ("JEŻELI(warunek; gdy tak; gdy nie)", "wybór wartości; bez trzeciej części wynik jest pusty, gdy warunek nie jest spełniony"),
        ("CZY.PUSTE(wartość)", "prawda, gdy danej nie ma"),
        ("ORAZ(warunek; …), LUB(warunek; …), NIE(warunek)", "łączenie warunków"),
        ("PIERWSZA(a; b; …)", "pierwsza wartość, która nie jest pusta"),
        ("SUMA(źródło; kwota; warunek)", "suma po wierszach, np. SUMA(ksiega; wpis.przychod); warunek można pominąć"),
        ("LICZBA(źródło; warunek)", "liczba wierszy, np. LICZBA(ksiega); warunek można pominąć"),
        ("SŁOWNIK(\"nazwa\"; wartość)", "zamiana według słowniczka definicji"),
        ("ZŁĄCZ(a; b; …)", "połączenie tekstów; puste części się pomija"),
        ("TEKST(wartość; miejsca)", "liczba albo data zapisana jak w pliku, np. 8.5; miejsca można pominąć"),
        ("LEWY(tekst; liczba znaków)", "początek tekstu"),
        ("ROK(data), MIESIĄC(data), DZIEŃ(data)", "część daty jako liczba"),
        ("MIN(a; b; …), MAX(a; b; …)", "najmniejsza i największa z podanych liczb albo dat"),
        ("ZAOKR(kwota; miejsca)", "zaokrąglenie do podanej liczby miejsc po przecinku")
    ];

    private static readonly string[] FunctionNames = ["MIN", "MAX", "JEŻELI", "JEZELI", "ORAZ", "LUB", "NIE", "ZAOKR", "SUMA", "LICZBA", "TEKST", "ZŁĄCZ", "ZLACZ",
        "SŁOWNIK", "SLOWNIK", "LEWY", "ROK", "MIESIĄC", "MIESIAC", "DZIEŃ", "DZIEN", "CZY.PUSTE", "PIERWSZA"];

    // Kind puste — sama wartość pusta (""), pasuje wszędzie.
    private abstract record Node(JpkValueKind? Kind, int Position);
    private sealed record Constant(object? Value, JpkValueKind? Type, int At) : Node(Type, At);
    private sealed record Reference(string Name, JpkValueKind Type, int At) : Node(Type, At);
    private sealed record Binary(string Operator, Node Left, Node Right, JpkValueKind Type, int At) : Node(Type, At);
    private sealed record Call(string Function, Node[] Arguments, JpkValueKind? Type, int At) : Node(Type, At);
    private sealed record Rows(string Source, Node? Amount, Node? Condition, int At) : Node(JpkValueKind.Number, At);

    private readonly Node _root;

    private JpkFormula(string text, Node root, string[] names, string[] sources) => (Text, _root, Names, Sources) = (text, root, names, sources);

    public string Text { get; }
    public string[] Names { get; }
    // Źródła wierszy użyte w SUMA i LICZBA.
    public string[] Sources { get; }
    // null — formuła zawsze pusta.
    public JpkValueKind? Kind => _root.Kind;

    // Nazwy danych i źródeł w tekście formuły, bez sprawdzania jej sensu; formuła z błędem zapisu nie ma nazw.
    public static IEnumerable<string> Words(string text)
    {
        try { return [.. Tokens(text, FunctionNames, extended: true).Where(x => x.Kind == FormulaLexer.Kind.Name).Select(x => x.Text).Distinct()]; }
        catch (TaxFormulaException) { return []; }
    }

    public static string Label(JpkValueKind? kind) => kind switch
    {
        JpkValueKind.Number => "liczba",
        JpkValueKind.Text => "tekst",
        JpkValueKind.Date => "data",
        JpkValueKind.Condition => "warunek",
        _ => "wartość pusta"
    };

    public static JpkFormula Parse(string? text, IJpkFormulaNames names, JpkValueKind? expected = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new TaxFormulaException("Formuła jest pusta.");
        if (text.Length > MaxLength) throw new TaxFormulaException($"Formuła ma najwyżej {MaxLength} znaków.");
        var parser = new Parser(Tokens(text, FunctionNames, extended: true), names);
        var root = parser.Formula();
        if (expected is { } kind && root.Kind != kind) throw new TaxFormulaException($"W tym miejscu ma być {Label(kind)}, a jest {Label(root.Kind)}.", root.Position);
        return new(text.Trim(), root, [.. parser.Names], [.. parser.Sources]);
    }

    private sealed class Parser(List<Token> tokens, IJpkFormulaNames scope)
    {
        private int _index, _depth;
        private IJpkFormulaNames _scope = scope;

        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Sources { get; } = new(StringComparer.Ordinal);

        private Token Current => tokens[_index];

        private bool Take(Kind kind)
        {
            if (Current.Kind != kind) return false;
            _index++;
            return true;
        }

        public Node Formula()
        {
            var node = Comparison();
            if (Current.Kind == FormulaLexer.Kind.Close) throw new TaxFormulaException("Za dużo nawiasów zamykających.", Current.Position);
            if (Current.Kind != FormulaLexer.Kind.End) throw new TaxFormulaException("W tym miejscu brakuje działania, np. + albo *.", Current.Position);
            return node;
        }

        private static Node Expect(Node node, params JpkValueKind[] kinds) => node.Kind is { } kind && !kinds.Contains(kind)
            ? throw new TaxFormulaException($"W tym miejscu ma być {string.Join(" albo ", kinds.Select(x => Label(x)))}, a jest {Label(kind)}.", node.Position) : node;

        private static Node Number(Node node) => Expect(node, JpkValueKind.Number);
        private static Node Condition(Node node) => node.Kind == JpkValueKind.Condition ? node
            : throw new TaxFormulaException($"W tym miejscu ma być warunek, a jest {Label(node.Kind)}.", node.Position);
        private static Node NotCondition(Node node) => Expect(node, JpkValueKind.Number, JpkValueKind.Text, JpkValueKind.Date);

        private static JpkValueKind? Common(IEnumerable<Node> nodes, string what)
        {
            JpkValueKind? kind = null;
            foreach (var x in nodes)
            {
                if (x.Kind is not { } own) continue;
                if (kind is { } first && first != own) throw new TaxFormulaException($"{what}: wszystkie wartości mają być tego samego rodzaju ({Label(first)}), a tu jest {Label(own)}.", x.Position);
                kind = own;
            }
            return kind;
        }

        private Node Comparison()
        {
            if (++_depth > MaxDepth) throw new TaxFormulaException("Formuła jest zbyt zagnieżdżona.", Current.Position);
            var left = Sum();
            if (Current is { Kind: FormulaLexer.Kind.Operator, Text: "=" or "<>" or "<" or "<=" or ">" or ">=" } token)
            {
                _index++;
                var right = Sum();
                if (left.Kind is null || right.Kind is null) throw new TaxFormulaException("Brak danej sprawdza się przez CZY.PUSTE(wartość).", token.Position);
                if (left.Kind != right.Kind) throw new TaxFormulaException($"Nie można porównać: {Label(left.Kind)} i {Label(right.Kind)}.", token.Position);
                if (left.Kind is JpkValueKind.Condition || (left.Kind is JpkValueKind.Text && token.Text is not ("=" or "<>")))
                    throw new TaxFormulaException("Tego porównania nie można tu użyć.", token.Position);
                left = new Binary(token.Text, left, right, JpkValueKind.Condition, token.Position);
            }
            _depth--;
            return left;
        }

        private Node Sum()
        {
            var left = Product();
            while (Current is { Kind: FormulaLexer.Kind.Operator, Text: "+" or "-" } token)
            {
                _index++;
                left = new Binary(token.Text, Number(left), Number(Product()), JpkValueKind.Number, token.Position);
            }
            return left;
        }

        private Node Product()
        {
            var left = Unary();
            while (Current is { Kind: FormulaLexer.Kind.Operator, Text: "*" or "/" } token)
            {
                _index++;
                left = new Binary(token.Text, Number(left), Number(Unary()), JpkValueKind.Number, token.Position);
            }
            return left;
        }

        private Node Unary()
        {
            if (Current is not { Kind: FormulaLexer.Kind.Operator, Text: "-" } token) return Primary();
            _index++;
            if (++_depth > MaxDepth) throw new TaxFormulaException("Formuła jest zbyt zagnieżdżona.", token.Position);
            var node = new Call("-", [Number(Unary())], JpkValueKind.Number, token.Position);
            _depth--;
            return node;
        }

        private Node Primary()
        {
            var token = Current;
            _index++;
            switch (token.Kind)
            {
                case FormulaLexer.Kind.Number: return new Constant(token.Number, JpkValueKind.Number, token.Position);
                case FormulaLexer.Kind.Text: return token.Text.Length == 0 ? new Constant(null, null, token.Position) : new Constant(token.Text, JpkValueKind.Text, token.Position);
                case FormulaLexer.Kind.Name:
                    if (Current.Kind == FormulaLexer.Kind.Open) throw new TaxFormulaException($"Nie ma funkcji „{token.Text}”.", token.Position);
                    if (_scope.Kind(token.Text) is not { } kind)
                        throw new TaxFormulaException(_scope.Source(token.Text) is null ? $"Nie ma tu danej „{token.Text}”."
                            : $"„{token.Text}” to źródło wierszy — użyj SUMA({token.Text}; kwota) albo LICZBA({token.Text}).", token.Position);
                    Names.Add(token.Text);
                    return new Reference(token.Text, kind, token.Position);
                case FormulaLexer.Kind.Open:
                    var node = Comparison();
                    if (!Take(FormulaLexer.Kind.Close)) throw new TaxFormulaException("Brakuje nawiasu zamykającego.", Current.Position);
                    return node;
                case FormulaLexer.Kind.Function: return token.Text is "SUMA" or "LICZBA" ? OverRows(token) : Function(token);
                case FormulaLexer.Kind.End: throw new TaxFormulaException("Formuła urywa się w połowie działania.", token.Position);
                default: throw new TaxFormulaException("W tym miejscu ma być liczba, tekst, nazwa albo nawias.", token.Position);
            }
        }

        private void Open(Token token)
        {
            if (!Take(FormulaLexer.Kind.Open)) throw new TaxFormulaException($"Po nazwie {token.Text} ma być nawias.", Current.Position);
        }

        private void Close()
        {
            if (!Take(FormulaLexer.Kind.Close))
                throw new TaxFormulaException(Current.Kind == FormulaLexer.Kind.End ? "Brakuje nawiasu zamykającego." : "Argumenty funkcji rozdziela średnik.", Current.Position);
        }

        // SUMA(źródło; kwota; warunek) i LICZBA(źródło; warunek): kwota i warunek dotyczą wiersza źródła.
        private Rows OverRows(Token token)
        {
            Open(token);
            var source = Current;
            if (!Take(FormulaLexer.Kind.Name) || _scope.Source(source.Text) is not { } rows)
                throw new TaxFormulaException(source.Kind == FormulaLexer.Kind.Name ? $"Nie ma tu źródła wierszy „{source.Text}”." : "Pierwsza część to źródło wierszy, np. ksiega.", source.Position);
            Sources.Add(source.Text);
            var outer = _scope;
            _scope = rows;
            Node? amount = null, condition = null;
            if (token.Text == "SUMA")
            {
                if (!Take(FormulaLexer.Kind.Separator)) throw new TaxFormulaException("Użycie: SUMA(źródło; kwota; warunek).", token.Position);
                amount = Number(Comparison());
            }
            if (Take(FormulaLexer.Kind.Separator)) condition = Condition(Comparison());
            _scope = outer;
            Close();
            return new(source.Text, amount, condition, token.Position);
        }

        private Call Function(Token token)
        {
            Open(token);
            var arguments = new List<Node>();
            do arguments.Add(Comparison()); while (Take(FormulaLexer.Kind.Separator));
            Close();
            void Count(int min, int max, string usage)
            {
                if (arguments.Count < min || arguments.Count > max) throw new TaxFormulaException($"Użycie: {usage}.", token.Position);
            }
            JpkValueKind? kind;
            switch (token.Text)
            {
                case "MIN" or "MAX":
                    Count(1, 20, token.Text + "(a; b)");
                    arguments.ForEach(x => Expect(x, JpkValueKind.Number, JpkValueKind.Date));
                    kind = Common(arguments, token.Text);
                    break;
                case "ORAZ" or "LUB":
                    Count(1, 20, token.Text + "(warunek; warunek)");
                    arguments.ForEach(x => Condition(x));
                    kind = JpkValueKind.Condition;
                    break;
                case "NIE":
                    Count(1, 1, "NIE(warunek)");
                    Condition(arguments[0]);
                    kind = JpkValueKind.Condition;
                    break;
                case "CZY.PUSTE":
                    Count(1, 1, "CZY.PUSTE(wartość)");
                    NotCondition(arguments[0]);
                    kind = JpkValueKind.Condition;
                    break;
                case "PIERWSZA":
                    Count(1, 20, "PIERWSZA(a; b)");
                    arguments.ForEach(x => NotCondition(x));
                    kind = Common(arguments, "PIERWSZA");
                    break;
                case "ZAOKR":
                    Count(2, 2, "ZAOKR(kwota; miejsca)");
                    arguments.ForEach(x => Number(x));
                    kind = JpkValueKind.Number;
                    break;
                case "TEKST":
                    Count(1, 2, "TEKST(wartość; miejsca)");
                    NotCondition(arguments[0]);
                    if (arguments.Count == 2) { Number(arguments[0]); Number(arguments[1]); }
                    kind = JpkValueKind.Text;
                    break;
                case "ZŁĄCZ":
                    Count(1, 20, "ZŁĄCZ(a; b)");
                    arguments.ForEach(x => NotCondition(x));
                    kind = JpkValueKind.Text;
                    break;
                case "LEWY":
                    Count(2, 2, "LEWY(tekst; liczba znaków)");
                    Expect(arguments[0], JpkValueKind.Text);
                    Number(arguments[1]);
                    kind = JpkValueKind.Text;
                    break;
                case "SŁOWNIK":
                    Count(2, 2, "SŁOWNIK(\"nazwa\"; wartość)");
                    if (arguments[0] is not Constant { Value: string name }) throw new TaxFormulaException("Nazwa słowniczka to tekst w cudzysłowie.", arguments[0].Position);
                    if (!_scope.HasDictionary(name)) throw new TaxFormulaException($"Definicja nie ma słowniczka „{name}”.", arguments[0].Position);
                    NotCondition(arguments[1]);
                    kind = JpkValueKind.Text;
                    break;
                case "ROK" or "MIESIĄC" or "MIESIAC" or "DZIEŃ" or "DZIEN":
                    Count(1, 1, token.Text + "(data)");
                    Expect(arguments[0], JpkValueKind.Date);
                    kind = JpkValueKind.Number;
                    break;
                default:
                    Count(2, 3, "JEŻELI(warunek; gdy tak; gdy nie)");
                    Condition(arguments[0]);
                    kind = Common(arguments.Skip(1), "JEŻELI");
                    break;
            }
            return new(token.Text, [.. arguments], kind, token.Position);
        }
    }

    // Wynik: decimal, string, DateOnly, bool albo null — wartość pusta.
    public object? Evaluate(IJpkFormulaValues values)
    {
        try { return Evaluate(_root, values); }
        catch (OverflowException) { throw new TaxFormulaException("Wynik formuły jest za duży."); }
    }

    public bool IsTrue(IJpkFormulaValues values) => Evaluate(values) is true;

    // Zapis wartości w pliku XML.
    public static string? Write(object? value) => value switch
    {
        null => null,
        string x => x,
        DateOnly x => x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal x => x.ToString("0.##########", CultureInfo.InvariantCulture),
        bool x => x ? "1" : null,
        _ => throw new InvalidOperationException()
    };

    private static object? Evaluate(Node node, IJpkFormulaValues values)
    {
        switch (node)
        {
            case Constant x: return x.Value;
            case Reference x:
                var value = values.Value(x.Name);
                return value is string text && string.IsNullOrWhiteSpace(text) ? null : value;
            case Rows x:
                decimal result = 0;
                foreach (var row in values.Rows(x.Source))
                    if (x.Condition is null || Evaluate(x.Condition, row) is true) result += x.Amount is null ? 1 : (decimal?)Evaluate(x.Amount, row) ?? 0;
                return result;
            case Binary x: return Operate(x, Evaluate(x.Left, values), Evaluate(x.Right, values));
            case Call { Function: "JEŻELI" } x:
                return Evaluate(x.Arguments[0], values) is true ? Evaluate(x.Arguments[1], values) : x.Arguments.Length == 3 ? Evaluate(x.Arguments[2], values) : null;
            case Call { Function: "ORAZ" } x: return Array.TrueForAll(x.Arguments, a => Evaluate(a, values) is true);
            case Call { Function: "LUB" } x: return Array.Exists(x.Arguments, a => Evaluate(a, values) is true);
            case Call { Function: "PIERWSZA" } x: return x.Arguments.Select(a => Evaluate(a, values)).FirstOrDefault(a => a is not null);
            case Call x: return Apply(x, Array.ConvertAll(x.Arguments, a => Evaluate(a, values)), values);
            default: throw new InvalidOperationException();
        }
    }

    private static object? Operate(Binary x, object? left, object? right)
    {
        if (x.Kind == JpkValueKind.Condition)
        {
            // Porównanie z brakiem danej nigdy nie jest spełnione, także „różne” — brak sprawdza CZY.PUSTE.
            if (left is null || right is null) return false;
            var order = left is string a ? string.CompareOrdinal(a.Trim(), ((string)right).Trim()) : ((IComparable)left).CompareTo(right);
            return x.Operator switch { "=" => order == 0, "<>" => order != 0, "<" => order < 0, "<=" => order <= 0, ">" => order > 0, _ => order >= 0 };
        }
        var (l, r) = ((decimal?)left, (decimal?)right);
        return x.Operator switch
        {
            "+" => l is null && r is null ? null : (l ?? 0) + (r ?? 0),
            "-" => l is null && r is null ? null : (l ?? 0) - (r ?? 0),
            "*" => l * r,
            _ => r == 0 ? throw new TaxFormulaException("Dzielenie przez zero.", x.Position) : l / r
        };
    }

    private static object? Apply(Call x, object?[] items, IJpkFormulaValues values)
    {
        int Whole(object? value, int max, string what) => value is decimal number && number >= 0 && number <= max && decimal.Truncate(number) == number
            ? (int)number : throw new TaxFormulaException($"{x.Function}: {what} od 0 do {max}.", x.Position);
        switch (x.Function)
        {
            case "-": return -(decimal?)items[0];
            case "NIE": return items[0] is not true;
            case "CZY.PUSTE": return items[0] is null;
            case "MIN": return items.Where(i => i is not null).Min();
            case "MAX": return items.Where(i => i is not null).Max();
            case "ZAOKR": return items[0] is decimal amount ? decimal.Round(amount, Whole(items[1], 8, "liczba miejsc"), MidpointRounding.AwayFromZero) : null;
            case "TEKST":
                return items.Length == 1 ? Write(items[0])
                    : (items[0] as decimal?)?.ToString("F" + Whole(items[1], 8, "liczba miejsc").ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            case "ZŁĄCZ": return string.Concat(items.Select(Write)) is { Length: > 0 } joined ? joined : null;
            case "LEWY": return items[0] is string source ? source[..Math.Min(source.Length, Whole(items[1], 10_000, "liczba znaków"))] : null;
            case "SŁOWNIK":
                if (Write(items[1]) is not { } key) return null;
                return values.Translate((string)items[0]!, key) ?? throw new TaxFormulaException($"Słowniczek „{items[0]}” nie ma pozycji „{key}”.", x.Position);
            case "ROK": return (decimal?)(items[0] as DateOnly?)?.Year;
            case "MIESIĄC" or "MIESIAC": return (decimal?)(items[0] as DateOnly?)?.Month;
            default: return (decimal?)(items[0] as DateOnly?)?.Day;
        }
    }
}
