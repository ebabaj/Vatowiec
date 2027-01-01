using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz ekranu reguł: zestaw z listy, pole zestawu, parametr, stawka, krok, własna dana, przykład albo okres próbnego przeliczenia.
public sealed class TaxRuleRow(string key, int index, object item, Func<string, object?> cell) : EditorRow, ITableRowValues
{
    public string Key => key;
    public int Index => index; // miejsce w zestawie, od 0
    public object Item => item; // ID rekordu na pasku stanu
    public object? Cell(string column) => cell(column);
}

// Pole zestawu w widoku „Zestaw”.
public sealed record TaxRuleField(string Code, string Label, string Hint);

// ADR-086 §5: Ustawienia instalacji → Reguły podatkowe. Lista zestawów (programu i własnych), a po otwarciu zestawu — jedna tabela zależna
// od części: zestaw, parametry, stawki, kroki, własne dane, przykłady, próbne przeliczenie. Zmieniać można tylko szkic: każda komórka zapisuje
// cały szkic z wersją, a serwer odsyła uwagi i wyniki przykładów. Podatku klient nie liczy.
public sealed class TaxRulesViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string Sets = "Sets";
    public const string Trial = "Trial";
    private const int ShownProblems = 6;

    public static readonly TaxCodeChoice[] Sections =
    [
        .. new[] { TaxRuleSections.Set, TaxRuleSections.Parameters, TaxRuleSections.Rates, TaxRuleSections.Steps, TaxRuleSections.OwnData, TaxRuleSections.Examples }
            .Select(x => new TaxCodeChoice(x, TaxRuleSections.Label(x))),
        new(Trial, "Próbne przeliczenie")
    ];
    public static readonly string[] Tables =
        ["TaxRuleSets", "TaxRuleSet", "TaxRuleParameters", "TaxRuleRates", "TaxRuleSteps", "TaxRuleOwnData", "TaxRuleExamples", "TaxRuleTrial"];
    public static string TableOf(string section) => section switch { Sets => "TaxRuleSets", TaxRuleSections.Set => "TaxRuleSet", _ => "TaxRule" + section };

    private static readonly TaxRuleField[] Fields =
    [
        new("Form", "Rodzaj zestawu", "Ryczałt, skala, podatek liniowy albo środki trwałe."),
        new("FromPeriod", "Pierwszy okres", "Miesiąc, np. 01.2028. Gdy reguły zmieniają się w środku roku, potrzebne są dwa zestawy."),
        new("ToPeriod", "Ostatni okres", "Miesiąc, np. 12.2028. Każdy okres liczy się regułami swojego zestawu od początku roku."),
        new("Name", "Nazwa", "Nazwa na liście i w rozliczeniu."),
        new("Source", "Źródło prawne", "Ustawa i pozycja Dziennika Ustaw, z której są stawki i progi."),
        new("PaymentDay", "Dzień wpłaty", "Dzień następnego miesiąca, np. 20. Sobota, niedziela i święto przesuwają termin na najbliższy dzień roboczy."),
        new("LastPaymentDate", "Termin za ostatni okres roku", "Dzień i miesiąc następnego roku, np. 20.01 albo 28.02."),
        new("Notes", "Uwagi", "Dowolny opis — nie wpływa na obliczenie.")
    ];

    private readonly IVatowiecApiClient api;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private CellEdits edits;
    private TaxRuleSetSummary[] sets = [];
    private TaxRuleSetDetails? details;
    private TaxRuleTrialResponse? trial;
    private TaxRuleRow[] all = [], rows = [];
    private TaxRuleRow? current;
    private string section = Sets;
    private string trialYear = "";
    private string? listKey; // zestaw wskazany na liście przed otwarciem
    public event PropertyChangedEventHandler? PropertyChanged;

    public TaxRulesViewModel(IVatowiecApiClient api, Func<Func<Task>, Task> run, Action<string> report, CompanyResponse[] companies,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null)
    {
        this.api = api; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report);
        Companies = [.. companies.Where(x => x.Permissions.Contains("ViewDocuments", StringComparer.Ordinal)).Select(x => new TaxCodeChoice(x.CompanyId.ToString(), x.Name))];
        TrialCompany = Companies.FirstOrDefault();
    }

    // --- Stan ---

    public TaxRuleSetDetails? Details => details;
    public bool IsList => details is null;
    public bool IsOpen => details is not null;
    public bool IsDraft => details?.Summary.Status == TaxRuleStatuses.Draft;
    public bool IsOwn => details?.Summary.Id is not null;
    private TaxRuleSetSummary? Chosen => details?.Summary ?? current?.Item as TaxRuleSetSummary;
    public bool HasChosen => Chosen is not null;
    public bool CanDelete => Chosen?.Id is not null;
    public string DeleteLabel => Chosen?.Status == TaxRuleStatuses.Draft ? "Usuń szkic…" : "Usuń własny zestaw…";
    public string DeleteQuestion => Chosen is not { } x ? "" : x.Status == TaxRuleStatuses.Approved
        ? $"Usunąć obowiązujący własny zestaw „{x.Name}” ({PeriodsOf(x)})? Dla tych okresów wrócą reguły programu, a gdy ich nie ma — rozliczenie będzie wstrzymane. Zapisane rozliczenia się nie zmienią."
        : $"Usunąć szkic „{x.Name}” ({PeriodsOf(x)})?";

    // Środki trwałe (ADR-087) mają same parametry i stawki — bez kroków, przykładów i próbnego przeliczenia.
    private bool IsAssets => details?.Set.Form == AssetRules.Form;
    private static readonly string[] AssetSections = [TaxRuleSections.Set, TaxRuleSections.Parameters, TaxRuleSections.Rates];
    private static readonly TaxCodeChoice[] SectionsOfAssets = [.. Sections.Where(x => AssetSections.Contains(x.Code))];
    public TaxCodeChoice[] VisibleSections => IsAssets ? SectionsOfAssets : Sections;

    public string Section => section;
    public TaxCodeChoice? SelectedSection
    {
        get => Sections.FirstOrDefault(x => x.Code == section);
        set
        {
            // Pasek części przy chowaniu ekranu oddaje null — część zostaje.
            if (value?.Code is not { } code || code == section || details is null) return;
            section = code;
            Arrange(null);
        }
    }
    public string TableId => TableOf(section);
    private TableDefinition Table => TableCatalog.Find(TableId)!;

    public string Title => details is not { } x ? "" : $"{x.Set.Name} — {TaxRuleValidator.FormLabel(x.Set.Form)}, {x.Set.Periods}";
    public string StateText => details is not { } x ? "Reguły programu obowiązują, dopóki nie zatwierdzisz własnego zestawu na te same okresy." : x.Summary.Status switch
    {
        TaxRuleStatuses.Draft => "Szkic — jeszcze nie obowiązuje. " + (x.Problems.Length > 0 ? "Popraw uwagi i zatwierdź."
            : WrongExamples > 0 ? "Nie wszystkie przykłady wychodzą — popraw reguły albo przykład." : "Nie ma uwag — sprawdź próbne przeliczenie i zatwierdź."),
        TaxRuleStatuses.Approved => $"Własny zestaw, obowiązuje w całej instalacji{(x.Summary.UpdatedAtUtc is { } at ? $" od {at.ToLocalTime():dd.MM.yyyy HH:mm}" : "")}{(x.Summary.UpdatedBy is { } by ? $" ({by})" : "")}. Zmienia się go przez „Popraw”.",
        _ => "Reguły programu — tylko do odczytu. „Popraw” tworzy z nich własny szkic."
    };

    private int WrongExamples => details is not { } x ? 0 : x.Examples.Zip(x.Set.Examples).Count(e => e.First.Tax != e.Second.Tax);
    public string ProblemsText => details is not { Problems: { Length: > 0 } problems } ? IsTrial ? trial?.Problem ?? "" : ""
        : string.Join("\n", problems.Take(ShownProblems).Select(x => x.ToString())) + (problems.Length > ShownProblems ? $"\n… i jeszcze {problems.Length - ShownProblems}." : "");

    // Nazwy i funkcje, których można użyć w formułach tego zestawu.
    public bool IsHelpShown { get; private set; }
    public void ToggleHelp() { IsHelpShown = !IsHelpShown; ChangedAll(); }
    public string HelpText
    {
        get
        {
            if (details is not { Set: var set }) return "";
            static string Lines(IEnumerable<(string Name, string Description)> items) => string.Join("\n", items.Select(x => $"   {x.Name} — {x.Description}"));
            if (set.Form == AssetRules.Form)
                return "Wartości wpisuje się jako liczby, np. 213 000 albo 1,4. Nazwy są stałe — po nich sięga program:\n" + Lines(AssetRules.Names)
                    + "\n\nStawka odnosi się do symbolu KŚT. Program podpowiada najdokładniejszą: rodzaj (3 cyfry) przed podgrupą (2) i grupą (1).";
            return "Formuły pisze się jak w Excelu: + − * / ( ), porównania = <> < <= > >=, argumenty po średniku, przecinek dziesiętny; 4,9% można zapisać jako 0,049.\n\nFunkcje:\n"
                + Lines(TaxFormula.Functions)
                + "\n\nDane, które zna program (kwoty od początku roku):\n" + Lines(TaxRuleNames.Data(set.Form))
                + "\n\nZnane dopiero w trakcie liczenia:\n" + Lines(TaxRuleNames.Calculated(set.Form))
                + "\n\nParametry, których program wymaga:\n" + Lines(TaxRuleNames.Required(set.Form))
                + (TaxRuleNames.Optional(set.Form) is { Length: > 0 } optional ? "\n\nParametry nieobowiązkowe (tylko informacja na ekranie):\n" + Lines(optional) : "")
                + (set.OwnData.Length == 0 ? "" : "\n\nWłasne dane tego zestawu:\n" + Lines(set.OwnData.Select(x => (x.Name, x.Description))))
                + "\n\nKroki liczy się w kolejności na liście. „Najwyżej” — tyle można odliczyć, „Pod warunkiem” — krok działa tylko wtedy, gdy warunek jest spełniony.";
        }
    }

    public TaxRuleRow[] Rows => rows;
    public TaxRuleRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
    public string PartLabel => CountName;
    private string CountName => section switch { Sets => "Zestawy reguł", Trial => "Okresy", TaxRuleSections.Set => "Pola zestawu", _ => TaxRuleSections.Label(section) };
    public string CountText => TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => TableCounts.Hint(CountName, "", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    private static string PeriodsOf(TaxRuleSetSummary x) =>
        x.FromPeriod == x.ToPeriod ? ClosedPeriodAreas.Month(x.FromPeriod) : $"{ClosedPeriodAreas.Month(x.FromPeriod)}–{ClosedPeriodAreas.Month(x.ToPeriod)}";
    private static string Key(TaxRuleSetSummary x) => $"{Sets}:{x.Id?.ToString(CultureInfo.InvariantCulture) ?? x.Form + ":" + x.Version}";

    // --- Odczyt i przejścia ---

    public Task Load() => run(ReadList);

    private async Task ReadList()
    {
        sets = await api.TaxRuleSets();
        details = null; trial = null; section = Sets; IsHelpShown = false;
        Arrange(listKey ?? current?.Key);
    }

    private Task<TaxRuleSetDetails> Read(TaxRuleSetSummary x) => x.Id is { } id ? api.TaxRuleSet(id) : api.BuiltInTaxRuleSet(x.Form, x.Version);

    public Task Refresh() => run(async () =>
    {
        if (details?.Summary is { } x) Accept(await Read(x));
        else await ReadList();
    });

    public Task Open() => current?.Item is not TaxRuleSetSummary x ? Task.CompletedTask : run(async () => Show(await Read(x)));

    private void Show(TaxRuleSetDetails opened)
    {
        listKey = Key(opened.Summary);
        section = TaxRuleSections.Set; current = null; trial = null;
        trialYear = (opened.Set.ToPeriod / 100).ToString(CultureInfo.InvariantCulture);
        edits = new(run, report);
        Accept(opened);
    }

    private void Accept(TaxRuleSetDetails value) { details = value; Arrange(current?.Key); }

    public Task Back() => Load();

    public Task Copy(bool nextYear) => Chosen is not { } x ? Task.CompletedTask : run(async () =>
    {
        Show(await api.CopyTaxRuleSet(x.Id is { } id ? new(id, NextYear: nextYear) : new(null, x.Form, x.Version, nextYear)));
        report(nextYear ? "Utworzono szkic na następny rok. Sprawdź stawki, progi i limity, zmień źródło prawne, a potem zatwierdź."
            : "Utworzono szkic. Popraw go i zatwierdź — do tego czasu obowiązują dotychczasowe reguły.");
    });

    public bool CanApprove => IsDraft && details!.Problems.Length == 0 && WrongExamples == 0;
    public string ApproveHint => CanApprove
        ? "Zestaw zacznie obowiązywać w całej instalacji dla wszystkich firm. Potem zmienia się go tylko przez „Popraw”."
        : "Najpierw popraw uwagi pod tabelą i przykłady, które nie wychodzą.";
    public string ApproveQuestion => details is not { } x ? "" :
        $"Zatwierdzić zestaw „{x.Set.Name}” ({x.Set.Periods})? Od teraz według niego będą liczone rozliczenia wszystkich firm tej instalacji. Zapisanych rozliczeń nie zmienia — program pokaże przy nich, że wynik jest inny."
        + (x.Set.Examples.Length == 0 ? " Zestaw nie ma przykładów kontrolnych, więc program nie sprawdził wyniku na znanej kwocie." : "");

    public Task Approve() => details is not { Summary.Id: { } id } x ? Task.CompletedTask : run(async () =>
    {
        Accept(await api.ApproveTaxRuleSet(id, new(x.RowVersion)));
        report($"Zestaw „{x.Set.Name}” obowiązuje dla okresów {x.Set.Periods}.");
    });

    public Task Delete() => Chosen is not { Id: { } id } x ? Task.CompletedTask : run(async () =>
    {
        // Lista nie niesie wersji — usuwa się zestaw w stanie, w jakim jest teraz na serwerze.
        var version = details?.RowVersion ?? (await api.TaxRuleSet(id)).RowVersion;
        await api.DeleteTaxRuleSet(id, version!);
        listKey = null; current = null;
        await ReadList();
        report(x.Status == TaxRuleStatuses.Approved ? $"Usunięto zestaw „{x.Name}”." : $"Usunięto szkic „{x.Name}”.");
    });

    // --- Próbne przeliczenie ---

    public TaxCodeChoice[] Companies { get; }
    public TaxCodeChoice? TrialCompany { get; set; }
    public string TrialYear { get => trialYear; set { trialYear = value ?? ""; Changed(); } }
    public bool IsTrial => section == Trial;
    public bool CanTry => IsOwn && !IsAssets && Companies.Length > 0;
    public string TrialHint => !IsOwn ? "Próbnie przelicza się własny zestaw — najpierw „Popraw” albo „Skopiuj na następny rok”."
        : Companies.Length == 0 ? "Próbne przeliczenie wymaga prawa podglądu dokumentów w firmie."
        : "Liczy rok firmy według reguł obowiązujących i według tego zestawu. Niczego nie zapisuje.";
    public Task Try() => run(async () =>
    {
        if (details?.Summary.Id is not { } id) throw new ArgumentException(TrialHint);
        if (TrialCompany?.Code is not { } company) throw new ArgumentException("Wybierz firmę.");
        if (!int.TryParse(trialYear.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 2000 or > 9998) throw new ArgumentException("Wpisz rok, np. 2028.");
        trial = await api.TryTaxRuleSet(id, new(Guid.Parse(company), year));
        section = Trial;
        Arrange(null);
    });

    // --- Tabela ---

    private void Arrange(string? key)
    {
        all = [.. details is { } x ? Items(x) : ListItems()];
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = all.FirstOrDefault(r => r.Key == key) ?? (section == Sets ? all.FirstOrDefault() : null);
        ChangedAll();
    }

    public Task Arrange() { Arrange(current?.Key); return Task.CompletedTask; }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    private IEnumerable<TaxRuleRow> ListItems() => sets.Select((s, i) => new TaxRuleRow(Key(s), i, s, column => column switch
    {
        "Form" => TaxRuleValidator.FormLabel(s.Form),
        "Year" => s.FromPeriod / 100,
        "Periods" => PeriodsOf(s),
        "Name" => s.Name,
        "State" => s.Status == TaxRuleStatuses.BuiltIn ? s.Replaced ? "program, zastąpiony własnym" : "program, obowiązuje" : TaxRuleStatuses.Label(s.Status),
        "Source" => s.Source,
        "Version" => s.Version,
        "UpdatedAt" => s.UpdatedAtUtc,
        "UpdatedBy" => s.UpdatedBy,
        _ => null
    }));

    private IEnumerable<TaxRuleRow> Items(TaxRuleSetDetails x)
    {
        var (set, part) = (x.Set, section);
        var lumpSum = set.Form == IncomeTaxForms.LumpSum;
        string? Problem(Func<TaxRuleProblem, bool> where) => DocumentText.Text(string.Join(" ", x.Problems.Where(p => p.Section == part && where(p)).Select(p => p.Text)));
        TaxRuleRow Row(int i, object item, Func<string, object?> cell) => new($"{x.Summary.Id}:{part}:{i}", i, item, column => column switch
        {
            "No" => i + 1,
            "Problem" => Problem(p => p.Row == i + 1) ?? cell(column),
            _ => cell(column)
        });
        return part switch
        {
            TaxRuleSections.Set => Fields.Where(f => !IsAssets || f.Code is not ("PaymentDay" or "LastPaymentDate")).Select((f, i) => new TaxRuleRow($"{x.Summary.Id}:{part}:{f.Code}", i, f, column => column switch
            {
                "Field" => f.Label,
                "Value" => FieldText(set, f.Code),
                "Description" => f.Hint,
                "Problem" => Problem(p => p.Field == f.Code),
                _ => null
            })),
            TaxRuleSections.Parameters => set.Parameters.Select((p, i) => Row(i, p, column => column switch
            {
                "Name" => p.Name,
                "Formula" => p.Formula,
                "Value" => set.Constant(p.Name),
                "Description" => p.Description,
                "Source" => p.Source,
                _ => null
            })),
            TaxRuleSections.Rates => set.Rates.Select((r, i) => Row(i, r, column => column switch
            {
                "Rate" => r.Rate,
                "Symbol" => r.Symbol,
                "From" => lumpSum || IsAssets ? null : r.From,
                "Reduction" => r.Reduction,
                "Evidence" => lumpSum ? r.Evidence : null,
                "Description" => r.Description,
                _ => null
            })),
            TaxRuleSections.Steps => set.Steps.Select((s, i) => Row(i, s, column => column switch
            {
                "Name" => s.Name,
                "Action" => TaxRuleActions.Label(s.Action),
                "Formula" => s.Formula,
                "Place" => TaxRulePlaces.Label(s.Place, set.Form),
                "Scope" => lumpSum ? TaxRuleScopes.Label(s.Scope) : null,
                "Limit" => s.Limit,
                "Condition" => s.Condition,
                "CarryOver" => s.CarryOver,
                "Column" => TaxRuleColumns.Label(s.Column),
                "Notes" => s.Notes,
                _ => null
            })),
            TaxRuleSections.OwnData => set.OwnData.Select((o, i) => Row(i, o, column => column switch
            {
                "Name" => o.Name,
                "Description" => o.Description,
                "Monthly" => o.Monthly,
                _ => null
            })),
            TaxRuleSections.Examples => set.Examples.Select((e, i) => Row(i, e, column => column switch
            {
                "Name" => e.Name,
                "Month" => e.Month,
                "Data" => e.Data,
                "Tax" => e.Tax,
                "Source" => e.Source,
                "Result" => x.Examples.ElementAtOrDefault(i)?.Tax,
                "Problem" => x.Examples.ElementAtOrDefault(i) is not { } result ? null : result.Problem ?? (result.Tax == e.Tax ? null : "Wychodzi inny podatek."),
                _ => null
            })),
            _ => (trial?.Rows ?? []).Select((t, i) => Row(i, t, column => column switch
            {
                "Owner" => t.Owner,
                "Period" => ClosedPeriodAreas.Month(t.Period),
                "TaxNow" => t.TaxNow,
                "TaxNew" => t.TaxNew,
                "Difference" => t.Difference,
                "DueNow" => t.DueNow,
                "DueNew" => t.DueNew,
                "Problem" => t.Problem,
                _ => null
            }))
        };
    }

    private static string? FieldText(TaxRuleSet x, string field) => field switch
    {
        "Form" => TaxRuleValidator.FormLabel(x.Form),
        "FromPeriod" => ClosedPeriodAreas.IsPeriod(x.FromPeriod) ? ClosedPeriodAreas.Month(x.FromPeriod) : null,
        "ToPeriod" => ClosedPeriodAreas.IsPeriod(x.ToPeriod) ? ClosedPeriodAreas.Month(x.ToPeriod) : null,
        "Name" => x.Name,
        "Source" => x.Source,
        "PaymentDay" => x.PaymentDay.ToString(CultureInfo.InvariantCulture),
        "LastPaymentDate" => x.LastPaymentDate,
        _ => x.Notes
    };

    // --- Edycja ---

    public string[] EditableColumns => !IsDraft ? [] : (section, details!.Set.Form == IncomeTaxForms.LumpSum) switch
    {
        (TaxRuleSections.Set, _) => ["Value"],
        (TaxRuleSections.Parameters, _) => ["Name", "Formula", "Description", "Source"],
        (TaxRuleSections.Rates, _) when IsAssets => ["Rate", "Symbol", "Description"],
        (TaxRuleSections.Rates, true) => ["Rate", "Evidence", "Description"],
        (TaxRuleSections.Rates, false) => ["Rate", "From", "Reduction", "Description"],
        (TaxRuleSections.Steps, true) => ["Name", "Action", "Formula", "Place", "Scope", "Limit", "Condition", "CarryOver", "Column", "Notes"],
        (TaxRuleSections.Steps, false) => ["Name", "Action", "Formula", "Place", "Limit", "Condition", "CarryOver", "Column", "Notes"],
        (TaxRuleSections.OwnData, _) => ["Name", "Description", "Monthly"],
        (TaxRuleSections.Examples, _) => ["Name", "Month", "Data", "Tax", "Source"],
        _ => []
    };
    public bool CanEditRows => IsDraft && section is not (TaxRuleSections.Set or Trial);
    public bool CanEditRow => CanEditRows && current is not null;
    public bool CanMoveUp => CanEditRow && current!.Index > 0;
    public bool CanMoveDown => CanEditRow && current!.Index < all.Length - 1;

    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    private static TaxCodeChoice[] Choices(IEnumerable<string> codes, Func<string, string> label) => [.. codes.Select(x => new TaxCodeChoice(x, label(x)))];
    private TaxCodeChoice[]? ChoicesOf(object item, string column) => (item, column) switch
    {
        (TaxRuleField { Code: "Form" }, "Value") => Choices(TaxRuleValidator.Forms, x => TaxRuleValidator.FormLabel(x)),
        (TaxRuleStep, "Action") => Choices(TaxRuleActions.All, x => TaxRuleActions.Label(x)),
        (TaxRuleStep, "Place") => Choices(TaxRulePlaces.All, x => TaxRulePlaces.Label(x, details?.Set.Form)),
        (TaxRuleStep, "Scope") => Choices(TaxRuleScopes.Values, x => TaxRuleScopes.Label(x)),
        (TaxRuleStep, "Column") => Choices(TaxRuleColumns.All, x => TaxRuleColumns.Label(x)),
        _ => null
    };
    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (row, column) =>
        row is TaxRuleRow r && ChoicesOf(r.Item, column.Id) is { } choices ? new(CellEditorKinds.Choice, [.. choices.Select(x => new CellChoice(x.Code, x.Label))]) : null;

    public Task WriteCell(TaxRuleRow row, string column, string? text) =>
        !all.Contains(row) || !EditableColumns.Contains(column) ? Task.CompletedTask : edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if ((text ?? "").Trim() == (TableFilters.Canonical(row.Cell(column)) ?? "")) return;
        var value = DocumentText.Text(text);
        if (ChoicesOf(row.Item, column) is { } choices)
            value = choices.FirstOrDefault(x => x.Code == value || string.Equals(x.Label, value, StringComparison.CurrentCultureIgnoreCase))?.Code
                ?? throw new ArgumentException("Wybierz pozycję z listy.");
        await Save(Change(details!.Set, row, column, value));
    });

    private static T[] With<T>(T[] items, int index, T value) { T[] next = [.. items]; next[index] = value; return next; }
    private static decimal Number(string? text, string name) => DocumentText.Decimal(text, name) ?? throw new ArgumentException($"{name}: wpisz liczbę.");
    private static int Whole(string? text, string name) => DocumentText.Int(text, name) ?? throw new ArgumentException($"{name}: wpisz liczbę całkowitą.");
    private static int Month(string? text) => CompanyTaxSettingsViewModel.ParseMonth(text) ?? throw new ArgumentException("Miesiąc: wpisz np. 01.2028.");

    private static TaxRuleSet Change(TaxRuleSet set, TaxRuleRow row, string column, string? value) => row.Item switch
    {
        TaxRuleField f => f.Code switch
        {
            "Form" => set with { Form = value ?? "" },
            "FromPeriod" => set with { FromPeriod = Month(value) },
            "ToPeriod" => set with { ToPeriod = Month(value) },
            "Name" => set with { Name = value ?? "" },
            "Source" => set with { Source = value ?? "" },
            "PaymentDay" => set with { PaymentDay = Whole(value, "Dzień wpłaty") },
            "LastPaymentDate" => set with { LastPaymentDate = value ?? "" },
            _ => set with { Notes = value }
        },
        TaxRuleParameter x => set with
        {
            Parameters = With(set.Parameters, row.Index, column switch
            {
                "Name" => x with { Name = TaxFormula.Normalize(value ?? "") },
                "Formula" => x with { Formula = value ?? "" },
                "Description" => x with { Description = value },
                _ => x with { Source = value }
            })
        },
        TaxRuleRate x => set with
        {
            Rates = With(set.Rates, row.Index, column switch
            {
                "Rate" => x with { Rate = Number(value, "Stawka") },
                "Symbol" => x with { Symbol = value },
                "From" => x with { From = Number(value, "Od kwoty") },
                "Reduction" => x with { Reduction = value },
                "Evidence" => x with { Evidence = value == "true" },
                _ => x with { Description = value }
            })
        },
        TaxRuleStep x => set with
        {
            Steps = With(set.Steps, row.Index, column switch
            {
                "Name" => x with { Name = value ?? "" },
                "Action" => x with { Action = value! },
                "Formula" => x with { Formula = value },
                "Place" => x with { Place = value! },
                "Scope" => x with { Scope = value! },
                "Limit" => x with { Limit = value },
                "Condition" => x with { Condition = value },
                "CarryOver" => x with { CarryOver = value == "true" },
                "Column" => x with { Column = value! },
                _ => x with { Notes = value }
            })
        },
        TaxRuleOwnData x => set with
        {
            OwnData = With(set.OwnData, row.Index, column switch
            {
                "Name" => x with { Name = TaxFormula.Normalize(value ?? "") },
                "Description" => x with { Description = value ?? "" },
                _ => x with { Monthly = value == "true" }
            })
        },
        TaxRuleExample x => set with
        {
            Examples = With(set.Examples, row.Index, column switch
            {
                "Name" => x with { Name = value ?? "" },
                "Month" => x with { Month = Whole(value, "Miesiąc") },
                "Data" => x with { Data = value ?? "" },
                "Tax" => x with { Tax = Number(value, "Oczekiwany podatek") },
                _ => x with { Source = value }
            })
        },
        _ => throw new ArgumentException("Tej kolumny nie można zmienić.")
    };

    private async Task Save(TaxRuleSet next)
    {
        if (details is not { Summary.Id: { } id } x) return;
        try { Accept(await api.SaveTaxRuleSet(id, new(next, x.RowVersion))); }
        catch (ApiException error) when (error.Code is "tax_rules_stale" or "tax_rules_approved")
        {
            Accept(await api.TaxRuleSet(id));
            throw;
        }
    }

    // Zmiana liczby albo kolejności wierszy: stany komórek dotyczyły poprzedniego układu. target — wiersz wskazany po zapisie.
    private Task Rebuild(Action<IList> change, int target) => run(async () =>
    {
        T[] On<T>(T[] items) { var list = items.ToList(); change(list); return [.. list]; }
        var set = details!.Set;
        edits = new(run, report);
        await Save(section switch
        {
            TaxRuleSections.Parameters => set with { Parameters = On(set.Parameters) },
            TaxRuleSections.Rates => set with { Rates = On(set.Rates) },
            TaxRuleSections.Steps => set with { Steps = On(set.Steps) },
            TaxRuleSections.OwnData => set with { OwnData = On(set.OwnData) },
            _ => set with { Examples = On(set.Examples) }
        });
        current = all.FirstOrDefault(x => x.Index == target) ?? all.LastOrDefault();
        ChangedAll();
    });

    public Task AddRow() => !CanEditRows ? Task.CompletedTask : Rebuild(x => x.Add(section switch
    {
        TaxRuleSections.Parameters => new TaxRuleParameter("nowy_parametr", "0"),
        TaxRuleSections.Rates => new TaxRuleRate(0, From: details!.Set.Form == IncomeTaxForms.LumpSum ? 0 : details.Set.Rates.LastOrDefault()?.From ?? 0),
        TaxRuleSections.Steps => new TaxRuleStep("Nowy krok", TaxRuleActions.Deduct, "0"),
        TaxRuleSections.OwnData => new TaxRuleOwnData("nowa_dana", ""),
        _ => new TaxRuleExample("Nowy przykład", 12, "", 0)
    }), all.Length);

    public Task DeleteRow()
    {
        if (!CanEditRow) return Task.CompletedTask;
        var index = current!.Index;
        return Rebuild(x => x.RemoveAt(index), index);
    }

    public Task Move(int by)
    {
        if (by < 0 ? !CanMoveUp : !CanMoveDown) return Task.CompletedTask;
        var (from, to) = (current!.Index, current.Index + by);
        return Rebuild(x => (x[from], x[to]) = (x[to], x[from]), to);
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
