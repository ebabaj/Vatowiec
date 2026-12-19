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
public sealed class LegacyImportViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string FindingsTable = "LegacyFindings", YearsTable = "LegacyYears", FilesTable = "LegacyFiles";
    public const string FindingsTab = "Uwagi", YearsTab = "Lata", FilesTab = "Pliki";
    public static readonly string[] Tables = [FindingsTable, YearsTable, FilesTable];
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool canImport;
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
    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyImportViewModel(IVatowiecApiClient api, Guid companyId, bool canImport, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null) =>
        (this.api, this.companyId, this.canImport, this.run, this.report, this.sort, this.filters) = (api, companyId, canImport, run, report, sort, filters);

    public bool BelongsTo(IVatowiecApiClient client, Guid company) => ReferenceEquals(api, client) && companyId == company;
    public bool CanImport => canImport;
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

    public string? AcceptHint => !canImport ? "Import wymaga prawa do edycji dokumentów i kontrahentów."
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
    public string FooterText => scan is not { } x ? "" : x.Findings.Count(f => f.Kind == LegacyFindingKinds.Blocking) is > 0 and var blocking
        ? $"Uwagi wstrzymujące: {blocking}. Dopóki są, danych nie można przyjąć."
        : x.Findings.Count(f => f.Kind == LegacyFindingKinds.Reminder) is > 0 and var reminders ? $"Do sprawdzenia: {reminders}. Nie wstrzymują przyjęcia danych." : "";
    private static string Years(LegacyScan x) => x.Years.Length == 0 ? "brak dokumentów" : x.Years[0].Year == x.Years[^1].Year ? $"{x.Years[0].Year}" : $"{x.Years[0].Year}–{x.Years[^1].Year}";
    private static string Count(int value) => value.ToString("N0", Pl);

    // --- Tabela ---

    public string[] Tabs => [FindingsTab, YearsTab, FilesTab];
    public string Tab { get => tab; set { if (value is null || value == tab || !Tabs.Contains(value)) return; tab = value; Arrange(null); } }
    public bool HasScan => scan is not null;
    public string TableId => tab switch { YearsTab => YearsTable, FilesTab => FilesTable, _ => FindingsTable };
    public LegacyImportRow[] Rows => rows;
    public LegacyImportRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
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
            _ => [.. x.Findings.Select(f => new LegacyImportRow(f, column => column switch { "Kind" => LegacyFindingKinds.Label(f.Kind), "Subject" => f.Subject, _ => f.Text }))]
        };
        rows = LocalTable.Apply(all, TableCatalog.Find(TableId)!, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = item is null ? null : rows.FirstOrDefault(r => Equals(r.Item, item));
        ChangedAll();
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.Find(TableId)!, column, others, search, (row, id) => row.Cell(id));

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
