using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.7 B: edycja kartoteki towarów i grup w komórkach tabeli, także dla wielu zaznaczonych wpisów (Ctrl+Enter). Zapis to ten sam
// PUT co z formularza (cały wpis z wersją); gdy ktoś w tym czasie zmienił inne pole, zmiana ponawia się na świeżej wersji, a gdy
// to samo — zostaje konflikt i niczego nie nadpisujemy. Pozostałe słowniki mają skutki podatkowe, więc zmienia się je w formularzu.
public sealed class DictionaryCellWriter(IVatowiecApiClient api, Guid companyId, Action<string> report, Func<string, Task<bool>> confirm)
{
    private const int Attempts = 3;
    public static readonly string[] Editable = ["Products", "ProductGroups"];

    private readonly CellWriteQueue queue = new();
    private readonly Dictionary<string, DocumentDictionaryRow> written = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, TableCellState> states = new Dictionary<string, TableCellState>();

    public event Action? StatesChanged;
    // Nazwa słownika i zapisany wpis.
    public event Action<string, DocumentDictionaryRow>? Saved;
    public IReadOnlyDictionary<string, TableCellState> States => states;
    public bool HasSaving => states.Values.Any(x => x.Kind == "Saving");
    public bool HasPending => states.Values.Any(x => x.Kind != "Saved");

    public static string Key(string dictionary, int id, string column) => $"Dict:{dictionary}:{id}|{column}";
    private static string Kind(DocumentDictionaryColumn column) => column.Type switch
    {
        "int" => CellEditorKinds.Integer,
        "decimal" => CellEditorKinds.Decimal,
        "bool" => CellEditorKinds.Boolean,
        _ => CellEditorKinds.Text
    };

    // rows — zaznaczone wpisy (Ctrl+Enter) albo tylko zmieniany; wpisy z inną wartością zastępuje się po pytaniu.
    public async Task Write(string dictionary, DocumentDictionaryColumn column, DictionaryTableRow edited, IReadOnlyList<DictionaryTableRow> rows, string? text, string? shown)
    {
        var key = Key(dictionary, edited.Id, column.Name);
        var (value, error) = CellValues.Normalize(Kind(column), text);
        if (error is null && value is null && column.Required) error = $"Pole „{column.Label}” jest wymagane.";
        if (error is null && column.MaxLength is { } max && value?.Length > max) error = $"Pole „{column.Label}” mieści najwyżej {max} znaków.";
        if (error is not null) { Set(key, new("Validation", text, error)); return; }
        string? Seen(DictionaryTableRow row) => row.Row.Values.GetValueOrDefault(column.Name);
        var change = rows.Where(x => Seen(x) != value || states.ContainsKey(Key(dictionary, x.Id, column.Name))).ToArray();
        var filled = change.Where(x => x != edited && Seen(x) is not null && Seen(x) != value).ToArray();
        if (filled.Length > 0 && !await confirm($"Inną wartość w polu „{column.Label}” ma już {filled.Length} z zaznaczonych wpisów. Zastąpić? „Anuluj” zostawi je bez zmian i uzupełni tylko puste."))
            change = [.. change.Except(filled)];
        var results = await Task.WhenAll(change.Select(x => Send(dictionary, column.Name, x.Row, value, shown ?? value)));
        if (rows.Count > 1) report($"Zapisano wpisy: {results.Count(x => x)}." + (results.Count(x => !x) is > 0 and var failed ? $" Nie zapisano: {failed} — wyjaśnienie jest w komórkach." : ""));
    }

    // ADR-089 §12: pole własne towaru albo grupy — osobny zapis, bez zmiany wersji wpisu; ta sama kolejka co reszta zapisów wpisu.
    public async Task WriteOwn(string dictionary, string place, TableColumn column, DictionaryTableRow edited, IReadOnlyList<DictionaryTableRow> rows, string? text)
    {
        string? Seen(DictionaryTableRow row) => TableFilters.Canonical(row.Cell(column.Id));
        var filled = rows.Where(x => x != edited && Seen(x) is not null && Seen(x) != text).ToArray();
        if (filled.Length > 0 && !await confirm($"Inną wartość w polu „{column.Label}” ma już {filled.Length} z zaznaczonych wpisów. Zastąpić? „Anuluj” zostawi je bez zmian i uzupełni tylko puste."))
            rows = [.. rows.Except(filled)];
        await Task.WhenAll(rows.Select(x => SendOwn(dictionary, place, column, x.Row, text)));
    }

    private Task SendOwn(string dictionary, string place, TableColumn column, DocumentDictionaryRow seen, string? text)
    {
        var key = Key(dictionary, seen.Id, column.Id);
        var saving = new TableCellState("Saving", text, "Zapisywanie…");
        Set(key, saving);
        return queue.Enqueue($"{dictionary}|{seen.Id}", async () =>
        {
            void Finish(TableCellState? state) { if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Set(key, state); }
            try
            {
                var row = written.GetValueOrDefault(Record(dictionary, seen.Id)) ?? seen;
                if (await OwnFieldTable.Write(api, companyId, place, row.Id, column, row.OwnValues, text) is not { } values) { Finish(null); return; }
                Accept(dictionary, row with { OwnValues = values });
                if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Show(key);
            }
            catch (ArgumentException wrong) { Finish(new("Validation", text, wrong.Message)); }
            catch (ApiException failure) { Finish(new(failure.Code == OwnFieldTable.ConflictCode ? "Conflict" : "Error", text, failure.Message)); }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { Finish(new("Unknown", text, CellWriteQueue.UnknownMessage)); }
        });
    }

    private async Task<bool> Send(string dictionary, string column, DocumentDictionaryRow seen, string? value, string? shown)
    {
        var key = Key(dictionary, seen.Id, column);
        var saving = new TableCellState("Saving", shown, "Zapisywanie…");
        Set(key, saving);
        var done = false;
        await queue.Enqueue($"{dictionary}|{seen.Id}", async () =>
        {
            void Fail(string kind, string message) { if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Set(key, new(kind, shown, message)); }
            try
            {
                var row = written.TryGetValue(Record(dictionary, seen.Id), out var own) ? own : seen;
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        var saved = await api.SaveDocumentDictionaryRow(companyId, dictionary, row.Id, new(new(row.Values) { [column] = value }, row.RowVersion));
                        Accept(dictionary, saved);
                        break;
                    }
                    catch (ApiException conflict) when (conflict is { StatusCode: 409, DictionaryCurrent: { } current } && attempt < Attempts)
                    {
                        Accept(dictionary, current);
                        if (current.Values.GetValueOrDefault(column) != row.Values.GetValueOrDefault(column) && current.Values.GetValueOrDefault(column) != value)
                        { Fail("Conflict", "Inna osoba zmieniła to pole. W tabeli jest wartość z serwera — wpisz swoją ponownie, jeśli jest właściwa."); return; }
                        row = current;
                    }
                }
                done = true;
                if (ReferenceEquals(states.GetValueOrDefault(key), saving)) Show(key);
            }
            catch (ApiException failure) { Fail(failure.Code == "dictionary_conflict" ? "Conflict" : "Error", failure.Message); }
            catch (Exception failure) when (CellWriteQueue.IsUnknownOutcome(failure)) { Fail("Unknown", CellWriteQueue.UnknownMessage); }
        });
        return done;
    }

    private static string Record(string dictionary, int id) => $"{dictionary}|{id}";
    private void Accept(string dictionary, DocumentDictionaryRow row) { written[Record(dictionary, row.Id)] = row; Saved?.Invoke(dictionary, row); }

    // Lista odczytana ponownie: wersje z niej są świeższe, a wartości odrzucone zostają w komórkach.
    public void Reloaded()
    {
        if (!HasSaving) written.Clear();
        var kept = states.Where(x => TableCells.Failed(x.Value) || x.Value.Kind == "Saving").ToDictionary(x => x.Key, x => x.Value);
        if (kept.Count == states.Count) return;
        states = kept; StatesChanged?.Invoke();
    }

    public void Stop() => queue.Reset();

    private void Show(string key)
    {
        var done = new TableCellState("Saved", null, "Zapisano");
        Set(key, done);
        _ = Hide();
        async Task Hide()
        {
            await Task.Delay(CellWriteQueue.SavedVisibleFor);
            if (ReferenceEquals(states.GetValueOrDefault(key), done)) Set(key, null);
        }
    }

    private void Set(string key, TableCellState? state)
    {
        var next = new Dictionary<string, TableCellState>(states);
        if (state is null) next.Remove(key); else next[key] = state;
        states = next;
        StatesChanged?.Invoke();
        if (state is { Kind: "Error" or "Conflict" or "Unknown" or "Validation", Message: { } message }) report(message);
    }
}
