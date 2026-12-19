namespace Vatowiec.SharedContracts;

// ADR-089: pole pliku odczytane ze schematu MF. Group — element z polami w środku, bez własnej wartości.
public enum JpkFieldType { Group, Text, Number, Integer, Date, DateTime }

public sealed record JpkSchemaValue(string Value, string? Description);

// Path — droga od elementu JPK, np. „PKPIRWiersz/K_7”, atrybut: „Naglowek/CelZlozenia/@poz”. Required — wymagane w elemencie nadrzędnym. Choice — pola
// z tym samym oznaczeniem wykluczają się. Fixed — wartość narzucona przez wzór, program wpisuje ją sam.
public sealed record JpkSchemaField(string Path, string? Description, JpkFieldType Type, bool Required, bool Repeats, string? Choice = null, string? Fixed = null,
    JpkSchemaValue[]? Values = null, int? MaxLength = null, int? Decimals = null, string? Rule = null)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    public string? Parent => Path.LastIndexOf('/') is > 0 and var at ? Path[..at] : null;
    public bool IsGroup => Type == JpkFieldType.Group;
    public bool IsAutomatic => Fixed is not null && Required;
    // Pole w uwagach: opis z wzoru, a w nawiasie nazwa.
    public string Label
    {
        get
        {
            var text = string.Join(' ', (Description ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length == 0 ? Name : $"{(text.Length > 90 ? text[..90].TrimEnd() + "…" : text)} ({Name})";
        }
    }
    public string TypeLabel => Type switch
    {
        JpkFieldType.Group => "",
        JpkFieldType.Number => Decimals is { } x ? $"liczba, miejsca po przecinku: {x}" : "liczba",
        JpkFieldType.Integer => "liczba całkowita",
        JpkFieldType.Date => "data",
        JpkFieldType.DateTime => "data i godzina",
        _ => Values is { Length: > 0 } ? "wybór z listy" : MaxLength is { } x ? $"tekst do {x} znaków" : "tekst"
    };
}

// Dane wzoru odczytane ze schematu.
public sealed record JpkSchemaInfo(string FormCode, string SystemCode, string SchemaVersion, string Variant, string Namespace, string? Description, JpkSchemaField[] Fields, string[] Warnings);

// Co zrobić, gdy wartość pola jest pusta.
public static class JpkMissing
{
    public const string Skip = "Skip";
    public const string Constant = "Constant";
    public const string Block = "Block";
    public const string Remind = "Remind";
    public static readonly string[] All = [Skip, Constant, Block, Remind];
    public static string Label(string? x) => x switch { Skip => "pomiń pole", Constant => "wpisz stałą", Block => "wstrzymaj plik", Remind => "przypomnij", _ => x ?? "" };
}

public static class JpkModes
{
    public const string Yearly = "Yearly";
    public const string Monthly = "Monthly";
    public const string OnDemand = "OnDemand";
    public static readonly string[] All = [Yearly, Monthly, OnDemand];
    public static string Label(string? x) => x switch { Yearly => "co rok", Monthly => "co miesiąc", OnDemand => "na żądanie urzędu", _ => x ?? "" };
}

// Ustawienie pola. Source — źródło powtarzanych wierszy (tylko elementy powtarzane), Condition — kiedy pole albo wiersz jest w pliku, Value — formuła,
// Missing — gdy wartość jest pusta, Text — stała albo treść uwagi, Cut — tekst dłuższy niż pole skrócić (z przypomnieniem) zamiast wstrzymać plik.
public sealed record JpkField(string Path, string? Value = null, string Missing = JpkMissing.Skip, string? Text = null, string? Condition = null, string? Source = null, bool Cut = false);

// Sprawdzenie przed wytworzeniem: gdy warunek jest spełniony — uwaga. Source — warunek dotyczy każdego wiersza źródła. W treści {formuła} zastępuje jej wynik.
public sealed record JpkCheck(string Condition, string Text, bool Blocks = true, string? Source = null);

public sealed record JpkDictionaryItem(string From, string To);
public sealed record JpkDictionary(string Name, JpkDictionaryItem[] Items);

// Opis pliku JPK (ADR-089 §2). FormCode–Namespace pochodzą ze schematu. Okresy RRRRMM; do 999912 — bez końca.
// YearlyFrom — pierwszy rok, za który plik składa się co roku; wcześniej tylko na żądanie.
public sealed record JpkDefinition(string FormCode, string SystemCode, string SchemaVersion, string Variant, string Namespace, string Name, int FromPeriod, int ToPeriod, string[] Modes,
    bool Corrections, bool AuthData, JpkField[] Fields, JpkCheck[] Checks, JpkDictionary[] Dictionaries, string? Notes = null, int? YearlyFrom = null)
{
    public const int NoEnd = 999912;
    // Rodzaj pliku bez numeru wariantu, np. JPK_PKPIR — tak nazywa go tabela deklaracji.
    public string Kind => SystemCode.Split(' ')[0];
    public JpkField? Field(string path) => Array.Find(Fields, x => x.Path == path);
    public bool Covers(int period) => period >= FromPeriod && period <= ToPeriod;
}

public sealed record JpkDefinitionProblem(string? Path, string Text);

public static class JpkFieldStates
{
    public const string Automatic = "Automatic";
    public const string Ready = "Ready";
    public const string Unused = "Unused";
    public const string New = "New";
    public const string Changed = "Changed";
    public const string ToFill = "ToFill";
    public static string Label(string? x) => x switch
    {
        Automatic => "wpisuje program",
        Ready => "gotowe",
        Unused => "nieużywane",
        New => "nowe",
        Changed => "zmienione",
        ToFill => "do uzupełnienia",
        _ => x ?? ""
    };
}

// Różnica wzoru od wzoru poprzedniej definicji.
public sealed record JpkSchemaChange(string Path, string Kind, string Text)
{
    public const string Added = "Added";
    public const string Removed = "Removed";
    public const string Changed = "Changed";
}
