using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Definicja pola własnego na liście. Wartości wpisuje się przy rekordach firm (OwnFieldTable), nie tutaj.
public sealed class OwnFieldRow(OwnFieldItem item) : EditorRow, ITableRowValues
{
    public OwnFieldItem Item => item;
    public object? Cell(string column) => column switch
    {
        "Label" => item.Field.Label,
        "Place" => OwnFieldPlaces.Label(item.Field.Place),
        "Kind" => OwnFieldKinds.Label(item.Field.Kind),
        "Options" => item.Field.Options is { } options ? string.Join("; ", options) : null,
        "Formula" => OwnFieldPlaces.IsInJpk(item.Field.Place) ? JpkDataCatalog.OwnName(item.Field) : null,
        "IsActive" => item.IsActive,
        _ => null
    };
}

// ADR-089 §12: Ustawienia instalacji → Pola własne — pola, które administrator dodaje do kartotek, dokumentów i ewidencji wszystkich firm. Zmienia się nazwę
// na ekranach, listę wartości i widoczność; miejsce, rodzaj i nazwa w formułach zostają, bo wskazują wpisane już wartości.
public sealed class OwnFieldsViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "JpkOwnFields"; // nazwa sprzed ADR-089 §12 — zostaje, żeby nie stracić zapisanych układów kolumn
    private const string CountName = "Pola własne";
    public static readonly TaxCodeChoice[] PlaceChoices = [.. OwnFieldPlaces.All.Select(x => new TaxCodeChoice(x, OwnFieldPlaces.Label(x)))];
    public static readonly TaxCodeChoice[] KindChoices = [.. OwnFieldKinds.All.Select(x => new TaxCodeChoice(x, OwnFieldKinds.Label(x)))];
    private static readonly TaxCodeChoice TextKind = KindChoices.Single(x => x.Code == OwnFieldKinds.Text);

    private readonly IVatowiecApiClient api;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<TableSort[]>? sort;
    private readonly Func<TableFilter[]>? filters;
    private readonly CellEdits edits;
    private OwnFieldRow[] all = [], rows = [];
    private OwnFieldRow? current;
    public event PropertyChangedEventHandler? PropertyChanged;

    public OwnFieldsViewModel(IVatowiecApiClient api, Func<Func<Task>, Task> run, Action<string> report, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null)
    {
        (this.api, this.run, this.report, this.sort, this.filters) = (api, run, report, sort, filters);
        edits = new(run, report);
    }

    // Po zmianie definicji: odświeżenie kolumn tabel otwartej firmy (podaje MainViewModel). Argument — miejsce pola.
    public Func<string, Task>? FieldsChanged { get; init; }

    // ADR-089 §14: ekran otwarty z menu tabeli pokazuje tylko pola jej miejsca; „Pokaż pola wszystkich miejsc” zdejmuje to ograniczenie.
    public string? Place { get; set; }
    public bool IsFromTable { get; init; }
    public bool HasPlace => Place is not null;
    public bool CanShowAllPlaces => HasPlace && IsList;
    public string PlaceText => HasPlace ? $"Miejsce: {OwnFieldPlaces.Label(Place)}  ✕" : "";
    public string Title => HasPlace ? $"Pola własne — {OwnFieldPlaces.Label(Place)}" : "Pola własne";
    public void ShowAllPlaces() { Place = null; Arrange(current?.Item.Id); }
    private OwnFieldRow[] InPlace => HasPlace ? [.. all.Where(x => x.Item.Field.Place == Place)] : all;

    public OwnFieldRow[] Rows => rows;
    public OwnFieldRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
    public bool IsForm { get; private set; }
    public bool IsList => !IsForm;
    public string CountText => IsForm ? "" : TableCounts.Text(CountName, TableCounts.Local(rows.Length, InPlace.Length), rows.Length, false);
    public string CountHint => IsForm ? "" : TableCounts.Hint(CountName, "", "autofiltr", TableCounts.Local(rows.Length, InPlace.Length), false);
    public string StateText => IsForm ? "Miejsca i rodzaju pola nie da się później zmienić."
        : HasPlace && InPlace.Length == 0 ? $"Nie ma jeszcze pól własnych w miejscu „{OwnFieldPlaces.Label(Place)}”. „Dodaj pole” tworzy nowe — pojawi się w formularzu i w tabeli wszystkich firm."
        : all.Length == 0 ? "Nie ma jeszcze pól własnych. „Dodaj pole” tworzy nowe — pojawi się w formularzach i tabelach wszystkich firm."
        : "Pola własne są w formularzach i tabelach wszystkich firm. Niepotrzebne pole ukryj — wpisane wartości zostaną.";

    // ADR-092 §11.25: domyślnie pola widoczne w formularzach; ukryte — na życzenie.
    private bool showHidden;
    public bool ShowHidden { get => showHidden; set { if (value == showHidden) return; showHidden = value; Arrange(current?.Item.Id); } }
    private IEnumerable<OwnFieldRow> Shown(TableFilter[]? filters, string? valuesOf = null) =>
        ActiveRows.Hides(showHidden, filters, valuesOf) ? InPlace.Where(x => x.Item.IsActive) : InPlace;

    private void Accept(OwnFieldItem[] items, int? id) { all = [.. items.Select(x => new OwnFieldRow(x))]; Arrange(id); }

    private void Arrange(int? id)
    {
        rows = LocalTable.Apply(Shown(filters?.Invoke()), TableCatalog.JpkOwnFields, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        current = InPlace.FirstOrDefault(x => x.Item.Id == id) ?? rows.FirstOrDefault();
        ChangedAll();
    }

    public Task Arrange() { Arrange(current?.Item.Id); return Task.CompletedTask; }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(Shown(others, column), TableCatalog.JpkOwnFields, column, others, search, (row, id) => row.Cell(id));

    public Task Load() => run(async () => Accept(await api.OwnFieldDefinitions(), current?.Item.Id));

    // --- Nowe pole ---

    private TaxCodeChoice newPlace = PlaceChoices[0], newKind = TextKind;
    private string newLabel = "", newName = "";
    private bool ownName; // nazwę w formułach zmienił użytkownik — przestaje wynikać z nazwy na ekranach
    public TaxCodeChoice NewPlace { get => newPlace; set { if (value is null || value == newPlace) return; newPlace = value; ChangedAll(); } }
    public TaxCodeChoice NewKind { get => newKind; set { if (value is null || value == newKind) return; newKind = value; ChangedAll(); } }
    public string NewLabel { get => newLabel; set { if (value is null || value == newLabel) return; newLabel = value; if (!ownName) newName = NameOf(value); ChangedAll(); } }
    public string NewName { get => newName; set { if (value is null || value == newName) return; (newName, ownName) = (value, true); ChangedAll(); } }
    public string NewOptions { get; set; } = "";
    public bool IsNewChoice => newKind.Code == OwnFieldKinds.Choice;
    // Nazwa w formułach jest potrzebna tylko polom, z których korzystają pliki JPK; pozostałym nadaje ją program.
    public bool IsNewInJpk => OwnFieldPlaces.IsInJpk(newPlace.Code);
    public string NewFormulaName => newName.Length == 0 || !IsNewInJpk ? "" : "W formułach plików JPK: " + JpkDataCatalog.OwnName(NewField(null));
    private OwnField NewField(string[]? options) => new(newPlace.Code!, newName.Trim(), newLabel.Trim(), newKind.Code!, options);

    public static string NameOf(string label)
    {
        var plain = label.Trim().ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD);
        var name = new string([.. plain.Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).Select(x => char.IsAsciiLetterOrDigit(x) ? x : '_')]).Trim('_');
        while (name.Contains("__")) name = name.Replace("__", "_");
        name = name.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_');
        return name.Length > 64 ? name[..64] : name;
    }

    private static string[]? OptionsOf(string? text) => text?.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } x ? x : null;

    public void Start()
    {
        // Miejsce tabeli, z której otwarto ekran; bez niej zostaje miejsce zaznaczonego pola — kolejne pola dodaje się zwykle w tej samej kartotece.
        (newPlace, newKind, newLabel, newName, ownName, NewOptions, IsForm) =
            (PlaceChoices.FirstOrDefault(x => x.Code == (Place ?? current?.Item.Field.Place)) ?? PlaceChoices[0], TextKind, "", "", false, "", true);
        ChangedAll();
    }

    public void Cancel() { IsForm = false; ChangedAll(); }

    public Task SaveNew() => run(async () =>
    {
        var field = NewField(IsNewChoice ? OptionsOf(NewOptions) : null);
        if (field.Problem() is { } problem) throw new ArgumentException(problem);
        var saved = await api.CreateOwnField(new(field, true, null));
        IsForm = false;
        await Read(saved);
        report($"Dodano pole „{saved.Field.Label}” ({OwnFieldPlaces.Label(saved.Field.Place)})." + (OwnFieldPlaces.IsInJpk(saved.Field.Place) ? $" W formułach plików JPK: {JpkDataCatalog.OwnName(saved.Field)}." : ""));
    });

    private async Task Read(OwnFieldItem changed)
    {
        Accept(await api.OwnFieldDefinitions(), changed.Id);
        if (FieldsChanged is { } refresh) await refresh(changed.Field.Place);
    }

    // --- Zmiana pola ---

    public bool CanToggle => IsList && current is not null;
    public string ToggleLabel => current?.Item.IsActive == false ? "Pokaż pole" : "Ukryj pole";
    public Task Toggle() => !CanToggle ? Task.CompletedTask : run(async () =>
    {
        var x = current!.Item;
        await Save(x, x.Field, !x.IsActive);
        report(x.IsActive ? $"Pole „{x.Field.Label}” ukryte. Wpisane wartości zostały w firmach, a pole pokaże ptaszek „Pokaż ukryte”." : $"Pole „{x.Field.Label}” znowu widoczne.");
    });

    private async Task Save(OwnFieldItem x, OwnField field, bool active)
    {
        try { await api.SaveOwnField(x.Id, new(field, active, x.RowVersion)); }
        catch
        {
            Accept(await api.OwnFieldDefinitions(), x.Id);
            throw;
        }
        await Read(x);
    }

    public string[] EditableColumns => ["Label", "Options", "IsActive"];
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(OwnFieldRow row, string column, string? text) =>
        !all.Contains(row) || !EditableColumns.Contains(column) ? Task.CompletedTask : edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if ((text ?? "").Trim() == (TableFilters.Canonical(row.Cell(column)) ?? "")) return;
        var (x, value) = (row.Item, DocumentText.Text(text));
        await Save(x, column switch
        {
            "Label" => x.Field with { Label = value ?? "" },
            "Options" when x.Field.Kind != OwnFieldKinds.Choice => throw new ArgumentException("Listę wartości ma tylko pole „wybór z listy”."),
            "Options" => x.Field with { Options = OptionsOf(value) },
            _ => x.Field
        }, column == "IsActive" ? value == "true" : x.IsActive);
    });

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll()
    {
        foreach (var name in new[] { nameof(Rows), nameof(Current), nameof(IsForm), nameof(IsList), nameof(ShowHidden), nameof(CountText), nameof(CountHint), nameof(StateText), nameof(CellStates),
            nameof(NewPlace), nameof(NewKind), nameof(NewLabel), nameof(NewName), nameof(NewOptions), nameof(IsNewChoice), nameof(IsNewInJpk), nameof(NewFormulaName), nameof(CanToggle), nameof(ToggleLabel) }) Changed(name);
    }
}
