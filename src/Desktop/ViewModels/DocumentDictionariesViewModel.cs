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
    // ADR-092 §11.24: przejście do wzoru numeru wprost z pola serii.
    public bool OpensSeries => Column.Reference == "NumberingSeries";
    public string SeriesText => choice?.Id is null ? "Załóż serię…" : "Otwórz serię…";
    public Choice[] References { get; }
    public TextChoice[] Options { get; }
    public string Text { get => text; set => Set(ref text, value); }
    public bool Flag { get => flag; set => Set(ref flag, value); }
    public Choice? Reference { get => choice; set { Set(ref choice, value ?? DocumentChoices.None); Notify(nameof(SeriesText)); } }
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
    public string Key(string column) => DictionaryCellWriter.Key(definition.Name, Id, column);

    public object? Cell(string column)
    {
        if (OwnColumns.Is(column)) return OwnColumns.Cell(Row.OwnValues, column);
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

// ADR-049: SŁOWNIKI → Słowniki dokumentów i KARTOTEKI → Towary i usługi. Wpis nieużywany
// można usunąć, używany wyłącza się polem „Aktywny” (ADR-092 §11.25). ADR-057 krok 6: lista na wspólnej tabeli —
// sortowanie i autofiltr z nagłówka (MainViewModel), porcje przy przewijaniu.
public sealed class DocumentDictionariesViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Func<string, Task>? tableSelected = null,
    Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, Func<bool>? refuseChange = null,
    Func<string, Task<bool>>? confirm = null) : INotifyPropertyChanged, ICountedTable
{
    public const int Chunk = MainViewModel.TableChunk;
    private DocumentDictionaryDefinition[] definitions = [];
    private DocumentDictionaryDefinition? definition;
    private IReadOnlyList<object> marked = [];
    private bool replacing;
    private DictionaryField[]? fields;
    private DocumentDictionaryRow? editing;
    // ADR-092 §11.33: wpis, z którego powstaje kopia.
    private DocumentDictionaryRow? source;
    private Guid operationId = Guid.NewGuid();
    private string filter = "", original = "";
    private string? loadedKey;
    private bool hasMore;
    private TableCountResponse? count;
    private readonly HashSet<(string Dictionary, int Id)> inactive = [];
    private readonly Dictionary<string, Choice[]> references = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<int, string?>> referenceLabels = new(StringComparer.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    // ADR-092 §11.34: jeden ekran ma dwa wejścia z menu. Kartoteka towarów i słowniki dokumentów mają osobny tytuł i osobną listę wyboru.
    public bool IsCatalogue => OfCatalogue(definition?.Name ?? requested);
    private string? requested; // wejście z menu, zanim wczytają się definicje
    private static bool OfCatalogue(string? name) => name is "Products" or "ProductGroups";
    public string Title => IsCatalogue ? "Towary i usługi" : "Słowniki dokumentów";
    private (DocumentDictionaryDefinition[] All, bool Catalogue, DocumentDictionaryDefinition[] Shown) choices = ([], false, []);
    public DocumentDictionaryDefinition[] Definitions
    {
        get
        {
            // Ta sama tablica przy każdym odczycie — nowa czyściłaby wybór na liście.
            if (choices.All != definitions || choices.Catalogue != IsCatalogue)
                choices = (definitions, IsCatalogue, [.. definitions.Where(x => OfCatalogue(x.Name) == IsCatalogue).OrderBy(x => x.Name == "ProductGroups")]);
            return choices.Shown;
        }
    }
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
    // ADR-092 §11.23: wzór numeru jest w „Seriach numeracji”, a serię wybiera się przy rodzaju dokumentu — przejście między nimi jednym przyciskiem.
    public string? SeriesTarget => definition?.Name switch { "DocumentKinds" => "NumberingSeries", "NumberingSeries" => "DocumentKinds", _ => null };
    public const string SeriesHint = "Wzór numeru zakłada się w „Seriach numeracji”, a serię wybiera przy rodzaju dokumentu: osobno dla numeru dokumentu i dla numeru ewidencyjnego.";
    public string? Help => definition?.Name switch
    {
        "NumberingSeries" => "Wzór numeru składa się ze znaczników: {NR} — kolejny numer, {NR:3} — z zerami (007), {RRRR} albo {RR} — rok, {MM} — miesiąc, {SYMBOL} — symbol rodzaju. " +
            "Przykład: {NR}/{RRRR} z zerowaniem co rok daje 15/2026. „Kontroluj ciągłość numerów” — program pyta, co zrobić, gdy usunięcie albo zmiana dokumentu zostawia lukę, " +
            "i podpowiada wolny numer. Serię przypisz potem w słowniku „Rodzaje dokumentów”.",
        "DocumentKinds" => "Seria numeru dokumentu nadaje numer własnym fakturom; bez niej program bierze następny numer po dotychczasowych fakturach FS. " +
            "Seria numeru ewidencyjnego nadaje dodatkowy numer wewnętrzny; bez niej dokument go nie ma. Wzór otwiera albo zakłada przycisk przy polu serii.",
        _ => null
    };
    public Task Show(string name)
    {
        if (definitions.FirstOrDefault(x => x.Name == name) is { } target) Definition = target;
        return Task.CompletedTask;
    }
    // §11.24: przycisk przy polu serii — otwiera wybraną serię, a gdy jej nie ma, zaczyna nową.
    public Task OpenSeries(DictionaryField field)
    {
        if (!field.OpensSeries || definitions.FirstOrDefault(x => x.Name == "NumberingSeries") is not { } target || KeepDraft()) return Task.CompletedTask;
        var id = field.Reference?.Id;
        // Serię wyłączoną też trzeba dać otworzyć — listę wyboru zna rodzaj dokumentu, zanim zmieni się słownik.
        var inactiveSeries = inactive.Where(x => x.Dictionary == target.Name).Select(x => x.Id).ToHashSet();
        return run(async () =>
        {
            await Select(target);
            if (id is null) { Edit(null); return; }
            if (!showInactive && inactiveSeries.Contains(id.Value)) { showInactive = true; await ReadRows(0); }
            if (Rows.FirstOrDefault(x => x.Id == id) is not { } row) { report("Nie ma tej serii na liście — odszukaj ją w „Seriach numeracji”."); return; }
            Selected = row;
            Edit(row.Row);
        });
    }

    // §11.24: numery, których brakuje w serii z kontrolą ciągłości.
    public string? GapsText { get; private set; }
    public Task GapsReading { get; private set; } = Task.CompletedTask;
    private async Task ReadGaps(DocumentDictionaryRow row)
    {
        var text = await Gaps(row);
        if (editing != row) return;
        GapsText = text;
        Changed(nameof(GapsText));
    }
    private async Task<string?> Gaps(DocumentDictionaryRow row)
    {
        if (definition?.Name != "NumberingSeries" || row.Values.GetValueOrDefault("CheckContinuity") != "true") return null;
        try
        {
            var gaps = (await api.NumberingGaps(companyId, row.Id)).Where(x => x.Missing.Length > 0).ToArray();
            return gaps.Length == 0 ? "W numeracji nie ma luk." : string.Join(Environment.NewLine, gaps.Select(x =>
                $"Brakuje {(x.Field == DocumentFields.Number ? "numerów dokumentów" : "numerów ewidencyjnych")}: {string.Join(", ", x.Missing)}."));
        }
        catch (Exception error) when (error is ApiException || CellWriteQueue.IsUnknownOutcome(error)) { return "Nie udało się sprawdzić ciągłości numerów — otwórz serię ponownie."; }
    }
    // Identyfikator tabeli bieżącego słownika (widok kolumn, sortowanie, filtry).
    public string? TableId => definition is null ? null : TableCatalog.DictionaryId(definition.Name);
    public System.Collections.ObjectModel.ObservableCollection<DictionaryTableRow> Rows { get; } = [];
    public DictionaryTableRow? Selected { get => marked is [DictionaryTableRow row] ? row : null; set => Mark(value is null ? [] : [value]); }
    // ADR-092 §4.7 B: zaznaczone wpisy (RowSelection) — Ctrl+Enter w komórce wpisuje wartość do wszystkich.
    public IReadOnlyList<object> Marked { get => marked; set { if (!replacing) Mark(value ?? []); } }
    private void Mark(IReadOnlyList<object> rows) { marked = rows; Changed(nameof(Marked)); Changed(nameof(Selected)); Changed(nameof(CanOpen)); }
    public DictionaryField[]? Fields => fields;
    public bool IsEditing => fields != null;
    public bool CanOpen => Selected != null;

    // Komórki: tylko kartoteka towarów i grup, i nie w trakcie edycji wpisu w formularzu.
    private DictionaryCellWriter? cells;
    private DictionaryCellWriter Cells
    {
        get
        {
            if (cells is not null) return cells;
            cells = new(api, companyId, report, confirm ?? (_ => Task.FromResult(false)));
            cells.StatesChanged += () => Changed(nameof(CellStates));
            cells.Saved += Replace;
            return cells;
        }
    }
    // ADR-089 §12: pola własne towarów i grup — kolumny z widoku tabeli, w formularzu wpisu osobny zapis zaraz po wpisie (także nowym).
    public Func<string, TableColumn[]>? Own { get; init; }
    private string? OwnPlace => OwnColumns.PlaceOf(TableId);
    private TableColumn[] OwnTable => OwnPlace is not null && Own is { } own ? own(TableId!) : [];
    public OwnValueInput[] OwnInputs { get; private set; } = [];
    private string[] editable = [];
    public string[] EditableColumns
    {
        get
        {
            string[] next = CanEdit && fields is null && definition is { } d && DictionaryCellWriter.Editable.Contains(d.Name) ? [.. d.Columns.Select(x => x.Name), .. OwnTable.Select(x => x.Id)] : [];
            if (!next.SequenceEqual(editable)) editable = next;
            return editable;
        }
    }
    public string? CellHint => EditableColumns.Length == 0 ? null : "Wartości zmienisz też wprost w tabeli; Ctrl+Enter wpisuje wartość do wszystkich zaznaczonych wierszy.";
    public IReadOnlyDictionary<string, TableCellState> CellStates => Cells.States;
    public bool HasPendingCells => cells?.HasPending == true;
    public void StopCellWrites() => cells?.Stop();

    private Func<object, TableColumn, CellEditorSpec?>? editor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => editor ??= (row, column) =>
    {
        if (row is not DictionaryTableRow entry || definition?.Columns.FirstOrDefault(x => x.Name == column.Id) is not { Type: "ref" or "choice" } c) return null;
        var current = entry.Row.Values.GetValueOrDefault(c.Name);
        var items = c.Type == "choice" ? (c.Choices ?? []).Select(x => new CellChoice(x, DocumentDictionaries.ChoiceLabel(x) ?? x))
            : references.GetValueOrDefault(c.Reference!, []).Where(x => x.Id is { } id && !(c.Reference == definition.Name && id == entry.Id) && (!inactive.Contains((c.Reference!, id)) || Text(id) == current))
                .Select(x => new CellChoice(Text(x.Id!.Value), x.Label));
        return new(CellEditorKinds.Choice, [.. c.Required ? [] : new[] { new CellChoice(null, "(brak)") }, .. items], Selected: current);
    };
    private static string Text(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public Task WriteCell(DictionaryTableRow row, string column, string? text, CellChoice? choice, bool toMarked)
    {
        if (definition is null || !EditableColumns.Contains(column) || !Rows.Contains(row)) return Task.CompletedTask;
        var rows = toMarked && marked.Contains(row) ? marked.OfType<DictionaryTableRow>().ToArray() : [row];
        if (OwnColumns.Is(column)) return OwnTable.FirstOrDefault(x => x.Id == column) is { } own ? Cells.WriteOwn(definition.Name, OwnPlace!, own, row, rows, text) : Task.CompletedTask;
        if (definition.Columns.FirstOrDefault(x => x.Name == column) is not { } c) return Task.CompletedTask;
        return Cells.Write(definition.Name, c, row, rows, text, choice?.Label);
    }

    // Zapisany wpis w miejscu dawnego — zaznaczenie i kolejność zostają.
    private void Replace(string name, DocumentDictionaryRow saved)
    {
        if (definition?.Name != name || Rows.FirstOrDefault(x => x.Id == saved.Id) is not { } old) return;
        var fresh = new DictionaryTableRow(definition, saved, referenceLabels);
        replacing = true;
        try { TableRows.Replace(Rows, Rows.IndexOf(old), fresh); }
        finally { replacing = false; }
        if (marked.Contains(old)) Mark([.. marked.Select(x => ReferenceEquals(x, old) ? fresh : x)]);
    }
    // ADR-092 §11.25: lista pokazuje wpisy aktywne, wyłączone — na życzenie.
    private bool showInactive, hidesInactive;
    public bool HasInactive => definition?.Columns.Any(x => x.Name == ActiveRows.Column) == true;
    public bool ShowInactive
    {
        get => showInactive;
        set
        {
            if (value == showInactive) return;
            if (refuseChange?.Invoke() == true) { Changed(); return; }
            showInactive = value; Changed();
            _ = Search();
        }
    }
    public bool HasMore => hasMore;
    public string Filter { get => filter; set { filter = value; Changed(); } }
    public string EditorTitle => editing is not null ? $"Wpis nr {editing.Id}" : source is null ? "Nowy wpis" : $"Nowy wpis — kopia {Name(source)}";
    // ADR-079 §10: pod tabelą tylko stan pustej listy; liczba wpisów — na pasku stanu okna.
    public string Status => definition is not null && Rows.Count == 0
        ? hidesInactive && count is { Total: > 0 } ? "Brak aktywnych wpisów — wyłączone pokaże ptaszek „Pokaż nieaktywne”." : "Brak wpisów." : "";
    public string CountText => definition is null ? "" : TableCounts.Text("Wpisy", count, Rows.Count, hasMore);
    public string CountHint => definition is null ? "" : TableCounts.Hint("Wpisy", IsCatalogue ? $"kartoteki „{definition.Label}”" : $"słownika „{definition.Label}”", hidesInactive ? "tylko aktywne, filtr, autofiltr" : "filtr, autofiltr", count, hasMore);
    public bool IsDirty => fields != null && (Snapshot() != original || OwnInputs.Any(x => x.IsChanged));

    public Task Load(string? name)
    {
        requested = name;
        return run(async () =>
        {
            definitions = await api.DocumentDictionaryDefinitions(companyId);
            await Select(definitions.FirstOrDefault(x => x.Name == name) ?? definitions.First(x => !OfCatalogue(x.Name)));
        });
    }

    private async Task Select(DocumentDictionaryDefinition value)
    {
        var changedTable = definition?.Name != value.Name;
        definition = value; fields = null; editing = null; source = null; GapsText = null;
        if (changedTable) filter = "";
        references.Clear(); referenceLabels.Clear(); inactive.Clear();
        foreach (var reference in value.Columns.Where(x => x.Reference != null).Select(x => x.Reference!).Distinct())
        {
            var target = definitions.First(x => x.Name == reference);
            var list = await api.DocumentDictionaryRows(companyId, reference);
            references[reference] = [DocumentChoices.None, .. list.Select(x => new Choice(x.Id, Summary(target, x)))];
            foreach (var row in list.Where(x => x.Values.GetValueOrDefault("IsActive") == "false")) inactive.Add((reference, row.Id));
            var code = DocumentDictionaries.CodeColumn(target);
            referenceLabels[reference] = list.ToDictionary(x => x.Id, x => DocumentDictionaries.ReferenceLabel(code is null ? null : x.Values.GetValueOrDefault(code), x.Values.GetValueOrDefault("Name")));
        }
        if (tableSelected != null) await tableSelected(TableId!);
        await ReadRows(0);
    }

    public Task Search() => definition is null ? Task.CompletedTask : run(() => ReadRows(0));
    // ADR-092 §11.32: powrót z dokumentów towaru — ten sam filtr, wczytane wiersze i zaznaczenie, świeże dane.
    public Task Returned()
    {
        var (shown, ids) = (Rows.Count, marked.OfType<DictionaryTableRow>().Select(x => x.Id).ToHashSet());
        return run(async () =>
        {
            await ReadRows(0);
            while (hasMore && Rows.Count < shown) await ReadRows(Rows.Count);
            Mark([.. Rows.Where(x => ids.Contains(x.Id))]);
        });
    }
    public Task LoadMore() => definition is null || !hasMore ? Task.CompletedTask : run(() => ReadRows(Rows.Count));

    public DocumentDictionarySearchRequest Request(TableFilter[]? others = null, bool forValues = false, string? valuesOf = null)
    {
        var columnFilters = forValues ? others : filters?.Invoke(TableId!);
        var order = sort?.Invoke(TableId!);
        return new(DocumentText.Text(filter), Sort: order is { Length: > 0 } ? order : null, Filters: columnFilters is { Length: > 0 } ? columnFilters : null,
            OnlyActive: HasInactive && ActiveRows.Hides(showInactive, columnFilters, valuesOf));
    }

    public Task<TableColumnValuesResponse> ColumnValues(string column, string? search, TableFilter[] others) =>
        api.DocumentDictionaryColumnValues(companyId, definition!.Name, new(Request(others, true, column), column, search));

    private readonly TableChunks<DocumentDictionaryRow> chunks = new(x => x.Id, x => x.RowVersion);
    public bool IsShifted => chunks.Shifted;
    public Task<bool> IsCurrent() => chunks.IsCurrent(Rows.Select(x => x.Row));

    private async Task ReadRows(int start)
    {
        var request = Request();
        hidesInactive = request.OnlyActive;
        var key = definition!.Name + System.Text.Json.JsonSerializer.Serialize(request);
        if (key != loadedKey || start != Rows.Count) start = 0;
        var name = definition.Name;
        Task<DocumentDictionaryRow[]> Page(int offset, int limit) => api.SearchDocumentDictionary(companyId, name, request with { Offset = offset, Limit = limit });
        var next = chunks.Accept(await Page(TableChunks.Offset(start), Chunk + 1), start, Rows.Select(x => x.Row), Page);
        var kept = marked.OfType<DictionaryTableRow>().Select(x => x.Key("")).ToHashSet();
        replacing = start == 0;
        try
        {
            if (start == 0) { Rows.Clear(); cells?.Reloaded(); }
            foreach (var row in next) Rows.Add(new DictionaryTableRow(definition, row, referenceLabels));
        }
        finally { replacing = false; }
        if (start == 0) marked = [.. Rows.Where(x => kept.Contains(x.Key("")))];
        hasMore = chunks.More; loadedKey = key;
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
        if (cells?.HasSaving == true) { report("Trwa zapis komórki — spróbuj ponownie za chwilę."); return true; }
        if (!IsDirty) return false;
        report("Słownik zawiera niezapisane zmiany. Zapisz wpis lub anuluj edycję.");
        return true;
    }

    public void New()
    {
        if (definition is null || !CanEdit || KeepDraft()) return;
        Edit(null);
    }

    public void Open()
    {
        if (definition is null || Selected is not { } selected || KeepDraft()) return;
        Edit(selected.Row);
    }

    // ADR-092 §11.33: kopia wpisu w formularzu — wszystkie wartości (także pola własne) oprócz symbolu, który musi być inny. Zapisuje dopiero „Zapisz wpis”.
    public bool CanDuplicate => CanEdit && definition is not null && (fields is null ? Selected is not null : editing is not null);
    public void Duplicate()
    {
        if (!CanDuplicate || KeepDraft()) return;
        var copied = editing ?? Selected!.Row;
        Edit(null, copied);
        var code = DocumentDictionaries.CodeColumn(definition!) is { } column ? definition!.Columns.Single(x => x.Name == column).Label.ToLowerInvariant() : null;
        report($"Kopia wpisu {Name(copied)} jest w formularzu. " + (code is null ? "Zmień to, co ma być inne," : $"Wpisz nowy {code}, zmień to, co ma być inne,") + " i zapisz wpis." +
            (definition!.Name == "DocumentKinds" && (copied.Values.GetValueOrDefault("DocumentNumberSeriesId") ?? copied.Values.GetValueOrDefault("NumberingSeriesId")) is not null
                ? " Seria numeracji jest ta sama, więc oba rodzaje będą miały wspólne numery — osobne dostaną po wybraniu innej serii." : ""));
    }
    private string Name(DocumentDictionaryRow row) =>
        DocumentDictionaries.ReferenceLabel(DocumentDictionaries.CodeColumn(definition!) is { } code ? row.Values.GetValueOrDefault(code) : null, row.Values.GetValueOrDefault("Name"))
            is { Length: > 0 } label ? $"„{label}”" : $"nr {row.Id}";
    private Dictionary<string, string?> CopyOf(DocumentDictionaryRow row)
    {
        var values = new Dictionary<string, string?>(row.Values);
        if (DocumentDictionaries.CodeColumn(definition!) is { } code) values[code] = null;
        if (HasInactive) values[ActiveRows.Column] = "true";
        return values;
    }

    // Formularz wpisu; null — nowy, pusty albo jako kopia (copied).
    private void Edit(DocumentDictionaryRow? row, DocumentDictionaryRow? copied = null)
    {
        editing = row; source = copied; GapsText = null;
        if (row is null) operationId = Guid.NewGuid();
        Build(row?.Values ?? (copied is null ? new Dictionary<string, string?>() : CopyOf(copied)));
        if (row is not null) GapsReading = ReadGaps(row);
    }

    private void Build(IReadOnlyDictionary<string, string?> values)
    {
        fields = definition!.Columns.Select(c => new DictionaryField(c, values.GetValueOrDefault(c.Name),
            c.Reference is { } r && references.TryGetValue(r, out var list) ? list : [])).ToArray();
        // Kopia jest od razu niezapisaną zmianą.
        original = source is null ? Snapshot() : "";
        OwnInputs = OwnValueInput.Create(OwnTable.Select(x => OwnColumns.Field(OwnPlace!, x)), (editing ?? source)?.OwnValues, () => { }, source is not null);
        ChangedAll();
    }

    private string Snapshot() => fields is null ? "" : string.Join("\u001f", fields.Select(x => x.Value() ?? ""));

    public Task Save() => run(async () =>
    {
        if (definition is null || fields is null || !CanEdit) return;
        var values = fields.ToDictionary(x => x.Column.Name, x => x.Value());
        var own = OwnValueInput.Changes(OwnInputs);
        // Zmienione są tylko pola własne — wpis zostaje w tej samej wersji.
        var saved = editing is { } same && own.Length > 0 && Snapshot() == original ? same : editing is null
            ? await api.SaveDocumentDictionaryRow(companyId, definition.Name, null, new DocumentDictionaryWriteRequest(values, OperationId: operationId))
            : await api.SaveDocumentDictionaryRow(companyId, definition.Name, editing.Id, new DocumentDictionaryWriteRequest(values, editing.RowVersion));
        report($"Zapisano wpis słownika „{definition.Label}” i historię zmian." + (await Gaps(saved) is { } gaps ? " " + gaps.ReplaceLineEndings(" ") : ""));
        if (own.Length > 0)
        {
            // Wpis jest już zapisany: ponowny zapis po odmowie ma dotyczyć jego, a nie zakładać drugi.
            editing = saved; original = Snapshot();
            await api.SaveOwnFields(companyId, OwnPlace!, saved.Id, new(own));
        }
        fields = null; editing = null; source = null;
        // Wpis mógł być wskazywany przez inne słowniki — odświeżamy też listy wyboru.
        await Select(definition);
        marked = Rows.Where(x => x.Row.Id == saved.Id).ToArray();
        ChangedAll();
    });

    // ADR-092 §11.25: usunięcie wpisu otwartego albo zaznaczonego. Używanego serwer nie usuwa — program proponuje wtedy wyłączenie.
    public bool CanDelete => CanEdit && definition is not null && (fields is null ? Selected is not null : editing is not null);
    public Task Delete()
    {
        if (!CanDelete || KeepDraft()) return Task.CompletedTask;
        var (target, row) = (definition!, editing ?? Selected!.Row);
        return run(async () =>
        {
            try
            {
                if (await DocumentQuestions.Ask(agreement => api.DeleteDocumentDictionaryRow(companyId, target.Name, row.Id, row.RowVersion, agreement), confirm) is null)
                { report("Wpis został bez zmian."); return; }
                report($"Usunięto wpis słownika „{target.Label}”. Ślad został w historii zmian.");
            }
            catch (ApiException used) when (used.Code == "dictionary_item_used" && confirm is not null && row.Values.GetValueOrDefault(ActiveRows.Column) == "true")
            {
                if (!await confirm(used.Message + Environment.NewLine + Environment.NewLine + "Wyłączyć go? Zniknie z list wyboru, a to, co już zapisano, się nie zmieni."))
                { report("Wpis został bez zmian."); return; }
                await api.SaveDocumentDictionaryRow(companyId, target.Name, row.Id, new DocumentDictionaryWriteRequest(new(row.Values) { [ActiveRows.Column] = "false" }, row.RowVersion));
                report("Wyłączono wpis. Na liście pokaże go ptaszek „Pokaż nieaktywne”.");
            }
            await Select(target);
        });
    }

    public void Cancel() { fields = null; editing = null; source = null; ChangedAll(); }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
