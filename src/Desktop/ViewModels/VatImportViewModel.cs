using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record VatImportRow(VatImportItem Item) : ITableRowValues
{
    // ADR-057 krok 6b: kolumny wspólnej tabeli (TableCatalog.VatImports).
    public object? Cell(string column) => column switch
    {
        "Id" => Item.Id,
        "Period" => Period,
        "FormCode" => Item.FormCode,
        "FileName" => Item.FileName,
        "ImportedAtUtc" => Item.ImportedAtUtc,
        "ActorName" => Item.ActorName,
        "SaleRows" => Item.SaleRows,
        "PurchaseRows" => Item.IsInvoiceFile ? null : Item.PurchaseRows,
        "DocumentsCreated" => Item.DocumentsCreated,
        "DocumentsCompleted" => Item.IsInvoiceFile ? Item.DocumentsCompleted : null,
        "ContractorsCreated" => Item.ContractorsCreated,
        "Gus" => GusState,
        "ReplacedByImportId" => Item.ReplacedByImportId,
        _ => null
    };
    public string? GusState => !Item.EnrichFromGus ? null : Item.Gus switch
    {
        { Running: true } => "trwa",
        { StopReason: not null } => "zatrzymane",
        { Pending: > 0 } => "wstrzymane",
        _ => HasProblems ? "zakończone z uwagami" : "zakończone"
    };
    public string Period => Item.IsInvoiceFile && Item.DateFrom is { } from && Item.DateTo is { } to
        ? $"JPK_FA {from:yyyy-MM-dd} – {to:yyyy-MM-dd}" : VatRegisterText.Period(Item.Period);
    public string File => Item.FileName ?? "(bez nazwy)";
    public string Summary => $"{Item.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} · {Item.ActorName} · " + (Item.IsInvoiceFile
        ? $"faktury {Item.SaleRows} · nowe dokumenty {Item.DocumentsCreated}, uzupełnione {Item.DocumentsCompleted}, nowi kontrahenci {Item.ContractorsCreated}"
        : $"sprzedaż {Item.SaleRows}, zakup {Item.PurchaseRows} · nowe dokumenty {Item.DocumentsCreated}, nowi kontrahenci {Item.ContractorsCreated}")
        + (Item.ReplacedByImportId is { } r ? $" · zastąpiony importem nr {r}" : "");
    public string Gus => !Item.EnrichFromGus ? "" : Item.Gus switch
    {
        { Running: true } g => $"GUS: trwa — uzupełniono {g.Done}, w kolejce {g.Pending}" + Rest(g),
        { StopReason: { } reason } g => $"GUS: zatrzymane — {reason} (uzupełniono {g.Done}, w kolejce {g.Pending})" + Rest(g),
        { Pending: > 0 } g => $"GUS: wstrzymane — w kolejce {g.Pending}; uzupełniono {g.Done}" + Rest(g),
        var g => $"GUS: zakończone — uzupełniono {g.Done}" + Rest(g)
    } + (HasProblems ? " · zaznacz import, aby zobaczyć szczegóły" : "");
    private static string Rest(VatImportGusProgress g) =>
        (g.Choice > 0 ? $", do wyboru podmiotu {g.Choice}" : "") + (g.NotFound > 0 ? $", nieznany NIP {g.NotFound}" : "") + (g.Failed > 0 ? $", błędy {g.Failed}" : "");
    public bool CanResumeGus => Item.EnrichFromGus && !Item.Gus.Running && (Item.Gus.Pending > 0 || Item.Gus.Failed > 0);
    public bool HasProblems => Item.Gus.Failed + Item.Gus.NotFound + Item.Gus.Choice > 0;
    public override string ToString() => $"Nr {Item.Id} · {Period} · {File}";
}

// ADR-051: kontrahent nieuzupełniony z GUS — przyczyna słowami i, przy kilku podmiotach, wybór.
public sealed class VatImportProblemRow(VatImportProblem problem) : EditorRow
{
    private RegistryCandidate? candidate;
    public VatImportProblem Problem { get; } = problem;
    public string Title => $"{Problem.Name} · NIP {Problem.TaxId} · kod {Problem.Code}";
    public string Message => Problem.Message;
    public RegistryCandidate[] Candidates => Problem.Candidates;
    public bool HasCandidates => Candidates.Length > 0;
    public RegistryCandidate? Candidate { get => candidate; set { Set(ref candidate, value); Notify(nameof(CanChoose)); } }
    public bool CanChoose => candidate is not null;
}

// ADR-069 §9: grupa wierszy z Vatowca przy ponownym imporcie — konflikt z wyborem albo informacja, że wiersze zostają.
public sealed class VatImportConflictRow : EditorRow
{
    public static readonly TextChoice None = new(null, "— wybierz —"), Keep = new("Keep", "Zostaw wiersz z Vatowca"),
        Replace = new("Replace", "Zastąp wierszem z pliku");
    public static readonly TextChoice[] Choices = [None, Keep, Replace];
    private TextChoice decision = None;

    public VatImportConflictRow(VatImportConflict item, string? previous)
    {
        Item = item;
        decision = Choices.FirstOrDefault(x => x.Code == previous) ?? None;
    }

    public VatImportConflict Item { get; }
    public bool NeedsDecision => Item.Action == VatImportActions.Conflict;
    public bool IsDecided => !NeedsDecision || decision.Code is not null;
    public TextChoice Decision { get => decision; set { Set(ref decision, value ?? None); Notify(nameof(IsDecided)); } }
    public string Text => $"{Item.DocumentNumber ?? $"dokument nr {Item.DocumentId}"} · {VatRegisterText.Register(Item.Register)} · " +
        $"{VatRegisterText.Period(Item.Period)}" + (Item.Kind == VatEntryEventKinds.Regular ? "" : $" · {VatEntryEventKinds.Label(Item.Kind)}") +
        Environment.NewLine + $"Vatowiec ({Item.VatowiecRows} wiersz.): {Amounts(Item.VatowiecAmounts)}" +
        (Item.FileRows > 0 ? Environment.NewLine + $"Plik ({Item.FileRows} wiersz.): {Amounts(Item.FileAmounts)}" : "") +
        Item.Action switch
        {
            VatImportActions.KeepManual => Environment.NewLine + "Plik nie ma tego dokumentu — wiersze z Vatowca zostają.",
            VatImportActions.KeepLinked => Environment.NewLine + $"Zostaje wersja z Vatowca: wiersz wskazuje późniejszy wiersz (np. zapłata po uldze, wiersz nr {Item.LinkedEntryId}). " +
                "Żeby przyjąć plik, najpierw wycofaj tamten wiersz i ponów import.",
            VatImportActions.KeepRelief => Environment.NewLine + "Zostaje wersja z Vatowca: od tej faktury policzono " +
                (Item.Register == "Sale" ? "ulgę na złe długi" : "korektę za niezapłaconą fakturę") + $" (wiersz nr {Item.LinkedEntryId}), a po przyjęciu kwot z pliku przekraczałaby ona kwoty faktury. " +
                "Żeby przyjąć plik, najpierw wycofaj tamten wiersz i ponów import.",
            _ => ""
        };
    private static string Amounts(VatRegisterAmountItem[] amounts) => amounts.Length == 0 ? "bez kwot"
        : string.Join("   ", amounts.Select(a => $"{VatEntryTable.Label(a.Field)}: {DocumentText.Amount(a.Amount)}"));
}

// ADR-051: DOKUMENTY → Import rejestru VAT (JPK). Najpierw podgląd (bez zapisu), potem import.
// Postęp uzupełniania z GUS odświeżamy co kilka sekund, dopóki serwer go prowadzi.
public sealed class VatImportViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, bool canGus,
    Func<Func<Task>, Task> run, Action<string> report, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, Func<bool>? refuseChange = null,
    Action? sessionLost = null) : INotifyPropertyChanged, ICountedTable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private string? fileName;
    private byte[]? content;
    private bool enrich;
    private VatImportPreview? preview;
    private string previewError = "";
    private VatImportRow[] all = [], imports = [];
    private VatImportRow? selected;
    private Guid operationId = Guid.NewGuid();
    private string[] sentAgreements = [];
    private bool closed, polling;

    public event PropertyChangedEventHandler? PropertyChanged;
    public Func<string, string[], Task<int?>>? Ask { get; init; }
    public bool CanImportRights { get; } = canImport;
    public bool CanGus { get; } = canImport && canGus;
    public string FileLabel => fileName ?? "Nie wybrano pliku.";
    public bool EnrichFromGus { get => enrich && CanGus; set { enrich = value; Changed(); } }
    public bool HasPreview => preview != null;
    // ADR-069 §9: konflikty z wierszami z Vatowca — bez decyzji w każdym import się nie wykonuje.
    private VatImportConflictRow[] conflicts = [];
    public VatImportConflictRow[] Conflicts => conflicts;
    public bool HasConflicts => conflicts.Length > 0;
    public string ConflictsTitle => $"Dokumenty z wierszami ewidencji z Vatowca: {conflicts.Length}" +
        (conflicts.Count(x => x.NeedsDecision) is var open and > 0 ? $" · do decyzji: {open}, nierozstrzygnięte: {conflicts.Count(x => !x.IsDecided)}" : "");
    public bool HasOpenConflicts => conflicts.Any(x => x.NeedsDecision);

    private void SetConflicts(VatImportConflict[]? items)
    {
        var previous = conflicts.ToDictionary(x => x.Item.Key, x => x.Decision.Code, StringComparer.Ordinal);
        foreach (var row in conflicts) row.PropertyChanged -= ConflictChanged;
        conflicts = [.. (items ?? []).Select(x => new VatImportConflictRow(x, previous.GetValueOrDefault(x.Key)))];
        foreach (var row in conflicts) row.PropertyChanged += ConflictChanged;
    }

    private void ConflictChanged(object? sender, PropertyChangedEventArgs e)
    {
        Changed(nameof(CanImport)); Changed(nameof(ConflictsTitle));
    }

    // Decyzja zbiorcza: „zostaw” (Keep) albo „zastąp” (Replace) dla wszystkich konfliktów.
    public void DecideAll(bool replace)
    {
        foreach (var row in conflicts.Where(x => x.NeedsDecision)) row.Decision = replace ? VatImportConflictRow.Replace : VatImportConflictRow.Keep;
    }

    public bool CanImport => CanImportRights && content != null && preview != null && conflicts.All(x => x.IsDecided);
    public string PreviewError => previewError;
    public string PreviewText => preview is not { } p ? "" : p.IsInvoiceFile ? InvoicePreview(p) : string.Join(Environment.NewLine, new[]
    {
        $"Okres: {VatRegisterText.Period(p.Period)} · {p.FormCode} ({VatRegisterText.Purpose(p.Purpose)})" + (p.SystemName is { } s ? $" · program: {s}" : ""),
        $"Wiersze: sprzedaż {p.SaleRows}, zakup {p.PurchaseRows}",
        $"Dokumenty: nowe {p.NewDocuments}, już w kartotece {p.ExistingDocuments}",
        $"Nowi kontrahenci: {p.NewContractors}" + (p.GusCandidates > 0 ? $", w tym z polskim NIP (do uzupełnienia z GUS): {p.GusCandidates}" : ""),
        p.PreviousImports.Length == 0 ? "Ten okres nie był jeszcze importowany."
            : $"Ten okres był już importowany ({string.Join(", ", p.PreviousImports.Select(x => $"nr {x.Id} z {x.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}"))}). " +
              $"Import zastąpi {p.ReplacedEntries.ToString(CultureInfo.InvariantCulture)} wierszy rejestru z poprzedniego importu; dokumenty i kontrahenci zostaną.",
        p.Conflicts.Length == 0 ? "" : p.Conflicts.Any(x => x.Action == VatImportActions.Conflict)
            ? "Część dokumentów ma wiersze wpisane albo poprawione w Vatowcu, a plik też je zawiera — wybierz niżej, która wersja zostaje. Bez decyzji import się nie wykona."
            : "Część dokumentów ma wiersze wpisane albo poprawione w Vatowcu — zostaną bez zmian (lista niżej).",
    }.Where(x => x.Length > 0).Concat(p.Warnings.Select(w => "Uwaga: " + w)));
    // ADR-052: podgląd pliku JPK_FA — faktury sprzedaży z pozycjami, bez rejestru VAT.
    private static string InvoicePreview(VatImportPreview p) => string.Join(Environment.NewLine, new[]
    {
        $"Faktury sprzedaży (JPK_FA): {p.DateFrom:yyyy-MM-dd} – {p.DateTo:yyyy-MM-dd} · {p.FormCode} ({VatRegisterText.Purpose(p.Purpose)})",
        $"Faktury: {p.SaleRows}, pozycje: {p.Lines}",
        $"Dokumenty: nowe {p.NewDocuments}, do uzupełnienia (są w kartotece bez pozycji) {p.DocumentsToComplete}, bez zmian {p.ExistingDocuments}",
        ImportQuestions.Note(p.Replacements.Length),
        $"Nowi kontrahenci: {p.NewContractors}; adresy z faktur do dopisania (z datą „obowiązuje od”): {p.Addresses}",
        "Ten import nie tworzy wierszy rejestru VAT — rejestr pochodzi z JPK_V7.",
    }.Where(x => x.Length > 0).Concat(p.Warnings.Select(w => "Uwaga: " + w)));

    public VatImportRow[] Imports => imports;
    public VatImportRow? Selected
    {
        get => selected;
        set
        {
            if (value?.Item.Id == selected?.Item.Id && value is not null) { selected = value; return; }
            if (refuseChange?.Invoke() == true) { Changed(); return; }
            selected = value; problems = []; ChangedAll();
            if (value?.HasProblems == true) _ = run(ReadProblems);
        }
    }
    private VatImportProblemRow[] problems = [];
    public VatImportProblemRow[] Problems => problems;
    public bool HasProblemRows => problems.Length > 0;
    public string ProblemsTitle => $"Kontrahenci nieuzupełnieni z GUS w imporcie nr {selected?.Item.Id}: {problems.Length}";

    private async Task ReadProblems()
    {
        if (selected is not { } row) return;
        problems = [.. (await api.VatImportProblems(companyId, row.Item.Id)).Select(x => new VatImportProblemRow(x))];
        ChangedAll();
    }

    public Task Choose(VatImportProblemRow row) => !CanGus || row.Candidate?.Regon is not { } regon || selected is not { } import ? Task.CompletedTask : run(async () =>
    {
        await api.ChooseVatImportGus(companyId, import.Item.Id, row.Problem.ContractorId, regon);
        report($"Uzupełniono kontrahenta danymi wybranego podmiotu z GUS: {row.Candidate.Name}.");
        await ReadImports();
        await ReadProblems();
    });
    public bool CanResumeGus => CanGus && selected?.CanResumeGus == true;
    // ADR-079 §10: pod tabelą tylko stan pustej listy; liczba importów — na pasku stanu okna.
    public string Status => all.Length == 0 ? "Brak importów." : "";
    public string CountText => TableCounts.Text("Importy", TableCounts.Local(imports.Length, all.Length), imports.Length, false);
    public string CountHint => TableCounts.Hint("Importy", "(ostatnie 100)", "autofiltr", TableCounts.Local(imports.Length, all.Length), false);
    // Szczegóły zaznaczonego importu pod tabelą (podsumowanie i stan uzupełniania z GUS).
    public string SelectedSummary => selected is { } row ? $"Nr {row.Item.Id} · {row.Summary}" + (row.Gus.Length > 0 ? Environment.NewLine + row.Gus : "") : "";

    // ADR-057 krok 6b: ostatnie 100 importów w pamięci — sortowanie i autofiltr bez zapytań do serwera.
    public Task Arrange()
    {
        imports = LocalTable.Apply(all, TableCatalog.VatImports, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.VatImports, column, others, search, (row, id) => row.Cell(id));

    private void Accept(IEnumerable<VatImportItem> items)
    {
        var id = selected?.Item.Id;
        all = [.. items.Select(x => new VatImportRow(x))];
        imports = LocalTable.Apply(all, TableCatalog.VatImports, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        selected = all.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
    }

    public Task Load() => run(ReadImports);

    public Task SetFile(string name, byte[] bytes)
    {
        fileName = name; content = bytes; preview = null; previewError = ""; operationId = Guid.NewGuid(); SetConflicts([]);
        ChangedAll();
        return Preview();
    }

    public void Reject(string message)
    {
        fileName = null; content = null; preview = null; previewError = message; SetConflicts([]);
        ChangedAll();
    }

    public Task Preview() => content is null ? Task.CompletedTask : run(async () =>
    {
        try
        {
            preview = await api.PreviewVatImport(companyId, Request());
            SetConflicts(preview.Conflicts);
            previewError = "";
        }
        catch (ApiException error) when (error.StatusCode is 400 or 403)
        {
            preview = null; previewError = error.Message; SetConflicts([]);
        }
        ChangedAll();
    });

    public Task Import() => !CanImport ? Task.CompletedTask : run(async () =>
    {
        VatImportItem result;
        if (await ImportQuestions.Ask(preview!.Replacements, "z pliku JPK_FA", Ask) is not { } agreements) { report("Nie zaimportowano pliku — nic się nie zmieniło."); return; }
        // Inna odpowiedź na pytanie to inne żądanie, więc dostaje nowy klucz operacji.
        if (!agreements.SequenceEqual(sentAgreements)) (sentAgreements, operationId) = (agreements, Guid.NewGuid());
        try { result = await api.ImportVatRegister(companyId, Request() with { Agreements = agreements.Length > 0 ? agreements : null }); }
        catch (ApiException error) when (error.StatusCode == 409 && error.Code == "vat_import_stale")
        {
            // ADR-069 §9: decyzje z nieaktualnego podglądu nie są stosowane — nowy podgląd z zachowaniem wyborów.
            preview = await api.PreviewVatImport(companyId, Request());
            SetConflicts(preview.Conflicts);
            ChangedAll();
            report(error.Message + " Podgląd odświeżono — sprawdź decyzje i importuj ponownie.");
            return;
        }
        report((result.IsInvoiceFile
            ? $"Zaimportowano faktury z JPK_FA: nowe dokumenty {result.DocumentsCreated}, uzupełnione {result.DocumentsCompleted}, "
            : $"Zaimportowano rejestr VAT za {VatRegisterText.Period(result.Period)}: nowe dokumenty {result.DocumentsCreated}, ") +
            $"nowi kontrahenci {result.ContractorsCreated}." + (result.EnrichFromGus ? " Adresy z GUS są uzupełniane w tle." : ""));
        fileName = null; content = null; preview = null; previewError = ""; operationId = Guid.NewGuid(); SetConflicts([]);
        await ReadImports();
        selected = all.FirstOrDefault(x => x.Item.Id == result.Id);
        ChangedAll();
    });

    public Task ResumeGus() => selected is not { } row || !CanResumeGus ? Task.CompletedTask : run(async () =>
    {
        await api.ResumeVatImportGus(companyId, row.Item.Id);
        report("Wznowiono uzupełnianie adresów z GUS.");
        await ReadImports();
    });

    public Task Refresh() => run(ReadImports);

    public void Close() => closed = true;

    private VatImportRequest Request() => new(fileName ?? "", Convert.ToBase64String(content!), EnrichFromGus, operationId, preview?.PlanToken,
        [.. conflicts.Where(x => x.NeedsDecision && x.IsDecided).Select(x => new VatImportDecision(x.Item.Key, x.Decision.Code == VatImportConflictRow.Replace.Code))]);

    private async Task ReadImports()
    {
        Accept(await api.VatImports(companyId));
        if (all.Any(x => x.Item.Gus.Running) && !polling) _ = Poll();
    }

    // Odświeżanie bez blokowania ekranu; po błędzie, którego nie da się ponowić, zostaje przycisk „Odśwież” (wznawia
    // odświeżanie). Błędy odświeżania — BackgroundPolling.
    private async Task Poll()
    {
        polling = true;
        try
        {
            await BackgroundPolling.Run(() => closed, () => all.Any(x => x.Item.Gus.Running), PollInterval,
                async () => Accept(await api.VatImports(companyId)), report, "uzupełnianie z GUS", sessionLost);
        }
        finally { polling = false; }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
