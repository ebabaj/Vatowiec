using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-096: wiersz kontrahenta (TableCatalog.EuSummary) i dokument zaznaczonego kontrahenta (TableCatalog.EuSummaryDocuments).
public sealed record EuSummaryTableRow(EuSummaryRow Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Part" => EuSummaryParts.Label(Item.Part),
        "CountryCode" => Item.CountryCode,
        "Number" => Item.Number,
        "Name" => Item.Name,
        "IsTriangular" => Item.IsTriangular,
        "Filed" => Item.Filed,
        "Amount" => Item.Amount,
        "Exact" => Item.Exact,
        "Documents" => Item.Documents.Length,
        "State" => EuSummaryStates.Label(Item.State),
        "Problem" => Item.Problem,
        _ => null
    };
    public override string ToString() => $"{Item.CountryCode} {Item.Number}, {EuSummaryParts.Label(Item.Part)}";
}

public sealed record EuSummaryDocumentRow(EuSummaryDocument Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Number" => Item.Number,
        "IssueDate" => Item.IssueDate,
        "Amount" => Item.Amount,
        "State" => EuSummaryStates.Label(Item.State),
        "Reason" => Item.Reason,
        "Problem" => Item.Problem,
        _ => null
    };
    public string Key => $"{Item.DocumentId}|{Item.Part}";
    public override string ToString() => Item.Number ?? $"dokument {Item.DocumentId}";
}

public sealed record EuSummaryLine(string Text, string Hint);

// ADR-096 §3: RAPORTY → „VAT-UE”. Kwoty, pozycje i plik liczy serwer z ewidencji VAT miesiąca; ekran pokazuje wiersze kontrahentów z dokumentami,
// zapisuje decyzje „Wykaż”/„Nie wykazuj” i gotowy plik w Dokumenty\[Firma]\Raporty\VAT-UE.
public sealed class EuSummaryViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "EuSummary";
    public const string DocumentsTableId = "EuSummaryDocuments";
    public const string DocumentsTab = "Dokumenty kontrahenta", RemarksTab = "Uwagi i porównanie z JPK_VAT";
    public static readonly string[] Tabs = [DocumentsTab, RemarksTab];
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly string companyName;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly CellEdits edits;
    private readonly LatestRead reading;
    private EuSummaryPreviewResponse? preview;
    private EuSummaryTableRow[] all = [], rows = [];
    private EuSummaryTableRow? current;
    private EuSummaryDocumentRow[] documents = [];
    private IReadOnlyList<object> marked = [];
    private string tab = DocumentsTab, reason = "";
    private bool instructionsAccepted;
    private string? resultText;
    private Guid? operation;
    public event PropertyChangedEventHandler? PropertyChanged;

    public EuSummaryViewModel(IVatowiecApiClient api, Guid companyId, string companyName, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, DateOnly? today = null, (int From, int To)? period = null)
    {
        (this.api, this.companyId, this.companyName, this.canEdit, this.run, this.report, this.sort, this.filters) = (api, companyId, companyName, canEdit, run, report, sort, filters);
        edits = new(run, report);
        Period = new TablePeriodState([TablePeriods.VatPeriod], TablePeriods.VatPeriod, Reload, _ => { }, (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
        // Informacja jest zawsze za jeden miesiąc: z zakresu wybranego na innym ekranie bierzemy ostatni.
        if (period is { } p) Period.Preset(p.To, p.To);
        reading = new(run, () => Period.From, Read, () => Abandoned?.Invoke() == true);
    }

    public Func<string, Task<bool>>? Confirm { get; init; }
    public Func<bool>? Abandoned { get; init; }
    public TablePeriodState Period { get; }
    public bool CanEdit => canEdit;

    // --- Wiersze kontrahentów ---

    public EuSummaryTableRow[] Rows => rows;
    public EuSummaryTableRow? Current
    {
        get => current;
        set
        {
            if (value is null && rows.Contains(current)) { Changed(); return; } // lista po wymianie wierszy czyści zaznaczenie
            if (ReferenceEquals(value, current)) return;
            current = value;
            ArrangeRows();
            marked = documents.Length == 1 ? [documents[0]] : [];
            ChangedAll();
        }
    }
    public string CountText => preview is null ? "" : TableCounts.Text("Pozycje", TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => preview is null ? "" : TableCounts.Hint("Pozycje", "miesiąca", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    public Task Arrange()
    {
        rows = LocalTable.Apply(all, TableCatalog.EuSummary, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        ChangedAll();
        return Task.CompletedTask;
    }
    public Task ArrangeDocuments() { ArrangeRows(); ChangedAll(); return Task.CompletedTask; }

    private EuSummaryDocumentRow[] own = [];
    private void ArrangeRows()
    {
        own = [.. (current?.Item.Documents ?? []).Select(x => new EuSummaryDocumentRow(x))];
        documents = LocalTable.Apply(own, TableCatalog.EuSummaryDocuments, sort?.Invoke(DocumentsTableId) ?? [], filters?.Invoke(DocumentsTableId) ?? [], (row, column) => row.Cell(column));
        var keys = Marks.Select(x => x.Key).ToHashSet();
        marked = [.. documents.Where(x => keys.Contains(x.Key))];
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.EuSummary, column, others, search, (row, id) => row.Cell(id));
    public TableColumnValuesResponse DocumentColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(own, TableCatalog.EuSummaryDocuments, column, others, search, (row, id) => row.Cell(id));

    // --- Dokumenty zaznaczonego kontrahenta ---

    public EuSummaryDocumentRow[] Documents => documents;
    public IReadOnlyList<object> Marked { get => marked; set { marked = value ?? []; ChangedAll(); } }
    private EuSummaryDocumentRow[] Marks => [.. marked.OfType<EuSummaryDocumentRow>()];
    public int? DocumentToOpen => Marks is [var first, ..] ? first.Item.DocumentId : own is [var only] ? only.Item.DocumentId : null;
    // Dokumenty zaznaczonego kontrahenta, w kolejności tabeli.
    public DocumentListSource DocumentList => new(() => documents.Select(x => (int?)x.Item.DocumentId),
        id => { if (DocumentToOpen != id && documents.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) Marked = [row]; });
    public string[] TabChoices => Tabs;
    public string Tab { get => tab; set { if (value is null || value == tab) return; tab = value; ChangedAll(); } }
    public bool ShowsDocuments => tab == DocumentsTab;
    public bool ShowsRemarks => !ShowsDocuments;
    public bool ShowsReason => ShowsDocuments && canEdit;
    public string DocumentsStatus => current is null ? "Zaznacz kontrahenta, żeby zobaczyć jego dokumenty."
        : own.Length == 0 ? "Ta pozycja jest tylko w złożonej informacji — w ewidencji miesiąca nie ma już jej dokumentów." : "";
    public string[] EditableColumns => canEdit ? ["Reason"] : [];
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    // --- Decyzje przy dokumentach ---

    public string Reason { get => reason; set { reason = value ?? ""; Changed(); } }
    private bool CanDecide => canEdit && ShowsDocuments && Marks.Length > 0;
    public bool CanExclude => CanDecide && Marks.Any(x => x.Item.IsIncluded != false);
    public bool CanInclude => CanDecide && Marks.Any(CanBeIncluded);
    private static bool CanBeIncluded(EuSummaryDocumentRow x) => x.Item.IsIncluded != true && x.Item.State != EuSummaryStates.InFile;
    public bool CanForget => CanDecide && Marks.Any(x => x.Item.IsIncluded is not null);

    public Task Exclude()
    {
        if (!CanExclude) return Task.CompletedTask;
        if (string.IsNullOrWhiteSpace(reason)) { report("Wpisz powód niewykazania w polu nad dokumentami."); return Task.CompletedTask; }
        return run(async () => { await Decide(Marks.Where(x => x.Item.IsIncluded != false), false, reason.Trim()); Reason = ""; });
    }
    public Task Include() => !CanInclude ? Task.CompletedTask : run(() => Decide(Marks.Where(CanBeIncluded), true, null));
    public Task Forget() => !CanForget ? Task.CompletedTask : run(() => Decide(Marks.Where(x => x.Item.IsIncluded is not null), null, null));

    // Komórka „Powód niewykazania”: wpisany powód wyłącza dokument, wyczyszczony — przywraca go do informacji.
    public Task WriteCell(EuSummaryDocumentRow row, string column, string? text)
    {
        var value = (text ?? "").Trim();
        if (!canEdit || column != "Reason" || value == (row.Item.Reason ?? "") || value.Length == 0 && row.Item.IsIncluded != false) return Task.CompletedTask;
        return edits.Write(row, column, text, () => Changed(nameof(CellStates)), () => Decide([row], value.Length == 0 ? null : false, value.Length == 0 ? null : value));
    }

    private async Task Decide(IEnumerable<EuSummaryDocumentRow> chosen, bool? included, string? why)
    {
        EuSummaryDecision[] items = [.. chosen.Select(x => new EuSummaryDecision(x.Item.DocumentId, x.Item.Part, included, why, x.Item.DecisionVersion))];
        foreach (var part in items.Chunk(EuSummaryDecisionRequest.Max)) await api.DecideEuSummary(companyId, new(part));
        await Read();
        report(included switch { false => "Dokumenty wyłączone z VAT-UE", true => "Dokumenty wykazane w VAT-UE", _ => "Dokumenty bez decyzji użytkownika" } + $": {items.Length}.");
    }

    // --- Odczyt ---

    public Task Load() => reading.Run();
    public Task Calculate() => run(async () => { resultText = null; await Read(); });
    public Task Refresh() => run(Read);
    private Task Reload() { (resultText, operation, instructionsAccepted, reason) = (null, null, false, ""); return reading.Run(); }

    private async Task Read()
    {
        var value = await api.EuSummaryPreview(companyId, new(Period.From));
        var moved = preview?.Period != value.Period;
        preview = value;
        all = [.. value.Rows.Select(x => new EuSummaryTableRow(x))];
        if (moved) { tab = value.Errors.Length > 0 && !all.Any(x => x.Item.State == EuSummaryStates.Problem) ? RemarksTab : DocumentsTab; marked = []; }
        rows = LocalTable.Apply(all, TableCatalog.EuSummary, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        // Po poprawce numeru klucz pozycji się zmienia — zostajemy przy tym samym dokumencie.
        var kept = Marks.Select(x => x.Key).ToHashSet();
        current = rows.FirstOrDefault(x => x.Item.Key == current?.Item.Key) ?? rows.FirstOrDefault(x => x.Item.Documents.Any(d => kept.Contains(new EuSummaryDocumentRow(d).Key)))
            ?? rows.FirstOrDefault(x => x.Item.State == EuSummaryStates.Problem) ?? rows.FirstOrDefault();
        ArrangeRows();
        if (marked.Count == 0 && documents.Length == 1) marked = [documents[0]];
        ChangedAll();
    }

    // --- Podsumowanie i uwagi ---

    public bool HasPreview => preview is not null;
    private static string Forms(int count) => count == 1 ? "1 pozycja" : $"liczba pozycji: {count}";
    public string Header => preview is not { } x ? "" : x.Form switch
    {
        EuSummaryForms.Summary => $"Informacja {EuSummaryForms.Summary} · {TablePeriods.MonthLabel(x.Period)} · {Forms(x.Positions)}",
        EuSummaryForms.Correction => $"Korekta {EuSummaryForms.Correction} · {TablePeriods.MonthLabel(x.Period)} · {Forms(x.Positions)} · złożono: {string.Join(", ", x.FiledNumbers)}",
        _ when x.FiledNumbers.Length > 0 => $"{TablePeriods.MonthLabel(x.Period)}: ewidencja zgadza się ze złożoną informacją ({string.Join(", ", x.FiledNumbers)}) — korekta nie jest potrzebna.",
        _ => $"{TablePeriods.MonthLabel(x.Period)}: nie ma transakcji do wykazania — informacji za ten miesiąc się nie składa."
    };
    public string[] Errors => preview?.Errors ?? [];
    public string[] Warnings => preview?.Warnings ?? [];
    public bool HasErrors => Errors.Length > 0;
    public bool HasWarnings => Warnings.Length > 0;
    public EuSummaryLine[] Comparison => [.. (preview?.Comparison ?? []).Select(x => new EuSummaryLine(
        $"{x.Label}: w JPK_VAT {Money(x.Declared)}, w VAT-UE {Money(x.Reported)}" + (x.Difference == 0 ? " — zgodnie." : $" — różnica {Money(x.Difference)}" + (x.Explanation is { } why ? $" ({why})." : ".")),
        $"Pole {x.Field} ewidencji i deklaracji JPK_VAT."))];
    public bool HasComparison => preview?.Comparison.Length > 0;
    private static string Money(long value) => value.ToString("N0", Pl) + " zł";

    public string FooterText => preview is not { } x ? "" : string.Join(" ", new[]
    {
        HasErrors ? $"Do poprawy: {Errors.Length}. Dopóki są, plik nie powstanie — zobacz zakładkę „{RemarksTab}”." : HasWarnings ? $"Uwagi do sprawdzenia: {Warnings.Length} — zakładka „{RemarksTab}”." : "",
        x.UnsentDeclarations > 0 ? $"Niewysłane pliki za ten miesiąc w tabeli deklaracji: {x.UnsentDeclarations}." : ""
    }.Where(t => t.Length > 0));
    public string? ResultText => resultText;

    // --- Wytworzenie pliku ---

    public bool NeedsInstructions => canEdit && preview is { Form: not null } && !HasErrors;
    public bool InstructionsAccepted { get => instructionsAccepted; set { if (value == instructionsAccepted) return; instructionsAccepted = value; ChangedAll(); } }
    public string? GenerateHint => !canEdit ? "Wytworzenie pliku wymaga prawa do edycji dokumentów."
        : preview is not { } x || x.Period != Period.From ? "Trwa odczyt miesiąca."
        : HasErrors ? $"Najpierw popraw dane opisane w zakładce „{RemarksTab}”."
        : x.Form is null ? "Za ten miesiąc nie ma czego składać."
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
            if (preview is not { Fingerprint: { } fingerprint } shown) return;
            var request = new EuSummaryRequest(shown.Period, instructionsAccepted, replace, operation, Environment.MachineName, fingerprint);
            var replaced = replace ? (await api.Declarations(companyId)).Where(x => x.Status == DeclarationStatuses.Created && x.Period == shown.Period && EuSummaryForms.IsKnown(x.FormCode)).ToArray() : [];
            EuSummaryGenerateResponse result;
            try { result = await GeneratedJpk.Pending(() => api.GenerateEuSummary(companyId, request), report); }
            catch (ApiException error) when (error.Code == "eu_summary_unsent_exists") { question = error.Message; return; }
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

    public string Folder => ReportFolders.EuSummary(companyName);
    public void OpenFolder() => DeclarationsViewModel.Launch(ReportFolders.EnsureFor(companyName, EuSummaryForms.Summary));
    public static void OpenUploadPage() => DeclarationsViewModel.Launch(EuSummaryForms.UploadPage);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
