using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz ekranu „Pliki JPK”: definicja, pole własne, dana ogólna, pole pliku, sprawdzenie, pozycja słowniczka, różnica wzoru, wynik próby albo plik schematu.
public sealed class JpkDefinitionRow(string key, int index, object item, Func<string, object?> cell) : EditorRow, ITableRowValues
{
    public string Key => key;
    public int Index => index; // miejsce na liście definicji, od 0
    public object Item => item;
    public object? Cell(string column) => cell(column);
}

public sealed record JpkGeneralField(string Code, string Label, string Hint);
public sealed record JpkDictionaryRow(string Name, string From, string To);
// Pole pliku: opis z wzoru (null — pola nie ma już we wzorze) i ustawienie administratora.
public sealed record JpkFieldRow(JpkSchemaField? Schema, JpkField Setting, string State);

// ADR-089 §4: Ustawienia instalacji → Pliki JPK. Dwie listy (pliki i pola własne), a po otwarciu definicji jedna tabela zależna od części. Zmienia się tylko
// szkic: każda komórka zapisuje cały szkic z wersją, a serwer odsyła uwagi. Formuł klient nie liczy — wynik pokazuje próbny plik z serwera.
public sealed class JpkDefinitionsViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string Files = "Files", OwnFields = "OwnFields";
    public const string General = "General", Fields = "Fields", Checks = "Checks", Dictionaries = "Dictionaries", Changes = "Changes", Trial = "Trial", Schema = "Schema";
    public const long MaxFileBytes = 14_000_000;
    private const int ShownProblems = 6;

    public static readonly TaxCodeChoice[] Lists = [new(Files, "Pliki"), new(OwnFields, "Pola własne")];
    public static readonly TaxCodeChoice[] Sections =
        [new(General, "Dane ogólne"), new(Fields, "Pola"), new(Checks, "Sprawdzenia"), new(Dictionaries, "Słowniczki"), new(Changes, "Zmiany wzoru"), new(Trial, "Próbny plik"), new(Schema, "Schemat")];
    public static readonly string[] Tables = [.. Lists.Concat(Sections).Select(x => TableOf(x.Code!))];
    public static string TableOf(string section) => section switch { Files => "JpkDefinitions", OwnFields => "JpkOwnFields", _ => "JpkDefinition" + section };

    private static readonly TaxCodeChoice[] YesNo = [new("true", "tak"), new("false", "nie")];
    private static readonly TaxCodeChoice[] MissingChoices = [.. JpkMissing.All.Select(x => new TaxCodeChoice(x, JpkMissing.Label(x)))];
    private static readonly TaxCodeChoice[] SourceChoices =
        [new("", "—"), .. JpkDataCatalog.Sources.SelectMany(x => x.Nested.Prepend(x)).Select(x => new TaxCodeChoice(x.Code, $"{x.Label} ({x.Code})"))];
    private static readonly JpkGeneralField[] GeneralFields =
    [
        new("Name", "Nazwa", "Tak plik nazywa się na ekranach, np. „Księga przychodów i rozchodów”."),
        new("FromPeriod", "Obowiązuje od miesiąca", "Np. 01.2027 — według informacji MF. Program go nie zna i nie podpowiada."),
        new("ToPeriod", "Obowiązuje do miesiąca", "Puste — bez końca. Definicja z późniejszym początkiem zastępuje tę od swojego miesiąca."),
        new(JpkModes.Yearly, "Składa się co rok", "Plik roczny powstaje po zakończeniu roku."),
        new("YearlyFrom", "Pierwszy rok pliku rocznego", "Puste — od pierwszego roku obowiązywania. Wcześniej plik powstaje tylko na żądanie."),
        new(JpkModes.Monthly, "Składa się co miesiąc", "Plik za jeden miesiąc, po jego zakończeniu."),
        new(JpkModes.OnDemand, "Na żądanie urzędu", "Plik za dowolny okres w jednym roku, cel złożenia 0."),
        new("Corrections", "Można go korygować", "Ponowne wytworzenie złożonego pliku daje korektę z celem 2."),
        new("AuthData", "Bramka przyjmuje dane autoryzujące", "Podpis kwotą przychodu zamiast podpisu kwalifikowanego albo zaufanego. Sprawdź w specyfikacji MF."),
        new("Notes", "Uwagi", "Dowolny opis — nie wpływa na plik.")
    ];

    private readonly IVatowiecApiClient api;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private CellEdits edits;
    private JpkDefinitionsResponse list = new([], []);
    private JpkDefinitionDetails? details;
    private JpkDefinitionTrial? trial;
    private string? trialCompany;
    private JpkDefinitionRow[] all = [], rows = [];
    private JpkDefinitionRow? current;
    private string section = Files;
    private string? listKey;
    public event PropertyChangedEventHandler? PropertyChanged;

    public JpkDefinitionsViewModel(IVatowiecApiClient api, Func<Func<Task>, Task> run, Action<string> report, CompanyResponse[] companies,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, DateOnly? today = null)
    {
        (this.api, this.run, this.report, this.sort, this.filters) = (api, run, report, sort, filters);
        edits = new(run, report);
        Companies = [.. companies.Where(x => x.Permissions.Contains("ViewDocuments", StringComparer.Ordinal)).Select(x => new TaxCodeChoice(x.CompanyId.ToString(), x.Name))];
        TrialCompany = Companies.FirstOrDefault();
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        var end = new DateTime(day.Year, day.Month, 1).AddDays(-1);
        (TrialFrom, TrialTo, TrialMonth) = (new DateTime(end.Year, 1, 1), end, $"{end:yyyy-MM}");
    }

    // --- Stan ---

    public JpkDefinitionDetails? Details => details;
    public bool IsOpen => details is not null;
    public bool IsUpload { get; private set; }
    public bool IsFieldForm { get; private set; }
    public bool IsForm => IsUpload || IsFieldForm;
    public bool IsTableShown => !IsForm;
    public bool IsList => !IsOpen && !IsForm;
    public bool IsFileList => IsList && section == Files;
    public bool IsOwnFieldList => IsList && section == OwnFields;
    public bool IsDraft => details?.Summary.Status == JpkDefinitionStatuses.Draft;
    public bool IsOwn => details?.Summary.Id is not null;
    private JpkDefinitionSummary? Chosen => details?.Summary ?? (IsFileList ? current?.Item as JpkDefinitionSummary : null);
    public bool HasChosen => Chosen is not null;
    public bool CanDelete => Chosen?.Id is not null;
    public string DeleteLabel => Chosen?.Status == JpkDefinitionStatuses.Draft ? "Usuń szkic…" : "Wycofaj definicję…";
    public string DeleteQuestion => Chosen is not { } x ? "" : x.Status == JpkDefinitionStatuses.Approved
        ? $"Wycofać obowiązującą definicję „{x.Name}” ({x.SystemCode}, {x.Periods})? Dla tych miesięcy wróci poprzednia definicja albo wzór programu, a gdy ich nie ma — pliku nie da się wytworzyć. Wytworzone pliki zostają."
        : $"Usunąć szkic „{x.Name}” ({x.SystemCode})?";

    public string Section => section;
    // Pasek części: listy albo części otwartej definicji. Bez wczytanego nowego wzoru nie ma części „Zmiany wzoru”.
    private static readonly TaxCodeChoice[] WithoutChanges = [.. Sections.Where(x => x.Code != Changes)];
    public TaxCodeChoice[] VisibleSections => details is not { } x ? Lists : x.Changes.Length > 0 ? Sections : WithoutChanges;
    public TaxCodeChoice? SelectedSection
    {
        get => notifying ? null : VisibleSections.FirstOrDefault(x => x.Code == section);
        set
        {
            // Pasek przy chowaniu ekranu oddaje null, a po zmianie zestawu części sam wybiera pierwszą — zmienia ją tylko użytkownik.
            if (notifying || value?.Code is not { } code || code == section || !VisibleSections.Contains(value)) return;
            section = code;
            if (code == Trial) PrepareTrial();
            Arrange(null);
        }
    }
    public string TableId => TableOf(section);
    private TableDefinition Table => TableCatalog.Find(TableId)!;

    public string Title => details is not { } x ? "" : $"{x.Summary.SystemCode} — {x.Definition.Name}, {x.Summary.Periods}, wersja schematu {x.Definition.SchemaVersion}" +
        (x.BasedOn is { } based ? $" (ustawienia z: {based})" : "");
    public string StateText => IsUpload ? "Plik XSD pobierz ze strony Ministerstwa Finansów. Program sam niczego z sieci nie pobiera." : IsFieldForm
        ? "Pole własne przechowuje daną, której program nie zna. Miejsca, nazwy w formułach i rodzaju nie da się później zmienić."
        : details is not { } x ? section == OwnFields
            ? "Pola własne pojawiają się w formularzach i tabelach wszystkich firm instalacji. Niepotrzebne pole ukryj — wpisane wartości zostaną."
            : "Wzory programu obowiązują, dopóki nie zatwierdzisz własnej definicji na te same miesiące."
        : x.Summary.Status switch
        {
            JpkDefinitionStatuses.Draft => "Szkic — jeszcze nie obowiązuje. " + (x.Problems.Length > 0 ? "Uzupełnij pola i popraw uwagi." : x.IsTested ? "Próbny plik był zgodny ze schematem — można zatwierdzić."
                : "Nie ma uwag — zrób próbny plik, a potem zatwierdź."),
            JpkDefinitionStatuses.Approved => $"Własna definicja, obowiązuje w całej instalacji{(x.Summary.UpdatedAtUtc is { } at ? $" od {at.ToLocalTime():dd.MM.yyyy HH:mm}" : "")}{(x.Summary.UpdatedBy is { } by ? $" ({by})" : "")}. Zmienia się ją przez „Popraw”.",
            _ => "Wzór programu — tylko do odczytu. „Popraw” tworzy z niego własny szkic."
        };
    public string ProblemsText => details is not { Problems: { Length: > 0 } problems } || section == Trial ? ""
        : string.Join("\n", problems.Take(ShownProblems).Select(ProblemText)) + (problems.Length > ShownProblems ? $"\n… i jeszcze {problems.Length - ShownProblems}." : "");
    private static string ProblemText(JpkDefinitionProblem x) => x.Path is null ? x.Text : $"{x.Path}: {x.Text}";

    public JpkDefinitionRow[] Rows => rows;
    public JpkDefinitionRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
    private string CountName => section switch
    {
        Files => "Definicje plików",
        OwnFields => "Pola własne",
        General => "Dane ogólne",
        Fields => "Pola pliku",
        Checks => "Sprawdzenia",
        Dictionaries => "Pozycje słowniczków",
        Changes => "Zmiany wzoru",
        Trial => "Uwagi i różnice",
        _ => "Dane schematu"
    };
    public string CountText => IsForm ? "" : TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => IsForm ? "" : TableCounts.Hint(CountName, "", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    // --- Opis zaznaczonego pola i pomoc do formuł ---

    public string FieldText
    {
        get
        {
            if (section != Fields || current?.Item is not JpkFieldRow { Schema: { } x } row) return "";
            var text = new StringBuilder($"{x.Path}{(x.Description is { Length: > 0 } about ? " — " + string.Join(' ', about.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : "")}");
            text.Append($"\n{(x.IsGroup ? "Element z polami w środku" : "Rodzaj: " + x.TypeLabel)}; {(x.Required ? "wymagane" : "nieobowiązkowe")}{(x.Repeats ? ", może się powtarzać (wiersze ze wskazanego źródła)" : "")}" +
                $"{(x.Choice is null ? "" : ", wyklucza się z innymi polami tego samego wyboru")}.");
            if (x.Fixed is { } value) text.Append($" Wartość narzucona przez wzór: {value}.");
            if (x.Rule is { Length: > 0 } rule) text.Append($" Reguła wzoru: {rule}.");
            if (x.Values is { Length: > 0 } values)
                text.Append("\nDozwolone: " + string.Join("; ", values.Take(25).Select(v => v.Description is { Length: > 0 } d ? $"{v.Value} — {d}" : v.Value)) + (values.Length > 25 ? $"; … razem {values.Length}" : "") + ".");
            foreach (var change in details?.Changes.Where(c => c.Path == x.Path) ?? []) text.Append("\nZmiana wzoru: " + change.Text);
            foreach (var problem in details?.Problems.Where(p => p.Path == x.Path) ?? []) text.Append("\nDo poprawy: " + problem.Text);
            return text.ToString();
        }
    }
    public bool HasFieldText => !IsHelpShown && FieldText.Length > 0;

    public bool IsHelpShown { get; private set; }
    public void ToggleHelp() { IsHelpShown = !IsHelpShown; ChangedAll(); }
    public string HelpText
    {
        get
        {
            static string Lines(IEnumerable<(string Name, string Description)> items) => string.Join("\n", items.Select(x => $"   {x.Name} — {x.Description}"));
            IEnumerable<(string, string)> Own(string? source) => ActiveFields.Where(x => JpkDataCatalog.IsIn(x, source)).Select(x => (JpkDataCatalog.OwnName(x), $"pole własne „{x.Label}” ({OwnFieldKinds.Label(x.Kind)})"));
            static IEnumerable<(string, string)> Names(IEnumerable<JpkDataName> x) => x.Select(n => (n.Name, n.Description));
            return "Formuły pisze się jak w Excelu: + − * / ( ), porównania = <> < <= > >=, argumenty po średniku, przecinek dziesiętny, teksty w cudzysłowie. Brak danej daje wynik pusty — nigdy zero.\n\nFunkcje:\n"
                + Lines(JpkFormula.Functions)
                + string.Concat(JpkDataCatalog.Globals.GroupBy(x => x.Area).Select(g => $"\n\n{JpkDataAreas.Label(g.Key)} — dostępne wszędzie:\n" + Lines(Names(g.Select(x => x.Name)))))
                + (Own(null).ToArray() is { Length: > 0 } own ? "\n\nPola własne pliku:\n" + Lines(own) : "")
                + string.Concat(JpkDataCatalog.Sources.SelectMany(x => x.Nested.Prepend(x)).Select(s => $"\n\nŹródło wierszy „{s.Code}” — {s.Label} (nazwy działają w wierszach tego źródła oraz w SUMA i LICZBA):\n"
                    + Lines(Names(s.Names).Concat(Own(s.Code)))));
        }
    }

    private IEnumerable<OwnField> ActiveFields => list.OwnFields.Where(x => x.IsActive).Select(x => x.Field);

    // --- Listy i przejścia ---

    private static string Key(JpkDefinitionSummary x) => $"{Files}:{x.Id?.ToString(CultureInfo.InvariantCulture) ?? x.SystemCode}";

    public Task Load() => run(ReadList);

    private async Task ReadList()
    {
        list = await api.JpkDefinitions();
        (details, trial, IsHelpShown, IsUpload, IsFieldForm) = (null, null, false, false, false);
        if (section != OwnFields) section = Files;
        Arrange(section == Files ? listKey ?? current?.Key : current?.Key);
    }

    private Task<JpkDefinitionDetails> Read(JpkDefinitionSummary x) => x.Id is { } id ? api.JpkDefinition(id) : api.BuiltInJpkDefinition(x.SystemCode);

    public Task Refresh() => run(async () =>
    {
        if (details?.Summary is not { } x) { await ReadList(); return; }
        list = await api.JpkDefinitions();
        Accept(await Read(x));
    });

    public Task Open() => Chosen is not { } x || IsOpen ? Task.CompletedTask : run(async () => Show(await Read(x)));

    private void Show(JpkDefinitionDetails opened)
    {
        listKey = Key(opened.Summary);
        (IsUpload, IsFieldForm, current, trial) = (false, false, null, null);
        edits = new(run, report);
        section = opened.Changes.Length > 0 ? Fields : General;
        onlyOpen = opened.Summary.Status == JpkDefinitionStatuses.Draft && opened.Changes.Length > 0;
        Accept(opened);
    }

    private void Accept(JpkDefinitionDetails value) { details = value; if (!VisibleSections.Any(x => x.Code == section)) section = General; Arrange(current?.Key); }

    public Task Back() => Load();

    public Task Copy() => Chosen is not { } x ? Task.CompletedTask : run(async () =>
    {
        Show(await api.CreateJpkDefinition(new(null, null, null, x.Id, x.Id is null ? x.SystemCode : null)));
        report("Utworzono szkic. Popraw go, zrób próbny plik i zatwierdź — do tego czasu obowiązuje dotychczasowa definicja.");
    });

    public bool CanApprove => IsDraft && details!.Problems.Length == 0 && details.IsTested;
    public string ApproveHint => CanApprove ? "Od podanego miesiąca według tej definicji powstaną pliki wszystkich firm instalacji."
        : details?.Problems.Length > 0 ? "Najpierw popraw uwagi pod tabelą." : "Najpierw zrób próbny plik na danych firmy. Zmiana definicji po próbie wymaga nowej próby.";
    // ADR-089 §7: ekran mówi wprost, czego program nie sprawdził.
    public string ApproveQuestion => details is not { } x ? "" :
        $"Zatwierdzić definicję „{x.Definition.Name}” ({x.Summary.SystemCode}, {x.Summary.Periods})? Od tych miesięcy według niej będą powstawać pliki wszystkich firm tej instalacji. " +
        "Próbny plik był zgodny ze schematem MF, ale to nie znaczy, że jest poprawny podatkowo: czy do pól trafiają właściwe kwoty, oceniasz Ty.";

    public Task Approve() => details is not { Summary.Id: { } id } x ? Task.CompletedTask : run(async () =>
    {
        Accept(await api.ApproveJpkDefinition(id, new(x.RowVersion!)));
        report($"Definicja „{x.Definition.Name}” obowiązuje {x.Summary.Periods}.");
    });

    public Task Delete() => Chosen is not { Id: { } id } x ? Task.CompletedTask : run(async () =>
    {
        // Lista nie niesie wersji — usuwa się definicję w stanie, w jakim jest teraz na serwerze.
        var version = details?.RowVersion ?? (await api.JpkDefinition(id)).RowVersion;
        await api.DeleteJpkDefinition(id, version!);
        (listKey, current) = (null, null);
        await ReadList();
        report(x.Status == JpkDefinitionStatuses.Approved ? $"Wycofano definicję „{x.Name}”." : $"Usunięto szkic „{x.Name}”.");
    });

    // --- Przenoszenie definicji między instalacjami ---

    public static string ExportFolder => Path.Combine(ReportFolders.DocumentsRoot, "VATowiec", "Definicje JPK");
    public bool CanExport => Chosen?.Id is not null;
    public Task Export() => Chosen?.Id is not { } id ? Task.CompletedTask : run(async () =>
    {
        var file = await api.ExportJpkDefinition(id);
        var path = Path.Combine(Directory.CreateDirectory(ExportFolder).FullName, PrintFiles.NamePart(Path.GetFileNameWithoutExtension(file.FileName)) + ".json");
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(file.ContentBase64));
        report("Zapisano definicję razem ze schematem w " + path + ". W innej instalacji użyj „Wczytaj definicję z pliku…”.");
    });

    public Task Import(PickedFile file) => run(async () =>
    {
        var opened = await api.ImportJpkDefinition(new(Convert.ToBase64String(file.Content)));
        list = await api.JpkDefinitions();
        Show(opened);
        report("Wczytano definicję jako szkic. Sprawdź ją, zrób próbny plik i zatwierdź.");
    });

    // --- Nowy wzór: schemat MF i definicja, z której przenieść ustawienia ---

    private PickedFile? mainSchema;
    private readonly List<PickedFile> otherSchemas = [];
    private TaxCodeChoice startFrom = new("", "");
    public TaxCodeChoice[] StartChoices { get; private set; } = [];
    public TaxCodeChoice StartFrom { get => startFrom; set { if (value is null || value == startFrom) return; startFrom = value; ChangedAll(); } }
    public string SchemaSource { get; set; } = "";
    public string MainSchemaText => mainSchema?.Name ?? "nie wybrano";
    public string OtherSchemasText => otherSchemas.Count == 0 ? "brak — program poprosi, gdy będą potrzebne" : string.Join(", ", otherSchemas.Select(x => x.Name));
    public bool CanCreate => mainSchema is not null;

    public void StartUpload()
    {
        mainSchema = null; otherSchemas.Clear(); SchemaSource = "";
        StartChoices = [new("", "Od zera — same pola wzoru"), .. list.Definitions.Select(x => new TaxCodeChoice(x.Id?.ToString(CultureInfo.InvariantCulture) ?? x.SystemCode,
            $"{x.SystemCode} — {x.Name} ({(x.Id is null ? "wzór programu" : JpkDefinitionStatuses.Label(x.Status))}, {x.Periods})"))];
        startFrom = StartChoices[0];
        IsUpload = true;
        ChangedAll();
    }

    public void CancelForm() { (IsUpload, IsFieldForm) = (false, false); ChangedAll(); }

    private static readonly Regex SystemCode = new("\"(JPK_[A-Za-z0-9_]+) \\(\\d+\\)\"", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // Główny wzór. Z kodu formularza program podpowiada ostatnią definicję tego samego pliku; użytkownik może wybrać inną.
    public void PickSchema(PickedFile file)
    {
        mainSchema = file;
        if (SystemCode.Match(Encoding.UTF8.GetString(file.Content)) is { Success: true } found)
            startFrom = StartChoices.Skip(1).Zip(list.Definitions).Where(x => x.Second.SystemCode.Split(' ')[0] == found.Groups[1].Value)
                .OrderByDescending(x => x.Second.FromPeriod).ThenBy(x => x.Second.Id is null ? 1 : 0).Select(x => x.First).FirstOrDefault() ?? StartChoices[0];
        ChangedAll();
    }

    public void AddSchema(PickedFile file)
    {
        otherSchemas.RemoveAll(x => string.Equals(x.Name, file.Name, StringComparison.OrdinalIgnoreCase));
        otherSchemas.Add(file);
        ChangedAll();
    }

    public Task CreateFromSchema() => mainSchema is not { } main ? Task.CompletedTask : run(async () =>
    {
        static JpkSchemaUpload Upload(PickedFile x) => new(x.Name, Convert.ToBase64String(x.Content));
        var number = int.TryParse(startFrom.Code, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (int?)null;
        Show(await api.CreateJpkDefinition(new(Upload(main), [.. otherSchemas.Select(Upload)], DocumentText.Text(SchemaSource), number, number is null ? DocumentText.Text(startFrom.Code) : null)));
        report(details!.Changes.Length > 0 ? $"Utworzono szkic z przeniesionymi ustawieniami. Różnice wzoru: {details.Changes.Length}. Uzupełnij nowe pola i miesiąc, od którego wzór obowiązuje."
            : "Utworzono szkic. Uzupełnij dane ogólne i pola, a potem zrób próbny plik.");
    });

    // --- Pola własne ---

    public static readonly TaxCodeChoice[] PlaceChoices = [.. OwnFieldPlaces.All.Select(x => new TaxCodeChoice(x, OwnFieldPlaces.Label(x)))];
    public static readonly TaxCodeChoice[] KindChoices = [.. OwnFieldKinds.All.Select(x => new TaxCodeChoice(x, OwnFieldKinds.Label(x)))];
    private TaxCodeChoice newPlace = PlaceChoices[0], newKind = KindChoices[0];
    private string newLabel = "", newName = "";
    private bool ownName; // nazwę w formułach zmienił użytkownik — przestaje wynikać z nazwy na ekranach
    public TaxCodeChoice NewPlace { get => newPlace; set { if (value is null || value == newPlace) return; newPlace = value; ChangedAll(); } }
    public TaxCodeChoice NewKind { get => newKind; set { if (value is null || value == newKind) return; newKind = value; ChangedAll(); } }
    public string NewLabel { get => newLabel; set { if (value is null || value == newLabel) return; newLabel = value; if (!ownName) newName = NameOf(value); ChangedAll(); } }
    public string NewName { get => newName; set { if (value is null || value == newName) return; (newName, ownName) = (value, true); ChangedAll(); } }
    public string NewOptions { get; set; } = "";
    public bool IsNewChoice => newKind.Code == OwnFieldKinds.Choice;
    public string NewFormulaName => newName.Length == 0 ? "" : "W formułach: " + JpkDataCatalog.OwnName(new(newPlace.Code!, newName, newLabel, newKind.Code!));

    public static string NameOf(string label)
    {
        var plain = label.Trim().ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD);
        var name = new string([.. plain.Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).Select(x => char.IsAsciiLetterOrDigit(x) ? x : '_')]).Trim('_');
        while (name.Contains("__")) name = name.Replace("__", "_");
        name = name.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_');
        return name.Length > 64 ? name[..64] : name;
    }

    private static string[]? OptionsOf(string? text) => text?.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } x ? x : null;

    public void StartField()
    {
        (newPlace, newKind, newLabel, newName, ownName, NewOptions, IsFieldForm) = (PlaceChoices[0], KindChoices[0], "", "", false, "", true);
        ChangedAll();
    }

    public Task SaveNewField() => run(async () =>
    {
        var field = new OwnField(newPlace.Code!, newName.Trim(), newLabel.Trim(), newKind.Code!, IsNewChoice ? OptionsOf(NewOptions) : null);
        if (field.Problem() is { } problem) throw new ArgumentException(problem);
        var saved = await api.CreateOwnField(new(field, true, null));
        await ReadList();
        Arrange($"{OwnFields}:{saved.Id}");
        report($"Dodano pole „{saved.Field.Label}”. W formułach: {JpkDataCatalog.OwnName(saved.Field)}.");
    });

    private OwnFieldItem? ChosenField => IsOwnFieldList ? current?.Item as OwnFieldItem : null;
    public bool CanToggleField => ChosenField is not null;
    public string ToggleFieldLabel => ChosenField?.IsActive == false ? "Pokaż pole" : "Ukryj pole";
    public Task ToggleField() => ChosenField is not { } x ? Task.CompletedTask : run(async () =>
    {
        await SaveField(x, x.Field, !x.IsActive);
        report(x.IsActive ? $"Pole „{x.Field.Label}” ukryte. Wpisane wartości zostały w firmach, a pole pokaże ptaszek „Pokaż ukryte”." : $"Pole „{x.Field.Label}” znowu widoczne.");
    });

    private async Task SaveField(OwnFieldItem x, OwnField field, bool active)
    {
        try { await api.SaveOwnField(x.Id, new(field, active, x.RowVersion)); }
        finally
        {
            list = await api.JpkDefinitions();
            Arrange(current?.Key);
        }
    }

    // --- Próbny plik ---

    public TaxCodeChoice[] Companies { get; }
    public TaxCodeChoice? TrialCompany { get; set; }
    public DateTime? TrialFrom { get; set; }
    public DateTime? TrialTo { get; set; }
    public string TrialMonth { get; set; }
    public string TrialOpening { get; set; } = "";
    public string TrialClosing { get; set; } = "";
    public bool TrialPlaceholders { get; set; }
    public OwnValueInput[] TrialInputs { get; private set; } = [];
    private HashSet<string> Words => details is { } x ? JpkDefinitionAreas.Words(x.Definition) : [];
    public bool IsTrial => IsOpen && section == Trial;
    public bool IsVat => details?.Definition.Kind is "JPK_V7M" or "JPK_V7K";
    public bool HasTrialPeriod => !IsVat;
    public bool HasTrialStock { get; private set; }
    public bool HasTrialPlaceholders { get; private set; }
    public bool CanTry => IsOwn && Companies.Length > 0;
    public string TrialHint => !IsOwn ? "Próbny plik robi się z własnej definicji — najpierw „Popraw”."
        : Companies.Length == 0 ? "Próbny plik wymaga prawa podglądu dokumentów w firmie."
        : "Okres może być wcześniejszy niż pierwszy miesiąc obowiązywania. W firmie nic się nie zapisuje.";
    public string TrialResult => trial is not { } x ? "" : x.IsValid
        ? $"Plik jest zgodny ze schematem MF, wiersze: {x.Rows}." + (x.Compared is { } compared ? x.DifferenceCount == 0 ? $" Nie różni się od pliku według: {compared}."
            : $" Różnice od pliku według „{compared}”: {x.DifferenceCount}{(x.DifferenceCount > x.Differences.Length ? $" (lista pokazuje {x.Differences.Length})" : "")}." : " Nie ma definicji, z którą można go porównać.")
        : "Plik nie powstał — popraw uwagi z tabeli.";
    public bool HasTrialFile => trial?.ContentBase64 is not null;

    private void PrepareTrial()
    {
        var words = Words;
        // Pola własne pliku użyte w definicji; wpisane wcześniej wartości zostają przy tych samych polach.
        var typed = TrialInputs.Select(x => x.Read(out _)).ToArray();
        TrialInputs = OwnValueInput.Create(ActiveFields.Where(x => x.Place == OwnFieldPlaces.File && words.Contains(JpkDataCatalog.OwnName(x))), typed, () => { });
        HasTrialStock = words.Any(x => x is "rok.spis_poczatkowy" or "rok.spis_koncowy" or "rok.koszty" or "rok.dochod" or "spisy");
        HasTrialPlaceholders = words.Contains("plik.zgoda_na_brak");
    }

    private static DateOnly? Day(DateTime? x) => x is { } at ? DateOnly.FromDateTime(at) : null;

    public Task Try() => run(async () =>
    {
        if (details is not { Summary.Id: { } id, RowVersion: { } version }) throw new ArgumentException(TrialHint);
        if (TrialCompany is not { Code: { } company } chosen) throw new ArgumentException("Wybierz firmę.");
        var errors = new List<string>();
        var own = OwnValueInput.ReadAll(TrialInputs, errors);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors));
        var (ledger, vat) = ((JpkLedgerRequest?)null, (JpkVatFileRequest?)null);
        if (IsVat)
        {
            if (CompanyTaxSettingsViewModel.ParseMonth(TrialMonth) is not { } month) throw new ArgumentException("Miesiąc próby: wpisz RRRR-MM, np. 2026-10.");
            vat = new(month, true, true, null, true, Own: own);
        }
        else
        {
            if (TrialFrom is null || TrialTo is null) throw new ArgumentException("Podaj okres próbnego pliku: datę od i datę do.");
            ledger = new(details.Definition.Kind, true, Day(TrialFrom), Day(TrialTo), new(Opening: DocumentText.Decimal(TrialOpening, "Spis na początek"),
                Closing: DocumentText.Decimal(TrialClosing, "Spis na koniec"), AcceptPlaceholders: TrialPlaceholders, Own: own));
        }
        trial = await api.TryJpkDefinition(id, new(Guid.Parse(company), ledger, vat, version));
        trialCompany = chosen.Label;
        section = Trial;
        Accept(await api.JpkDefinition(id)); // udana próba zmienia wersję i pozwala zatwierdzić
        report(trial.IsValid ? "Próbny plik jest zgodny ze schematem. Sprawdź jego treść i różnice, zanim zatwierdzisz definicję." : "Próbny plik nie powstał — popraw uwagi.");
    });

    // Zapis próbnego pliku na dysku do obejrzenia; do tabeli deklaracji nie trafia. Zwraca ścieżkę.
    public async Task<string?> SaveTrial()
    {
        if (trial is not { ContentBase64: { } content, FileName: { } name } || trialCompany is null) return null;
        var path = Path.Combine(ReportFolders.EnsureJpk(trialCompany), name);
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(content));
        return path;
    }

    // --- Tabela ---

    private bool onlyOpen;
    public bool IsFieldSection => IsOpen && section == Fields;
    // Po wczytaniu nowego wzoru lista pokazuje tylko to, co wymaga uwagi.
    public bool OnlyOpen { get => onlyOpen; set { if (value == onlyOpen) return; onlyOpen = value; Arrange(current?.Key); } }

    // ADR-092 §11.25: pola własne widoczne w formularzach; ukryte — na życzenie.
    private bool showHiddenFields;
    public bool ShowHiddenFields { get => showHiddenFields; set { if (value == showHiddenFields) return; showHiddenFields = value; Arrange(current?.Key); } }
    private IEnumerable<JpkDefinitionRow> Shown(TableFilter[]? filters, string? valuesOf = null) =>
        IsOwnFieldList && ActiveRows.Hides(showHiddenFields, filters, valuesOf) ? all.Where(x => x.Item is not OwnFieldItem { IsActive: false }) : all;

    private void Arrange(string? key)
    {
        all = [.. details is { } x ? Items(x) : section == OwnFields ? FieldItems() : ListItems()];
        rows = LocalTable.Apply(Shown(filters?.Invoke(TableId)), Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = all.FirstOrDefault(r => r.Key == key) ?? (IsList ? all.FirstOrDefault() : null);
        ChangedAll();
    }

    public Task Arrange() { Arrange(current?.Key); return Task.CompletedTask; }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(Shown(others, column), Table, column, others, search, (row, id) => row.Cell(id));

    private static string State(JpkDefinitionSummary x) => x.Status == JpkDefinitionStatuses.BuiltIn
        ? x.IsReplaced ? "wzór programu, zastąpiony własnym" : "wzór programu, obowiązuje"
        : x.Status == JpkDefinitionStatuses.Approved ? x.IsReplaced ? "własna, obowiązuje do następnej" : "własna, obowiązuje" : JpkDefinitionStatuses.Label(x.Status);

    private IEnumerable<JpkDefinitionRow> ListItems() => list.Definitions.Select((x, i) => new JpkDefinitionRow(Key(x), i, x, column => column switch
    {
        "SystemCode" => x.SystemCode,
        "Name" => x.Name,
        "Periods" => x.Periods,
        "Modes" => string.Join(", ", x.Modes.Select(JpkModes.Label)),
        "State" => State(x),
        "SchemaVersion" => x.SchemaVersion,
        "UpdatedAt" => x.UpdatedAtUtc,
        "UpdatedBy" => x.UpdatedBy,
        _ => null
    }));

    private IEnumerable<JpkDefinitionRow> FieldItems() => list.OwnFields.Select((x, i) => new JpkDefinitionRow($"{OwnFields}:{x.Id}", i, x, column => column switch
    {
        "Label" => x.Field.Label,
        "Place" => OwnFieldPlaces.Label(x.Field.Place),
        "Kind" => OwnFieldKinds.Label(x.Field.Kind),
        "Options" => x.Field.Options is { } options ? string.Join("; ", options) : null,
        "Formula" => JpkDataCatalog.OwnName(x.Field),
        "IsActive" => x.IsActive,
        _ => null
    }));

    private static string StateOf(JpkDefinitionDetails x, JpkSchemaField? schema, JpkField setting)
    {
        if (schema is null || x.Problems.Any(p => p.Path == (schema?.Path ?? setting.Path))) return JpkFieldStates.ToFill;
        if (schema.IsAutomatic) return JpkFieldStates.Automatic;
        if (x.Changes.FirstOrDefault(c => c.Path == schema.Path) is { } change) return change.Kind == JpkSchemaChange.Added ? JpkFieldStates.New : JpkFieldStates.Changed;
        return JpkDefinitionValidator.IsUsed(setting) ? JpkFieldStates.Ready : JpkFieldStates.Unused;
    }

    private static string? GeneralText(JpkDefinition x, string code) => code switch
    {
        "Name" => x.Name,
        "FromPeriod" => TablePeriods.ValidMonth(x.FromPeriod) ? ClosedPeriodAreas.Month(x.FromPeriod) : null,
        "ToPeriod" => TablePeriods.ValidMonth(x.ToPeriod) && x.ToPeriod != JpkDefinition.NoEnd ? ClosedPeriodAreas.Month(x.ToPeriod) : null,
        "YearlyFrom" => x.YearlyFrom?.ToString(CultureInfo.InvariantCulture),
        "Corrections" => x.Corrections ? "tak" : "nie",
        "AuthData" => x.AuthData ? "tak" : "nie",
        "Notes" => x.Notes,
        _ => x.Modes.Contains(code) ? "tak" : "nie"
    };

    private IEnumerable<JpkDefinitionRow> Items(JpkDefinitionDetails x)
    {
        var (definition, part) = (x.Definition, section);
        JpkDefinitionRow Row(int i, object item, Func<string, object?> cell, string? id = null) => new($"{x.Summary.Id}:{part}:{id ?? i.ToString(CultureInfo.InvariantCulture)}", i, item, column => column == "No" ? i + 1 : cell(column));
        switch (part)
        {
            case General:
                return GeneralFields.Select((f, i) => Row(i, f, column => column switch
                {
                    "Field" => f.Label,
                    "Value" => GeneralText(definition, f.Code),
                    "Description" => f.Hint,
                    _ => null
                }, f.Code));
            case Fields:
                var known = x.Schema.Fields.Select(f => (Schema: (JpkSchemaField?)f, Setting: definition.Field(f.Path) ?? new JpkField(f.Path)));
                var gone = definition.Fields.Where(f => !x.Schema.Fields.Any(s => s.Path == f.Path)).Select(f => (Schema: (JpkSchemaField?)null, Setting: f));
                return known.Concat(gone).Select(f => new JpkFieldRow(f.Schema, f.Setting, StateOf(x, f.Schema, f.Setting)))
                    .Where(f => !onlyOpen || f.State is JpkFieldStates.New or JpkFieldStates.Changed or JpkFieldStates.ToFill)
                    .Select((f, i) => Row(i, f, column => column switch
                    {
                        "Path" => f.Setting.Path,
                        "Description" => f.Schema?.Description is { } text ? string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : f.Schema is null ? "tego pola nie ma już we wzorze" : null,
                        "Required" => f.Schema?.Required,
                        "Type" => f.Schema is { } s ? s.IsGroup ? s.Repeats ? "powtarzane wiersze" : "grupa pól" : s.TypeLabel : null,
                        "Source" => f.Setting.Source is { } source ? SourceChoices.FirstOrDefault(c => c.Code == source)?.Label ?? source : null,
                        "Value" => f.Schema is { IsAutomatic: true } automatic ? automatic.Fixed : f.Setting.Value,
                        "Condition" => f.Setting.Condition,
                        "Missing" => f.Schema is { IsAutomatic: true } or { IsGroup: true } ? null : JpkMissing.Label(f.Setting.Missing),
                        "Text" => f.Setting.Text,
                        "Cut" => f.Schema is { Type: JpkFieldType.Text } ? f.Setting.Cut : null,
                        "State" => JpkFieldStates.Label(f.State),
                        "Problem" => DocumentText.Text(string.Join(" ", x.Problems.Where(p => p.Path == f.Setting.Path).Select(p => p.Text))),
                        _ => null
                    }, f.Setting.Path));
            case Checks:
                return definition.Checks.Select((c, i) => Row(i, c, column => column switch
                {
                    "Source" => c.Source is { } source ? SourceChoices.FirstOrDefault(s => s.Code == source)?.Label ?? source : null,
                    "Condition" => c.Condition,
                    "Text" => c.Text,
                    "Blocks" => c.Blocks,
                    _ => null
                }));
            case Dictionaries:
                return DictionaryRows(definition).Select((d, i) => Row(i, d, column => column switch { "Name" => d.Name, "From" => d.From, "To" => d.To, _ => null }));
            case Changes:
                return x.Changes.Select((c, i) => Row(i, c, column => column switch
                {
                    "Path" => c.Path,
                    "Change" => c.Kind switch { JpkSchemaChange.Added => "nowe", JpkSchemaChange.Removed => "usunięte", _ => "zmienione" },
                    "Text" => c.Text,
                    _ => null
                }));
            case Trial:
                return TrialItems().Select((t, i) => Row(i, t, column => column switch { "Kind" => t.Kind, "Subject" => t.Subject, "Text" => t.Text, _ => null }));
            default:
                (string Name, string? Value, string? About)[] data =
                [
                    ("Formularz", x.Schema.SystemCode, x.Schema.Description), ("Wersja schematu", x.Schema.SchemaVersion, null), ("Przestrzeń nazw", x.Schema.Namespace, null),
                    .. x.Schema.Warnings.Select(w => ("Uwaga do schematu", (string?)w, (string?)null)),
                    .. x.Files.Select(f => (f.IsMain ? "Plik wzoru" : "Schemat typów", (string?)f.FileName,
                        (string?)string.Join(" · ", new[] { f.Source, f.AddedAtUtc is { } at ? $"dodany {at.ToLocalTime():dd.MM.yyyy HH:mm}" : null, f.AddedBy, "SHA-256 " + f.Sha256 }.Where(t => t is not null))))
                ];
                return data.Select((d, i) => Row(i, d, column => column switch { "Field" => d.Name, "Value" => d.Value, "Description" => d.About, _ => null }));
        }
    }

    private sealed record TrialRow(string Kind, string? Subject, string Text);
    private IEnumerable<TrialRow> TrialItems() => trial is not { } x ? [] : x.Problems.Select(p => new TrialRow("definicja", null, p))
        .Concat(x.Remarks.Select(r => new TrialRow(JpkLedgerRemarkKinds.Label(r.Kind), r.Subject, r.Text)))
        .Concat(x.Differences.Select(d => new TrialRow("różnica: " + d.Change, null, d.Text)));

    private static JpkDictionaryRow[] DictionaryRows(JpkDefinition x) =>
        [.. x.Dictionaries.SelectMany(d => d.Items.DefaultIfEmpty(new("", "")).Select(i => new JpkDictionaryRow(d.Name, i.From, i.To)))];
    private static JpkDefinition With(JpkDefinition x, IEnumerable<JpkDictionaryRow> items) =>
        x with { Dictionaries = [.. items.GroupBy(i => i.Name).Select(g => new JpkDictionary(g.Key, [.. g.Select(i => new JpkDictionaryItem(i.From, i.To))]))] };

    // --- Edycja ---

    public string[] EditableColumns => IsOwnFieldList ? ["Label", "Options", "IsActive"] : !IsDraft ? [] : section switch
    {
        General => ["Value"],
        Fields => ["Source", "Value", "Condition", "Missing", "Text", "Cut"],
        Checks => ["Source", "Condition", "Text", "Blocks"],
        Dictionaries => ["Name", "From", "To"],
        _ => []
    };
    public bool CanEditRows => IsDraft && section is Checks or Dictionaries;
    public bool CanEditRow => CanEditRows && current is not null;
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    private static TaxCodeChoice[]? ChoicesOf(object item, string column) => (item, column) switch
    {
        (JpkGeneralField { Code: JpkModes.Yearly or JpkModes.Monthly or JpkModes.OnDemand or "Corrections" or "AuthData" }, "Value") => YesNo,
        (JpkFieldRow or JpkCheck, "Source") => SourceChoices,
        (JpkFieldRow, "Missing") => MissingChoices,
        _ => null
    };
    private Func<object, TableColumn, CellEditorSpec?>? cellEditor;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => cellEditor ??= (row, column) =>
        row is JpkDefinitionRow r && ChoicesOf(r.Item, column.Id) is { } choices ? new(CellEditorKinds.Choice, [.. choices.Select(x => new CellChoice(x.Code, x.Label))]) : null;

    public Task WriteCell(JpkDefinitionRow row, string column, string? text) =>
        !all.Contains(row) || !EditableColumns.Contains(column) ? Task.CompletedTask : edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if ((text ?? "").Trim() == (TableFilters.Canonical(row.Cell(column)) ?? "")) return;
        var value = DocumentText.Text(text);
        if (ChoicesOf(row.Item, column) is { } choices)
            value = choices.FirstOrDefault(x => x.Code == (value ?? "") || string.Equals(x.Label, value, StringComparison.CurrentCultureIgnoreCase))?.Code ?? throw new ArgumentException("Wybierz pozycję z listy.");
        if (row.Item is OwnFieldItem field)
            await SaveField(field, column switch
            {
                "Label" => field.Field with { Label = value ?? "" },
                "Options" when field.Field.Kind != OwnFieldKinds.Choice => throw new ArgumentException("Listę wartości ma tylko pole „wybór z listy”."),
                "Options" => field.Field with { Options = OptionsOf(value) },
                _ => field.Field
            }, column == "IsActive" ? value == "true" : field.IsActive);
        else await Save(Change(details!.Definition, row, column, value));
    });

    private static int Month(string? text) => CompanyTaxSettingsViewModel.ParseMonth(text) ?? throw new ArgumentException("Miesiąc: wpisz np. 01.2027.");

    private static JpkDefinition Change(JpkDefinition x, JpkDefinitionRow row, string column, string? value)
    {
        static T[] Replace<T>(T[] items, int index, T item) { T[] next = [.. items]; next[index] = item; return next; }
        switch (row.Item)
        {
            case JpkGeneralField f:
                return f.Code switch
                {
                    "Name" => x with { Name = value ?? "" },
                    "FromPeriod" => x with { FromPeriod = Month(value) },
                    "ToPeriod" => x with { ToPeriod = value is null ? JpkDefinition.NoEnd : Month(value) },
                    "YearlyFrom" => x with { YearlyFrom = DocumentText.Int(value, f.Label) is not { } year ? null : year is >= 2000 and <= 9998 ? year : throw new ArgumentException("Podaj rok, np. 2027.") },
                    "Corrections" => x with { Corrections = value == "true" },
                    "AuthData" => x with { AuthData = value == "true" },
                    "Notes" => x with { Notes = value },
                    _ => x with { Modes = [.. JpkModes.All.Where(m => m == f.Code ? value == "true" : x.Modes.Contains(m))] }
                };
            case JpkFieldRow { Schema.IsAutomatic: true }:
                throw new ArgumentException("Wartość tego pola narzuca wzór — program wpisuje ją sam.");
            case JpkFieldRow f:
                var setting = column switch
                {
                    "Source" => f.Setting with { Source = DocumentText.Text(value) },
                    "Value" => f.Setting with { Value = value },
                    "Condition" => f.Setting with { Condition = value },
                    "Missing" => f.Setting with { Missing = value! },
                    "Text" => f.Setting with { Text = value },
                    _ => f.Setting with { Cut = value == "true" }
                };
                return x with { Fields = x.Field(setting.Path) is null ? [.. x.Fields, setting] : [.. x.Fields.Select(s => s.Path == setting.Path ? setting : s)] };
            case JpkCheck c:
                return x with
                {
                    Checks = Replace(x.Checks, row.Index, column switch
                    {
                        "Source" => c with { Source = DocumentText.Text(value) },
                        "Condition" => c with { Condition = value ?? "" },
                        "Text" => c with { Text = value ?? "" },
                        _ => c with { Blocks = value == "true" }
                    })
                };
            case JpkDictionaryRow d:
                return With(x, Replace(DictionaryRows(x), row.Index, column switch { "Name" => d with { Name = value ?? "" }, "From" => d with { From = value ?? "" }, _ => d with { To = value ?? "" } }));
            default:
                throw new ArgumentException("Tej kolumny nie można zmienić.");
        }
    }

    private async Task Save(JpkDefinition next)
    {
        if (details is not { Summary.Id: { } id, RowVersion: { } version }) return;
        try { Accept(await api.SaveJpkDefinition(id, new(next, version))); }
        catch (ApiException error) when (error.Code is "jpk_definition_stale" or "jpk_definition_approved")
        {
            Accept(await api.JpkDefinition(id));
            throw;
        }
    }

    // Zmiana liczby wierszy: stany komórek dotyczyły poprzedniego układu.
    private Task Rebuild(Func<JpkDefinition, JpkDefinition> change, Func<JpkDefinitionRow, bool> target) => run(async () =>
    {
        edits = new(run, report);
        await Save(change(details!.Definition));
        current = all.FirstOrDefault(target) ?? all.LastOrDefault();
        ChangedAll();
    });

    public Task AddRow()
    {
        if (!CanEditRows) return Task.CompletedTask;
        var last = all.Length;
        if (section == Checks) return Rebuild(x => x with { Checks = [.. x.Checks, new("okres.rok < 2000", "Treść uwagi")] }, r => r.Index == last);
        // Pozycja trafia do słowniczka zaznaczonego wiersza, więc po zapisie stoi na jego końcu.
        var name = (current?.Item as JpkDictionaryRow)?.Name ?? "nowy";
        return Rebuild(x => With(x, [.. DictionaryRows(x), new(name, $"wartość {last + 1}", "")]), r => r.Item is JpkDictionaryRow d && d.Name == name && d.From == $"wartość {last + 1}");
    }

    public Task DeleteRow()
    {
        if (!CanEditRow) return Task.CompletedTask;
        var index = current!.Index;
        T[] Without<T>(T[] items) => [.. items.Where((_, i) => i != index)];
        return Rebuild(x => section == Checks ? x with { Checks = Without(x.Checks) } : With(x, Without(DictionaryRows(x))), r => r.Index == index);
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool notifying;
    private TaxCodeChoice[] shown = Lists;
    private void ChangedAll()
    {
        // Nowy zestaw części: pasek najpierw traci wybór, potem dostaje właściwy — tej samej wartości wiązanie nie przekazałoby drugi raz.
        notifying = shown != VisibleSections;
        shown = VisibleSections;
        try { Changed(string.Empty); }
        finally { notifying = false; }
        Changed(nameof(SelectedSection));
    }
}
