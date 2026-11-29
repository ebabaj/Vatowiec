using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Pole formularza wpisu słownika zbudowane z definicji kolumny (ADR-049 pkt 7.1).
public sealed class DictionaryField : EditorRow
{
    // Kody wewnętrzne Vatowca (CHECK w bazie) z polską etykietą; zapisujemy kod.
    private static readonly Dictionary<string, string> ChoiceLabels = new(StringComparer.Ordinal)
    {
        ["Sale"] = "Sprzedaż",
        ["Purchase"] = "Zakup",
        ["Internal"] = "Wewnętrzny",
        ["Goods"] = "Towar",
        ["Service"] = "Usługa",
        ["None"] = "Bez zerowania",
        ["Year"] = "Co rok",
        ["Month"] = "Co miesiąc",
        ["IssueDate"] = "Data wystawienia",
        ["ReceivedDate"] = "Data otrzymania",
        ["SaleDate"] = "Data dostawy / usługi"
    };
    private string text = ""; private bool flag; private Choice? choice; private TextChoice? option;
    public DictionaryField(DocumentDictionaryColumn column, string? value, Choice[] references)
    {
        Column = column; References = references;
        Options = [new TextChoice(null, "(brak)"), .. (column.Choices ?? []).Select(x => new TextChoice(x, ChoiceLabels.GetValueOrDefault(x, x)))];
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

public sealed record DictionaryRowView(DocumentDictionaryRow Row, string Summary)
{
    public override string ToString() => Summary;
}

// ADR-049: SŁOWNIKI → Słowniki dokumentów i KARTOTEKI → Towary i usługi. Bez usuwania
// wpisów — wpis wyłącza się polem „Aktywny”.
public sealed class DocumentDictionariesViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report) : INotifyPropertyChanged
{
    private DocumentDictionaryDefinition[] definitions = [];
    private DocumentDictionaryDefinition? definition;
    private DictionaryRowView[] rows = [];
    private DictionaryRowView? selected;
    private DictionaryField[]? fields;
    private DocumentDictionaryRow? editing;
    private Guid operationId = Guid.NewGuid();
    private string filter = "", original = "";
    private readonly Dictionary<string, Choice[]> references = new(StringComparer.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    public DocumentDictionaryDefinition[] Definitions => definitions;
    public DocumentDictionaryDefinition? Definition
    {
        get => definition;
        set { if (value != null && value != definition) _ = run(() => Select(value)); }
    }
    public DictionaryRowView[] Rows => rows;
    public DictionaryRowView? Selected { get => selected; set { selected = value; Changed(); Changed(nameof(CanOpen)); } }
    public DictionaryField[]? Fields => fields;
    public bool IsEditing => fields != null;
    public bool CanOpen => selected != null;
    public string Filter { get => filter; set { filter = value; Changed(); } }
    public string EditorTitle => editing is null ? "Nowy wpis" : $"Wpis nr {editing.Id}";
    public string Status => definition is null ? "" : rows.Length == 0 ? "Brak wpisów." : $"Wpisy: {rows.Length}" + (rows.Length >= 1000 ? " (pierwsze 1000 — zawęź filtr)" : "");
    public bool IsDirty => fields != null && Snapshot() != original;

    public Task Load(string? name) => run(async () =>
    {
        definitions = await api.DocumentDictionaryDefinitions(companyId);
        await Select(definitions.FirstOrDefault(x => x.Name == name) ?? definitions.First());
    });

    private async Task Select(DocumentDictionaryDefinition value)
    {
        definition = value; fields = null; editing = null; filter = "";
        references.Clear();
        foreach (var reference in value.Columns.Where(x => x.Reference != null).Select(x => x.Reference!).Distinct())
        {
            var target = definitions.First(x => x.Name == reference);
            var list = await api.DocumentDictionaryRows(companyId, reference);
            references[reference] = [DocumentChoices.None, .. list.Select(x => new Choice(x.Id, Summary(target, x)))];
        }
        await ReadRows();
    }

    public Task Search() => definition is null ? Task.CompletedTask : run(ReadRows);

    private async Task ReadRows()
    {
        var list = await api.DocumentDictionaryRows(companyId, definition!.Name, filter);
        rows = list.Select(x => new DictionaryRowView(x, Summary(definition, x))).ToArray();
        selected = null;
        ChangedAll();
    }

    private static string Summary(DocumentDictionaryDefinition d, DocumentDictionaryRow row)
    {
        var parts = d.Columns.Where(c => c.Type is "text" or "choice" or "decimal").Take(3).Select(c => row.Values.GetValueOrDefault(c.Name)).Where(x => !string.IsNullOrEmpty(x));
        var active = row.Values.GetValueOrDefault("IsActive") == "false" ? " (nieaktywny)" : "";
        var text = string.Join(" · ", parts);
        return (text.Length == 0 ? $"Wpis nr {row.Id}" : text) + active;
    }

    public void New()
    {
        if (definition is null || !CanEdit) return;
        editing = null; operationId = Guid.NewGuid();
        Build(new Dictionary<string, string?>());
    }

    public void Open()
    {
        if (definition is null || selected is null) return;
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
        selected = rows.FirstOrDefault(x => x.Row.Id == saved.Id);
        ChangedAll();
    });

    public void Cancel() { fields = null; editing = null; ChangedAll(); }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
