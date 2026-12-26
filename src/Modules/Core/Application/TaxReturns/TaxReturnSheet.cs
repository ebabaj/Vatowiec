using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-103 §3: arkusz zeznania — wartości z programu, wpisane przez użytkownika i wyliczone. Pozycja wyliczona nie jest edytowalna;
// wartość z programu użytkownik może zastąpić własną, a usunięcie wpisu ją przywraca.
public sealed class TaxReturnSheet(TaxReturnSchema schema, IReadOnlyDictionary<string, string> entered)
{
    private sealed record Cell(string? Value, string Source, string? Note);

    public const int MaxRows = 50;
    private readonly Dictionary<string, Cell> _cells = new(StringComparer.Ordinal);
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    public TaxReturnSchema Schema { get; } = schema;

    public void Error(string text) { if (!Errors.Contains(text)) Errors.Add(text); }
    // Pozycja, bez której zeznania nie da się wytworzyć, choć sam wzór jej nie wymaga.
    public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);
    public void Require(string key, string? why = null) { Missing.Add(key); Error($"Podaj pozycję {Label(key)}{why}."); }
    public void Warn(string text) { if (!Warnings.Contains(text)) Warnings.Add(text); }

    public bool Has(string key) => Schema.Find(key) is not null;

    private bool IsComputed(string key) => _cells.GetValueOrDefault(key)?.Source == TaxReturnSources.Computed;

    public bool IsEntered(string key) => entered.ContainsKey(key) && !IsComputed(key) && Schema.Find(key) is { Unsupported: null };

    // Czy użytkownik wpisał cokolwiek w tej części (załączniku albo tabeli).
    public bool HasEntered(string prefix) => entered.Keys.Any(x => x.StartsWith(prefix, StringComparison.Ordinal) && IsEntered(x));

    public string? Value(string key) => IsEntered(key) ? entered[key] : _cells.GetValueOrDefault(key)?.Value;

    public string Source(string key) => IsEntered(key) ? TaxReturnSources.Entered : _cells.GetValueOrDefault(key) is { Value: not null } or { Source: TaxReturnSources.Computed }
        ? _cells[key].Source : Schema.Find(key)?.Unsupported is null ? TaxReturnSources.Empty : TaxReturnSources.Unsupported;

    public string? ProgramValue(string key) => _cells.GetValueOrDefault(key)?.Value;
    public string? Note(string key) => _cells.GetValueOrDefault(key)?.Note;

    // Program zna tę pozycję (choćby jako zero) i użytkownik jej nie zmienił.
    public bool HasProgramSource(string key) => !IsEntered(key) && _cells.ContainsKey(key);

    // Kwota pozycji; pusta i nieistniejąca we wzorze to 0.
    public decimal this[string key] => decimal.TryParse(Value(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? x : 0;

    public decimal this[int position] => this["P_" + position.ToString(CultureInfo.InvariantCulture)];

    // Numery wierszy tabeli, w których coś jest.
    public int[] Rows(string list) =>
        [.. entered.Keys.Where(IsEntered).Concat(_cells.Where(x => x.Value.Value is not null).Select(x => x.Key)).Where(x => x.StartsWith(list + "[", StringComparison.Ordinal))
            .Select(x => int.Parse(x[(list.Length + 1)..x.IndexOf(']', StringComparison.Ordinal)], CultureInfo.InvariantCulture)).Distinct().Order()];

    // --- Zapis wartości przez program ---

    private void Put(string key, string? value, string source, string? note)
    {
        if (Schema.Find(key) is not { } field) throw new InvalidOperationException($"Wzór {Schema.Form} nie ma pozycji {key}.");
        _cells[key] = new(string.IsNullOrWhiteSpace(value) || field.Unsupported is not null ? null : value.Trim(), source, note);
    }

    private void Put(string key, decimal? value, string source, string? note, bool always)
    {
        var field = Schema.Find(key)?.Node.Field ?? throw new InvalidOperationException($"Wzór {Schema.Form} nie ma pozycji {key}.");
        if (value is not { } x || (x == 0 && !always && !field.Required)) { Put(key, (string?)null, source, note); return; }
        var decimals = field.Type == JpkFieldType.Integer ? 0 : field.Decimals ?? 2;
        if (decimal.Round(x, decimals) != x)
        {
            // Kwoty nie zaokrąglamy po cichu: nie wiadomo, czy to grosze z pomyłki, czy wpłata zapisana w złym miesiącu.
            Put(key, (string?)null, source, $"W programie jest {TaxStepRunner.Money(x)}, a ta pozycja przyjmuje {(decimals == 0 ? "pełne złote" : $"{decimals} miejsce po przecinku")}. Wpisz właściwą kwotę.");
            if (!IsEntered(key)) Error($"Pozycja {Label(key)}: w programie jest {TaxStepRunner.Money(x)}, a wzór przyjmuje {(decimals == 0 ? "pełne złote" : "kwotę bez pojedynczych groszy")}. Popraw dane albo wpisz kwotę w zeznaniu.");
            return;
        }
        Put(key, x.ToString(decimals switch { 0 => "0", 1 => "0.0", 2 => "0.00", _ => "0.######" }, CultureInfo.InvariantCulture), source, note);
    }

    public void Book(string key, decimal? value, string? note = null) => Put(key, value, TaxReturnSources.Book, note, false);
    public void Book(string key, string? value, string? note = null) => Put(key, value, TaxReturnSources.Book, note);
    public void Suggest(string key, decimal? value, string? note = null) => Put(key, value, TaxReturnSources.Suggested, note, false);
    public void Suggest(string key, string? value, string? note = null) => Put(key, value, TaxReturnSources.Suggested, note);

    public void Set(string key, decimal? value, bool always = false, string? note = null)
    {
        if (value < 0) { Error($"Pozycja {Label(key)} wychodzi ujemna ({TaxStepRunner.Money(value.Value)}). Sprawdź kwoty, z których wynika."); value = 0; }
        Put(key, value, TaxReturnSources.Computed, note, always);
    }

    public void Set(string key, string? value, string? note = null) => Put(key, value, TaxReturnSources.Computed, note);

    public void Set(int position, decimal? value, bool always = false, string? note = null) => Set("P_" + position.ToString(CultureInfo.InvariantCulture), value, always, note);
    public void Book(int position, decimal? value, string? note = null) => Book("P_" + position.ToString(CultureInfo.InvariantCulture), value, note);
    public void Suggest(int position, decimal? value, string? note = null) => Suggest("P_" + position.ToString(CultureInfo.InvariantCulture), value, note);

    // Nazwa pozycji w komunikatach: numer urzędowy z formularza i skrócony opis.
    public string Label(string key)
    {
        if (Schema.Find(key) is not { } field) return key;
        var name = field.Name.Length > 70 ? field.Name[..70].TrimEnd() + "…" : field.Name;
        var attachment = key.IndexOf(':') is > 0 and var at ? key[..at] + " " : "";
        var row = key.IndexOf('[') is > 0 and var open ? $", wiersz {key[(open + 1)..key.IndexOf(']', StringComparison.Ordinal)]}" : "";
        return field.Position.Length == 0 ? $"„{field.Part}: {name}”" : $"{attachment}{field.Position} „{name}”{row}";
    }

    // --- Pozycje do pokazania ---

    // Klucze w kolejności formularza; tabela ma wypełnione wiersze i jeden pusty do dopisania.
    public IEnumerable<(string Key, TaxReturnField Field)> Keys()
    {
        for (var i = 0; i < Schema.Fields.Count;)
        {
            var field = Schema.Fields[i];
            if (field.List is not { } list) { yield return (field.Pattern, field); i++; continue; }
            var columns = Schema.Fields.Skip(i).TakeWhile(x => x.List == list).ToArray();
            i += columns.Length;
            var rows = Rows(list);
            var next = rows.Length == 0 ? 1 : rows[^1] + 1;
            foreach (var row in next <= MaxRows ? [.. rows, next] : rows)
                foreach (var column in columns) yield return (column.Pattern.Replace("[]", $"[{row}]", StringComparison.Ordinal), column);
        }
    }

    public bool IsEditable(string key) => Schema.Find(key) is { Unsupported: null } && !IsComputed(key);
}
