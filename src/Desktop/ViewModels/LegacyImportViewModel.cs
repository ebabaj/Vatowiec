using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed class LegacyImportRow(object item, Func<string, object?> cell) : ITableRowValues
{
    public object Item => item;
    public object? Cell(string column) => cell(column);
}

// Pozycja wyboru paczki: przyjęta wcześniej albo dopiero wskazany katalog (Batch = null).
public sealed record LegacyBatchChoice(LegacyBatch? Batch, string Text) { public override string ToString() => Text; }

// ADR-080: IMPORTY → „Import ze starego VATowca”. Klient pakuje pliki z listy, rozpoznaje je serwer. „Rozpoznaj” niczego nie zapisuje;
// „Przyjmij dane” zapisuje paczkę, z której czytają kolejne kroki importu.
public sealed partial class LegacyImportViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string FindingsTable = "LegacyFindings", YearsTable = "LegacyYears", FilesTable = "LegacyFiles", MappingsTable = "LegacyMappings", ContractorsTable = "LegacyContractors",
        DocumentsTable = "LegacyDocuments", VatCheckTable = "LegacyVatCheck", LedgerTable = "LegacyLedger", TaxCheckTable = "LegacyTaxCheck", AssetsTable = "LegacyAssets", ClosingTable = "LegacyClosing";
    public const string FindingsTab = "Uwagi", YearsTab = "Lata", FilesTab = "Pliki", MappingsTab = "Słowniki", ContractorsTab = "Kontrahenci", DocumentsTab = "Dokumenty", VatCheckTab = "Uzgodnienie VAT", LedgerTab = "Księga", TaxCheckTab = "Uzgodnienie podatku", AssetsTab = "Środki trwałe", ClosingTab = "Zakończenie";
    public static readonly string[] Tables = [FindingsTable, YearsTable, FilesTable, MappingsTable, ContractorsTable, DocumentsTable, VatCheckTable, LedgerTable, TaxCheckTable, AssetsTable, ClosingTable];
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool mayImport;
    // Zakończony import: kroki tylko do wglądu, dopóki użytkownik go nie wznowi.
    private bool canImport => mayImport && Batch?.State != LegacyBatchStates.Completed;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private LegacyPackageRequest? package; // wskazany katalog, jeszcze nieprzyjęty
    private LegacyScan? scan;
    private LegacyBatch[] batches = [];
    private LegacyBatchChoice? selected;
    private string tab = FindingsTab;
    private LegacyImportRow[] all = [], rows = [];
    private LegacyImportRow? current;
    private LegacyMappingView? mappings;       // krok 2 — tylko dla przyjętej paczki
    private LegacyContractorView? contractors;
    private LegacyMappingEditor? mapping;
    private LegacyContractorEditor? contractor;
    private LegacyDocumentView? documents;     // krok 3
    private LegacyVatCheck? vatCheck;
    private LegacyDocumentEditor? document;
    private LegacyYearPick[] startYears = [];
    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyImportViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null) =>
        (this.api, this.companyId, mayImport, this.run, this.report, this.sort, this.filters) =
            // Zakładka wybrana w trakcie innej czynności doczytuje swoje dane na jej końcu — inaczej zostałaby pusta.
            (api, companyId, canImport, action => run(async () => { await action(); await ReadStep(); }), report, sort, filters);

    public bool BelongsTo(IVatowiecApiClient client, Guid company) => ReferenceEquals(api, client) && companyId == company;
    public bool CanImport => mayImport;
    public bool CanEditSteps => canImport;
    public LegacyScan? Scan => scan;

    // --- Paczka ---

    public ObservableCollection<LegacyBatchChoice> Choices { get; } = [];
    public bool HasChoices => Choices.Count > 0;
    public LegacyBatchChoice? Selected
    {
        get => selected;
        set
        {
            if (value is null || value == selected) return;
            selected = value;
            if (value.Batch is { } batch) _ = run(() => Show(batch.Id)); else ChangedAll();
        }
    }
    public LegacyBatch? Batch => selected?.Batch;

    // Lista zmienia się w miejscu: najpierw dochodzą nowe pozycje i zaznaczenie, potem znikają stare — podmiana całej listy gubiła wybór.
    private void SetChoices(int? batchId)
    {
        LegacyBatchChoice[] next = [.. package is null ? Array.Empty<LegacyBatchChoice>() : [new(null, $"{package.SourceName} — nieprzyjęta")],
            .. batches.Select(x => new LegacyBatchChoice(x, $"{x.SourceName} — {x.CreatedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm}, {LegacyBatchStates.Label(x.State)}"))];
        for (var i = 0; i < next.Length; i++) if (!Choices.Contains(next[i])) Choices.Insert(Math.Min(i, Choices.Count), next[i]);
        selected = batchId is null ? next.FirstOrDefault(x => x.Batch is null) : next.FirstOrDefault(x => x.Batch?.Id == batchId);
        Changed(nameof(Selected));
        foreach (var old in Choices.Except(next).ToArray()) Choices.Remove(old);
        Changed(nameof(HasChoices));
    }

    public Task Load() => run(async () =>
    {
        batches = await api.LegacyBatches(companyId);
        var last = Batch?.Id ?? batches.FirstOrDefault()?.Id;
        SetChoices(package is null ? last : null);
        if (package is null && last is { } id) await Show(id);
        ChangedAll();
    });

    private async Task Show(int batchId) => Accept(await api.LegacyBatchScan(companyId, batchId));

    private void Accept(LegacyScan value)
    {
        scan = value;
        scope = null;
        Forget();
        if (!Tabs.Contains(tab)) tab = FindingsTab;
        Arrange(null);
    }

    // Wskazany katalog: spakowanie na komputerze użytkownika i rozpoznanie na serwerze — bez zapisu.
    public Task Choose(string directory) => run(async () =>
    {
        LegacyFolder.Package packed;
        try { packed = await LegacyFolder.Pack(directory); }
        catch (LegacyFolderException error) { report(error.Message); return; }
        var request = new LegacyPackageRequest(packed.Name, Convert.ToBase64String(packed.Content));
        report($"Rozpoznawanie danych z katalogu {packed.Name}…");
        var result = await api.ScanLegacyPackage(companyId, request);
        tab = FindingsTab;
        package = result.BatchId is null ? request : null;
        if (result.BatchId is { } known) batches = await api.LegacyBatches(companyId);
        SetChoices(result.BatchId);
        Accept(result);
        report(result.BatchId is not null ? "Te dane są już przyjęte — pokazano przyjętą paczkę." : result.IsBlocked ? "Danych nie można przyjąć — wyjaśnij uwagi oznaczone „wstrzymuje”."
            : "Dane rozpoznane, jeszcze bez zapisu. Obejrzyj uwagi i kliknij „Przyjmij dane”.");
    });

    public string? AcceptHint => !mayImport ? "Import wymaga prawa do edycji dokumentów i kontrahentów."
        : package is null || Batch is not null ? "Najpierw wskaż katalog firmy starego programu."
        : scan?.IsBlocked != false ? "Wyjaśnij uwagi oznaczone „wstrzymuje”."
        : null;
    public bool CanAccept => AcceptHint is null;

    public async Task AcceptPackage()
    {
        if (!CanAccept) return;
        await run(async () =>
        {
            var batch = await GeneratedJpk.Pending(() => api.AcceptLegacyPackage(companyId, package!), report);
            package = null;
            batches = await api.LegacyBatches(companyId);
            SetChoices(batch.Id);
            await Show(batch.Id);
            report($"Przyjęto dane {batch.SourceName}. Paczka jest w bazie plików firmy; dokumentów ani kontrahentów jeszcze nie przeniesiono.");
        });
    }

    // --- Opis ---

    public string Header => scan is not { } x ? "Wskaż katalog jednej firmy starego VATowca. Program odczyta kopię danych, a w starym programie niczego nie zmieni."
        : $"{x.SourceName} · {Years(x)} · dokumenty w księdze: {Count(x.Years.Sum(y => y.LedgerDocuments))}, w rejestrze VAT: {Count(x.Years.Sum(y => y.VatDocuments))}"
            + $" · kontrahenci: {Count(x.Tables.Where(t => t.Name == "DK").Sum(t => t.Records))}";
    public string FooterText => tab == MappingsTab ? MappingsFooter : tab == ContractorsTab ? ContractorsFooter : tab == DocumentsTab ? DocumentsFooter : tab == VatCheckTab ? VatCheckFooter : tab == LedgerTab ? LedgerFooter : tab == TaxCheckTab ? TaxCheckFooter : tab == AssetsTab ? AssetsFooter : tab == ClosingTab ? ClosingFooter : scan is not { } x ? "" : x.Findings.Count(f => f.Kind == LegacyFindingKinds.Blocking) is > 0 and var blocking
        ? $"Uwagi wstrzymujące: {blocking}. Dopóki są, danych nie można przyjąć."
        : x.Findings.Count(f => f.Kind == LegacyFindingKinds.Reminder) is > 0 and var reminders ? $"Do sprawdzenia: {reminders}. Nie wstrzymują przyjęcia danych." : "";
    private static string Years(LegacyScan x) => x.Years.Length == 0 ? "brak dokumentów" : x.Years[0].Year == x.Years[^1].Year ? $"{x.Years[0].Year}" : $"{x.Years[0].Year}–{x.Years[^1].Year}";
    private static string Count(int value) => value.ToString("N0", Pl);

    // --- Tabela ---

    // Stałe tablice: nowa lista przy każdym odświeżeniu gubiła wybór paska zakładek.
    private static readonly string[] ScanTabs = [FindingsTab, YearsTab, FilesTab], BatchTabs = [.. ScanTabs, MappingsTab, ContractorsTab, DocumentsTab, VatCheckTab, LedgerTab, TaxCheckTab, AssetsTab, ClosingTab];
    public string[] Tabs => Batch is null ? ScanTabs : BatchTabs;
    private bool IsStep => tab is MappingsTab or ContractorsTab or DocumentsTab or VatCheckTab or LedgerTab or TaxCheckTab or AssetsTab or ClosingTab;
    public string Tab { get => tab; set { if (value is null || value == tab || !Tabs.Contains(value)) return; (tab, scope) = (value, null); if (tab == ClosingTab) closing = null; Arrange(null); if (IsStep) _ = run(ReadStep); } }
    public bool HasScan => scan is not null;
    public string TableId => tab switch { YearsTab => YearsTable, FilesTab => FilesTable, MappingsTab => MappingsTable, ContractorsTab => ContractorsTable, DocumentsTab => DocumentsTable, VatCheckTab => VatCheckTable, LedgerTab => LedgerTable, TaxCheckTab => TaxCheckTable, AssetsTab => AssetsTable, ClosingTab => ClosingTable, _ => FindingsTable };
    public LegacyImportRow[] Rows => rows;
    private bool isArranging; // lista czyści zaznaczenie przy wymianie wierszy — to nie wybór użytkownika i nie kasuje niezapisanej decyzji
    public LegacyImportRow? Current { get => current; set { if (isArranging) return; if (value is null && rows.Contains(current)) { Changed(); return; } if (current != value) (endKind, closingNotes) = (null, null); current = value; Edit(); ChangedAll(); } }
    public string CountText => scan is null ? "" : TableCounts.Text(tab, TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => scan is null ? "" : TableCounts.Hint(tab, "danych starego programu", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    public Task Arrange() { Arrange(current?.Item); return Task.CompletedTask; }

    private void Arrange(object? item)
    {
        all = scan is not { } x ? [] : tab switch
        {
            YearsTab => [.. x.Years.Select(y => new LegacyImportRow(y, column => column switch { "Year" => y.Year, "Form" => y.FormText, "Ledger" => y.LedgerDocuments, _ => y.VatDocuments }))],
            FilesTab => [.. x.Tables.Select(t => new LegacyImportRow(t, column => column switch
            {
                "Label" => t.Label,
                "Name" => t.Name + LegacyTables.Extension,
                "Records" => t.Records,
                "Skipped" => t.Skipped,
                "Years" => t.FirstYear is null ? null : t.FirstYear == t.LastYear ? $"{t.FirstYear}" : $"{t.FirstYear}–{t.LastYear}",
                _ => t.IsData ? "do przeniesienia" : "tylko archiwum"
            }))],
            MappingsTab => [.. (mappings?.Rows ?? []).Select(MappingRow)],
            ContractorsTab => [.. Scoped(contractors?.Rows, r => r.Key).Select(ContractorRow)],
            DocumentsTab => [.. Scoped(documents?.Rows, r => r.Key).Select(DocumentRow)],
            VatCheckTab => [.. (vatCheck?.Rows ?? []).Select(VatCheckRow)],
            LedgerTab => [.. (ledger?.Rows ?? []).Select(LedgerRow)],
            TaxCheckTab => [.. (taxCheck?.Rows ?? []).Select(TaxCheckRow)],
            AssetsTab => [.. (assets?.Rows ?? []).Select(AssetRow)],
            ClosingTab => [.. (closing?.Rows ?? []).Select(ClosingRow)],
            _ => [.. x.Findings.Select(f => new LegacyImportRow(f, column => column switch { "Kind" => LegacyFindingKinds.Label(f.Kind), "Subject" => f.Subject, _ => f.Text }))]
        };
        rows = LocalTable.Apply(all, TableCatalog.Find(TableId)!, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        // Najpierw wiersze, potem zaznaczenie: lista nie zaznaczy wiersza, którego jeszcze nie dostała.
        var kept = item is null ? null : rows.FirstOrDefault(r => Equals(Key(r.Item), Key(item)));
        isArranging = true;
        current = null;
        Changed(nameof(Rows));
        Changed(nameof(Current));
        current = kept;
        isArranging = false;
        Edit();
        ChangedAll();
    }

    // Wiersz po zapisie ma nową treść, ale ten sam klucz — zaznaczenie zostaje.
    private static object Key(object item) => item switch { LegacyMappingRow x => (x.Kind, x.Key), LegacyContractorRow x => x.Key, LegacyDocumentRow x => x.Key, LegacyVatCheckRow x => (x.Period, x.Register), LegacyLedgerRow x => x.Key, LegacyTaxCheckRow x => x.Period, LegacyAssetRow x => x.Key, LegacyClosingRow x => (x.Area, x.Period), _ => item };

    // --- Krok 2: słowniki i kontrahenci ---

    public LegacyMappingEditor? Mapping => mapping;
    public LegacyContractorEditor? Contractor => contractor;
    public bool HasMapping => mapping is not null;
    public bool HasContractor => contractor is not null;

    private async Task ReadStep()
    {
        if (Batch?.Id is not { } id) return;
        if (tab == MappingsTab && mappings is null)
        {
            var view = await api.LegacyMappings(companyId, id);
            if (Batch?.Id != id) return;
            mappings = view;
        }
        else if (tab == ContractorsTab && contractors is null)
        {
            var view = await api.LegacyContractors(companyId, id);
            if (Batch?.Id != id) return;
            contractors = view;
        }
        else if (tab == DocumentsTab && documents is null)
        {
            var view = await api.LegacyDocuments(companyId, id);
            if (Batch?.Id != id) return;
            SetDocuments(view);
        }
        else if (tab == VatCheckTab && vatCheck is null)
        {
            var view = await api.LegacyVatCheck(companyId, id);
            if (Batch?.Id != id) return;
            vatCheck = view;
        }
        else if (tab == LedgerTab && ledger is null)
        {
            var view = await api.LegacyLedger(companyId, id);
            if (Batch?.Id != id) return;
            ledger = view;
        }
        else if (tab == TaxCheckTab && taxCheck is null)
        {
            var view = await api.LegacyTaxCheck(companyId, id);
            if (Batch?.Id != id) return;
            taxCheck = view;
        }
        else if (tab == AssetsTab && assets is null)
        {
            var view = await api.LegacyAssets(companyId, id);
            if (Batch?.Id != id) return;
            assets = view;
        }
        else if (tab == ClosingTab && closing is null)
        {
            var view = await api.LegacyClosing(companyId, id);
            if (Batch?.Id != id) return;
            closing = view;
        }
        else return;
        Arrange(current?.Item);
    }

    // „Odśwież” po konflikcie: świeże dane z serwera, wybór w panelu zaczyna się od nowa.
    public Task Refresh() => run(async () => { Forget(); await ReadStep(); });

    private void Forget() { (mappings, contractors, documents, vatCheck, source) = (null, null, null, null, null); ForgetLedger(); }

    private void Edit()
    {
        mapping = tab == MappingsTab && current?.Item is LegacyMappingRow m && mappings is not null ? mapping?.Row == m ? mapping : new(m, mappings) : null;
        contractor = tab == ContractorsTab && current?.Item is LegacyContractorRow c ? contractor?.Row == c ? contractor : new(c) : null;
        document = tab == DocumentsTab && current?.Item is LegacyDocumentRow d ? document?.Row == d ? document : new(d) : null;
        if (source?.Key != document?.Row.Key) source = null;
        if (document is not null) { document.PropertyChanged -= EditorChanged; document.PropertyChanged += EditorChanged; }
        if (mapping is not null) { mapping.PropertyChanged -= EditorChanged; mapping.PropertyChanged += EditorChanged; }
        if (contractor is not null) { contractor.PropertyChanged -= EditorChanged; contractor.PropertyChanged += EditorChanged; }
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "CanApprove") return;
        Changed(nameof(CanApproveMapping));
        Changed(nameof(CanDecide));
        Changed(nameof(CanDecideDocument));
    }

    private string TargetText(LegacyMappingRow x, LegacyTarget? target)
    {
        static string Option(LegacyOption[] options, int? id, string none) => id is null ? none : options.FirstOrDefault(o => o.Id == id)?.Text ?? $"{id}";
        return target is null || mappings is not { } view ? "" : x.Kind switch
        {
            LegacyMappingKinds.DocumentKind => target.NewSymbol is { } symbol ? $"nowy rodzaj {symbol}" : Option(view.DocumentKinds, target.DocumentKindId, ""),
            LegacyMappingKinds.Category => Option(view.Categories, target.AccountingCategoryId, "bez ujęcia w księdze"),
            LegacyMappingKinds.Vat => string.Join(", ", Option(view.VatCategories, target.VatCategoryId, ""), Option(view.VatRates, target.VatRateId, "bez stawki"), Option(view.VatRegisters, target.VatRegisterId, "poza ewidencją VAT")),
            _ => target.CountryCode ?? ""
        };
    }

    private static string MappingState(LegacyMappingRow x) => x.IsApproved ? "zatwierdzone" : x.Proposal is null ? "do decyzji" : "propozycja";

    private LegacyImportRow MappingRow(LegacyMappingRow x) => new(x, column => column switch
    {
        "State" => MappingState(x),
        "Kind" => LegacyMappingKinds.Label(x.Kind),
        "Source" => x.Source,
        "Description" => x.Description,
        "Target" => TargetText(x, x.Target ?? x.Proposal),
        "Uses" => x.Uses,
        "Years" => x.FirstYear is null ? null : x.FirstYear == x.LastYear ? $"{x.FirstYear}" : $"{x.FirstYear}–{x.LastYear}",
        _ => x.Remark
    });

    private static LegacyImportRow ContractorRow(LegacyContractorRow x) => new(x, column => column switch
    {
        "State" => LegacyContractorStates.Label(x.State),
        "Key" => x.Key,
        "Name" => x.Name,
        "ShortName" => x.ShortName,
        "Number" => x.Number,
        "Country" => x.CountryCode,
        "Target" => x.TargetText is { Length: > 0 } ? x.TargetText : x.Proposal is { } p && x.Options.FirstOrDefault(o => o.Choice == p with { Code = null }) is { } option ? $"Propozycja: {option.Text}" : "",
        "Code" => (x.Choice ?? x.Proposal)?.Code,
        "Documents" => x.Documents,
        _ => x.Remark
    });

    private string MappingsFooter => mappings is not { } x ? "" : $"Zatwierdzone: {Count(x.Rows.Count(r => r.IsApproved))} z {Count(x.Rows.Length)}."
        + (x.Rows.Count(r => !r.IsApproved && r.Proposal is not null) is > 0 and var proposals ? $" Propozycje do zatwierdzenia: {Count(proposals)}." : "")
        + (x.Rows.Count(r => !r.IsApproved && r.Proposal is null) is > 0 and var open ? $" Do decyzji: {Count(open)}." : "");

    private string ContractorsFooter
    {
        get
        {
            if (contractors is not { } x) return "";
            return string.Join(" · ", LegacyContractorStates.All.Select(s => (State: s, Count: x.Rows.Count(r => r.State == s))).Where(s => s.Count > 0).Select(s => $"{LegacyContractorStates.Label(s.State)}: {Count(s.Count)}"));
        }
    }

    // Zatwierdzanie zbiorcze obejmuje wiersze widoczne w tabeli, więc autofiltr pozwala zatwierdzić np. same kategorie księgi.
    private LegacyMappingRow[] ProposedMappings => [.. rows.Select(x => x.Item).OfType<LegacyMappingRow>().Where(x => !x.IsApproved && x.Proposal is not null)];
    private LegacyContractorRow[] ProposedContractors => [.. rows.Select(x => x.Item).OfType<LegacyContractorRow>().Where(x => x.State == LegacyContractorStates.Decision && x.Proposal is not null)];
    public bool CanApproveMapping => canImport && mapping?.CanApprove == true;
    public bool CanApproveMappings => canImport && ProposedMappings.Length > 0;
    public bool CanDecide => canImport && contractor?.CanApprove == true;
    public bool CanDecideAll => canImport && ProposedContractors.Length > 0;
    public bool CanUndoDecision => canImport && contractor?.Row is { IsDecided: true } row && row.State != LegacyContractorStates.Moved && row.State != LegacyContractorStates.Changed;
    // „Nie przenoś”: zaznaczony kontrahent albo wszyscy widoczni, których nie ma na żadnym dokumencie starego programu. Własnych decyzji użytkownika nie rusza.
    private static bool CanSkipRow(LegacyContractorRow x) => x.State != LegacyContractorStates.Skipped && x.Options.Any(o => o.Choice.Action == LegacyContractorActions.Skip);
    private LegacyContractorRow[] UnusedContractors => [.. rows.Select(x => x.Item).OfType<LegacyContractorRow>().Where(x => x.Documents == 0 && !x.IsDecided && CanSkipRow(x))];
    private LegacyContractorRow[] SkippedContractors => [.. rows.Select(x => x.Item).OfType<LegacyContractorRow>().Where(x => x.State == LegacyContractorStates.Skipped)];
    public bool CanSkipContractor => canImport && contractor is { } x && CanSkipRow(x.Row);
    public bool CanSkipUnused => canImport && Confirm is not null && UnusedContractors.Length > 0;
    public bool CanRestoreSkipped => canImport && SkippedContractors.Length > 0;
    public bool CanConfirmChange => canImport && contractor?.Row.State == LegacyContractorStates.Changed;
    public bool CanMove => canImport && contractors?.Rows.Any(x => x.State == LegacyContractorStates.Ready) == true;

    public Task ApproveMapping() => CanApproveMapping ? SaveMappings([new(mapping!.Row.Kind, mapping.Row.Key, mapping.Target!, mapping.Row.RowVersion)]) : Task.CompletedTask;
    public Task ApproveMappings() => SaveMappings([.. ProposedMappings.Select(x => new LegacyMappingWrite(x.Kind, x.Key, x.Proposal!, x.RowVersion))]);

    private Task SaveMappings(LegacyMappingWrite[] values) => values.Length == 0 || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        mappings = await api.SaveLegacyMappings(companyId, batch.Id, values);
        (contractors, documents, vatCheck) = (null, null, null); // odpowiedniki zmieniają plan kontrahentów, dokumentów i księgi
        ForgetLedger();
        Arrange(current?.Item);
        report(values.Length == 1 ? "Zatwierdzono odpowiednik." : $"Zatwierdzono odpowiedniki: {Count(values.Length)}.");
    });

    public Task Decide() => CanDecide ? SaveDecisions([new(contractor!.Row.Key, contractor.Decision)], "Zapisano decyzję.") : Task.CompletedTask;
    public Task DecideAll() => ProposedContractors is { Length: > 0 } x ? SaveDecisions([.. x.Select(r => new LegacyContractorDecisionWrite(r.Key, r.Proposal))], $"Zatwierdzono propozycje: {Count(x.Length)}.") : Task.CompletedTask;
    public Task UndoDecision() => CanUndoDecision ? SaveDecisions([new(contractor!.Row.Key, null)], "Cofnięto decyzję.") : Task.CompletedTask;
    public Task SkipContractor() => CanSkipContractor ? SaveDecisions([new(contractor!.Row.Key, new(LegacyContractorActions.Skip))], "Kontrahent zostaje tylko w starym programie.") : Task.CompletedTask;
    public Task RestoreSkipped() => SkippedContractors is { Length: > 0 } x ? SaveDecisions([.. x.Select(r => new LegacyContractorDecisionWrite(r.Key, null))], $"Przywrócono pominiętych kontrahentów: {Count(x.Length)}.") : Task.CompletedTask;

    public async Task SkipUnused()
    {
        if (UnusedContractors is not { Length: > 0 } unused || !CanSkipUnused) return;
        if (!await Confirm!($"Program nie przeniesie kontrahentów z tabeli, których nie ma na żadnym dokumencie starego programu: {Count(unused.Length)}. Zostaną tylko w starym programie. Decyzję można cofnąć. Kontynuować?")) return;
        await SaveDecisions([.. unused.Select(r => new LegacyContractorDecisionWrite(r.Key, new(LegacyContractorActions.Skip)))], $"Pominięto kontrahentów bez dokumentów: {Count(unused.Length)}.");
    }

    public Task ConfirmChange() => CanConfirmChange ? SaveDecisions([new(contractor!.Row.Key, null)], "Zmiana oznaczona jako uwzględniona.") : Task.CompletedTask;

    private Task SaveDecisions(LegacyContractorDecisionWrite[] items, string done) => Batch is not { } batch || contractors is null ? Task.CompletedTask : run(async () =>
    {
        contractors = await api.DecideLegacyContractors(companyId, batch.Id, new(contractors!.PlanToken, items));
        (documents, vatCheck) = (null, null); // „nie przenoś” zatrzymuje dokumenty kontrahenta
        ForgetLedger();
        Arrange(current?.Item);
        report(done);
    });

    public Task Move() => !CanMove || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        var result = await api.MoveLegacyContractors(companyId, batch.Id, new(contractors!.PlanToken));
        contractors = result.View;
        (documents, vatCheck) = (null, null); // dokumenty czekały na kontrahentów
        ForgetLedger();
        Arrange(current?.Item);
        var left = contractors.Rows.Count(x => x.State is LegacyContractorStates.Decision or LegacyContractorStates.Waiting);
        report($"Przeniesiono kontrahentów. Nowi: {Count(result.Created)}, połączeni z istniejącymi: {Count(result.Linked)}." + (left > 0 ? $" Czekają na decyzję: {Count(left)}." : ""));
    });

    // --- Krok 3: dokumenty z ewidencją VAT i uzgodnienie VAT ---

    public LegacyDocumentEditor? Document => document;
    public bool HasDocument => document is not null;
    public bool IsDocuments => tab == DocumentsTab;
    public LegacyYearPick[] StartYears => startYears;
    public LegacyYearPick? StartYear
    {
        get => documents is null ? null : startYears.FirstOrDefault(x => x.Year == documents.StartYear);
        set { if (value is not null && documents is not null && canImport && value.Year != documents.StartYear) _ = SaveStartYear(value); }
    }

    private async Task SaveStartYear(LegacyYearPick value)
    {
        await run(async () =>
        {
            SetDocuments(await api.SetLegacyStartYear(companyId, Batch!.Id, new(value.Year)));
            vatCheck = null;
            ForgetLedger();
            Arrange(current?.Item);
            report(value.Year is null ? "Program przeniesie całą historię." : $"Program przeniesie dokumenty od {value.Year} r. Już przeniesione zostają.");
        });
        Changed(nameof(StartYear)); // po odmowie serwera lista wraca do zapisanego roku
    }

    // Lista lat zmienia się tylko z innymi danymi — nowa tablica gubiła wybór.
    private void SetDocuments(LegacyDocumentView view)
    {
        documents = view;
        var years = view.StartYear is { } saved ? view.Years.Append(saved).Distinct().Order() : view.Years.AsEnumerable();
        LegacyYearPick[] next = [new(null, "cała historia"), .. years.Select(y => new LegacyYearPick(y, $"od {y} r."))];
        if (!next.SequenceEqual(startYears)) startYears = next;
    }

    private LegacyImportRow DocumentRow(LegacyDocumentRow x) => new(x, column => column switch
    {
        "State" => LegacyDocumentStates.Label(x.State),
        "Date" => x.Date,
        "Kind" => x.Kind,
        "Number" => x.Number,
        "Contractor" => x.Contractor,
        "Amount" => x.Amount,
        "VatPeriod" => x.VatPeriod,
        "Net" => x.Net,
        "Vat" => x.Vat,
        "Target" => x.State is LegacyDocumentStates.Decision or LegacyDocumentStates.Changed && x.Proposal is { } proposal ? $"Propozycja: {x.Options.FirstOrDefault(o => o.Choice == proposal)?.Text}" : x.TargetText,
        "Key" => x.Key,
        _ => x.Remark
    });

    private LegacyImportRow VatCheckRow(LegacyVatCheckRow x) => new(x, column => column switch
    {
        "Period" => x.Period,
        "Register" => x.Register == VatRegisterSides.Sale ? "sprzedaż" : "zakup",
        "State" => x.IsEqual ? "zgodne" : "różnica",
        "OldNet" => x.OldNet,
        "NewNet" => x.NewNet,
        "NetDifference" => x.NetDifference,
        "OldVat" => x.OldVat,
        "NewVat" => x.NewVat,
        "VatDifference" => x.VatDifference,
        "OldTax" => x.OldTax,
        "OldDocuments" => x.OldDocuments,
        "NewDocuments" => x.NewDocuments,
        _ => x.Remark
    });

    private string DocumentsFooter => documents is not { } x ? "" :
        string.Join(" · ", LegacyDocumentStates.All.Select(s => (State: s, Count: x.Rows.Count(r => r.State == s))).Where(s => s.Count > 0).Select(s => $"{LegacyDocumentStates.Label(s.State)}: {Count(s.Count)}"));

    private string VatCheckFooter => vatCheck is not { } x ? "" : $"Zgodne: {Count(x.Rows.Count(r => r.IsEqual))} z {Count(x.Rows.Length)} (miesiąc i strona rejestru)."
        + (x.CarryForward is { } carry ? $" Nadwyżka VAT do przeniesienia z {x.CarryPeriod % 100:00}.{x.CarryPeriod / 100}: {carry.ToString("N2", Pl)} zł — program podpowie ją w pliku JPK_VAT za następny okres." : "");

    private LegacyDocumentRow[] ProposedDocuments => [.. rows.Select(x => x.Item).OfType<LegacyDocumentRow>().Where(x => x.State is LegacyDocumentStates.Decision or LegacyDocumentStates.Changed && x.Proposal is not null)];
    public bool CanDecideDocument => canImport && document?.CanApprove == true;
    public bool CanDecideDocuments => canImport && ProposedDocuments.Length > 0;
    public bool CanUndoDocument => canImport && document?.Row is { IsDecided: true };
    public bool CanSkipDocument => canImport && document is { Row.State: not LegacyDocumentStates.Skipped } x && x.Row.Options.Any(o => o.Choice.Action == LegacyDocumentActions.Skip);
    public bool CanMoveDocuments => canImport && documents?.Rows.Any(x => x.State == LegacyDocumentStates.Ready) == true;
    public int? DocumentToOpen => document?.Row.DocumentId;

    public Task DecideDocument() => CanDecideDocument ? SaveDocumentDecisions([new(document!.Row.Key, document.Choice!.Choice)], "Zapisano decyzję.") : Task.CompletedTask;
    public Task DecideDocuments() => ProposedDocuments is { Length: > 0 } x ? SaveDocumentDecisions([.. x.Select(r => new LegacyDocumentDecisionWrite(r.Key, r.Proposal))], $"Zatwierdzono propozycje: {Count(x.Length)}.") : Task.CompletedTask;
    public Task SkipDocument() => CanSkipDocument ? SaveDocumentDecisions([new(document!.Row.Key, new(LegacyDocumentActions.Skip))], "Dokument zostaje tylko w starym programie.") : Task.CompletedTask;
    public Task UndoDocument() => CanUndoDocument ? SaveDocumentDecisions([new(document!.Row.Key, null)], "Cofnięto decyzję.") : Task.CompletedTask;

    private Task SaveDocumentDecisions(LegacyDocumentDecisionWrite[] items, string done) => Batch is not { } batch || documents is null ? Task.CompletedTask : run(async () =>
    {
        SetDocuments(await api.DecideLegacyDocuments(companyId, batch.Id, new(documents!.PlanToken, items)));
        vatCheck = null; // pominięty dokument zmienia uzgodnienie i księgę
        ForgetLedger();
        Arrange(current?.Item);
        report(done);
    });

    // Porcja po porcji: każda zapisuje się osobno, więc po przerwie zostaje to, co już przeniesiono, a reszta czeka jako „gotowe”.
    public Task MoveDocuments() => !CanMoveDocuments || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        var (created, linked, replaced, left) = (0, 0, 0, 0);
        do
        {
            var result = await api.MoveLegacyDocuments(companyId, batch.Id, new(documents!.PlanToken));
            (created, linked, replaced, left, vatCheck) = (created + result.Created, linked + result.Linked, replaced + result.Replaced, result.Left, null);
            ForgetLedger();
            SetDocuments(result.View);
            Arrange(current?.Item);
            if (left > 0) report($"Przenoszenie dokumentów… przeniesiono {Count(created + linked + replaced)}, zostało {Count(left)}.");
        } while (left > 0);
        var open = documents!.Rows.Count(x => x.State is LegacyDocumentStates.Decision or LegacyDocumentStates.Waiting or LegacyDocumentStates.Changed);
        report($"Przeniesiono dokumenty. Nowe: {Count(created)}, połączone z istniejącymi: {Count(linked)}, odświeżone: {Count(replaced)}."
            + (open > 0 ? $" Czekają na decyzję albo uzupełnienie: {Count(open)}." : "") + " Sprawdź zakładkę „Uzgodnienie VAT”.");
    });

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.Find(TableId)!, column, others, search, (row, id) => row.Cell(id));

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
