using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-049: ekran DOKUMENTY — lista i formularz całego dokumentu. Operacje wykonuje MainViewModel.Run
// (zajętość, błędy, komunikat); ten model trzyma stan ekranu. ADR-057 krok 5: lista na wspólnej tabeli —
// miesiąc według wybranej daty, sortowanie i autofiltr z nagłówka (MainViewModel), porcje przy przewijaniu.
public sealed class DocumentsViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, bool canSearchContractors,
    Func<Func<Task>, Task> run, Action<string> report, string? dateKind = null, Action<string>? dateKindChosen = null,
    Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, bool canEditContractors = false,
    Func<int, bool, Task>? openContractor = null) : INotifyPropertyChanged, ICountedTable
{
    public const int Chunk = MainViewModel.TableChunk;
    private DocumentChoices? choices;
    private DocumentListItem? selected;
    private DocumentEditor? editor;
    private string searchText = "", contractorSearch = "";
    private TextChoice direction = Directions[0];
    private static readonly Choice AllKinds = new(null, "Wszystkie rodzaje");
    private Choice kindFilter = AllKinds;
    private bool confirmDelete;
    private bool hasMore;
    private string? loadedKey;
    private TablePeriodState? period;

    public static readonly TextChoice[] Directions = [new(null, "Wszystkie"), new("Sale", "Sprzedaż"), new("Purchase", "Zakup"), new("Internal", "Wewnętrzne")];
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    public bool CanSearchContractors { get; } = canSearchContractors;
    public DocumentChoices? Choices => choices;
    private Choice[]? kindFilters;
    public Choice[] KindFilters => kindFilters ??= choices is null ? [AllKinds] : [AllKinds, .. choices.KindsWithNames];
    public TablePeriodState Period => period ??= new TablePeriodState(TablePeriods.DateKinds, dateKind, Search, k => dateKindChosen?.Invoke(k));
    public ObservableCollection<DocumentListItem> Rows { get; } = [];
    public DocumentListItem? Selected
    {
        get => selected;
        set
        {
            // Podmiana wierszy listy (odświeżenie, zapis komórki) nie zmienia zaznaczonego dokumentu.
            if (replacing) return;
            if (selected is { } left && value?.Id != left.Id && HasDetailsDraft)
            {
                // ADR-092 §3.2: niezapisana wartość albo propozycja w szczegółach — najpierw pytanie, zaznaczenie zostaje.
                Discard?.Invoke(() => { DropDetailsDraft(); Selected = value is null ? null : Rows.FirstOrDefault(r => r.Id == value.Id); });
                _ = Restore();
                return;
            }
            Select(value);
            async Task Restore() { await Task.Yield(); Changed(nameof(Selected)); }
        }
    }
    private void Select(DocumentListItem? value)
    {
        selected = value; confirmDelete = false;
        Changed(nameof(Selected)); Changed(nameof(CanOpen)); Changed(nameof(ConfirmDelete));
        Details.Show(value);
        PdfTargetChanged();
    }
    private bool replacing;
    // Pytanie o porzucenie zmian przed działaniem — podaje okno (MainViewModel.RequestDiscard).
    public Action<Action>? Discard { get; init; }
    public bool HasDetailsDraft => details is { Document: { } shown } d && (d.HasProposal || cells?.HasFailedDetails(shown.Id) == true);
    private void DropDetailsDraft()
    {
        if (details is not { Document: { } shown } d) return;
        d.DropProposals(); cells?.DropDetails(shown.Id);
    }

    // ADR-092 §3.2: szczegóły zaznaczonego dokumentu pod listą.
    private DocumentDetailsViewModel? details;
    public DocumentDetailsViewModel Details => details ??= new(api, companyId, CanEdit, () => choices, run, report, RefreshDocument,
        new(LineSort ?? (() => []), LineFilters ?? (() => [])), new(SummarySort ?? (() => []), SummaryFilters ?? (() => [])));
    public Func<TableSort[]>? SummarySort { get; init; }
    public Func<TableFilter[]>? SummaryFilters { get; init; }
    public Task WriteDetail(DocumentDetailRow row, string column, string? text, CellChoice? choice) =>
        Details.Document is { } document && document.Id == row.DocumentId
            ? Cells.Write(row, column, text, choice, document, () => Details.Version(row.DocumentId), () => Rows.FirstOrDefault(r => r.Id == row.DocumentId))
            : Task.CompletedTask;

    // Zmiana dokumentu poza komórkami listy (ewidencja w szczegółach, formularz): wiersz listy, szczegóły i liczby przy miesiącach.
    private async Task RefreshDocument(int id)
    {
        try
        {
            var fresh = await api.DocumentRow(companyId, id);
            if (Rows.FirstOrDefault(r => r.Id == id) is { } old) Replace(old, fresh);
        }
        catch (Exception error) when (error is ApiException or NotSupportedException || CellWriteQueue.IsUnknownOutcome(error)) { }
        await Details.Refresh(id);
        CountMonths();
    }

    private void Replace(DocumentListItem old, DocumentListItem fresh)
    {
        var index = Rows.IndexOf(old);
        if (index < 0) return;
        var wasSelected = selected?.Id == old.Id;
        replacing = true;
        try { Rows[index] = fresh; }
        finally { replacing = false; }
        if (!wasSelected) return;
        selected = fresh;
        Changed(nameof(Selected));
        Details.Show(fresh);
    }

    // ADR-092 §3.4: liczba dokumentów „do uzupełnienia” w miesiącach pokazanego roku — w tle, bez blokowania pracy.
    public DocumentMonthCount[] MonthCounts { get; private set; } = [];
    public Task MonthCounting { get; private set; } = Task.CompletedTask;
    private bool countAgain;
    private void CountMonths()
    {
        if (!MonthCounting.IsCompleted) { countAgain = true; return; }
        MonthCounting = Read();
        async Task Read()
        {
            do
            {
                countAgain = false;
                var year = Period.From / 100 * 100;
                try { MonthCounts = await api.DocumentMonths(companyId, new(Period.Value.DateKind, year + 1, year + 12)); }
                catch (Exception error) when (error is ApiException or NotSupportedException or JsonException || CellWriteQueue.IsUnknownOutcome(error)) { MonthCounts = []; }
                Changed(nameof(MonthCounts));
            } while (countAgain);
        }
    }

    // ADR-092 §4.6: „Cofnij” — ostatnie zmiany z komórek, od najnowszej.
    private const int UndoLimit = 50;
    private readonly List<DocumentUndoEntry> undo = [];
    private bool undoing;
    public bool CanUndo => undo.Count > 0 && !undoing;
    public string? UndoHint => undo.Count == 0 ? "Cofa zmiany zrobione w tabelach tego ekranu." : $"Cofnie ostatnią zmianę dokumentu {undo[^1].Number ?? $"nr {undo[^1].DocumentId}"}.";
    public async Task Undo()
    {
        if (!CanUndo) return;
        var entry = undo[^1];
        undoing = true; Changed(nameof(CanUndo));
        try { if (await Cells.Undo(entry, () => Rows.FirstOrDefault(r => r.Id == entry.DocumentId))) undo.Remove(entry); }
        finally { undoing = false; Changed(nameof(CanUndo)); }
    }

    // ADR-092 §4.5: tylko dokumenty „do uzupełnienia”.
    private bool onlyIncomplete;
    public bool OnlyIncomplete { get => onlyIncomplete; set { if (onlyIncomplete == value) return; onlyIncomplete = value; Changed(); _ = Search(); } }
    public DocumentEditor? Editor => editor;
    // ADR-092 §4.3–4.4: pytanie przed zapisem, który zmienia wysłany miesiąc albo ewidencję; bez okna — zapis nie dochodzi do skutku.
    public Func<string, Task<bool>>? Confirm { get; set; }
    // ADR-079 §13: sortowanie i autofiltr tabeli pozycji formularza (stan tabeli trzyma okno, jak dla innych tabel).
    public Func<TableSort[]>? LineSort { get; init; }
    public Func<TableFilter[]>? LineFilters { get; init; }
    private DocumentEditor Edit(DocumentEditor value)
    {
        value.UsePartyLoader(request => api.DocumentPartyViews(companyId, request));
        if (CanSearchContractors) value.UseBankAccountLoader(id => api.Details(companyId, id, "bank-accounts", 0, 100));
        value.UseLineTable(LineSort ?? (() => []), LineFilters ?? (() => []));
        return value;
    }
    public bool IsEditing => editor != null;
    public bool IsBrowsing => editor == null;
    public bool CanOpen => selected != null;
    public bool CanSave => CanEdit && editor != null;
    public bool CanDelete => CanEdit && editor is { IsNew: false } && confirmDelete;
    public bool ConfirmDelete { get => confirmDelete; set { confirmDelete = value; Changed(); Changed(nameof(CanDelete)); } }
    public string SearchText { get => searchText; set { searchText = value; Changed(); } }
    // Kierunek i rodzaj zawężają listę od razu (bez osobnego „Szukaj” — ADR-079); ta sama wartość nie czyta listy ponownie,
    // a pusty wybór (chwilowo przy odświeżeniu listy rodzajów) nie zmienia filtra.
    public TextChoice Direction
    {
        get => direction;
        set { if (value is not { } chosen || chosen.Code == direction.Code) return; direction = chosen; Changed(); _ = Search(); }
    }
    public Choice KindFilter
    {
        get => kindFilter;
        set { if (value is not { } chosen || chosen.Id == kindFilter.Id) return; kindFilter = chosen; Changed(); _ = Search(); }
    }
    public string ContractorSearch { get => contractorSearch; set { contractorSearch = value; Changed(); } }
    public bool HasMore => hasMore;
    // ADR-079 §9 (uwaga właściciela 2026-12-12): liczba dokumentów — na pasku stanu okna, pod tabelą tylko brak wyników.
    public string Status => Rows.Count == 0 ? $"Brak dokumentów spełniających filtry ({Period.Label})." : "";
    private TableCountResponse? count;
    public string CountText => IsBrowsing ? TableCounts.Text("Dokumenty", count, Rows.Count, hasMore) : "";
    public string CountHint => IsBrowsing ? TableCounts.Hint("Dokumenty", $"w okresie {Period.Label}", "szukanie, kierunek, rodzaj, autofiltr", count, hasMore) : "";
    public bool IsDirty => editor?.IsDirty == true;

    // ADR-079: edycja komórek listy dokumentów (DocumentCellWriter — zasady i granice pól).
    private DocumentCellWriter? cells;
    private DocumentDictionaryRow[] registers = [];
    private DocumentCellWriter Cells
    {
        get
        {
            if (cells != null) return cells;
            cells = new DocumentCellWriter(api, companyId, CanEdit, CanSearchContractors, report, () => choices, text => Confirm?.Invoke(text) ?? Task.FromResult(false))
            {
                Registers = registers,
                AfterWrite = async id => { await Details.Refresh(id); CountMonths(); }
            };
            cells.StatesChanged += () => Changed(nameof(CellStates));
            cells.RowReplaced += Replace;
            cells.Undoable += entry =>
            {
                undo.Add(entry);
                if (undo.Count > UndoLimit) undo.RemoveAt(0);
                Changed(nameof(CanUndo));
            };
            return cells;
        }
    }
    public string[] EditableColumns => Cells.EditableColumns;
    public IReadOnlyDictionary<string, TableCellState> CellStates => Cells.States;
    public Func<object, string, string?> CellLock => Cells.CellLock;
    public Func<object, string, string?> CellWarning => Cells.CellWarning;
    public Func<object, string, string?> CellMissing => Cells.CellMissing;
    public Func<object, TableColumn, CellEditorSpec?> CellEditor => Cells.CellEditor;
    // Zapis w toku albo wartość odrzucona w komórce — wyjście z ekranu pyta o porzucenie.
    public bool HasPendingCells => cells?.States.Values.Any(s => s.Kind != "Saved") == true;
    public Task WriteCell(DocumentListItem row, string column, string? text, CellChoice? choice) =>
        Cells.Write(row, column, text, choice, () => Rows.FirstOrDefault(r => r.Id == row.Id));
    public void StopCellWrites() => cells?.Stop();

    public Task Load() => run(async () =>
    {
        choices = new DocumentChoices(await api.DocumentLookups(companyId)); kindFilters = null;
        // ADR-079 §13: ustawienia dokumentów firmy; bez nich (starsze API) — wartości domyślne.
        try { choices.Display = DocumentDisplaySettings.From(await api.DocumentSettings(companyId)); }
        catch (ApiException ex) when (ex.StatusCode is 403 or 404 or 405) { }
        catch (NotSupportedException) { }
        try { registers = await api.DocumentDictionaryRows(companyId, "VatRegisters"); Cells.Registers = registers; }
        catch (ApiException ex) { report("Nie wczytano listy rejestrów VAT — wybór rejestru w tabeli jest niedostępny: " + ex.Message); }
        catch (NotSupportedException) { }
        await LoadContractors(null);
        await ReadRows(0);
        ChangedAll();
    });

    public Task Search() => run(() => ReadRows(0));
    public Task LoadMore() => hasMore ? run(() => ReadRows(Rows.Count)) : Task.CompletedTask;

    // Kryteria listy (bez porcji) — także dla listy wartości autofiltru.
    public DocumentSearchRequest Request(TableFilter[]? others = null, bool forValues = false)
    {
        var columnFilters = forValues ? others : filters?.Invoke();
        var order = sort?.Invoke();
        return new(DocumentText.Text(searchText), kindFilter.Id, direction.Code, Period: Period.Value,
            Sort: order is { Length: > 0 } ? order : null, Filters: columnFilters is { Length: > 0 } ? columnFilters : null, OnlyIncomplete: onlyIncomplete);
    }

    public Task<TableColumnValuesResponse> ColumnValues(string column, string? search, TableFilter[] others) =>
        api.DocumentColumnValues(companyId, new(Request(others, true), column, search));

    private async Task ReadRows(int start)
    {
        var request = Request();
        var key = JsonSerializer.Serialize(request);
        // Doczytujemy tylko do tej samej listy; po zmianie kryteriów — od początku.
        if (key != loadedKey || start != Rows.Count) start = 0;
        var found = await api.SearchDocuments(companyId, request with { Offset = start, Limit = Chunk + 1 });
        var kept = selected?.Id;
        replacing = start == 0;
        try
        {
            if (start == 0) { Rows.Clear(); selected = null; pdf = null; cells?.KeepFailed(); }
            foreach (var row in found.Take(Chunk)) Rows.Add(row);
        }
        finally { replacing = false; }
        hasMore = found.Length > Chunk; loadedKey = key;
        if (start == 0)
        {
            // Zaznaczony dokument zostaje zaznaczony, jeśli nadal jest na liście.
            selected = kept is { } id ? Rows.FirstOrDefault(r => r.Id == id) : null;
            Details.Show(selected);
            count = await Count(request);
        }
        ChangedAll();
        PdfTargetChanged();
        if (start != 0) return;
        CountMonths();
        if (selected is { } same) await Details.Refresh(same.Id);
    }

    private Task<TableCountResponse?> Count(DocumentSearchRequest request) => TableCounts.Read(() => api.CountDocuments(companyId, request));


    private async Task LoadContractors(string? text)
    {
        if (choices is null || !CanSearchContractors) return;
        var found = await api.SearchContractors(companyId, new ContractorSearchRequest(DocumentText.Text(text), Limit: 200), CancellationToken.None);
        foreach (var c in found.OrderBy(x => x.Id != 0).ThenBy(x => x.Name))
            if (choices.Contractors.All(x => x.Id != c.Id)) choices.Contractors.Add(new Choice(c.Id, c.Id == 0 ? $"{c.Name} (Twoja firma)" : c.Code is { } code ? $"{c.Name} · {code}" : c.Name));
            else
            {
                var i = choices.Contractors.ToList().FindIndex(x => x.Id == c.Id);
                var label = c.Id == 0 ? $"{c.Name} (Twoja firma)" : c.Code is { } code ? $"{c.Name} · {code}" : c.Name;
                if (choices.Contractors[i].Label != label) choices.Contractors[i] = new Choice(c.Id, label);
            }
        editor?.ContractorsChanged();
    }

    // ADR-061: karta kontrahenta strony otwiera się w miejscu dokumentu (dokument zostaje w pamięci).
    // „Zapisz w kartotece…” — karta w edycji z kursorem w polu Kod; kod jest wtedy niezbędny do zapisu.
    public bool CanSaveToRegister => canEditContractors;
    public bool CanOpenContractorCard => CanSearchContractors && openContractor is not null;
    public Task OpenContractorCard(int? contractorId, bool saveToRegister)
    {
        if (openContractor is null) return Task.CompletedTask;
        if (contractorId is not { } id) { report("Najpierw wybierz kontrahenta strony."); return Task.CompletedTask; }
        if (saveToRegister && !canEditContractors) { report("Zapis w kartotece wymaga prawa edycji kontrahentów."); return Task.CompletedTask; }
        return openContractor(id, saveToRegister);
    }

    // Po zamknięciu karty: odświeżone etykiety wyboru (kod) i okienka stron, bez ruszania niezapisanego dokumentu.
    public Task ContractorCardClosed() => run(async () =>
    {
        await LoadContractors(null);
        if (editor is not null) await editor.RefreshPartyBoxes(true);
        report("Wrócono do dokumentu.");
        ChangedAll();
    });

    public Task SearchContractors() => run(async () =>
    {
        await LoadContractors(contractorSearch);
        report(CanSearchContractors ? $"Lista kontrahentów do wyboru: {choices?.Contractors.Count ?? 0} pozycji." :
            "Wyszukiwanie kontrahentów wymaga prawa odczytu kontrahentów.");
    });

    public Task LoadAccounts(BankAccountRow row) => run(async () =>
    {
        if (row.Contractor?.Id is not { } contractor) { report("Najpierw wybierz kontrahenta rachunku."); return; }
        var accounts = await api.Details(companyId, contractor, "bank-accounts", 0, 100);
        if (row.Contractor?.Id != contractor) return;
        if (accounts is null || accounts.Any(x => x?.Data is null || x.ContractorId != contractor || x.Kind != "bank-accounts" ||
            x.Id <= 0 || string.IsNullOrWhiteSpace(x.Data.AccountNumber)) || accounts.Select(x => x.Id).Distinct().Count() != accounts.Length)
            throw new ArgumentException("Nieprawidłowa odpowiedź podczas pobierania rachunków kontrahenta.");
        row.Accounts = accounts.Select(x => new Choice(x.Id, DocumentEditor.AccountLabel(x))).ToArray();
        row.Account = row.Accounts.SingleOrDefault(x => x.Id == row.Account?.Id);
        report(row.Accounts.Length == 0 ? "Ten kontrahent nie ma rachunków w kartotece." : $"Rachunki kontrahenta: {row.Accounts.Length}.");
    });

    public void New()
    {
        if (choices is null || !CanEdit) return;
        var kind = kindFilter.Id ?? choices.Lookups.Kinds.FirstOrDefault(x => x.IsActive)?.Id;
        editor = Edit(new DocumentEditor(choices, null, kind));
        ChangedAll();
        PdfTargetChanged();
        OwnCompanyChecking = CheckOwnCompany(editor);
    }

    // Polecenie właściciela 2026-12-14: przy dodawaniu dokumentu — informacja o niepełnych danych własnej firmy
    // (kontrahent 0, dane na dziś z kartoteki). Nieudane sprawdzenie nie przeszkadza w pracy z dokumentem.
    public Task OwnCompanyChecking { get; private set; } = Task.CompletedTask;
    private async Task CheckOwnCompany(DocumentEditor target)
    {
        DocumentPartyView[] views;
        try { views = await api.DocumentPartyViews(companyId, new DocumentPartyViewsRequest([OwnCompanyData.ContractorId])); }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or NotSupportedException or OperationCanceledException or TimeoutException or JsonException)
        {
            return;
        }
        var notice = OwnCompanyData.Notice(OwnCompanyData.Missing(views?.FirstOrDefault(x => x.ContractorId == OwnCompanyData.ContractorId)));
        if (notice.Length == 0 || !ReferenceEquals(editor, target)) return;
        target.CompanyDataNotice = notice;
        report(notice);
    }

    public Task Open() => selected is { } row ? OpenId(row.Id) : Task.CompletedTask;

    public Task OpenId(int id) => run(async () =>
    {
        if (choices is null) return;
        editor = Edit(new DocumentEditor(choices, await api.Document(companyId, id)));
        confirmDelete = false;
        ChangedAll();
        pdf = null; PdfTargetChanged();
        await LoadPanels(editor, id);
    });

    // ADR-051/069/082/085: zakładki ewidencji dokumentu; brak odpowiedzi nie blokuje formularza dokumentu.
    private DocumentPanels Panels => new(api, companyId, CanEdit, run, report);
    private async Task LoadPanels(DocumentEditor target, int id)
    {
        var issued = target.Response?.Data.Header.IssueDate;
        if (await Panels.Vat(id, x => target.SetVatRegister(x.Entries)) is { } vat) target.VatPanel = vat;
        else
        {
            // Starsze API bez działań ewidencji — sam odczyt wierszy. Stabilizacja 2 (przegląd §3.1 A17): odmowa albo błąd odczytu
            // nie może wyglądać jak „brak wierszy ewidencji”.
            try { target.SetVatRegister(await api.DocumentVatRegister(companyId, id)); }
            catch (ApiException ex) { report("Nie wczytano zakładki „Rejestr VAT”: " + ex.Message); }
            catch (NotSupportedException) { }
        }
        if (await Panels.Kpir(id, issued) is { } kpir) target.KpirPanel = kpir;
        if (await Panels.Revenue(id, issued) is { } revenue) target.RevenuePanel = revenue;
    }

    public Task Reload() => editor is { IsNew: false } e ? OpenId(e.Response!.Id) : Task.CompletedTask;

    public Task Save() => run(async () =>
    {
        if (editor is null || !CanEdit) return;
        var data = editor.Data();
        var id = editor.Response?.Id;
        var request = editor.IsNew ? new DocumentWriteRequest(data, OperationId: editor.OperationId) : new DocumentWriteRequest(data, editor.Response!.RowVersion);
        if (await DocumentQuestions.Ask(x => api.SaveDocument(companyId, id, request with { Agreement = x }), Confirm) is not { } saved)
        {
            report("Nie zapisano dokumentu — zmiany zostały w formularzu.");
            return;
        }
        editor = Edit(new DocumentEditor(choices!, saved));
        pdf = null;
        report("Zapisano dokument i historię zmian" + (saved.Data.Header.InternalNumber is { } n ? $". Numer ewidencyjny: {n}." : ".") + string.Concat((saved.Messages ?? []).Select(x => " " + x)));
        await ReadRows(0);
        ChangedAll();
        await LoadPanels(editor, saved.Id);
    });

    public Task Delete() => run(async () =>
    {
        if (editor is not { IsNew: false } e || !CanDelete) return;
        await api.DeleteDocument(companyId, e.Response!.Id, e.Response.RowVersion);
        editor = null; confirmDelete = false;
        report("Usunięto dokument. Historia zmian została zachowana.");
        await ReadRows(0);
    });

    public void Close()
    {
        var edited = editor?.Response?.Id;
        editor = null; confirmDelete = false; ChangedAll(); PdfTargetChanged();
        // Ewidencję zmienioną na zakładkach formularza widać od razu na liście i w szczegółach.
        if (edited is { } id && Rows.Any(r => r.Id == id)) Closing = RefreshDocument(id);
    }
    public Task Closing { get; private set; } = Task.CompletedTask;

    // ADR-052: jawne zapisanie pozycji w kartotece towarów i usług (nazwa, jednostka, stawka, kategoria VAT);
    // pozycja dostaje powiązanie z nowym towarem. Dokument trzeba potem zapisać zwykłym „Zapisz”.
    public Task SaveLineAsProduct(LineRow line) => !CanEdit || !line.CanSaveAsProduct ? Task.CompletedTask : run(async () =>
    {
        string? Id(Choice choice) => choice.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string?>
        {
            ["Name"] = line.Name.Trim(),
            ["Unit"] = DocumentText.Text(line.Unit),
            ["VatRateId"] = Id(line.VatRate),
            ["VatCategoryId"] = Id(line.VatCategory),
            ["IsActive"] = "true"
        };
        var saved = await api.SaveDocumentDictionaryRow(companyId, "Products", null, new DocumentDictionaryWriteRequest(values, OperationId: Guid.NewGuid()));
        line.ProductId = saved.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        report($"Zapisano „{line.Name.Trim()}” w kartotece towarów i usług (nr {saved.Id}). Zapisz dokument, żeby zachować powiązanie pozycji.");
    });

    // ADR-065: wizualizacja PDF — na liście wskazany dokument, w formularzu otwarty (zapisany) dokument. Przycisk jest aktywny,
    // gdy serwer potwierdzi: oryginał z KSeF albo komplet danych FA(3) w tabelach dokumentu; dymek podaje braki. Sprawdzenie
    // rusza chwilę po zmianie wiersza (przewijanie strzałkami nie wysyła zapytania o każdy mijany wiersz).
    public static TimeSpan PdfCheckDelay { get; set; } = TimeSpan.FromMilliseconds(250);
    private DocumentPdfCheck? pdf;
    private CancellationTokenSource? pdfWait;
    public Task PdfChecking { get; private set; } = Task.CompletedTask;
    private int? PdfDocumentId => editor is null ? selected?.Id : editor.Response?.Id;
    public bool CanShowPdf => pdf is { Available: true } p && p.DocumentId == PdfDocumentId;
    public string PdfHint => PdfDocumentId is not { } id ? (editor is null ? "Wskaż dokument na liście." : "Zapisz dokument, żeby zobaczyć wizualizację.")
        : pdf is not { } p || p.DocumentId != id ? "Sprawdzanie danych dokumentu…"
        : p.Available ? (p.Source == DocumentPdfSources.Ksef ? "Wizualizacja oryginału faktury z KSeF."
            : p.KsefNumber is null ? "Wizualizacja z danych dokumentu (wzór FA(3)), znak wodny „WERSJA ROBOCZA”."
            : "Wizualizacja z danych dokumentu (wzór FA(3)) z numerem KSeF, bez kodu QR, znak wodny „KOPIA — NIE ORYGINAŁ Z KSeF” — brak oryginału z KSeF w skrzynce.")
        : "Brak danych wymaganych przez wzór FA(3):" + Environment.NewLine +
          string.Join(Environment.NewLine, p.Problems.Take(8).Select(x => "• " + x)) + (p.Problems.Length > 8 ? $"{Environment.NewLine}… i {p.Problems.Length - 8} więcej" : "");

    private void PdfTargetChanged()
    {
        pdfWait?.Cancel();
        Changed(nameof(CanShowPdf)); Changed(nameof(PdfHint));
        if (PdfDocumentId is not { } id || pdf?.DocumentId == id) return;
        var wait = pdfWait = new CancellationTokenSource();
        PdfChecking = CheckPdf(id, wait.Token);
    }

    private async Task CheckPdf(int id, CancellationToken token)
    {
        DocumentPdfCheck result;
        try
        {
            await Task.Delay(PdfCheckDelay, token);
            result = await api.DocumentPdfCheck(companyId, id);
        }
        // Stabilizacja 2 (przegląd §3.1 A9): anulowanie (inny dokument) ≠ przekroczony czas żądania (TaskCanceledException
        // bez anulowania tokenu) — po przekroczeniu czasu przycisk dostaje opis zamiast stałego „sprawdzania”.
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (NotSupportedException) { return; }
        catch (ApiException ex) { result = new(id, false, null, null, [ex.Message]); }
        catch (HttpRequestException) { result = new(id, false, null, null, ["Brak połączenia z serwerem."]); }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        { result = new(id, false, null, null, ["Serwer nie odpowiedział w oczekiwanym czasie. Wybierz dokument ponownie, żeby sprawdzić jeszcze raz."]); }
        catch (System.Text.Json.JsonException) { result = new(id, false, null, null, ["Serwer zwrócił nieczytelną odpowiedź."]); }
        if (token.IsCancellationRequested || PdfDocumentId != id) return;
        pdf = result;
        Changed(nameof(CanShowPdf)); Changed(nameof(PdfHint));
    }

    // Plik w katalogu tymczasowym tego uruchomienia (DocumentTempFiles), otwierany domyślnym programem PDF. O wizualizacji
    // oryginału z KSeF informuje komunikat (nazwa pliku to wtedy numer KSeF). Formularz ze zmianami — wersja zapisana.
    public Task ShowPdf(Func<string, Task> open) => PdfDocumentId is not { } id || !CanShowPdf ? Task.CompletedTask : run(async () =>
    {
        var dirty = editor?.IsDirty == true;
        var file = await api.DocumentPdf(companyId, id);
        var ksef = file.Source == DocumentPdfSources.Ksef;
        var name = ksef && pdf?.KsefNumber is { } k ? k : editor?.Response?.Data.Header.Number ?? selected?.Number ?? $"dokument-{id}";
        await open(await DocumentTempFiles.Write(name, file.Content));
        report((ksef ? "Wizualizacja oryginału faktury z KSeF" + (pdf?.KsefNumber is { } n ? $" ({n})." : ".")
                : pdf?.KsefNumber is { } d ? $"Kopia z danych dokumentu (wzór FA(3), numer KSeF {d}, bez kodu QR) — nie oryginał z KSeF, którego nie ma w skrzynce."
                : "Wersja robocza z danych dokumentu (wzór FA(3), bez numeru KSeF i kodu QR).") +
            (dirty ? " Niezapisane zmiany formularza nie są w niej uwzględnione." : ""));
    });

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
