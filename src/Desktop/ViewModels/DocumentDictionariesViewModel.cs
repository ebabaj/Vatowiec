using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Pole formularza wpisu słownika zbudowane z definicji kolumny (ADR-049 pkt 7.1).
public sealed class DictionaryField : EditorRow
{
    private string text = ""; private bool flag; private Choice? choice; private TextChoice? option;
    public DictionaryField(DocumentDictionaryColumn column, string? value, Choice[] references)
    {
        Column = column; References = references;
        Options = [new TextChoice(null, "(brak)"), .. (column.Choices ?? []).Select(x => new TextChoice(x, DocumentDictionaries.ChoiceLabel(x) ?? x))];
        switch (column.Type)
        {
            case "bool": flag = value == "true" || (value is null && column.Name == "IsActive"); break;
            case "ref": choice = value is null ? DocumentChoices.None : references.FirstOrDefault(x => x.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) == value) ?? new Choice(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture), $"Nr {value}"); break;
            case "choice": option = Options.FirstOrDefault(x => x.Code == value) ?? Options[0]; break;
            default: text = column.Type == "decimal" ? (value ?? "").Replace('.', ',') : value ?? ""; break;
        }
    }
    public DocumentDictionaryColumn Column { get; }
    public string Label => Column.Label + (Column.Required ? " *" : "");
    public bool IsText => Column.Type is "text" or "int" or "decimal";
    public bool IsFlag => Column.Type == "bool";
    public bool IsReference => Column.Type == "ref";
    public bool IsOption => Column.Type == "choice";
    public Choice[] References { get; }
    public TextChoice[] Options { get; }
    public string Text { get => text; set => Set(ref text, value); }
    public bool Flag { get => flag; set => Set(ref flag, value); }
    public Choice? Reference { get => choice; set => Set(ref choice, value ?? DocumentChoices.None); }
    public TextChoice? Option { get => option; set => Set(ref option, value ?? Options[0]); }
    public string? Value() => Column.Type switch
    {
        "bool" => flag ? "true" : "false",
        "ref" => choice?.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "choice" => option?.Code,
        "decimal" => DocumentText.Text(text)?.Replace(',', '.'),
        _ => DocumentText.Text(text)
    };
}

// ADR-057 krok 6: wiersz słownika we wspólnej tabeli — wartości komórek według typu kolumny; „choice” i „ref”
// pokazują te same etykiety, po których sortuje i filtruje serwer.
public sealed class DictionaryTableRow(DocumentDictionaryDefinition definition, DocumentDictionaryRow row,
    IReadOnlyDictionary<string, Dictionary<int, string?>> referenceLabels) : ITableRowValues
{
    public DocumentDictionaryRow Row { get; } = row;
    public int Id => Row.Id;

    public object? Cell(string column)
    {
        var definitionColumn = definition.Columns.FirstOrDefault(c => c.Name == column);
        var value = Row.Values.GetValueOrDefault(column);
        if (definitionColumn is null || value is null) return null;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        return definitionColumn.Type switch
        {
            "bool" => value == "true",
            "int" => int.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, invariant, out var number) ? number : value,
            "decimal" => decimal.TryParse(value, System.Globalization.NumberStyles.Number, invariant, out var amount) ? amount : value,
            "choice" => DocumentDictionaries.ChoiceLabel(value),
            "ref" => int.TryParse(value, System.Globalization.NumberStyles.None, invariant, out var id) && definitionColumn.Reference is { } reference &&
                referenceLabels.TryGetValue(reference, out var labels) && labels.TryGetValue(id, out var label) ? label : $"Nr {value}",
            _ => value
        };
    }

    public override string ToString() => Row.Values.GetValueOrDefault("Name") ?? $"Wpis nr {Row.Id}";
}

// ADR-049: SŁOWNIKI → Słowniki dokumentów i KARTOTEKI → Towary i usługi. Bez usuwania
// wpisów — wpis wyłącza się polem „Aktywny”. ADR-057 krok 6: lista na wspólnej tabeli —
// sortowanie i autofiltr z nagłówka (MainViewModel), porcje przy przewijaniu.
public sealed class DocumentDictionariesViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Func<string, Task>? tableSelected = null,
    Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, Func<bool>? refuseChange = null) : INotifyPropertyChanged, ICountedTable
{
    public const int Chunk = MainViewModel.TableChunk;
    private DocumentDictionaryDefinition[] definitions = [];
    private DocumentDictionaryDefinition? definition;
    private DictionaryTableRow? selected;
    private DictionaryField[]? fields;
    private DocumentDictionaryRow? editing;
    private Guid operationId = Guid.NewGuid();
    private string filter = "", original = "";
    private string? loadedKey;
    private bool hasMore;
    private TableCountResponse? count;
    private readonly Dictionary<string, Choice[]> references = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<int, string?>> referenceLabels = new(StringComparer.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    public DocumentDictionaryDefinition[] Definitions => definitions;
    public DocumentDictionaryDefinition? Definition
    {
        get => definition;
        set
        {
            if (value == null || value == definition) return;
            if (KeepDraft()) { Changed(); return; }
            _ = run(() => Select(value));
        }
    }
    // Identyfikator tabeli bieżącego słownika (widok kolumn, sortowanie, filtry).
    public string? TableId => definition is null ? null : TableCatalog.DictionaryId(definition.Name);
    public System.Collections.ObjectModel.ObservableCollection<DictionaryTableRow> Rows { get; } = [];
    public DictionaryTableRow? Selected { get => selected; set { selected = value; Changed(); Changed(nameof(CanOpen)); } }
    public DictionaryField[]? Fields => fields;
    public bool IsEditing => fields != null;
    public bool CanOpen => selected != null;
    public bool HasMore => hasMore;
    public string Filter { get => filter; set { filter = value; Changed(); } }
    public string EditorTitle => editing is null ? "Nowy wpis" : $"Wpis nr {editing.Id}";
    // ADR-079 §10: pod tabelą tylko stan pustej listy; liczba wpisów — na pasku stanu okna.
    public string Status => definition is not null && Rows.Count == 0 ? "Brak wpisów." : "";
    public string CountText => definition is null ? "" : TableCounts.Text("Wpisy", count, Rows.Count, hasMore);
    public string CountHint => definition is null ? "" : TableCounts.Hint("Wpisy", $"słownika „{definition.Label}”", "filtr, autofiltr", count, hasMore);
    public bool IsDirty => fields != null && Snapshot() != original;

    public Task Load(string? name) => run(async () =>
    {
        definitions = await api.DocumentDictionaryDefinitions(companyId);
        await Select(definitions.FirstOrDefault(x => x.Name == name) ?? definitions.First());
    });

    private async Task Select(DocumentDictionaryDefinition value)
    {
        var changedTable = definition?.Name != value.Name;
        definition = value; fields = null; editing = null;
        if (changedTable) filter = "";
        references.Clear(); referenceLabels.Clear();
        foreach (var reference in value.Columns.Where(x => x.Reference != null).Select(x => x.Reference!).Distinct())
        {
            var target = definitions.First(x => x.Name == reference);
            var list = await api.DocumentDictionaryRows(companyId, reference);
            references[reference] = [DocumentChoices.None, .. list.Select(x => new Choice(x.Id, Summary(target, x)))];
            var code = DocumentDictionaries.CodeColumn(target);
            referenceLabels[reference] = list.ToDictionary(x => x.Id, x => DocumentDictionaries.ReferenceLabel(code is null ? null : x.Values.GetValueOrDefault(code), x.Values.GetValueOrDefault("Name")));
        }
        if (tableSelected != null) await tableSelected(TableId!);
        await ReadRows(0);
    }

    public Task Search() => definition is null ? Task.CompletedTask : run(() => ReadRows(0));
    public Task LoadMore() => definition is null || !hasMore ? Task.CompletedTask : run(() => ReadRows(Rows.Count));

    public DocumentDictionarySearchRequest Request(TableFilter[]? others = null, bool forValues = false)
    {
        var columnFilters = forValues ? others : filters?.Invoke(TableId!);
        var order = sort?.Invoke(TableId!);
        return new(DocumentText.Text(filter), Sort: order is { Length: > 0 } ? order : null, Filters: columnFilters is { Length: > 0 } ? columnFilters : null);
    }

    public Task<TableColumnValuesResponse> ColumnValues(string column, string? search, TableFilter[] others) =>
        api.DocumentDictionaryColumnValues(companyId, definition!.Name, new(Request(others, true), column, search));

    private async Task ReadRows(int start)
    {
        var request = Request();
        var key = definition!.Name + System.Text.Json.JsonSerializer.Serialize(request);
        if (key != loadedKey || start != Rows.Count) start = 0;
        var found = await api.SearchDocumentDictionary(companyId, definition.Name, request with { Offset = start, Limit = Chunk + 1 });
        if (start == 0) { Rows.Clear(); selected = null; }
        foreach (var row in found.Take(Chunk)) Rows.Add(new DictionaryTableRow(definition, row, referenceLabels));
        hasMore = found.Length > Chunk; loadedKey = key;
        if (start == 0) count = await TableCounts.Read(() => api.CountDocumentDictionary(companyId, definition.Name, request with { Offset = 0, Limit = 1 }));
        ChangedAll();
    }

    private static string Summary(DocumentDictionaryDefinition d, DocumentDictionaryRow row)
    {
        var parts = d.Columns.Where(c => c.Type is "text" or "choice" or "decimal").Take(3).Select(c => row.Values.GetValueOrDefault(c.Name)).Where(x => !string.IsNullOrEmpty(x));
        var active = row.Values.GetValueOrDefault("IsActive") == "false" ? " (nieaktywny)" : "";
        var text = string.Join(" · ", parts);
        return (text.Length == 0 ? $"Wpis nr {row.Id}" : text) + active;
    }

    private bool KeepDraft()
    {
        if (refuseChange?.Invoke() == true) return true;
        if (!IsDirty) return false;
        report("Słownik zawiera niezapisane zmiany. Zapisz wpis lub anuluj edycję.");
        return true;
    }

    public void New()
    {
        if (definition is null || !CanEdit || KeepDraft()) return;
        editing = null; operationId = Guid.NewGuid();
        Build(new Dictionary<string, string?>());
    }

    public void Open()
    {
        if (definition is null || selected is null || KeepDraft()) return;
        editing = selected.Row;
        Build(editing.Values);
    }

    private void Build(IReadOnlyDictionary<string, string?> values)
    {
        fields = definition!.Columns.Select(c => new DictionaryField(c, values.GetValueOrDefault(c.Name),
            c.Reference is { } r && references.TryGetValue(r, out var list) ? list : [])).ToArray();
        original = Snapshot();
        ChangedAll();
    }

    private string Snapshot() => fields is null ? "" : string.Join("\u001f", fields.Select(x => x.Value() ?? ""));

    public Task Save() => run(async () =>
    {
        if (definition is null || fields is null || !CanEdit) return;
        var values = fields.ToDictionary(x => x.Column.Name, x => x.Value());
        var saved = editing is null
            ? await api.SaveDocumentDictionaryRow(companyId, definition.Name, null, new DocumentDictionaryWriteRequest(values, OperationId: operationId))
            : await api.SaveDocumentDictionaryRow(companyId, definition.Name, editing.Id, new DocumentDictionaryWriteRequest(values, editing.RowVersion));
        report($"Zapisano wpis słownika „{definition.Label}” i historię zmian.");
        fields = null; editing = null;
        // Wpis mógł być wskazywany przez inne słowniki — odświeżamy też listy wyboru.
        await Select(definition);
        selected = Rows.FirstOrDefault(x => x.Row.Id == saved.Id);
        ChangedAll();
    });

    public void Cancel() { fields = null; editing = null; ChangedAll(); }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
