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
public sealed partial class DocumentsViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, bool canSearchContractors,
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
                _ = RestoreMarked();
                return;
            }
            Select(value);
        }
    }
    // ADR-092 §4.7: zaznaczone wiersze (RowSelection). Jeden — szczegóły dokumentu; kilka — panel „Przypisz kategorie”, a operacje
    // jednego dokumentu są niedostępne.
    private IReadOnlyList<object> marked = [];
    public IReadOnlyList<object> Marked
    {
        get => marked;
        set
        {
            if (replacing) return;
            var rows = (value ?? []).OfType<DocumentListItem>().ToArray();
            if (rows.Length <= 1 && !IsMany)
            {
                if (rows.FirstOrDefault()?.Id != selected?.Id) Selected = rows.FirstOrDefault();
                return;
            }
            if (selected is not null && HasDetailsDraft)
            {
                Discard?.Invoke(() => { DropDetailsDraft(); Mark(rows.Select(x => x.Id)); });
                _ = RestoreMarked();
                return;
            }
            Mark(rows.Select(x => x.Id));
        }
    }
    public bool IsMany => marked.Count > 1;
    public bool IsOne => !IsMany;
    // Nowa lista to nowy obiekt — tabela zaznacza wiersze ponownie także wtedy, gdy podmieniono tylko ich treść.
    private void ShowMarked(IReadOnlyList<object> rows) { marked = rows; MarkedChanged(); }
    private void MarkedChanged() { KeepPanel(); Changed(nameof(Marked)); Changed(nameof(IsMany)); Changed(nameof(IsOne)); ChangedPanel(); }
    // Pytanie o niezapisaną wartość wstrzymuje zmianę zaznaczenia: tabela dostaje z powrotem poprzednie wiersze, ale dopiero po obsłudze
    // kliknięcia. Gdy w międzyczasie zaznaczenie się zmieniło (użytkownik porzucił wartość), spóźnione przywrócenie go nie nadpisuje.
    private async Task RestoreMarked()
    {
        var shown = marked;
        await Task.Yield();
        if (!ReferenceEquals(Interlocked.CompareExchange(ref marked, [.. shown], shown), shown)) return;
        Changed(nameof(Selected));
        MarkedChanged();
    }
    private void Mark(IEnumerable<int> ids)
    {
        var wanted = ids.ToHashSet();
        var rows = Rows.Where(x => wanted.Contains(x.Id)).ToArray();
        if (rows.Length <= 1) { Select(rows.FirstOrDefault()); return; }
        // Bez pustego zaznaczenia po drodze: tabela straciłaby wiersz, od którego liczy się Shift.
        Select(null, rows);
        Assignment.Show(rows);
    }

    // Ctrl+A: wszystkie dokumenty listy z bieżącymi filtrami, także jeszcze niewczytane.
    public const int MarkLimit = 5000;
    public Task MarkAll() => run(async () =>
    {
        while (hasMore && Rows.Count < MarkLimit) await ReadRows(Rows.Count);
        if (HasDetailsDraft) { report("Najpierw dokończ albo porzuć niezapisaną wartość w szczegółach dokumentu."); return; }
        Mark(Rows.Select(x => x.Id));
        report(hasMore ? $"Zaznaczono pierwsze {DocumentAssignmentViewModel.Documents(Rows.Count)} — więcej naraz się nie da. Zawęź listę filtrem albo miesiącem." : $"Zaznaczono: {DocumentAssignmentViewModel.Documents(Rows.Count)}.");
    });

    private void Saved(DocumentListItem fresh) { if (Rows.FirstOrDefault(r => r.Id == fresh.Id) is { } old) Replace(old, fresh); }
    private DocumentAssignmentViewModel? assignment;
    public DocumentAssignmentViewModel Assignment => assignment ??= new(api, companyId, CanEdit, (column, side) => Cells.Active(column, side), run, report,
        text => Confirm?.Invoke(text) ?? Task.FromResult(false), () => cells?.HasSaving == true)
    {
        Saved = Saved,
        Finished = (entries, skipped) =>
        {
            Remember(entries);
            if (skipped.Length > 0) Mark(skipped);
            CountMonths();
        }
    };
    // §4.7 B: „Uzupełnij z kartoteki” dla jednego albo wielu zaznaczonych; panel zajmuje miejsce szczegółów do zmiany zaznaczenia.
    private DocumentCatalogViewModel? catalog;
    // Panel otwarty w miejscu szczegółów poleceniem z kolumny operacji (kartoteka, kursy albo wysyłka do KSeF).
    private INotifyPropertyChanged? panel;
    public DocumentCatalogViewModel Catalog => catalog ??= new(api, companyId, CanEdit, run, report, text => Confirm?.Invoke(text) ?? Task.FromResult(false), () => cells?.HasSaving == true)
    {
        Saved = Saved,
        Finished = (entries, _) =>
        {
            Remember(entries);
            if (selected is { } shown) CatalogRefreshing = Details.Refresh(shown.Id);
            CountMonths();
        }
    };
    // ADR-095 §3.9: „Uzupełnij kurs” w tym samym miejscu.
    private DocumentRatesViewModel? rates;
    public DocumentRatesViewModel Rates => rates ??= new(api, companyId, CanEdit, run, report, text => Confirm?.Invoke(text) ?? Task.FromResult(false), () => cells?.HasSaving == true)
    {
        Saved = Saved,
        Finished = (entries, _) =>
        {
            Remember(entries);
            if (selected is { } shown) CatalogRefreshing = Details.Refresh(shown.Id);
            CountMonths();
        }
    };
    // ADR-099 §4: „Wyślij do KSeF…” w tym samym miejscu; tylko w firmie z włączoną wysyłką.
    private KsefSendViewModel? ksefSend;
    public KsefSendViewModel KsefSend => ksefSend ??= new(api, companyId, CanEdit, run, report, text => Confirm?.Invoke(text) ?? Task.FromResult(false))
    {
        Closed = () => IsClosed(),
        SessionLost = SessionLost,
        Refreshed = async ids =>
        {
            await RefreshRows(ids);
            if (selected is { } shown && ids.Contains(shown.Id)) await Details.Refresh(shown.Id);
        }
    };
    public Func<bool> IsClosed { get; set; } = () => false;
    public Action? SessionLost { get; init; }
    public bool HasKsefSending => CanEdit && choices?.Lookups.KsefSending == true;
    public bool CanSendToKsef => HasKsefSending && marked.OfType<DocumentListItem>().Any(x => x.Direction == VatRegisterSides.Sale);
    public string KsefSendHint => CanSendToKsef ? "Sprawdza zaznaczone faktury sprzedaży i — po potwierdzeniu — wysyła je do KSeF. Pokazuje też stan wysyłki i UPO."
        : "Zaznacz co najmniej jedną fakturę sprzedaży.";
    public Task CatalogRefreshing { get; private set; } = Task.CompletedTask;
    public bool IsCatalog => panel is DocumentCatalogViewModel;
    public bool IsRates => panel is DocumentRatesViewModel;
    public bool IsKsefSend => panel is KsefSendViewModel;
    public bool ShowsDetails => IsOne && panel is null;
    public bool ShowsAssignment => IsMany && panel is null;
    public string PanelLabel => IsCatalog ? DocumentCatalogViewModel.TabLabel : IsRates ? DocumentRatesViewModel.TabLabel : IsKsefSend ? KsefSendViewModel.TabLabel : IsMany ? DocumentAssignmentViewModel.TabLabel : Details.TabLabel;
    public bool CanFillFromCatalog => CanEdit && marked.Count > 0;
    public Task FillFromCatalog()
    {
        if (!CanFillFromCatalog) return Task.CompletedTask;
        if (HasDetailsDraft) { Discard?.Invoke(() => { DropDetailsDraft(); _ = FillFromCatalog(); }); return Task.CompletedTask; }
        Catalog.Show(marked.OfType<DocumentListItem>());
        ShowPanel(Catalog);
        return Catalog.Load();
    }
    public Task FillRates()
    {
        if (!CanFillFromCatalog) return Task.CompletedTask;
        if (HasDetailsDraft) { Discard?.Invoke(() => { DropDetailsDraft(); _ = FillRates(); }); return Task.CompletedTask; }
        Rates.Show(marked.OfType<DocumentListItem>());
        ShowPanel(Rates);
        return Rates.Load();
    }
    public Task SendToKsef()
    {
        if (!CanSendToKsef) return Task.CompletedTask;
        if (HasDetailsDraft) { Discard?.Invoke(() => { DropDetailsDraft(); _ = SendToKsef(); }); return Task.CompletedTask; }
        KsefSend.Show(marked.OfType<DocumentListItem>());
        ShowPanel(KsefSend);
        return KsefSend.Load();
    }
    public void ClosePanel() => ShowPanel(null);
    private void ShowPanel(INotifyPropertyChanged? open)
    {
        if (panel == open) return;
        panel = open;
        ChangedPanel();
    }
    private void ChangedPanel() { foreach (var name in new[] { nameof(IsCatalog), nameof(IsRates), nameof(IsKsefSend), nameof(ShowsDetails), nameof(ShowsAssignment), nameof(CanFillFromCatalog), nameof(CanSendToKsef) }) Changed(name); }
    // Otwarty panel dotyczy konkretnych dokumentów: te same tylko się odświeżają, inne go zamykają.
    private void KeepPanel()
    {
        if (panel is not { } open) return;
        var rows = marked.OfType<DocumentListItem>().ToArray();
        var shown = open is KsefSendViewModel send ? send.Rows : ((DocumentBatchViewModel)open).Rows;
        if (!rows.Select(x => x.Id).ToHashSet().SetEquals(shown.Select(x => x.Id))) { panel = null; return; }
        if (IsKsefSend) KsefSend.Show(rows); else if (IsRates) Rates.Show(rows); else Catalog.Show(rows);
    }

    public bool CanAssign => CanEdit && IsMany;
    public string AssignHint => IsMany ? "Kategoria VAT, rejestr i kategoria księgowa dla wszystkich zaznaczonych dokumentów."
        : "Zaznacz co najmniej dwa dokumenty: Shift+strzałki, Ctrl+kliknięcie albo Ctrl+A (wszystkie z listy).";
    public void Assign() { if (!CanAssign) return; ShowPanel(null); Assignment.Focus(); }

    private void Select(DocumentListItem? value, DocumentListItem[]? many = null)
    {
        selected = value; confirmDelete = false;
        ShowMarked(many ?? (value is null ? [] : [value]));
        Changed(nameof(CanAssign)); Changed(nameof(AssignHint));
        Changed(nameof(Selected)); Changed(nameof(CanOpen)); Changed(nameof(ConfirmDelete));
        Details.Show(value);
        PdfTargetChanged();
    }
    private bool replacing;
    // Pytanie o porzucenie zmian przed działaniem — podaje okno (MainViewModel.RequestDiscard).
    public Action<Action>? Discard { get; init; }
    public bool HasDetailsDraft => details?.HasDraft == true;
    private void DropDetailsDraft() => details?.DropDraft();

    // ADR-092 §3.2: szczegóły zaznaczonego dokumentu pod listą.
    private DocumentDetailsViewModel? details;
    public DocumentDetailsViewModel Details => details ??= new(api, companyId, CanEdit, () => choices, run, report, RefreshDocument,
        new(LineSort ?? (() => []), LineFilters ?? (() => []), OwnLines), new(SummarySort ?? (() => []), SummaryFilters ?? (() => [])))
    {
        Writer = () => Cells,
        Confirm = text => Confirm?.Invoke(text) ?? Task.FromResult(false),
        Current = id => Rows.FirstOrDefault(r => r.Id == id),
        AdvanceTable = AdvanceTable
    };
    public Func<TableSort[]>? SummarySort { get; init; }
    public Func<TableFilter[]>? SummaryFilters { get; init; }
    public TableArrangement AdvanceTable { get; init; } = TableArrangement.None;
    public Task WriteDetail(DocumentDetailRow row, string column, string? text, CellChoice? choice, bool toMarked = false) => Details.Write(row, column, text, choice, toMarked);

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
        var wasMarked = marked.Contains(old);
        replacing = true;
        try { TableRows.Replace(Rows, index, fresh); }
        finally { replacing = false; }
        if (wasMarked) ShowMarked([.. marked.Select(x => ReferenceEquals(x, old) ? fresh : x)]);
        if (wasMarked && IsMany) Assignment.Show(marked.OfType<DocumentListItem>());
        if (!wasSelected) return;
        selected = fresh;
        Changed(nameof(Selected));
        Details.Show(fresh);
    }

    // ADR-092 §3.4: liczba dokumentów „do uzupełnienia” w miesiącach pokazanego roku — w tle, bez blokowania pracy.
    private MonthCounter? months;
    private MonthCounter Months => months ??= new(() => Period, (from, to) => api.DocumentMonths(companyId, new(Period.Value.DateKind, from, to)), () => Changed(nameof(MonthCounts)));
    public DocumentMonthCount[] MonthCounts => Months.Items;
    public Task MonthCounting => Months.Counting;
    private void CountMonths() { if (HasPeriod) Months.Count(); }

    // ADR-092 §4.6: „Cofnij” — ostatnie zmiany z komórek, od najnowszej.
    private const int UndoLimit = 50;
    // Operacja na wielu dokumentach (§4.7) to jeden wpis — cofa się w całości.
    private readonly List<DocumentUndoEntry[]> undo = [];
    private bool undoing;
    public bool CanUndo => undo.Count > 0 && !undoing;
    public string? UndoHint => undo.Count == 0 ? "Cofa zmiany zrobione w tabelach tego ekranu." : undo[^1] is [var last] ? $"Cofnie ostatnią zmianę dokumentu {last.Number ?? $"nr {last.DocumentId}"}."
        : $"Cofnie ostatnią operację: {DocumentAssignmentViewModel.Documents(undo[^1].Length)}.";
    private void Remember(DocumentUndoEntry[] entries)
    {
        if (entries.Length == 0) return;
        undo.Add(entries);
        if (undo.Count > UndoLimit) undo.RemoveAt(0);
        Changed(nameof(CanUndo)); Changed(nameof(UndoHint));
    }
    public async Task Undo()
    {
        if (!CanUndo) return;
        var entries = undo[^1];
        undoing = true; Changed(nameof(CanUndo));
        try
        {
            if (entries is not [var entry]) await run(() => UndoMany(entries));
            else if (await Cells.Undo(entry, () => Rows.FirstOrDefault(r => r.Id == entry.DocumentId))) undo.Remove(entries);
        }
        finally { undoing = false; Changed(nameof(CanUndo)); Changed(nameof(UndoHint)); }
    }

    // Cofnięcie całej operacji: dokument po dokumencie, z jednym pytaniem o skutki. Dokument zmieniony później przez kogoś zostaje bez
    // zmian; te, o których serwer nie odpowiedział albo na które nie ma zgody, można cofnąć ponownie (ten sam klucz operacji).
    private async Task UndoMany(DocumentUndoEntry[] entries)
    {
        List<DocumentUndoEntry> again = [];
        List<(DocumentUndoEntry Entry, DocumentConfirmation Question)> asked = [];
        List<string> refused = [];
        var done = 0;
        var left = new Queue<(DocumentUndoEntry Entry, string? Agreement)>(entries.Select(x => (x, (string?)null)));
        try
        {
            while (left.Count > 0 || asked.Count > 0)
            {
                if (left.Count == 0)
                {
                    var messages = asked.SelectMany(x => x.Question.Questions).Select(x => x.Message).Distinct().ToArray();
                    if (await (Confirm?.Invoke(string.Join(Environment.NewLine + Environment.NewLine, [$"Cofnięcie zmieni jeszcze: {DocumentAssignmentViewModel.Documents(asked.Count)}.", .. messages.Take(8)])) ?? Task.FromResult(false)))
                        foreach (var (entry, question) in asked) left.Enqueue((entry, question.Token));
                    else again.AddRange(asked.Select(x => x.Entry));
                    asked.Clear();
                    continue;
                }
                var part = left.Take(DocumentBatchRequest.MaxItems).ToArray();
                var results = (await api.BatchDocuments(companyId, new([.. part.Select(x => new DocumentBatchItem(x.Entry.DocumentId,
                    new(x.Entry.OperationId, x.Entry.Undo.Changes, x.Agreement, x.Entry.Undo.RestoreChangeId)))]))).ToDictionary(x => x.DocumentId);
                foreach (var (entry, _) in part)
                {
                    left.Dequeue();
                    switch (results.GetValueOrDefault(entry.DocumentId))
                    {
                        case { Saved: { } saved }:
                            done++;
                            if (Rows.FirstOrDefault(r => r.Id == entry.DocumentId) is { } old) Replace(old, saved.Item);
                            break;
                        case { Questions: { } question }: asked.Add((entry, question)); break;
                        case { } failure: refused.Add($"{entry.Number ?? $"nr {entry.DocumentId}"} — {failure.Message}"); break;
                        default: again.Add(entry); break;
                    }
                }
            }
            report($"Cofnięto: {DocumentAssignmentViewModel.Documents(done)}." + (refused.Count > 0 ? $" Bez zmian zostało: {refused.Count} ({string.Join("; ", refused.Take(3))}{(refused.Count > 3 ? "; …" : "")})." : "") +
                (again.Count > 0 ? $" Nie cofnięto: {DocumentAssignmentViewModel.Documents(again.Count)} — użyj „Cofnij” ponownie." : ""));
        }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error) || error is ApiException { StatusCode: >= 500 })
        {
            report($"Cofnięto na pewno: {DocumentAssignmentViewModel.Documents(done)}. O pozostałych serwer nie odpowiedział — użyj „Cofnij” ponownie, żeby dokończyć.");
        }
        finally
        {
            again.AddRange(asked.Select(x => x.Entry)); again.AddRange(left.Select(x => x.Entry));
            var place = undo.IndexOf(entries);
            if (place >= 0) { if (again.Count == 0) undo.RemoveAt(place); else undo[place] = [.. again]; }
            CountMonths();
        }
        if (selected is { } shown && entries.Any(x => x.DocumentId == shown.Id)) await Details.Refresh(shown.Id);
    }

    // ADR-092 §11.21: „Dokumenty kontrahenta” — wszystkie jego dokumenty, bez podziału na miesiące, od najnowszych.
    private Choice? contractor;
    public Choice? Contractor { get => contractor; init => contractor = value; }
    public bool HasContractor => contractor is not null;
    public bool HasPeriod => contractor is null && product is null;
    public string ContractorText => contractor is null ? "" : $"Kontrahent: {contractor.Label}  ✕";
    // §11.32: „Dokumenty towaru” — dokumenty, których pozycja jest powiązana z tym towarem; tak samo bez miesięcy.
    private Choice? product;
    public Choice? Product { get => product; init => product = value; }
    public bool HasProduct => product is not null;
    public string ProductText => product is null ? "" : $"Towar: {product.Label}  ✕";
    public Task ShowAllOwners()
    {
        if (HasPeriod) return Task.CompletedTask;
        contractor = null; product = null;
        Changed(nameof(Contractor)); Changed(nameof(HasContractor)); Changed(nameof(HasPeriod)); Changed(nameof(ContractorText));
        Changed(nameof(Product)); Changed(nameof(HasProduct)); Changed(nameof(ProductText));
        return Search();
    }

    // ADR-092 §4.5: tylko dokumenty „do uzupełnienia”.
    private bool onlyIncomplete;
    public bool OnlyIncomplete { get => onlyIncomplete; set { if (onlyIncomplete == value) return; onlyIncomplete = value; Changed(); _ = Search(); } }
    public DocumentEditor? Editor => editor;
    // ADR-092 §4.3–4.4: pytanie przed zapisem, który zmienia wysłany miesiąc albo ewidencję; bez okna — zapis nie dochodzi do skutku.
    public Func<string, Task<bool>>? Confirm { get; set; }
    // ADR-092 §11.24: pytanie z trzema odpowiedziami (luka w numeracji).
    public Func<string, string[], Task<int?>>? Choose { get; set; }
    // ADR-079 §13: sortowanie i autofiltr tabeli pozycji formularza (stan tabeli trzyma okno, jak dla innych tabel).
    public Func<TableSort[]>? LineSort { get; init; }
    public Func<TableFilter[]>? LineFilters { get; init; }
    // ADR-089 §12: kolumny pól własnych listy i pozycji (widoki tabel okna) oraz odświeżenie tych widoków przy wczytaniu ekranu.
    public Func<TableColumn[]>? OwnTable { get; init; }
    public Func<TableColumn[]>? OwnLines { get; init; }
    public Func<Task>? ReadViews { get; init; }
    private async Task<ProductDefaults?> LoadProduct(int id)
    {
        try { return await api.DocumentProduct(companyId, id); }
        catch (NotSupportedException) { return null; }
        catch (Exception error) when (error is ApiException or JsonException || CellWriteQueue.IsUnknownOutcome(error))
        {
            report("Nie odczytano wartości towaru z kartoteki — puste pola pozycji uzupełnij ręcznie.");
            return null;
        }
    }
    private Func<string?, CancellationToken, Task<IEnumerable<object>>>? productPopulator;
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> ProductPopulator => productPopulator ??= async (text, token) => await Cells.SearchProducts(text ?? "", token);
    private DocumentEditor Edit(DocumentEditor value)
    {
        value.UsePartyLoader(request => api.DocumentPartyViews(companyId, request with { DocumentId = value.Response?.Id }));
        if (CanSearchContractors) value.UseBankAccountLoader(id => api.Details(companyId, id, "bank-accounts", 0, 100));
        value.UseProducts(Cells.SearchProducts, LoadProduct);
        value.UseOwn(OwnTable?.Invoke() ?? [], OwnLines?.Invoke() ?? []);
        value.UseLineTable(LineSort ?? (() => []), LineFilters ?? (() => []));
        value.UseRegisters(registers);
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
    private readonly TableChunks<DocumentListItem> chunks = new(x => x.Id, x => x.RowVersion);
    public bool HasMore => hasMore;
    public bool IsShifted => chunks.Shifted;
    public Task<bool> IsCurrent() => chunks.IsCurrent(Rows);
    // ADR-079 §9 (uwaga właściciela 2026-12-12): liczba dokumentów — na pasku stanu okna, pod tabelą tylko brak wyników.
    public string Status => Rows.Count == 0 ? product is not null ? $"Brak dokumentów z towarem „{product.Label}”. Widać tu tylko dokumenty, których pozycja jest powiązana z kartoteką." : $"Brak dokumentów spełniających filtry ({Scope})." : "";
    private string Scope => contractor is null ? Period.Label : contractor.Label;
    private TableCountResponse? count;
    public string CountText => IsBrowsing ? TableCounts.Text("Dokumenty", count, Rows.Count, hasMore) : "";
    public string CountHint => IsBrowsing ? TableCounts.Hint("Dokumenty", product is not null ? $"z towarem {product.Label}" : contractor is null ? $"w okresie {Period.Label}" : $"kontrahenta {contractor.Label}", "szukanie, kierunek, rodzaj, autofiltr", count, hasMore) : "";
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
                OwnTable = OwnTable,
                DateKind = () => Period.Kind?.Code ?? TablePeriods.Issue,
                Choose = (text, answers) => Choose?.Invoke(text, answers) ?? Task.FromResult<int?>(null),
                UsesDefaults = (row, newLine) => started.Contains(row.Id) || IsOpenInvoice(row) && (newLine || row is { VatRegisterIds: null, TotalAmount: null }),
                AfterWrite = async id => { await Details.Refresh(id); CountMonths(); }
            };
            cells.StatesChanged += () => { Changed(nameof(CellStates)); Details.ChangedCellStates(); };
            cells.RowReplaced += (old, fresh) => { Replace(old, fresh); FinishStarted(fresh); };
            cells.Undoable += entry => Remember([entry]);
            cells.NumberOffered += (id, free) => NumberOffering = OfferNumber(id, free);
            cells.Renumbered += ids => Renumbering = RefreshRows(ids);
            return cells;
        }
    }
    // ADR-092 §11.24: o wolny numer program pyta raz przy każdym nowym dokumencie.
    private readonly HashSet<int> offered = [];
    public Task NumberOffering { get; private set; } = Task.CompletedTask;
    public Task Renumbering { get; private set; } = Task.CompletedTask;
    private async Task OfferNumber(int id, DocumentFreeNumber[] numbers)
    {
        if (!offered.Add(id)) return;
        foreach (var free in numbers)
            if (Rows.FirstOrDefault(x => x.Id == id) is { } row && await (Confirm?.Invoke(DocumentNumberQuestions.Offer(free)) ?? Task.FromResult(false)))
                await Cells.TakeNumber(row, free, () => Rows.FirstOrDefault(x => x.Id == id));
    }
    private async Task RefreshRows(int[] ids)
    {
        foreach (var id in ids)
        {
            if (Rows.All(x => x.Id != id)) continue;
            try { var fresh = await api.DocumentRow(companyId, id); if (Rows.FirstOrDefault(x => x.Id == id) is { } row) Replace(row, fresh); }
            catch (Exception error) when (error is ApiException || CellWriteQueue.IsUnknownOutcome(error)) { report("Numery zmieniły się — odśwież listę dokumentów."); return; }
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
    // toMarked — Ctrl+Enter: kategoria, rejestr albo opis dla wszystkich zaznaczonych, po sprawdzeniu skutków w panelu.
    public Task WriteCell(DocumentListItem row, string column, string? text, CellChoice? choice, bool toMarked = false)
    {
        if (!toMarked || !IsMany) return Cells.Write(row, column, text, choice, () => Rows.FirstOrDefault(r => r.Id == row.Id));
        if (OwnColumns.Is(column)) return FillOwn(row, column, text);
        if (column is not (DocumentFields.VatCategory or DocumentFields.AccountingCategory or DocumentFields.VatRegister or DocumentFields.Description))
        { report("Dla wielu dokumentów naraz ustawia się kategorię VAT, rejestr VAT, kategorię księgową, opis i pola własne. Pozostałe pola zmieniaj pojedynczo."); return Task.CompletedTask; }
        if (string.IsNullOrWhiteSpace(text) || text is not { } value) { report("Kategorię, rejestr i opis czyści się w pojedynczych dokumentach."); return Task.CompletedTask; }
        ShowPanel(null);
        return Assignment.Fill(column, DocumentAssignmentViewModel.Side(row), value);
    }
    // ADR-089 §12: pole własne dla wszystkich zaznaczonych; inną wartość zastępuje się tylko za zgodą.
    private async Task FillOwn(DocumentListItem edited, string column, string? text)
    {
        string? Seen(DocumentListItem x) => TableFilters.Canonical(TableCells.Cell(x, column));
        var rows = marked.OfType<DocumentListItem>().Where(x => Seen(x) != text).ToArray();
        var filled = rows.Where(x => x.Id != edited.Id && Seen(x) is not null).ToArray();
        if (filled.Length > 0 && !await (Confirm?.Invoke($"Inną wartość w tym polu ma już {filled.Length} z zaznaczonych dokumentów. Zastąpić? „Anuluj” zostawi je bez zmian i uzupełni tylko puste.") ?? Task.FromResult(false)))
            rows = [.. rows.Except(filled)];
        await Task.WhenAll(rows.Select(x => Cells.Write(x, column, text, null, () => Rows.FirstOrDefault(r => r.Id == x.Id))));
    }
    public void StopCellWrites() => cells?.Stop();

    public Task Load() => run(async () =>
    {
        if (ReadViews is { } read) await read();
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

    // Okno zamknięte albo z inną firmą — czekający odczyt listy przestaje czekać (LatestRead).
    public Func<bool>? Abandoned { get; init; }
    private LatestRead? latest;
    public Task Search() => (latest ??= new(run, () => JsonSerializer.Serialize(Request()), () => ReadRows(0), Abandoned)).Run();
    // Powrót z wpisu księgi albo ewidencji VAT: te same miesiące, filtry, wczytane wiersze i zaznaczenie, świeże dane.
    public async Task Returned()
    {
        var (count, ids) = (Rows.Count, marked.OfType<DocumentListItem>().Select(x => x.Id).ToArray());
        await run(async () =>
        {
            await ReadAgain(count);
            if (marked.Count != ids.Length) Mark(ids);
        });
    }
    private async Task ReadAgain(int count)
    {
        await ReadRows(0);
        while (hasMore && Rows.Count < count) await ReadRows(Rows.Count);
    }
    // Rezygnacja z wartości odrzuconych w komórkach i niezapisanych w szczegółach — lista zostaje w pamięci.
    public void DropPending() { DropDetailsDraft(); cells?.DropFailed(); }
    // Odsyłacz w komórce: „Tak” w kolumnach „W księdze” i „W ewidencji VAT”.
    public static Func<object, string, string?> CellLink { get; } = static (row, column) => row is not DocumentListItem d ? null
        : column == "InLedger" && d.InLedger == true ? "Pokaż wpis dokumentu w księdze"
        : column == "InVatRegister" && d.InVatRegister == true ? "Pokaż wiersz dokumentu w rejestrze VAT" : null;
    public Task LoadMore() => hasMore ? run(() => ReadRows(Rows.Count)) : Task.CompletedTask;

    // Kryteria listy (bez porcji) — także dla listy wartości autofiltru.
    public DocumentSearchRequest Request(TableFilter[]? others = null, bool forValues = false)
    {
        var columnFilters = forValues ? others : filters?.Invoke();
        var order = sort?.Invoke();
        return new(DocumentText.Text(searchText), kindFilter.Id, direction.Code, Period: HasPeriod ? Period.Value : null,
            Sort: order is { Length: > 0 } ? order : null, Filters: columnFilters is { Length: > 0 } ? columnFilters : null, OnlyIncomplete: onlyIncomplete, ContractorId: contractor?.Id, ProductId: product?.Id);
    }

    public Task<TableColumnValuesResponse> ColumnValues(string column, string? search, TableFilter[] others) =>
        api.DocumentColumnValues(companyId, new(Request(others, true), column, search));

    private async Task ReadRows(int start)
    {
        var request = Request();
        var key = JsonSerializer.Serialize(request);
        // Doczytujemy tylko do tej samej listy; po zmianie kryteriów — od początku.
        if (key != loadedKey || start != Rows.Count) start = 0;
        Task<DocumentListItem[]> Page(int offset, int limit) => api.SearchDocuments(companyId, request with { Offset = offset, Limit = limit });
        var next = chunks.Accept(await Page(TableChunks.Offset(start), Chunk + 1), start, Rows, Page);
        var kept = marked.OfType<DocumentListItem>().Select(x => x.Id).ToHashSet();
        replacing = start == 0;
        try
        {
            if (start == 0) { Rows.Clear(); selected = null; pdf = null; cells?.KeepFailed(); }
            foreach (var row in next) Rows.Add(row);
        }
        finally { replacing = false; }
        hasMore = chunks.More; loadedKey = key;
        if (start == 0)
        {
            // Zaznaczony dokument zostaje zaznaczony, jeśli nadal jest na liście.
            var still = Rows.Where(r => kept.Contains(r.Id)).ToArray();
            selected = still is [var one] ? one : null;
            ShowMarked(still);
            if (IsMany) Assignment.Show(still);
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

    // ADR-092 §11.19 (polecenie właściciela 2026-12-25: „nowy dokument chcę, żeby program dodawał nowy rekord w tabeli”): dokument powstaje od razu
    // jako wiersz na górze listy, a treść wpisuje się w jego komórkach. Formularz jest dodatkiem („Nowy w formularzu…”).
    public bool CanAddRow => CanEdit && choices is not null && editor is null;
    // Wiersz dodany albo wskazany — widok ustawia kursor w pierwszej pustej komórce.
    public event Action<DocumentListItem>? RowAdded;
    private DocumentWriteRequest? adding;
    public Task AddRow() => AddRow(NewKind());

    // ADR-092 §11.22–§11.23 (właściciel 2026-12-26): jeden „Nowy” — zaczyna od faktury sprzedaży z kursorem na rodzaju, więc zakup to zmiana FS na FZ.
    // Program uzupełnia to, co wynika z ustawień firmy, kontrahenta i dotychczasowych faktur; Enter prowadzi po polach, które musi wpisać użytkownik.
    public const string SaleNotice = "Nowy dokument: FS — faktura sprzedaży; zakup — wpisz FZ. Enter przechodzi do następnego pola, które trzeba wypełnić, resztę uzupełnia program.";
    private readonly HashSet<int> started = [];
    private bool Fills(int? kindId) => choices?.Lookups.Kinds.Any(x => x.Id == kindId && x is { Direction: "Sale" or "Purchase", InvoiceKind: "VAT" }) == true;
    // Faktura, której treść wpisuje użytkownik. Niedokończona nie ma jeszcze wartości brutto ani rejestru — także po ponownym uruchomieniu programu.
    private bool IsOpenInvoice(DocumentListItem row) => row.KsefNumber is null or "" && Fills(row.DocumentKindId);
    private void FinishStarted(DocumentListItem row) { if (row is { VatRegisterIds: not null, CounterpartyId: not null, ItemName.Length: > 0 } && !row.Gaps.Contains(DocumentGaps.AccountingCategory)) started.Remove(row.Id); }

    /// <summary>Następne pole do wpisania w nowym wierszu; <c>null</c> — zwykłe przejście jak w każdej tabeli. Pusta kolumna — wiersz właśnie dodany.</summary>
    public string? NextToFill(object row, string column, IReadOnlyCollection<string> visible)
    {
        if (row is not DocumentListItem shown || !started.Contains(shown.Id)) return null;
        if (column.Length == 0 && visible.Contains(DocumentFields.Kind)) return DocumentFields.Kind;
        var purchase = shown.Direction == "Purchase";
        bool Typed(string field) => field == column || CellStates.GetValueOrDefault(DocumentCellWriter.Key(shown, field)) is { Kind: "Saving" or "Saved" };
        var amount = shown.NetTotal is not null || shown.TotalAmount is not null || Typed(DocumentFields.NetTotal) || Typed(DocumentFields.TotalAmount);
        (string Field, bool Done)[] steps = [(DocumentFields.Kind, true), (DocumentFields.Counterparty, shown.CounterpartyId is not null || Typed(DocumentFields.Counterparty)),
            // Numer i datę faktury zakupu nadał dostawca, a rejestr i kategorię świadomie wybiera użytkownik.
            .. purchase ? new[] { (DocumentFields.Number, shown.Number is { Length: > 0 } || Typed(DocumentFields.Number)), (DocumentFields.IssueDate, shown.IssueDate is not null || Typed(DocumentFields.IssueDate)) } : [],
            (DocumentFields.ItemName, shown.ItemName is { Length: > 0 } || Typed(DocumentFields.ItemName)),
            (visible.Contains(DocumentFields.NetTotal) ? DocumentFields.NetTotal : DocumentFields.TotalAmount, amount),
            .. purchase ? new[] { (DocumentFields.VatRate, shown.VatRateIds is { Length: > 0 } || Typed(DocumentFields.VatRate)), (DocumentFields.VatRegister, shown.VatRegisterIds is not null || Typed(DocumentFields.VatRegister)),
                (DocumentFields.AccountingCategory, !shown.Gaps.Contains(DocumentGaps.AccountingCategory) || Typed(DocumentFields.AccountingCategory)) } : []];
        // Najpierw dalsze pola, potem pominięte wcześniej. Po ostatnim kursor zostaje w wierszu, żeby dalsze pisanie nie trafiło do innego dokumentu.
        var at = Array.FindIndex(steps, x => x.Field == column);
        return steps.Skip(at + 1).Concat(steps.Take(at + 1)).Where(x => !x.Done && visible.Contains(x.Field)).Select(x => x.Field).FirstOrDefault() ?? column;
    }

    private Task AddRow(int? kind)
    {
        if (!CanAddRow) return Task.CompletedTask;
        if (HasDetailsDraft) { Discard?.Invoke(() => { DropDetailsDraft(); _ = AddRow(kind); }); return Task.CompletedTask; }
        var fills = Fills(kind);
        // §11.32: pozycję nowego dokumentu wybiera użytkownik, więc towaru listy program nie wpisuje.
        var notice = (fills ? SaleNotice : AddedNotice) + (product is null ? "" : $" Lista pokazuje dokumenty z towarem „{product.Label}” — nowy zostanie na niej, gdy wskażesz ten towar w pozycji.");
        return run(async () =>
        {
            // Pusty wiersz dodany wcześniej wystarczy — kolejne kliknięcia nie mnożą pustych dokumentów.
            if (Rows.FirstOrDefault(x => IsBlank(contractor is null || x.CounterpartyId != contractor.Id ? x : x with { CounterpartyId = null })) is { } blank && blank.DocumentKindId == kind) { Select(blank); report(notice); RowAdded?.Invoke(blank); return; }
            if (adding is null || adding.Data.Header.DocumentKindId != kind)
            {
                var draft = new DocumentEditor(choices!, null, kind);
                draft.StartWithOwnCompany();
                if (contractor is { Id: > 0 } counterparty && draft.PicksCounterparty) draft.SetCounterparty(counterparty.Id, counterparty.Label);
                adding = new DocumentWriteRequest(draft.Data(), OperationId: draft.OperationId) { Defaults = fills };
            }
            // Po utracie odpowiedzi następne kliknięcie ponawia to samo żądanie (ten sam klucz), więc nie powstanie drugi dokument.
            DocumentResponse saved;
            try { saved = await api.SaveDocument(companyId, null, adding); }
            catch (ApiException error) when (error.StatusCode < 500) { adding = null; throw; }
            var row = await api.DocumentRow(companyId, saved.Id);
            adding = null;
            if (fills) started.Add(row.Id);
            replacing = true;
            try { if (Rows.All(x => x.Id != row.Id)) Rows.Insert(0, row); }
            finally { replacing = false; }
            if (count is { } known) count = new(known.Matching + 1, known.Total + 1);
            Changed(nameof(Status)); Changed(nameof(CountText)); Changed(nameof(CountHint));
            Select(Rows.First(x => x.Id == row.Id));
            report(notice);
            RowAdded?.Invoke(selected!);
            CountMonths();
            if (await OwnCompanyNotice() is { Length: > 0 } missing) report(missing + " " + notice);
        });
    }
    public const string AddedNotice = "Nowy dokument jest pierwszym wierszem tabeli. Wpisuj wartości w komórkach: Tab — następne pole, strzałki — dowolne. Każda wartość zapisuje się od razu.";
    // W nowym wierszu numer, daty i miejsce wpisał program, więc nie znaczą, że użytkownik coś już wprowadził.
    private bool IsBlank(DocumentListItem x) => IsEmpty(started.Contains(x.Id) ? x with { Number = null, IssueDate = null, SaleDate = null } : x);
    private static bool IsEmpty(DocumentListItem x) => x is
    {
        Number: null or "", KsefNumber: null or "", IssueDate: null, SaleDate: null, ReceivedDate: null, CounterpartyId: null, TotalAmount: null, NetTotal: null,
        VatTotal: null, LineCount: null or 0, Description: null or "", Notes: null or "", Attention: null or "", VatRegisterIds: null, VatCategoryIds: null, PaymentDueDate: null, PaidDate: null, PaymentMethodCode: null
    };
    // Rodzaj nowego dokumentu: z filtru rodzaju, a bez niego faktura sprzedaży (zakupu, gdy lista pokazuje sam zakup). Użytkownik zmienia go
    // w pierwszej komórce wiersza (właściciel 2026-12-26: „Domyślnie niech wchodzi sprzedaż, ale kursor zostaje na FS i może zmienić na FZ”).
    private int? NewKind()
    {
        var active = choices!.Lookups.Kinds.Where(x => x.IsActive && (direction.Code is null || x.Direction == direction.Code)).ToArray();
        return kindFilter.Id
            ?? active.OrderBy(x => x.InvoiceKind == "VAT" ? 0 : 1).ThenBy(x => x.Direction == "Sale" ? 0 : x.Direction == "Purchase" ? 1 : 2).ThenBy(x => x.Id).FirstOrDefault()?.Id
            ?? choices.Lookups.Kinds.FirstOrDefault(x => x.IsActive)?.Id;
    }

    // Usunięcie zaznaczonych dokumentów z listy (kilka — DocumentsViewModel.Removal); jednego pustego wiersza — bez pytania.
    public bool CanRemove => CanEdit && editor is null && (selected is not null || IsMany);
    public const string RemovalRules = "Dokument z ewidencji program usuwa razem z jej wpisami, po jednym pytaniu. Dokument z importu można potem pobrać ponownie. Nie usuwa się tylko sprzedaży wystawionej w VATowcu, która jest w KSeF albo w wysłanym JPK — taką fakturę koryguje się do zera.";
    public string RemoveHint => (IsMany ? $"Usuwa zaznaczone: {DocumentBatchViewModel.Documents(marked.Count)}." : "Usuwa zaznaczony dokument. Kilka naraz: Shift+strzałki, Ctrl+kliknięcie albo Ctrl+A (wszystkie z listy).") +
        " Historia zmian zostaje. " + RemovalRules;
    public Task Remove() => IsMany ? RemoveMarked() : run(async () =>
    {
        if (!CanRemove || selected is not { } row) return;
        if (!await Removed(row.Id, row.RowVersion, !IsBlank(row))) return;
        DropDetailsDraft();
        report("Usunięto dokument. Historia zmian została zachowana.");
        await ReadRows(0);
    });

    // §11.24: jedno pytanie o dokument i jego wpisy w ewidencjach, a przy serii z kontrolą ciągłości — co zrobić z numerem.
    private async Task<bool> Removed(int id, string rowVersion, bool ask)
    {
        if (await DocumentNumberQuestions.Ask(async agreement => { await api.DeleteDocument(companyId, id, rowVersion, agreement, ask); return ""; }, Confirm, Choose) is not null) return true;
        report("Nie usunięto dokumentu — nic się nie zmieniło.");
        return false;
    }

    public void New()
    {
        if (choices is null || !CanEdit) return;
        var kind = NewKind();
        editor = Edit(new DocumentEditor(choices, null, kind));
        editor.StartWithOwnCompany();
        editor.IsSimple = SimpleForm?.Invoke() == true;
        ChangedAll();
        PdfTargetChanged();
        OwnCompanyChecking = CheckOwnCompany(editor);
        Started?.Invoke();
    }

    // ADR-092 §11.18: prosty formularz (jedna strona) albo wszystkie pola (zakładki) — ten sam szkic; wybór pamięta okno dla nowych dokumentów.
    public Func<bool>? SimpleForm { get; init; }
    public Action<bool>? SimpleFormChosen { get; init; }
    public bool IsSimpleForm => editor?.IsSimple == true;
    // Listy wyboru kontrahentów (strony, rachunki) są tylko w pełnym formularzu.
    public bool SearchesLists => CanSearchContractors && !IsSimpleForm;
    public void SwitchForm()
    {
        if (editor is null) return;
        editor.IsSimple = !editor.IsSimple;
        if (editor.IsNew) SimpleFormChosen?.Invoke(editor.IsSimple);
        ChangedAll();
    }
    // Zaczęto nowy dokument — widok ustawia kursor w pierwszym polu do wpisania.
    public event Action? Started;

    // Kontrahenta w formularzu wybiera się jednym polem; nieznanego zakłada karta otwarta w miejscu dokumentu.
    private Func<string?, CancellationToken, Task<IEnumerable<object>>>? contractorPopulator;
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> ContractorPopulator => contractorPopulator ??= async (text, token) =>
    {
        try { return await Cells.SearchContractors(text ?? "", token); }
        catch (Exception error) when (!token.IsCancellationRequested && (error is ApiException || CellWriteQueue.IsUnknownOutcome(error)))
        {
            report("Nie wyszukano kontrahentów: " + (error is ApiException refused ? refused.Message : "brak odpowiedzi serwera."));
            return [];
        }
    };
    public Action<string>? CreateContractor { get; init; }
    public bool CanCreateContractor => CanEdit && canEditContractors && CreateContractor is not null;
    public void NewContractor() { if (CanCreateContractor && editor is { PicksCounterparty: true } e) CreateContractor!(e.IsCounterpartyPending ? e.CounterpartyText.Trim() : ""); }
    internal void ContractorCreated(int id, string name) => editor?.SetCounterparty(id, name);

    // ADR-092 §11.12: „Kopiuj dokument” — z listy zaznaczony, z formularza — zapisana wersja otwartego (formularz ze zmianami najpierw się zapisuje).
    public bool CanCopy => CanEdit && choices is not null && (editor is null ? selected is not null : editor is { IsNew: false, IsDirty: false });
    public string CopyHint => editor is { IsDirty: true } ? "Najpierw zapisz zmiany dokumentu." : "Nowy dokument z treścią tego dokumentu — zmień numer, daty i kwoty, potem zapisz.";
    public Task Copy() => run(async () =>
    {
        if (!CanCopy) return;
        var source = editor?.Response ?? await api.Document(companyId, selected!.Id);
        editor = Edit(DocumentEditor.Copy(choices!, source));
        confirmDelete = false;
        ChangedAll();
        pdf = null; PdfTargetChanged();
        OwnCompanyChecking = CheckOwnCompany(editor);
        report(editor.CopyNotice);
    });

    // Polecenie właściciela 2026-12-14: przy dodawaniu dokumentu — informacja o niepełnych danych własnej firmy
    // (kontrahent 0, dane na dziś z kartoteki). Nieudane sprawdzenie nie przeszkadza w pracy z dokumentem.
    public Task OwnCompanyChecking { get; private set; } = Task.CompletedTask;
    private async Task<string> OwnCompanyNotice()
    {
        try
        {
            var views = await api.DocumentPartyViews(companyId, new DocumentPartyViewsRequest([OwnCompanyData.ContractorId]));
            return OwnCompanyData.Notice(OwnCompanyData.Missing(views?.FirstOrDefault(x => x.ContractorId == OwnCompanyData.ContractorId)));
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or NotSupportedException or OperationCanceledException or TimeoutException or JsonException)
        {
            return "";
        }
    }
    private async Task CheckOwnCompany(DocumentEditor target)
    {
        var notice = await OwnCompanyNotice();
        if (notice.Length == 0 || !ReferenceEquals(editor, target)) return;
        target.CompanyDataNotice = notice;
        report(notice);
    }

    public Task Open() => selected is { } row ? OpenId(row.Id, OwnList) : Task.CompletedTask;

    // from — lista, po której chodzą „Poprzedni dokument” i „Następny dokument”; bez niej (np. z karty środka trwałego) tych operacji nie ma.
    public Task OpenId(int id, DocumentListSource? from = null)
    {
        navigation = from is null ? null : new(from);
        return run(() => ShowDocument(id));
    }

    private async Task ShowDocument(int id, bool simple = false)
    {
        if (choices is null) return;
        editor = Edit(new DocumentEditor(choices, await api.Document(companyId, id)));
        editor.IsSimple = simple;
        viewed = id;
        confirmDelete = false;
        var completed = CanEdit && editor.CompleteAmounts();
        ChangedAll();
        pdf = null; PdfTargetChanged();
        await LoadPanels(editor, id);
        if (completed) report("Dokument nie miał wszystkich kwot — program policzył je w formularzu. Zapisz dokument, żeby zostały.");
    }

    // ADR-092 §11.28: przejście do sąsiedniego dokumentu listy, z której otwarto formularz.
    private DocumentNavigation? navigation;
    private int? viewed; // ostatnio oglądany dokument — zaznacza go lista po zamknięciu formularza
    private bool moving;
    private DocumentListSource? ownList;
    private DocumentListSource OwnList => ownList ??= new(() => Rows.Select(x => (int?)x.Id), SelectViewed, () => hasMore, LoadMore);
    public bool HasNavigation => navigation is not null && editor is { IsNew: false };
    public bool CanGoPrevious => !moving && HasNavigation && navigation!.HasPrevious(editor!.Response!.Id);
    public bool CanGoNext => !moving && HasNavigation && navigation!.HasNext(editor!.Response!.Id);
    public event Action? Moved;
    public const string UnsavedQuestion = "Dokument ma niezapisane zmiany. Co z nimi zrobić przed przejściem do innego dokumentu?";
    public const string ProposalQuestion = "Na zakładce ewidencji jest niezapisana propozycja wpisu. Zapisujesz ją na tej zakładce; przejście do innego dokumentu ją porzuci.";
    public static readonly string[] UnsavedAnswers = ["Zapisz i przejdź", "Odrzuć zmiany i przejdź"];
    public Task Previous() => CanGoPrevious ? Move(id => Task.FromResult(navigation!.Previous(id))) : Task.CompletedTask;
    public Task Next() => CanGoNext ? Move(id => navigation!.Next(id)) : Task.CompletedTask;

    private async Task Move(Func<int, Task<int?>> neighbor)
    {
        moving = true; ChangedNavigation();
        try
        {
            var from = editor!.Response!.Id;
            var skipped = 0;
            var asked = false;
            while (await neighbor(from) is { } id)
            {
                if (!asked && !await LeaveEdited()) return;
                asked = true;
                var gone = false;
                await run(async () =>
                {
                    try { await ShowDocument(id, IsSimpleForm); }
                    catch (ApiException error) when (error.StatusCode == 404) { gone = true; }
                });
                if (!gone)
                {
                    Moved?.Invoke();
                    if (skipped > 0 && editor?.Response?.Id == id) report(skipped == 1 ? "Pominięto dokument, którego już nie ma." : $"Pominięto dokumenty, których już nie ma: {skipped}.");
                    return;
                }
                navigation!.Forget(id);
                skipped++;
            }
            if (skipped > 0 || !navigation!.HasNext(from)) report("Na liście nie ma dalszych dokumentów.");
        }
        finally { moving = false; ChangedNavigation(); }
    }

    // Niezapisane zmiany: zapis, odrzucenie albo rezygnacja z przejścia. false — formularz zostaje na tym dokumencie, z wpisaną treścią.
    private async Task<bool> LeaveEdited()
    {
        if (editor is not { } open) return false;
        var proposal = open.HasProposal;
        if (!IsDirty) return !proposal || Choose is not null && await Choose(ProposalQuestion, ["Porzuć propozycję i przejdź"]) is 0;
        var answers = CanSave ? UnsavedAnswers : [UnsavedAnswers[1]];
        var text = UnsavedQuestion + (proposal ? Environment.NewLine + Environment.NewLine + ProposalQuestion : "");
        if (Choose is null || await Choose(text, answers) is not { } answer || !ReferenceEquals(editor, open)) return false;
        if (answers[answer] != UnsavedAnswers[0]) return true;
        var saved = false;
        await run(async () => saved = await SaveOpen());
        return saved;
    }

    private void ChangedNavigation() { foreach (var name in new[] { nameof(HasNavigation), nameof(CanGoPrevious), nameof(CanGoNext) }) Changed(name); }
    // Niezapisana wartość w szczegółach poprzedniego wiersza: zmiana zaznaczenia najpierw o nią pyta (Selected).
    private void SelectViewed(int id) { if (selected?.Id != id && Rows.FirstOrDefault(x => x.Id == id) is { } row) Selected = row; }

    // ADR-051/069/082/085: zakładki ewidencji dokumentu; brak odpowiedzi nie blokuje formularza dokumentu.
    private DocumentPanels Panels => new(api, companyId, CanEdit, run, report, text => Confirm?.Invoke(text) ?? Task.FromResult(false));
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

    public Task Reload() => editor is { IsNew: false } e ? run(() => ShowDocument(e.Response!.Id, e.IsSimple)) : Task.CompletedTask;

    public Task Save() => run(async () => await SaveOpen());

    // Seria podobnych dokumentów: następny zaczyna z tym samym rodzajem i rejestrem VAT, reszta jest pusta.
    public bool CanSaveAndNew => CanSave && editor is { IsNew: true, IsSimple: true };
    public Task SaveAndNew() => run(async () =>
    {
        if (!CanSaveAndNew || editor is not { } last || !await SaveOpen(false)) return;
        editor = Edit(new DocumentEditor(choices!, null, last.Kind?.Id));
        editor.StartWithOwnCompany();
        editor.IsSimple = true;
        editor.EntryRegister = last.EntryRegister;
        editor.CompanyDataNotice = last.CompanyDataNotice;
        ChangedAll();
        Started?.Invoke();
    });

    // stay — formularz zostaje na zapisanym dokumencie.
    private async Task<bool> SaveOpen(bool stay = true)
    {
        if (editor is null || !CanEdit) return false;
        if (editor.IsCounterpartyPending) throw new ArgumentException(DocumentEditor.PendingNotice);
        var simple = editor.IsSimple;
        if (simple) editor.DropBlankLines();
        var data = editor.Data();
        var id = editor.Response?.Id;
        var (own, ownLines) = (OwnValueInput.Changes(editor.OwnInputs), editor.OwnLineChanges());
        var request = editor.IsNew ? new DocumentWriteRequest(data, OperationId: editor.OperationId, Entry: editor.Entry) : new DocumentWriteRequest(data, editor.Response!.RowVersion)
        {
            Defaults = editor.Response.Data is { VatSummaries: not { Length: > 0 }, Header: { KsefNumber: null or "", DocumentKindId: var kind } } && Fills(kind),
            LineSources = [.. editor.Lines.Select(x => x.Id)]
        };
        // Zmienione są tylko pola własne — dokument i jego ewidencje zostają bez zmian.
        var onlyOwn = !editor.IsNew && !editor.IsContentChanged && (own.Length > 0 || ownLines.Length > 0);
        if ((onlyOwn ? editor.Response! with { Messages = [] } : await DocumentNumberQuestions.Ask(x => api.SaveDocument(companyId, id, request with { Agreement = x?.Token, Renumber = x?.Renumber }), Confirm, Choose)) is not { } saved)
        {
            report("Nie zapisano dokumentu — zmiany zostały w formularzu.");
            return false;
        }
        // §11.24: wolny numer zamiast nadanego przed chwilą.
        foreach (var free in onlyOwn ? [] : saved.FreeNumbers ?? [])
            if (offered.Add(saved.Id) && await (Confirm?.Invoke(DocumentNumberQuestions.Offer(free)) ?? Task.FromResult(false)))
            {
                await api.PatchDocument(companyId, saved.Id, DocumentNumberQuestions.Take(free));
                saved = (await api.Document(companyId, saved.Id)) with { Messages = saved.Messages };
            }
        var ownProblem = await SaveOwn(saved, own, ownLines);
        if (own.Length > 0 || ownLines.Length > 0) saved = (await api.Document(companyId, saved.Id)) with { Messages = saved.Messages };
        var before = editor;
        editor = Edit(new DocumentEditor(choices!, saved));
        if (ownProblem is not null) editor.KeepOwn(before);
        editor.IsSimple = simple;
        viewed = saved.Id;
        pdf = null;
        report((onlyOwn ? ownProblem is null ? "Zapisano pola własne dokumentu." : "" : "Zapisano dokument i historię zmian" + (saved.Data.Header.InternalNumber is { } n ? $". Numer ewidencyjny: {n}." : "."))
            + string.Concat((saved.Messages ?? []).Select(x => " " + x)) + (ownProblem is null ? "" : " Nie zapisano pól własnych: " + ownProblem));
        // Tyle wierszy, ile było wczytanych — dokument z dalszej porcji zostaje na liście i da się go zaznaczyć po zamknięciu formularza.
        await ReadAgain(Rows.Count);
        // Nowy dokument zapisany z listy dokumentów ma sąsiadów według jej aktualnej treści.
        if (id is null && (navigation is null || navigation.Source == OwnList)) navigation = new(OwnList);
        if (!stay) return true;
        ChangedAll();
        await LoadPanels(editor, saved.Id);
        return true;
    }

    // Pola własne po zapisie dokumentu; opis problemu zamiast wyjątku, bo sam dokument jest już zapisany.
    private async Task<string?> SaveOwn(DocumentResponse saved, OwnValueChange[] own, (int Index, OwnValueChange[] Changes)[] lines)
    {
        try
        {
            if (own.Length > 0) await api.SaveOwnFields(companyId, OwnFieldPlaces.Document, saved.Id, new(own));
            foreach (var (index, changes) in lines)
            {
                if (index >= saved.LineIds.Length) return "dokument ma inne pozycje niż formularz.";
                await api.SaveOwnFields(companyId, OwnFieldPlaces.DocumentLine, saved.LineIds[index], new(changes));
            }
            return null;
        }
        catch (ApiException error) when (error.StatusCode != 401) { return error.Message; }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error)) { return "brak odpowiedzi serwera."; }
    }

    public Task Delete() => run(async () =>
    {
        if (editor is not { IsNew: false } e || !CanDelete) return;
        if (!await Removed(e.Response!.Id, e.Response.RowVersion, false)) return;
        editor = null; confirmDelete = false;
        navigation = null; viewed = null;
        report("Usunięto dokument. Historia zmian została zachowana.");
        await ReadRows(0);
    });

    public void Close()
    {
        var edited = editor?.Response?.Id;
        editor = null; confirmDelete = false; ChangedAll(); PdfTargetChanged();
        // Ewidencję zmienioną na zakładkach formularza widać od razu na liście i w szczegółach.
        if (viewed is { } last) (navigation?.Source ?? OwnList).Select(last);
        navigation = null; viewed = null;
        if (edited is { } id && Rows.Any(r => r.Id == id)) Closing = RefreshDocument(id);
    }
    public Task Closing { get; private set; } = Task.CompletedTask;

    // ADR-052: jawne zapisanie pozycji w kartotece towarów i usług (nazwa, jednostka, stawka, kategoria VAT);
    // pozycja dostaje powiązanie z nowym towarem. Dokument trzeba potem zapisać zwykłym „Zapisz”.
    public Task SaveLineAsProduct(LineRow line) => !CanEdit || !line.CanSaveAsProduct ? Task.CompletedTask : run(async () =>
    {
        string? Id(Choice choice) => choice.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var saved = await ProductSearch.Create(api, companyId, line.Name.Trim(), DocumentText.Text(line.Unit), Id(line.VatRate), Id(line.VatCategory));
        line.Product = new Choice(int.Parse(saved.Value!, System.Globalization.CultureInfo.InvariantCulture), saved.Label);
        report($"Zapisano „{line.Name.Trim()}” w kartotece towarów i usług (nr {saved.Value}). Zapisz dokument, żeby zachować powiązanie pozycji.");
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
        await open(await DocumentTempFiles.Write(name, file.Content, company: companyId));
        report((ksef ? "Wizualizacja oryginału faktury z KSeF" + (pdf?.KsefNumber is { } n ? $" ({n})." : ".")
                : pdf?.KsefNumber is { } d ? $"Kopia z danych dokumentu (wzór FA(3), numer KSeF {d}, bez kodu QR) — nie oryginał z KSeF, którego nie ma w skrzynce."
                : "Wersja robocza z danych dokumentu (wzór FA(3), bez numeru KSeF i kodu QR).") +
            (dirty ? " Niezapisane zmiany formularza nie są w niej uwzględnione." : ""));
    });

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
