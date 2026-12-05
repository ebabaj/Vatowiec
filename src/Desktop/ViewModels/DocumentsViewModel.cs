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
    Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null, bool canEditContractors = false) : INotifyPropertyChanged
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
    public Choice[] KindFilters => choices is null ? [AllKinds] : [AllKinds, .. choices.Kinds];
    public TablePeriodState Period => period ??= new TablePeriodState(TablePeriods.DateKinds, dateKind, Search, k => dateKindChosen?.Invoke(k));
    public ObservableCollection<DocumentListItem> Rows { get; } = [];
    public DocumentListItem? Selected { get => selected; set { selected = value; confirmDelete = false; Changed(); Changed(nameof(CanOpen)); Changed(nameof(ConfirmDelete)); } }
    public DocumentEditor? Editor => editor;
    public bool IsEditing => editor != null;
    public bool IsBrowsing => editor == null;
    public bool CanOpen => selected != null;
    public bool CanSave => CanEdit && editor != null;
    public bool CanDelete => CanEdit && editor is { IsNew: false } && confirmDelete;
    public bool ConfirmDelete { get => confirmDelete; set { confirmDelete = value; Changed(); Changed(nameof(CanDelete)); } }
    public string SearchText { get => searchText; set { searchText = value; Changed(); } }
    public TextChoice Direction { get => direction; set { direction = value ?? Directions[0]; Changed(); } }
    public Choice KindFilter { get => kindFilter; set { kindFilter = value ?? AllKinds; Changed(); } }
    public string ContractorSearch { get => contractorSearch; set { contractorSearch = value; Changed(); } }
    public bool HasMore => hasMore;
    public string Status => Rows.Count == 0 ? $"Brak dokumentów spełniających filtry ({Period.Label})." :
        hasMore ? $"Wczytano {Rows.Count} dokumentów ({Period.Label}) — kolejne po przewinięciu" : $"Dokumentów: {Rows.Count} ({Period.Label})";
    public bool IsDirty => editor?.IsDirty == true;

    public Task Load() => run(async () =>
    {
        choices = new DocumentChoices(await api.DocumentLookups(companyId));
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
            Sort: order is { Length: > 0 } ? order : null, Filters: columnFilters is { Length: > 0 } ? columnFilters : null);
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
        if (start == 0) { Rows.Clear(); selected = null; }
        foreach (var row in found.Take(Chunk)) Rows.Add(row);
        hasMore = found.Length > Chunk; loadedKey = key;
        ChangedAll();
    }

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

    // ADR-058: „Zapisz w kartotece” przy stronie dokumentu — nadanie kodu kontrahentowi spoza kartoteki
    // (zapis jednego pola, z kontrolą wersji i historią zmian, jak edycja w komórce kartoteki).
    public bool CanSaveToRegister => canEditContractors;
    public Task SaveToRegister(PartyRow row) => run(async () =>
    {
        if (!canEditContractors) { report("Zapis w kartotece wymaga prawa edycji kontrahentów."); return; }
        if (row.Contractor?.Id is not { } id || id == 0) { report("Wybierz kontrahenta strony (nie Twoją firmę)."); return; }
        var code = row.RegisterCode.Trim();
        if (code.Length == 0) { report("Wpisz kod — nazwę skróconą, pod którą kontrahent będzie w kartotece."); return; }
        var current = await api.Contractor(companyId, id);
        if (current.CompanyId != companyId || current.Id != id) throw new ApiException(502, "Odpowiedź dotyczy innej firmy lub kontrahenta.");
        if (current.Code is { } existing) { row.CloseRegister(); report($"Kontrahent jest już w kartotece z kodem {existing}."); return; }
        var saved = (await api.WriteContractorField(companyId, id, new("Code", code, null, current.RowVersion))).Contractor;
        row.CloseRegister();
        if (choices?.Contractors.ToList().FindIndex(x => x.Id == id) is { } i and >= 0) choices.Contractors[i] = new Choice(id, $"{saved.Name} · {saved.Code}");
        editor?.ContractorsChanged();
        report($"Zapisano kontrahenta w kartotece z kodem {saved.Code}.");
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
        row.Accounts = accounts.Select(x => new Choice(x.Id, $"{x.Data.AccountNumber} · {x.Data.BankName ?? x.Data.Name ?? "rachunek"}")).ToArray();
        row.Account = row.Accounts.FirstOrDefault();
        report(row.Accounts.Length == 0 ? "Ten kontrahent nie ma rachunków w kartotece." : $"Rachunki kontrahenta: {row.Accounts.Length}.");
    });

    public void New()
    {
        if (choices is null || !CanEdit) return;
        var kind = kindFilter.Id ?? choices.Lookups.Kinds.FirstOrDefault(x => x.IsActive)?.Id;
        editor = new DocumentEditor(choices, null, kind);
        ChangedAll();
    }

    public Task Open() => selected is { } row ? OpenId(row.Id) : Task.CompletedTask;

    public Task OpenId(int id) => run(async () =>
    {
        if (choices is null) return;
        editor = new DocumentEditor(choices, await api.Document(companyId, id));
        confirmDelete = false;
        ChangedAll();
        await LoadVatRegister(editor, id);
    });

    // ADR-051: wiersze rejestru VAT; brak odpowiedzi nie blokuje formularza dokumentu.
    private async Task LoadVatRegister(DocumentEditor target, int id)
    {
        try { target.SetVatRegister(await api.DocumentVatRegister(companyId, id)); }
        catch (ApiException) { }
        catch (NotSupportedException) { }
    }

    public Task Reload() => editor is { IsNew: false } e ? OpenId(e.Response!.Id) : Task.CompletedTask;

    public Task Save() => run(async () =>
    {
        if (editor is null || !CanEdit) return;
        var data = editor.Data();
        var saved = editor.IsNew
            ? await api.SaveDocument(companyId, null, new DocumentWriteRequest(data, OperationId: editor.OperationId))
            : await api.SaveDocument(companyId, editor.Response!.Id, new DocumentWriteRequest(data, editor.Response.RowVersion));
        editor = new DocumentEditor(choices!, saved);
        report("Zapisano dokument i historię zmian" + (saved.Data.Header.InternalNumber is { } n ? $". Numer ewidencyjny: {n}." : "."));
        await ReadRows(0);
        ChangedAll();
        await LoadVatRegister(editor, saved.Id);
    });

    public Task Delete() => run(async () =>
    {
        if (editor is not { IsNew: false } e || !CanDelete) return;
        await api.DeleteDocument(companyId, e.Response!.Id, e.Response.RowVersion);
        editor = null; confirmDelete = false;
        report("Usunięto dokument. Historia zmian została zachowana.");
        await ReadRows(0);
    });

    public void Close() { editor = null; confirmDelete = false; ChangedAll(); }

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

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
