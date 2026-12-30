using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Sortowanie i autofiltr tabeli szczegółów (stan tabeli trzyma okno).
// Own — kolumny pól własnych tabeli (ADR-089 §12); podaje je widok tabeli z serwera.
public sealed record TableArrangement(Func<TableSort[]> Sort, Func<TableFilter[]> Filters, Func<TableColumn[]>? Own = null)
{
    public TableDefinition With(TableDefinition table) => Own?.Invoke() is { Length: > 0 } own ? table with { Columns = [.. table.Columns, .. own] } : table;
    public static readonly TableArrangement None = new(() => [], () => []);
}

// ADR-049 §7.4: faktura zaliczkowa rozliczana zaznaczonym dokumentem — tylko do odczytu; czego nie podaje faktura ani zaliczka, zostaje puste.
public sealed class DocumentAdvanceRow(DocumentAdvanceView view) : ITableRowValues
{
    public const string InDocuments = "jest w dokumentach", InKsef = "jest w Fakturach z KSeF — dodaj ją do dokumentów", Missing = "nie ma jej jeszcze w dokumentach";
    public int? DocumentId => view.DocumentId;
    public object? Cell(string column) => column switch
    {
        "Number" => view.Number,
        "IssueDate" => view.IssueDate,
        "KsefNumber" => view.KsefNumber,
        "GrossAmount" => view.GrossAmount,
        "Currency" => view.CurrencyCode,
        "Source" => view.Source switch { DocumentAdvanceSources.Document => InDocuments, DocumentAdvanceSources.Ksef => InKsef, _ => Missing },
        _ => null
    };
}

// ADR-092 §3.2: szczegóły zaznaczonego dokumentu pod listą — pozycje, podsumowanie VAT, rejestr VAT i księga. Wczytują się po krótkim
// zatrzymaniu na wierszu; odpowiedź dla wiersza, który nie jest już zaznaczony, jest pomijana. Odczyt nie zajmuje okna (bez run),
// więc nie przeszkadza w chodzeniu po liście. changed — działanie na zakładce ewidencji: lista odświeża wiersz dokumentu.
public sealed class DocumentDetailsViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<DocumentChoices?> choices,
    Func<Func<Task>, Task> run, Action<string> report, Func<int, Task> changed, TableArrangement lineTable, TableArrangement summaryTable) : INotifyPropertyChanged
{
    public const int LinesTab = 0, SummaryTab = 1, VatTab = 2, LedgerTab = 3, AdvancesTab = 4;
    public static TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(300);

    private readonly List<DocumentDetailRow> lines = [], summaries = [];
    private DocumentListItem? document;
    private DocumentResponse? loaded;
    private CancellationTokenSource? wait;
    private string status = "";
    private int tab;
    private IReadOnlyList<object> markedLines = [], markedSummaries = [];
    private (int DocumentId, DocumentVatRegisterViewModel? Vat, DocumentKpirViewModel? Kpir, DocumentRevenueViewModel? Revenue)? panels;

    public event PropertyChangedEventHandler? PropertyChanged;
    // Za chwilę szczegóły pokażą inny dokument: widok zatwierdza otwartą komórkę, dopóki należy do poprzedniego.
    public event Action? Leaving;
    public ObservableCollection<DocumentDetailRow> Lines { get; } = [];
    public ObservableCollection<DocumentDetailRow> Summaries { get; } = [];
    // Faktury zaliczkowe — zakładka jest widoczna tylko przy dokumencie, który je rozlicza.
    private DocumentAdvanceRow[] advances = [];
    public TableArrangement AdvanceTable { get; init; } = TableArrangement.None;
    public IReadOnlyList<DocumentAdvanceRow> Advances { get; private set; } = [];
    public bool HasAdvances => advances.Length > 0;
    // Zaznaczone wiersze (RowSelection); Ctrl+Enter wpisuje wartość komórki do wszystkich.
    public IReadOnlyList<object> MarkedLines { get => markedLines; set { markedLines = value ?? []; Changed(); Changed(nameof(SelectedLine)); } }
    public IReadOnlyList<object> MarkedSummaries { get => markedSummaries; set { markedSummaries = value ?? []; Changed(); Changed(nameof(SelectedSummary)); } }
    public DocumentDetailRow? SelectedLine => markedLines.FirstOrDefault() as DocumentDetailRow;
    public DocumentDetailRow? SelectedSummary => markedSummaries.FirstOrDefault() as DocumentDetailRow;
    public IReadOnlyList<DocumentDetailRow> Marked(DocumentDetailRow row) => [.. (row.IsSummary ? markedSummaries : markedLines).OfType<DocumentDetailRow>()];
    public Task Loading { get; private set; } = Task.CompletedTask;
    public Task PanelsLoading { get; private set; } = Task.CompletedTask;

    public DocumentListItem? Document => document;
    public bool HasDocument => document is not null;
    private string? emptyTitle;
    // Wiersz listy bez dokumentu (np. faktura z KSeF jeszcze niedodana do dokumentów) — zamiast zakładek opis.
    public string EmptyText { get; private set; } = "";
    public bool HasEmptyText => document is null && EmptyText.Length > 0;
    public void ShowEmpty(string? title, string text) { emptyTitle = title; EmptyText = text; Changed(nameof(Title)); Changed(nameof(EmptyText)); Changed(nameof(HasEmptyText)); }
    public string Title => document is not { } d ? emptyTitle ?? "Zaznacz dokument na liście — tutaj zobaczysz jego pozycje i ewidencję."
        : string.Join("  ·  ", new[] { d.Number ?? "Dokument bez numeru", d.CounterpartyName, d.TotalAmount is { } total ? $"{DocumentText.Amount(total)} {d.CurrencyCode}".Trim() : null }.OfType<string>());
    public string Status { get => status; private set { status = value; Changed(); Changed(nameof(HasStatus)); } }
    public bool HasStatus => status.Length > 0;

    private string[] lineColumns = [];
    public string[] LineColumns
    {
        get
        {
            string[] next = canEdit ? [.. DocumentRowFields.LineColumns, .. DocumentFields.Lines, .. (lineTable.Own?.Invoke() ?? []).Select(x => x.Id)] : [];
            return next.SequenceEqual(lineColumns) ? lineColumns : lineColumns = next;
        }
    }
    public string[] SummaryColumns { get; } = canEdit ? DocumentRowFields.SummaryColumns : [];

    public int Tab { get => tab; set { if (tab == value || value < 0) return; tab = value; Changed(); ShowPanels(); } }
    // Nazwy zakładek są też miejscem w zgłoszeniu błędu (ADR-090) — bez danych dokumentu.
    public static readonly string[] Tabs = ["Pozycje", "Podsumowanie VAT", "Rejestr VAT", "Księga", "Zaliczki"];
    public string TabLabel => Tabs[tab];
    public DocumentVatRegisterViewModel? VatPanel => Shown?.Vat;
    public DocumentKpirViewModel? KpirPanel => Shown?.Kpir;
    public DocumentRevenueViewModel? RevenuePanel => Shown?.Revenue;
    public bool HasVatPanel => VatPanel is not null;
    public bool HasKpirPanel => KpirPanel is { } panel && (panel.HasEntries || RevenuePanel is not { KeepsRecords: true });
    public bool HasRevenuePanel => RevenuePanel is { } panel && (panel.KeepsRecords || panel.HasEntries);
    private (int DocumentId, DocumentVatRegisterViewModel? Vat, DocumentKpirViewModel? Kpir, DocumentRevenueViewModel? Revenue)? Shown =>
        panels is { } x && x.DocumentId == document?.Id ? x : null;
    // Propozycja wpisu otwarta na zakładce, jeszcze niezapisana.
    public bool HasProposal => VatPanel?.HasProposal == true || KpirPanel?.HasProposal == true || RevenuePanel?.HasProposal == true;

    public bool HasDraft => document is { } shown && (HasProposal || Cells?.HasFailedDetails(shown.Id) == true);
    public void DropDraft() { DropProposals(); if (document is { } shown) Cells?.DropDetails(shown.Id); }

    // Zapis komórek — jeden dla listy i szczegółów ekranu (podaje ekran).
    public Func<DocumentCellWriter>? Writer { get; init; }
    public Func<int, DocumentListItem?>? Current { get; init; }
    // Pytanie serwera o zmianę miesiąca z wysłanym JPK (ADR-092 §4.4).
    public Func<string, Task<bool>>? Confirm { get; init; }
    private DocumentCellWriter? Cells => Writer?.Invoke();
    public IReadOnlyDictionary<string, TableCellState>? CellStates => Cells?.States;
    public Func<object, string, string?>? CellLock => Cells?.CellLock;
    public Func<object, string, string?>? CellMissing => Cells?.CellMissing;
    public Func<object, TableColumn, CellEditorSpec?>? CellEditor => Cells?.CellEditor;
    public void ChangedCellStates() => Changed(nameof(CellStates));

    // toMarked — Ctrl+Enter: wartość dla wszystkich zaznaczonych wierszy.
    public Task Write(DocumentDetailRow row, string column, string? text, CellChoice? choice, bool toMarked = false)
    {
        if (document is not { } shown || shown.Id != row.DocumentId || Cells is not { } cells) return Task.CompletedTask;
        string? Seen() => Version(row.DocumentId);
        DocumentListItem? Now() => Current?.Invoke(row.DocumentId);
        if (OwnColumns.Is(column))
            return (lineTable.Own?.Invoke() ?? []).FirstOrDefault(x => x.Id == column) is not { } own || row.IsSummary ? Task.CompletedTask
                : cells.WriteOwn(toMarked && Marked(row) is { Count: > 1 } many && many.Contains(row) ? many : [row], row, own, text);
        return toMarked && Marked(row) is { Count: > 1 } rows && rows.Contains(row)
            ? cells.Fill(rows, row, column, text, choice, shown, Seen, Now)
            : cells.Write(row, column, text, choice, shown, Seen, Now);
    }

    // ADR-092 §11.26: prawy przycisk na pozycji — towar albo usługa z tej pozycji w kartotece, od razu z nią powiązany.
    public bool CanSaveAsProduct(DocumentDetailRow row) => canEdit && !savingProduct && document?.Id == row.DocumentId && row is { IsSummary: false, IsNew: false }
        && row.Seen(ProductSearch.Column) is null && !string.IsNullOrWhiteSpace(row.Seen("Name"));
    private bool savingProduct;

    public async Task SaveAsProduct(DocumentDetailRow row)
    {
        if (!CanSaveAsProduct(row)) return;
        var name = row.Seen("Name")!.Trim();
        CellChoice? product = null;
        var created = false;
        savingProduct = true;
        try
        {
            if (Cells?.HasSaving == true) { report("Trwa zapis dokumentu — spróbuj ponownie za chwilę."); return; }
            await run(async () =>
            {
                product = await ProductSearch.Named(api, companyId, name);
                if (product is not null) return;
                product = await ProductSearch.Create(api, companyId, name, row.Seen("Unit"), row.Seen("VatRate"), row.Seen(DocumentFields.VatCategory));
                created = true;
            });
            if (product is not { } found) return;
            if (!created && !(Confirm is not null && await Confirm($"W kartotece jest już „{found.Label}”. Powiązać z nim tę pozycję? „Anuluj” niczego nie zmieni."))) return;
            var saved = $"Zapisano „{name}” w kartotece towarów i usług. ";
            if (document?.Id != row.DocumentId) { if (created) report(saved + "Pozycja nie została z nim powiązana, bo wybrano inny dokument."); return; }
            await Write(row, ProductSearch.Column, found.Value, found);
            if (row.Seen(ProductSearch.Column) == found.Value) report((created ? saved : "") + $"Pozycja jest powiązana z „{found.Label}”.");
            else if (created) report(saved + "Pozycji nie udało się z nim powiązać — wybierz go w kolumnie „Towar z kartoteki”.");
        }
        finally { savingProduct = false; }
    }

    // Wersja dokumentu, z której pochodzą wiersze szczegółów.
    public string? Version(int documentId) => loaded?.Id == documentId ? loaded.RowVersion : null;

    // Zaznaczenie na liście. Ten sam dokument (np. po zapisie komórki) zmienia tylko nagłówek i braki.
    // now — wiersz podany już po postoju (LinkedDocumentViewModel).
    public void Show(DocumentListItem? row, bool now = false)
    {
        var same = row is not null && row.Id == document?.Id;
        if (!same && document is not null) Leaving?.Invoke();
        document = row;
        if (same) { if (loaded is not null) Apply(loaded, false); ChangedAll(); return; }
        wait?.Cancel();
        loaded = null; panels = null; lines.Clear(); summaries.Clear(); Lines.Clear(); Summaries.Clear(); advances = []; Advances = []; status = "";
        ChangedAll();
        if (row is null) return;
        var next = wait = new CancellationTokenSource();
        Loading = Load(row.Id, now, next.Token);
    }

    private async Task Load(int id, bool now, CancellationToken token)
    {
        try { if (!now) await Task.Delay(Delay, token); }
        catch (OperationCanceledException) { return; }
        await Read(id, true);
        if (!token.IsCancellationRequested) { ShowPanels(); await PanelsLoading; }
    }

    // Po zapisie: treść i wersja z serwera, wiersze w miejscu; zakładki ewidencji — gdy były otwarte i nie ma na nich propozycji.
    public async Task Refresh(int id)
    {
        if (document?.Id != id || loaded is null) return;
        await Read(id, false);
        if (HasProposal) return;
        if (panels is null) return;
        if (tab is not (VatTab or LedgerTab)) { panels = null; ChangedPanels(); return; }
        await (PanelsLoading = LoadPanels(id));
    }

    private async Task Read(int id, bool arrange)
    {
        try
        {
            var response = await api.Document(companyId, id);
            if (document?.Id != id) return;
            Apply(response, arrange);
            Status = "";
        }
        catch (Exception error) when (error is ApiException or NotSupportedException or System.Text.Json.JsonException || CellWriteQueue.IsUnknownOutcome(error))
        {
            if (document?.Id == id) Status = "Nie wczytano szczegółów dokumentu: " + (error is ApiException refused ? refused.Message : "brak odpowiedzi serwera. Wybierz dokument ponownie.");
        }
        Changed(nameof(TotalsText)); Changed(nameof(DifferenceText)); Changed(nameof(HasDifference));
    }

    private void Apply(DocumentResponse response, bool arrange)
    {
        if (choices() is not { } list) return;
        loaded = response;
        var data = response.Data;
        var ksef = data.Header.KsefNumber is { Length: > 0 };
        var gaps = document?.Gaps ?? [];
        var own = response.LineOwnValues.ToLookup(x => x.RecordId, x => x.Value);
        Fill(lines, false, (data.Lines ?? []).Length, response.Id, ksef, (row, i) =>
        {
            var line = data.Lines![i];
            var shown = LineRow.From(list, line, products: response.Products);
            shown.HeaderDate = () => DocumentText.Date(data.Header.SaleDate ?? data.Header.IssueDate);
            // Pozycja „od brutto” (samo P_11A): wartość netto pokazuje się wyliczona, dokument jej nie dostaje.
            row.Show(column => column == "NetAmount" && line.NetAmount is null && line.GrossAmount - line.VatAmount is { } net ? net : shown.Cell(column), column => column switch
            {
                DocumentFields.VatCategory => line.VatCategoryId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                DocumentFields.AccountingCategory => line.AccountingCategoryId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => DocumentRowFields.Get(line, column)
            }, i < response.LineIds.Length ? response.LineIds[i] : null, line.IsBeforeCorrection, ksef, gaps, i < response.LineIds.Length ? [.. own[response.LineIds[i]]] : null);
        });
        Fill(summaries, true, (data.VatSummaries ?? []).Length, response.Id, ksef, (row, i) =>
        {
            var summary = data.VatSummaries![i];
            row.Show(column => column switch
            {
                "VatCategory" => list.Find(list.VatCategories, summary.VatCategoryId).Label,
                "VatRate" => summary.VatRateId is null ? null : list.Find(list.VatRates, summary.VatRateId).Label,
                "NetAmount" => summary.NetAmount,
                "VatAmount" => summary.VatAmount,
                "VatAmountPLN" => summary.VatAmountPLN,
                _ => null
            }, column => DocumentRowFields.Get(summary, column), null, false, ksef, gaps);
        });
        Arrange(lines, Lines, lineTable.With(TableCatalog.DocumentLines), lineTable, arrange);
        Arrange(summaries, Summaries, TableCatalog.DocumentVatSummaries, summaryTable, arrange);
        advances = [.. response.Advances.Select(x => new DocumentAdvanceRow(x))];
        ArrangeAdvances();
        Changed(nameof(HasAdvances));
        if (!HasAdvances && tab == AdvancesTab) Tab = LinesTab;
    }

    private void Fill(List<DocumentDetailRow> rows, bool summary, int count, int documentId, bool ksef, Action<DocumentDetailRow, int> show)
    {
        // Ostatni wiersz jest pusty i dopisuje nowy — z prawem edycji i bez numeru KSeF.
        var all = count + (canEdit && !ksef ? 1 : 0);
        if (rows.Count > all) rows.RemoveRange(all, rows.Count - all);
        while (rows.Count < all) rows.Add(new DocumentDetailRow(summary, documentId, rows.Count + 1));
        for (var i = 0; i < count; i++) show(rows[i], i);
        if (all > count) rows[count].Show(null, null, null, false, ksef, []);
    }

    // full — kolejność według sortowania i filtru; po zapisie komórki wiersze zostają na miejscach (nie uciekają spod kursora).
    private static void Arrange(List<DocumentDetailRow> rows, ObservableCollection<DocumentDetailRow> shown, TableDefinition table, TableArrangement by, bool full)
    {
        if (!full)
        {
            foreach (var gone in shown.Except(rows).ToArray()) shown.Remove(gone);
            var hidden = rows.Where(x => !x.IsNew && !shown.Contains(x)).ToHashSet();
            // Wiersz ukryty filtrem pozostaje ukryty; pokazujemy tylko nowy pusty na końcu.
            foreach (var added in rows.Except(shown).Where(x => !hidden.Contains(x)).ToArray()) shown.Add(added);
            return;
        }
        DocumentDetailRow[] ordered = [.. LocalTable.Apply(rows.Where(x => !x.IsNew), table, by.Sort(), by.Filters(), (row, column) => row.Cell(column)), .. rows.Where(x => x.IsNew)];
        if (ordered.SequenceEqual(shown)) return;
        shown.Clear();
        foreach (var row in ordered) shown.Add(row);
    }

    public void ArrangeLines() => Arrange(lines, Lines, lineTable.With(TableCatalog.DocumentLines), lineTable, true);
    public void ArrangeSummaries() => Arrange(summaries, Summaries, TableCatalog.DocumentVatSummaries, summaryTable, true);
    public void ArrangeAdvances()
    {
        Advances = [.. LocalTable.Apply(advances, TableCatalog.DocumentAdvances, AdvanceTable.Sort(), AdvanceTable.Filters(), (row, column) => row.Cell(column))];
        Changed(nameof(Advances));
    }
    public TableColumnValuesResponse AdvanceValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(advances, TableCatalog.DocumentAdvances, column, others, search, (row, id) => row.Cell(id));
    public TableColumnValuesResponse LineValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(lines.Where(x => !x.IsNew), lineTable.With(TableCatalog.DocumentLines), column, others, search, (row, id) => row.Cell(id));
    public TableColumnValuesResponse SummaryValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(summaries.Where(x => !x.IsNew), TableCatalog.DocumentVatSummaries, column, others, search, (row, id) => row.Cell(id));

    // Pod pozycjami: sumy i informacja, że różnią się od podsumowania VAT. Program niczego nie poprawia (dokument jak wystawiony).
    public string TotalsText => loaded?.Data.Lines is not { Length: > 0 } rows ? "" :
        $"Razem pozycje: wartość netto {Sum(rows, x => x.NetAmount)}   kwota VAT {Sum(rows, x => x.VatAmount)}   wartość brutto {Sum(rows, x => x.GrossAmount)}";
    private static string Sum(DocumentLineData[] rows, Func<DocumentLineData, decimal?> amount) =>
        rows.Any(x => amount(x) is not null) ? DocumentText.Amount(Total(rows, amount)) : "—";
    private static decimal Total(DocumentLineData[] rows, Func<DocumentLineData, decimal?> amount) => rows.Sum(x => (x.IsBeforeCorrection ? -1 : 1) * (amount(x) ?? 0));

    public bool HasDifference => DifferenceText.Length > 0;
    public string DifferenceText
    {
        get
        {
            if (loaded?.Data is not { Lines: { Length: > 0 } rows, VatSummaries: { Length: > 0 } totals }) return "";
            // Porównujemy tylko kwoty podane w każdej pozycji; różnica zaokrągleń do grosza na pozycję nie jest uwagą.
            bool Differs(Func<DocumentLineData, decimal?> line, Func<DocumentVatSummaryData, decimal?> total) =>
                rows.All(x => line(x) is not null) && Math.Abs(Total(rows, line) - totals.Sum(x => total(x) ?? 0)) > 0.01m * rows.Length;
            return Differs(x => x.NetAmount, x => x.NetAmount) || Differs(x => x.VatAmount, x => x.VatAmount)
                ? $"Podsumowanie VAT ma inne kwoty: wartość netto {DocumentText.Amount(totals.Sum(x => x.NetAmount ?? 0))}, kwota VAT {DocumentText.Amount(totals.Sum(x => x.VatAmount ?? 0))}." : "";
        }
    }

    private void ShowPanels()
    {
        if (tab is not (VatTab or LedgerTab) || document is not { } row || loaded is null || Shown is not null) return;
        PanelsLoading = LoadPanels(row.Id);
    }

    private async Task LoadPanels(int id)
    {
        var source = new DocumentPanels(api, companyId, canEdit, work => run(async () => { await work(); await changed(id); }), report, Confirm);
        try
        {
            var issued = loaded?.Data.Header.IssueDate;
            var (vat, kpir, revenue) = (await source.Vat(id), await source.Kpir(id, issued), await source.Revenue(id, issued));
            if (document?.Id != id) return;
            panels = (id, vat, kpir, revenue);
            if (vat is null) Status = "Nie wczytano ewidencji VAT dokumentu.";
        }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error)) { if (document?.Id == id) Status = "Nie wczytano ewidencji dokumentu: brak odpowiedzi serwera."; }
        ChangedPanels();
    }

    // „Rozlicz VAT ręcznie…”: zakładka „Rejestr VAT” z propozycją, w której zmienia się rejestry, miesiące i daty pozycji.
    public async Task SettleVat()
    {
        await Loading;
        Tab = VatTab;
        await PanelsLoading;
        if (VatPanel is { HasProposal: false } panel) await panel.Propose();
    }

    public void DropProposals() { VatPanel?.CancelProposal(); KpirPanel?.CancelProposal(); RevenuePanel?.CancelProposal(); }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
    private void ChangedPanels()
    {
        foreach (var name in new[] { nameof(VatPanel), nameof(HasVatPanel), nameof(KpirPanel), nameof(HasKpirPanel), nameof(RevenuePanel), nameof(HasRevenuePanel) }) Changed(name);
    }
}
