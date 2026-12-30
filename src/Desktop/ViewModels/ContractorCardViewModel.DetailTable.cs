using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-060: wiersz tabeli pozycji karty kontrahenta (adres, kontakt, rachunek). Kolumny = pola DetailValues,
// a dodatkowo nazwa rodzaju adresu i wynik kontroli numeru rachunku.
public sealed class DetailTableRow(DetailResponse detail, string? addressTypeName, string? positionName = null, string? taxOffice = null,
    string? ownerShare = null, OwnValue[]? own = null) : ITableRowValues
{
    public DetailResponse Detail { get; } = detail;
    public object? Cell(string column) => column switch
    {
        "AddressType" => addressTypeName ?? $"Rodzaj {Detail.Data.AddressTypeId}",
        "Position" => positionName ?? (Detail.Data.PositionId is { } p ? $"Stanowisko {p}" : null),
        "Validation" => Detail.BankValidation?.Message,
        "TaxOfficeCode" => taxOffice ?? Detail.Data.TaxOfficeCode,
        "OwnerShare" => ownerShare,
        _ when OwnColumns.Is(column) => OwnColumns.Cell(own, column),
        "Phone" => PhoneNumberService.FormatForDisplay(Detail.Data.Phone),
        _ => typeof(DetailValues).GetProperty(column)?.GetValue(Detail.Data)
    };
    public override string ToString() => Detail.ToString();
}

// ADR-060: pozycje karty na wspólnej tabeli — sortowanie i autofiltr w pamięci (pozycji jednego kontrahenta
// jest niewiele), edycja w komórce przez zwykły zapis pozycji z kontrolą wersji i audytem. Konflikt dotyczy
// pola: gdy ktoś w międzyczasie zmienił inne pole tej pozycji, zapis ponawia się na świeżej wersji; gdy to samo
// pole — wartość zostaje w komórce z komunikatem i niczego nie nadpisujemy.
public sealed partial class ContractorCardViewModel
{
    private const int DetailRowsLimit = 2000;
    private bool detached;
    // Karta zamknięta albo zastąpiona — spóźnione odpowiedzi zapisu w komórce nie zmieniają już stanu ekranu.
    internal void Detach() => detached = true;
    private DetailTableRow[] detailTableRows = [];
    private IReadOnlyDictionary<string, TableCellState> detailCellStates = new Dictionary<string, TableCellState>();
    private string[] detailEditableColumns = [];
    // ADR-089 §12: pola własne pozycji karty — wartości tylko tego kontrahenta.
    private OwnFieldTable? ownDetails;
    private string? ownDetailsKind;
    private OwnFieldTable OwnDetails => ownDetailsKind == DetailKind && ownDetails is { } made ? made
        : ownDetails = new(api, companyId, OwnColumns.PlaceOf(TableCatalog.ContractorDetails(ownDetailsKind = DetailKind).Id)!);
    private TableDefinition DetailDefinition => OwnDetails.With(TableCatalog.ContractorDetails(DetailKind));

    public DetailTableRow[] DetailTableRows => detailTableRows;
    public IReadOnlyDictionary<string, TableCellState> DetailCellStates => detailCellStates;
    public DetailTableRow? SelectedDetailRow
    {
        get => SelectedDetail is { } selected ? detailTableRows.FirstOrDefault(r => r.Detail.Id == selected.Id) : null;
        set { SelectedDetail = value?.Detail; Changed(); access.OperationsChanged(); }
    }
    public bool HasDetailRows => detailTableRows.Length > 0;
    public string DetailRowsStatus => !HasSavedContractor ? "" : DetailRows.Length == 0 ? "Brak pozycji." :
        detailTableRows.Length == DetailRows.Length ? $"{DetailRows.Length} poz." : $"{detailTableRows.Length} z {DetailRows.Length} poz." +
            (hiddenDetails > 0 ? $" (ukryte nieaktywne: {hiddenDetails})" : " (filtr)");
    // ADR-092 §11.25: adresy i rachunki aktywne, wyłączone — na życzenie; wybór wspólny dla zakładek karty.
    private bool showInactiveDetails;
    private int hiddenDetails;
    public bool HasInactiveDetails => IsDetailTab && !IsContactsTab;
    public bool ShowInactiveDetails { get => showInactiveDetails; set { if (showInactiveDetails == value) return; showInactiveDetails = value; Changed(); ArrangeDetailRows(); } }
    private IEnumerable<DetailResponse> ShownDetails(TableFilter[] filters, string? valuesOf = null) =>
        HasInactiveDetails && ActiveRows.Hides(showInactiveDetails, filters, valuesOf) ? DetailRows.Where(x => x.Data.IsActive) : DetailRows;

    // Kolumny edytowalne w komórce: z prawem edycji kartoteki — także w podglądzie karty (ADR-062, decyzja właściciela
    // 2026-12-05: komórki pozycji edytuje się bez „Edytuj”, jak tabelę kontrahentów). Rodzaju adresu (lista wyboru),
    // numeru rachunku (kontrola i ostrzeżenia) i wyniku kontroli nie zmienia się w komórce — w formularzu pozycji.
    // Tak samo urzędu właściciela (lista wyboru) i udziału (wpis od miesiąca), ADR-084.
    public string[] DetailEditableColumns
    {
        get
        {
            string[] next = !access.CanEditContractors() || !HasSavedContractor || !IsDetailTab ? [] : DetailDefinition.Columns
                .Select(c => c.Id).Where(id => id is not ("AddressType" or "Position" or "AccountNumber" or "Validation" or "TaxOfficeCode" or "OwnerShare")).ToArray();
            if (!next.SequenceEqual(detailEditableColumns, StringComparer.Ordinal)) detailEditableColumns = next;
            return detailEditableColumns;
        }
    }

    // Etykieta pola „Nazwa” zależy od rodzaju pozycji; błędy formularza w jednej linii pod polami.
    public string DetailNameLabel => tab switch { AddressesTab => "Nazwa (np. oddział)", ContactsTab => "Nazwisko / nazwa kontaktu *", _ => "Nazwa rachunku" };
    public string DetailDefaultLabel => tab == BankTab ? "Domyślny w tej walucie" : "Preferowany tego rodzaju";
    public string DetailErrors => detailEditor is null ? "" : string.Join(" ", detailEditor.Errors.Values.Where(x => x.Length > 0));

    private async Task LoadDetailRows()
    {
        if (editor is not { IsNew: false }) return;
        var kind = DetailKind; var contractorId = editor.Id;
        await access.EnsureTableView(TableCatalog.ContractorDetails(kind).Id);
        if (kind == "contacts" && memory.TaxOffices.Length == 0) memory.TaxOffices = await api.TaxOffices();
        var rows = new List<DetailResponse>();
        while (rows.Count < DetailRowsLimit)
        {
            var chunk = await api.Details(companyId, contractorId, kind, rows.Count, 100);
            foreach (var row in chunk) CheckDetail(row);
            var added = chunk.Where(x => rows.All(r => r.Id != x.Id)).ToArray();
            rows.AddRange(added);
            if (chunk.Length < 100 || added.Length == 0) break;
        }
        if (detached || editor?.Id != contractorId || DetailKind != kind) return;
        await OwnDetails.Read(contractorId: contractorId);
        if (detached || editor?.Id != contractorId || DetailKind != kind) return;
        var selected = SelectedDetail?.Id;
        DetailRows = rows.Select(x => x.Kind == "addresses"
            ? x with { AddressTypeName = AddressTypes.SingleOrDefault(t => t.Id == x.Data.AddressTypeId)?.Name } : x).ToArray();
        SelectedDetail = DetailRows.FirstOrDefault(x => x.Id == selected);
        ArrangeDetailRows();
    }

    private DetailTableRow DetailRow(DetailResponse x) =>
        new(x, x.AddressTypeName, ContactPositions.FirstOrDefault(p => p.Id == x.Data.PositionId)?.Name,
            OwnerOffice(x.Data.TaxOfficeCode)?.ToString(), OwnerShareText(x.Data.OwnerTerms), OwnDetails.Of(x.Id));

    private void ArrangeDetailRows()
    {
        var table = DetailDefinition;
        var shown = ShownDetails(access.DetailTable.Filters()).ToArray();
        hiddenDetails = DetailRows.Length - shown.Length;
        detailTableRows = LocalTable.Apply(shown.Select(DetailRow), table, access.DetailTable.Sort(), access.DetailTable.Filters(),
            (row, column) => row.Cell(column));
        Changed(nameof(DetailTableRows)); Changed(nameof(SelectedDetailRow)); Changed(nameof(HasDetailRows)); Changed(nameof(DetailRowsStatus));
        Changed(nameof(OwnerSharesWarning));
    }

    internal Task ArrangeDetails()
    {
        ArrangeDetailRows();
        return Task.CompletedTask;
    }

    internal TableColumnValuesResponse DetailColumnValues(string columnId, string? search, TableFilter[] others) =>
        LocalTable.Values(ShownDetails(others, columnId).Select(DetailRow), DetailDefinition, columnId, others, search,
            (row, id) => row.Cell(id));

    public async Task WriteDetailCell(DetailTableRow row, string column, string? text)
    {
        if (detached || editor is null || !DetailEditableColumns.Contains(column, StringComparer.Ordinal) || row.Detail.Kind != DetailKind) return;
        var client = api; var contractorId = editor.Id;
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var seen = TableFilters.Canonical(row.Cell(column));
        var key = MainViewModel.CellKey(row, column);
        if (value == seen)
        {
            if (detailCellStates.ContainsKey(key)) SetDetailCellState(key, null);
            return;
        }
        SetDetailCellState(key, new("Saving", value, "Zapisywanie…"));
        string? failure;
        try
        {
            if (OwnColumns.Is(column)) { await OwnDetails.Write(row.Detail.Id, column, value); failure = null; }
            else failure = await SaveDetailField(client, companyId, contractorId, row.Detail, column, value, seen);
        }
        catch (ArgumentException wrong) { failure = wrong.Message; }
        catch (Exception error) when (MainViewModel.IsExpected(error))
        {
            if (error is ApiException { StatusCode: 401 }) { access.ResetSession(); return; }
            failure = (error as ApiException)?.Message ?? "Nie połączono z API. Wartość nie została zapisana.";
        }
        if (detached || editor?.Id != contractorId) return;
        SetDetailCellState(key, failure is null ? null : new("Error", value, failure));
        if (failure is null)
        {
            await LoadDetailRows();
            // Otwarty w formularzu, niezmieniony szkic tej pozycji pokazuje zapisane dane.
            if (detailEditor is { IsDirty: false } open && open.Id == row.Detail.Id && DetailRows.FirstOrDefault(x => x.Id == open.Id) is { } fresh)
                SetDetailEditor(new DetailEditor(fresh));
            if (IsContractorReadOnly && DetailKind == "addresses") await LoadPreviewExtras(); // adres rejestrowy w podsumowaniu
            host.Report("Zapisano pole i audyt zmian.");
        }
        host.ChangedAll();
    }

    // Zapis jednego pola przez zwykły zapis pozycji. Zwraca komunikat błędu albo null po zapisie.
    private async Task<string?> SaveDetailField(IVatowiecApiClient client, Guid companyId, int contractorId, DetailResponse row,
        string column, string? value, string? seen)
    {
        var current = row;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var draft = new DetailEditor(current);
            if (SetDetailField(draft, column, value) is { } invalid) return invalid;
            var errors = draft.Validate();
            if (errors.Count > 0) return string.Join(" ", errors.Values.SelectMany(x => x));
            try
            {
                var saved = await client.SaveDetail(companyId, contractorId, row.Kind, draft.Request(), false);
                if (saved.CompanyId != companyId || saved.ContractorId != contractorId || saved.Id != row.Id)
                    return "API zwróciło dane innej pozycji. Odmowa zapisu.";
                return null;
            }
            catch (ApiException ex) when (ex.Code == "detail_conflict" && ex.DetailCurrent is { } server && server.Id == row.Id)
            {
                var serverValue = TableFilters.Canonical(DetailRow(server).Cell(column));
                if (serverValue != seen)
                    return $"Ktoś zmienił to pole w międzyczasie (teraz: {serverValue ?? "puste"}). Niczego nie nadpisano — odśwież listę i zdecyduj.";
                current = server; // zmieniono inne pole pozycji — zapisujemy to pole na świeżej wersji
            }
            catch (ApiException ex) when (ex.Code == "validation_failed" && ex.Errors is not null)
            { return string.Join(" ", ex.Errors.Values.SelectMany(x => x)); }
            catch (ApiException ex) when (ex.Code == "bank_warning")
            { return "Zapis wymaga potwierdzenia ostrzeżenia rachunku — otwórz pozycję (Ctrl+O) i zapisz w formularzu."; }
        }
        return "Pozycja zmienia się w tej chwili. Odśwież listę i spróbuj ponownie.";
    }

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd-MM-yyyy"];

    // Ustawia pole szkicu z tekstu komórki; zwraca komunikat, gdy wartości nie da się odczytać.
    private static string? SetDetailField(DetailEditor draft, string column, string? value)
    {
        switch (column)
        {
            case "IsDefault": draft.IsDefault = value == "true"; return null;
            case "IsActive": draft.IsActive = value != "false"; return null;
            case "ValidFrom":
                if (value is null) { draft.ValidFrom = null; return null; }
                if (!DateOnly.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    return "Data: wpisz dd.mm.rrrr albo zostaw puste pole.";
                draft.ValidFrom = date; return null;
            case "BirthDate":
                if (value is null) { draft.BirthDate = null; return null; }
                if (!DateOnly.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var birth))
                    return "Data: wpisz dd.mm.rrrr albo zostaw puste pole.";
                draft.BirthDate = birth; return null;
            default:
                var property = typeof(DetailEditor).GetProperty(column);
                if (property is null || property.PropertyType != typeof(string)) return "Tego pola nie zmienia się w komórce.";
                property.SetValue(draft, value);
                return null;
        }
    }

    private void SetDetailCellState(string key, TableCellState? state)
    {
        var next = new Dictionary<string, TableCellState>(detailCellStates);
        if (state == null) next.Remove(key); else next[key] = state;
        detailCellStates = next;
        Changed(nameof(DetailCellStates));
    }

    private void ResetDetailTable()
    {
        detailTableRows = [];
        detailCellStates = new Dictionary<string, TableCellState>();
    }
}
