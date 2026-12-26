using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-103: pozycja zeznania (TableCatalog.TaxReturn). Wartość pokazuje się po polsku, a przy wyborze z listy — z opisem ze wzoru.
public sealed record TaxReturnTableRow(TaxReturnRow Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Position" => Item.Position,
        "Part" => Item.Part,
        "Name" => Item.Name,
        "Value" => Show(Item.Value),
        "Source" => TaxReturnSources.Label(Item.Source),
        "ProgramValue" => Show(Item.ProgramValue),
        "Note" => Item.Note,
        "Key" => Item.Key,
        _ => null
    };

    public string? Show(string? value) => value is null ? null : Item.IsYesOnly && value == "1" ? "Tak"
        : Item.Values?.FirstOrDefault(x => x.Value == value) is { } known ? Label(known) : TaxReturnText.Show(value, Item.Type, Item.Decimals);

    public static string Label(JpkSchemaValue x) => string.IsNullOrWhiteSpace(x.Description) || x.Description == x.Value ? x.Value : $"{x.Value} — {x.Description.Trim()}";

    // Pozycja z treścią albo taka, bez której zeznanie nie powstanie.
    public bool IsRelevant => Item.Value is not null || Item.ProgramValue is not null || Item.IsMissing || Item.Note is not null && Item.Source != TaxReturnSources.Unsupported;

    // Wzory czyta się przy każdym odczycie od nowa, więc listy wartości porównujemy bez nich.
    public bool SameAs(TaxReturnTableRow other) => Item with { Values = null } == other.Item with { Values = null };
    public override string ToString() => Item.Position.Length > 0 ? $"poz. {Item.Position} {Item.Name}" : $"{Item.Part}: {Item.Name}";
}

// ADR-103 §3: RAPORTY → „Zeznania roczne”. Pozycje liczy serwer z księgi, zaliczek albo ryczałtu; użytkownik uzupełnia je w komórkach, a gotowy plik
// trafia do tabeli deklaracji i do Dokumenty\[Firma]\Raporty\PIT.
public sealed class TaxReturnViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "TaxReturn";
    public const string PositionTab = "Pozycja", RemarksTab = "Uwagi";
    public static readonly string[] Tabs = [PositionTab, RemarksTab];
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly string companyName;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<TableSort[]>? sort;
    private readonly Func<TableFilter[]>? filters;
    private readonly CellEdits edits;
    private readonly LatestRead reading;
    private TaxReturnResponse? preview;
    private TaxReturnTableRow[] all = [];
    private TaxReturnTableRow? current;
    private int year;
    // Wybór użytkownika; null — podatnika i zeznanie ustala serwer. Osobno od odpowiedzi, żeby odczyt nie zmieniał sam sobie pytania.
    private int? contactId;
    private string? form;
    private bool wantsCorrection, showsAll, instructionsAccepted;
    private string tab = PositionTab;
    private string? resultText;
    private Guid? operation;
    public event PropertyChangedEventHandler? PropertyChanged;

    public TaxReturnViewModel(IVatowiecApiClient api, Guid companyId, string companyName, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, int? year = null, int? contactId = null, string? form = null)
    {
        (this.api, this.companyId, this.companyName, this.canEdit, this.run, this.report, this.sort, this.filters) = (api, companyId, companyName, canEdit, run, report, sort, filters);
        (this.year, this.contactId, this.form) = (year is { } y && TaxReturnForms.Covers(y) ? y : TaxReturnForms.LastYear, contactId, form);
        edits = new(run, report);
        reading = new(run, () => (this.year, this.contactId, this.form, wantsCorrection), Read, () => Abandoned?.Invoke() == true);
    }

    public Func<string, Task<bool>>? Confirm { get; init; }
    public Func<bool>? Abandoned { get; init; }

    // --- Rok, podatnik, zeznanie ---

    public int[] Years { get; } = [.. Enumerable.Range(TaxReturnForms.FirstYear, TaxReturnForms.LastYear - TaxReturnForms.FirstYear + 1)];
    public int Year { get => year; set { if (value == 0 || value == year) return; year = value; ChangedChoice(); } }
    public TaxCodeChoice[] OwnerChoices { get; private set; } = [];
    public bool HasManyOwners => OwnerChoices.Length > 1;
    public int? ContactId => contactId ?? preview?.ContactId;
    public TaxCodeChoice? Owner
    {
        get => OwnerChoices.FirstOrDefault(x => x.Code == ContactId?.ToString(CultureInfo.InvariantCulture));
        set
        {
            if (value?.Code is not { } code || !int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == ContactId) return;
            (contactId, form) = (id, null); // każdy wspólnik może mieć inną formę opodatkowania
            ChangedChoice();
        }
    }
    public static TaxCodeChoice[] FormChoices { get; } = [.. TaxReturnForms.All.Select(x => new TaxCodeChoice(x, TaxReturnForms.Label(x)))];
    public string? FormCode => form ?? preview?.Form;
    public TaxCodeChoice? Form
    {
        get => FormChoices.FirstOrDefault(x => x.Code == FormCode);
        set { if (value?.Code is not { } code || code == FormCode) return; form = code; ChangedChoice(); }
    }

    // Po złożeniu zeznania kolejne jest zawsze korektą.
    public bool IsCorrection { get => wantsCorrection || preview?.IsCorrection == true; set { if (value == IsCorrection) return; wantsCorrection = value; ChangedChoice(); } }
    public bool CanChooseCorrection => preview?.FiledNumbers is not { Length: > 0 };

    private void ChangedChoice()
    {
        (resultText, operation, instructionsAccepted) = (null, null, false);
        ChangedAll();
        _ = reading.Run();
    }

    // --- Pozycje ---

    public ObservableCollection<TaxReturnTableRow> Rows { get; } = [];
    public TaxReturnTableRow? Current
    {
        get => current;
        set
        {
            if (value is null && current is not null && Rows.Contains(current)) { Changed(); return; } // lista po wymianie wierszy czyści zaznaczenie
            if (ReferenceEquals(value, current)) return;
            current = value;
            ChangedAll();
        }
    }
    public bool ShowsAll { get => showsAll; set { if (value == showsAll) return; showsAll = value; ArrangeRows(); ChangedAll(); } }
    private TaxReturnTableRow[] Shown => showsAll ? all : [.. all.Where(x => x.IsRelevant)];
    public string CountText => preview is null ? "" : TableCounts.Text("Pozycje", TableCounts.Local(Rows.Count, all.Length), Rows.Count, false);
    public string CountHint => preview is null ? "" : TableCounts.Hint("Pozycje", "zeznania", "autofiltr albo wyłączone „Pokaż wszystkie pozycje”", TableCounts.Local(Rows.Count, all.Length), false);

    public Task Arrange() { ArrangeRows(); ChangedAll(); return Task.CompletedTask; }

    // Wiersze podmieniamy pojedynczo, żeby po zapisie komórki zostały kursor i otwarta następna komórka.
    private void ArrangeRows()
    {
        var wanted = LocalTable.Apply(Shown, TableCatalog.TaxReturn, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        var chosen = current?.Item.Key;
        var keys = wanted.Select(x => x.Item.Key).ToHashSet(StringComparer.Ordinal);
        for (var i = Rows.Count - 1; i >= 0; i--) if (!keys.Contains(Rows[i].Item.Key)) Rows.RemoveAt(i);
        for (var i = 0; i < wanted.Length; i++)
        {
            var row = wanted[i];
            if (i < Rows.Count && Rows[i].Item.Key == row.Item.Key) { if (!Rows[i].SameAs(row)) TableRows.Replace(Rows, i, row); continue; }
            for (var j = i + 1; j < Rows.Count; j++) if (Rows[j].Item.Key == row.Item.Key) { Rows.RemoveAt(j); break; }
            Rows.Insert(i, row);
        }
        current = Rows.FirstOrDefault(x => x.Item.Key == chosen) ?? Rows.FirstOrDefault(x => x.Item.IsMissing) ?? Rows.FirstOrDefault();
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(Shown, TableCatalog.TaxReturn, column, others, search, (row, id) => row.Cell(id));

    // --- Wpisywanie w komórkach ---

    public string[] EditableColumns => canEdit ? ["Value"] : [];
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public static Func<object, string, string?> CellLock { get; } = static (row, column) => column != "Value" || row is not TaxReturnTableRow { Item: { IsEditable: false } item } ? null
        : item.Source switch
        {
            TaxReturnSources.Unsupported => item.Note ?? "Tej pozycji program nie obsługuje.",
            TaxReturnSources.Computed => "Tę pozycję wylicza program. Zmień pozycje, z których wynika.",
            _ => "Numery PESEL w zeznaniu widzi i zmienia użytkownik z prawem „Odczyt i edycja PESEL”."
        };
    public static Func<object, string, string?> CellMissing { get; } = static (row, column) =>
        column == "Value" && row is TaxReturnTableRow { Item: { IsMissing: true } } ? "Bez tej pozycji plik zeznania nie powstanie." : null;
    public static Func<object, TableColumn, CellEditorSpec?> CellEditor { get; } = static (row, column) => column.Id != "Value" || row is not TaxReturnTableRow { Item: var item } ? null
        : item.IsYesOnly ? new(CellEditorKinds.Choice, [new(null, "(brak)"), new("1", "Tak")], Selected: item.Value)
        : item.Values is { Length: > 0 } values ? new(CellEditorKinds.Choice, [new(null, "(brak)"), .. values.Select(x => new CellChoice(x.Value, TaxReturnTableRow.Label(x)))], Selected: item.Value)
        : item.Type switch
        {
            JpkFieldType.Date => new(CellEditorKinds.Date),
            JpkFieldType.Number => new(CellEditorKinds.Decimal),
            JpkFieldType.Integer => new(CellEditorKinds.Integer),
            _ => new(CellEditorKinds.Text)
        };

    public Task WriteCell(TaxReturnTableRow row, string column, string? text)
    {
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        // Zatwierdzenie komórki bez zmiany oddaje tekst z ekranu, nie wartość z pliku.
        if (!canEdit || column != "Value" || !row.Item.IsEditable || value == row.Item.Value || value is not null && value == row.Show(row.Item.Value)) return Task.CompletedTask;
        if (value is null && row.Item.Source != TaxReturnSources.Entered)
        {
            if (row.Item.Value is not null) report("Tę wartość podaje program. Możesz ją zastąpić własną albo wpisać 0.");
            return Task.CompletedTask;
        }
        return edits.Write(row, column, text, () => Changed(nameof(CellStates)), () => Save(row, value));
    }

    public bool CanRestore => canEdit && current is { Item: { Source: TaxReturnSources.Entered, IsEditable: true } };
    public Task Restore() => !CanRestore ? Task.CompletedTask : run(() => Save(current!, null));

    private async Task Save(TaxReturnTableRow row, string? value)
    {
        if (preview is not { Form: { } code, ContactId: { } contact } shown) return;
        try { await api.SaveTaxReturnField(companyId, new(shown.Year, code, contact, row.Item.Key, value, row.Item.RowVersion)); }
        catch (ApiException error) when (error.Code == "tax_return_changed") { await Read(); throw; }
        operation = null;
        await Read();
        report(value is null ? $"Usunięto wpis: {row}." : $"Zapisano: {row}.");
    }

    // --- Odczyt ---

    public Task Load() => reading.Run();
    public Task Calculate() => run(async () => { resultText = null; await Read(); });

    private async Task Read()
    {
        var value = await api.TaxReturnPreview(companyId, new(year, form, contactId, wantsCorrection));
        var moved = (preview?.Year, preview?.Form, preview?.ContactId) != (value.Year, value.Form, value.ContactId);
        preview = value;
        TaxCodeChoice[] owners = [.. value.Owners.Select(x => new TaxCodeChoice(x.ContactId.ToString(CultureInfo.InvariantCulture), x.Name))];
        if (!owners.SequenceEqual(OwnerChoices)) OwnerChoices = owners;
        all = [.. value.Rows.Select(x => new TaxReturnTableRow(x))];
        if (moved) (current, tab) = (null, value.Rows.Length == 0 ? RemarksTab : PositionTab);
        ArrangeRows();
        ChangedAll();
    }

    // --- Podsumowanie, szczegóły pozycji i uwagi ---

    private static string Money(decimal value) => value.ToString("N2", Pl) + " zł";
    public string Header => preview is not { Form: { } code } x ? "" : string.Join(" · ", new[]
    {
        $"{(x.IsCorrection ? "Korekta zeznania" : "Zeznanie")} {code} za {x.Year} r.",
        x.Tax is { } tax ? $"podatek {Money(tax)}" : null,
        x.ToPay is > 0 and { } due ? $"do zapłaty {Money(due)}" : x.Overpaid is > 0 and { } over ? $"nadpłata {Money(over)}" : x.Tax is null ? null : "nic do zapłaty",
        x.FiledNumbers.Length > 0 ? $"złożono: {string.Join(", ", x.FiledNumbers)}" : null
    }.OfType<string>());

    public string[] TabChoices => Tabs;
    public string Tab { get => tab; set { if (value is null || value == tab) return; tab = value; ChangedAll(); } }
    public bool ShowsPosition => tab == PositionTab;
    public bool ShowsRemarks => !ShowsPosition;

    public string PositionTitle => current is not { Item: var x } ? "Zaznacz pozycję, żeby zobaczyć jej opis." : x.Position.Length > 0 ? $"Pozycja {x.Position} — {x.Name}" : $"{x.Part} — {x.Name}";
    public string? PositionValue => current is not { } x ? null : x.Item.Value is { } value ? $"Wartość: {x.Show(value)} ({TaxReturnSources.Label(x.Item.Source)})" + (x.Item.ProgramValue is { } own ? $"; według programu: {x.Show(own)}" : "")
        : x.Item.ProgramValue is { } hidden ? $"Według programu: {x.Show(hidden)}" : x.Item.IsMissing ? "Do uzupełnienia — bez tej pozycji plik nie powstanie." : "Pozycja jest pusta.";
    public string? PositionNote => current?.Item.Note;
    public string? PositionHint => current?.Item.Hint is { } hint && hint != current.Item.Name ? "Według wzoru MF: " + hint : null;

    public string[] Errors => preview?.Errors ?? [];
    public string[] Warnings => preview?.Warnings ?? [];
    public bool HasErrors => Errors.Length > 0;
    public bool HasWarnings => Warnings.Length > 0;
    public bool HasNoRemarks => preview is not null && !HasErrors && !HasWarnings;
    private int Missing => all.Count(x => x.Item.IsMissing);
    public string FooterText => preview is not { } x ? "" : string.Join(" ", new[]
    {
        Missing > 0 ? $"Do uzupełnienia: {Missing} (żółte komórki)." : "",
        HasErrors ? $"Plik jeszcze nie powstanie — powody ({Errors.Length}) są w zakładce „{RemarksTab}”." : HasWarnings ? $"Uwagi do sprawdzenia: {Warnings.Length} — zakładka „{RemarksTab}”." : "",
        x.UnsentDeclarations > 0 ? $"Niewysłane zeznania za ten rok w tabeli deklaracji: {x.UnsentDeclarations}." : "",
        x.HidesPesel ? "Numery PESEL są zasłonięte, bo nie masz prawa do ich odczytu." : ""
    }.Where(t => t.Length > 0));
    public string? ResultText => resultText;

    // --- Wytworzenie pliku ---

    public bool NeedsInstructions => canEdit && preview is { Form: not null } && !HasErrors;
    public bool InstructionsAccepted { get => instructionsAccepted; set { if (value == instructionsAccepted) return; instructionsAccepted = value; ChangedAll(); } }
    private bool IsShown => preview is { } x && (x.Year, x.Form, x.ContactId, x.IsCorrection) == (year, form ?? x.Form, contactId ?? x.ContactId, wantsCorrection || x.IsCorrection);
    public string? GenerateHint => !canEdit ? "Wytworzenie pliku wymaga prawa do edycji dokumentów."
        : !IsShown ? "Trwa odczyt zeznania."
        : HasErrors ? $"Powody wstrzymania są w zakładce „{RemarksTab}”."
        : preview!.HidesPesel ? "W zeznaniu są numery PESEL, a nie masz prawa do ich odczytu."
        : !instructionsAccepted ? "Zaznacz nad tabelą, że znasz pouczenie."
        : null;
    public bool CanGenerate => GenerateHint is null;

    public async Task Generate()
    {
        if (!CanGenerate) return;
        operation ??= Guid.NewGuid();
        if (await Send(false) is not { } question) return;
        if (Confirm is { } ask && await ask(question)) await Send(true);
        else operation = null;
    }

    // Zwraca pytanie o zastąpienie niewysłanego pliku; null — plik zapisany albo błąd pokazany użytkownikowi.
    private async Task<string?> Send(bool replace)
    {
        string? question = null;
        await run(async () =>
        {
            if (preview is not { Fingerprint: { } fingerprint, Form: { } code } shown) return;
            var request = new TaxReturnRequest(shown.Year, code, shown.ContactId, wantsCorrection, instructionsAccepted, replace, operation, Environment.MachineName, fingerprint);
            var replaced = replace ? (await api.Declarations(companyId)).Where(x => x.Status == DeclarationStatuses.Created && x.FormCode == code && x.Period == TaxReturnForms.Period(shown.Year)).ToArray() : [];
            TaxReturnGenerateResponse result;
            try { result = await GeneratedJpk.Pending(() => api.GenerateTaxReturn(companyId, request), report); }
            catch (ApiException error) when (error.Code == "tax_return_unsent_exists") { question = error.Message; return; }
            catch (ApiException) { operation = null; throw; }
            operation = null;
            var removed = await GeneratedJpk.RemoveReplaced(api, companyId, companyName, replaced);
            var path = await GeneratedJpk.Save(companyName, result.FileName, result.ContentBase64, result.Declaration.FormCode);
            await GeneratedJpk.WritePath(api, companyId, result.Declaration, path, report);
            instructionsAccepted = false;
            resultText = $"Wytworzono {result.Declaration.DocumentNumber}: {path}.{removed} Wyślij plik na stronie Ministerstwa Finansów („Strona wysyłki MF”), "
                + "a potem w RAPORTY → Deklaracje wpisz numer referencyjny, zmień status i dołącz UPO.";
            report(resultText);
            await Read();
        });
        return question;
    }

    public string Folder => ReportFolders.TaxReturns(companyName);
    public void OpenFolder() => DeclarationsViewModel.Launch(ReportFolders.EnsureFor(companyName, TaxReturnForms.Scale));
    public static void OpenUploadPage() => DeclarationsViewModel.Launch(TaxReturnForms.UploadPage);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
