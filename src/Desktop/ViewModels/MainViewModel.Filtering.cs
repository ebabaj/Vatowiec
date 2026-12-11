using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-057 krok 3: autofiltr kolumn. Filtr ukrytej kolumny czeka (nie działa, póki kolumna
// jest ukryta); zmiana firmy czyści filtry tak jak sortowanie.
public sealed partial class MainViewModel
{
    private readonly Dictionary<string, TableFilter[]> tableFilters = new(StringComparer.Ordinal);

    public TableFilter[] ContractorFilters => FiltersOf("Contractors");
    public TableFilter[] CurrencyFilters => FiltersOf("Currencies");
    public TableFilter[] RateFilters => FiltersOf("CurrencyRates");
    public TableFilter[] DocumentFilters => FiltersOf("Documents");
    public TableFilter[] KsefFilters => FiltersOf("KsefInvoices");
    public TableFilter[] DictionaryFilters => FiltersOf(DictionaryTableId);
    public TableFilter[] UserFilters => FiltersOf("Users");
    public TableFilter[] VatImportFilters => FiltersOf("VatImports");

    // Lista użytkowników instalacji działa także bez otwartej firmy (ADR-057 krok 6b).
    private bool TableOpen(string tableId) => tableId == "Users" ? IsUsersSettings : profile != null;

    public TableFilter[] FiltersOf(string tableId)
    {
        if (!tableFilters.TryGetValue(tableId, out var filters) || filters.Length == 0) return [];
        var visible = ColumnsOf(tableId).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return filters.Where(f => visible.Contains(f.Column)).ToArray();
    }

    private TableColumn[] ColumnsOf(string tableId) => tableId switch
    {
        "Contractors" => ContractorColumns,
        "Currencies" => CurrencyColumns,
        "CurrencyRates" => RateColumns,
        "Documents" => DocumentColumns,
        "KsefInvoices" => KsefColumns,
        "Users" => UserColumns,
        "VatImports" => VatImportColumns,
        DeclarationsViewModel.TableId => DeclarationColumns,
        VatRegistersViewModel.PendingTableId => VatPendingColumns,
        VatRegistersViewModel.BadDebtTableId => VatBadDebtColumns,
        _ when IsVatEntryTable(tableId) => Visible(View(tableId)),
        _ when tableId == DictionaryTableId => DictionaryColumns,
        _ when tableId == DetailTableId && IsDetailTab => DetailColumns,
        _ => []
    };

    // Ponowne wczytanie tabeli po zmianie sortowania, filtrów lub widocznych kolumn z filtrem.
    private Task ReloadTable(string tableId) => tableId switch
    {
        "Contractors" => LoadContractors(),
        "CurrencyRates" => LoadRates(),
        "Currencies" => SortCurrencies(),
        "Documents" => documents?.Search() ?? Task.CompletedTask,
        "KsefInvoices" => ksef?.Show() ?? Task.CompletedTask,
        "Users" => ArrangeAdminUsers(),
        "VatImports" => vatImport?.Arrange() ?? Task.CompletedTask,
        DeclarationsViewModel.TableId => declarations?.Arrange() ?? Task.CompletedTask,
        VatRegistersViewModel.PendingTableId => vatRegisters?.ArrangePending() ?? Task.CompletedTask,
        VatRegistersViewModel.BadDebtTableId => vatRegisters?.ArrangeBadDebts() ?? Task.CompletedTask,
        _ when IsVatEntryTable(tableId) => vatRegisters?.Show() ?? Task.CompletedTask,
        _ when IsDictionaryTable(tableId) => documentDictionaries?.Search() ?? Task.CompletedTask,
        _ when tableId == DetailTableId && IsDetailTab => ArrangeDetails(),
        _ => Task.CompletedTask
    };

    private void NotifyTableState()
    {
        foreach (var name in new[] { nameof(ContractorSort), nameof(CurrencySort), nameof(RateSort), nameof(DocumentSort), nameof(KsefSort), nameof(DictionarySort), nameof(UserSort), nameof(VatImportSort), nameof(DetailSort),
            nameof(ContractorFilters), nameof(CurrencyFilters), nameof(RateFilters), nameof(DocumentFilters), nameof(KsefFilters), nameof(DictionaryFilters), nameof(UserFilters), nameof(VatImportFilters),
            nameof(DetailFilters), nameof(VatEntrySort), nameof(VatEntryFilters), nameof(VatPendingSort), nameof(VatPendingFilters), nameof(DeclarationSort), nameof(DeclarationFilters) })
            Changed(name);
    }

    public Task ApplyFilter(string tableId, string columnId, TableFilter? filter)
    {
        if (busy || !TableOpen(tableId)) return Task.CompletedTask;
        var column = ColumnsOf(tableId).FirstOrDefault(c => c.Id == columnId);
        if (column == null || filter != null && (filter.Column != columnId || !TableFilters.Valid([filter], [column]))) return Task.CompletedTask;
        var others = (tableFilters.GetValueOrDefault(tableId) ?? []).Where(f => f.Column != columnId);
        tableFilters[tableId] = filter == null ? others.ToArray() : [.. others, filter];
        return ReloadFiltered(tableId);
    }

    public Task ClearFilters(string tableId)
    {
        if (busy || !TableOpen(tableId) || !tableFilters.Remove(tableId)) return Task.CompletedTask;
        return ReloadFiltered(tableId);
    }

    private Task ReloadFiltered(string tableId)
    {
        NotifyTableState();
        return ReloadTable(tableId);
    }

    private Task ArrangeAdminUsers()
    {
        Changed(nameof(AdminUserRows));
        return Task.CompletedTask;
    }

    private void ResetTableFilters()
    {
        tableFilters.Clear();
        NotifyTableState();
    }

    private string FilterKey(string tableId) => JsonSerializer.Serialize(FiltersOf(tableId));

    // Wartości kolumny z liczbą wierszy przy pozostałych filtrach (jak w arkuszu).
    public async Task<TableColumnValuesResponse> ColumnValues(string tableId, string columnId, string? search)
    {
        if (tableId == "Users" && IsUsersSettings)
            return LocalTable.Values(adminUsers, TableCatalog.Users, columnId, FiltersOf(tableId).Where(f => f.Column != columnId).ToArray(), search, UserValue);
        if (api == null || profile == null) throw new ApiException(401, "Sesja wygasła.");
        var companyId = profile.CompanyId;
        var others = FiltersOf(tableId).Where(f => f.Column != columnId).ToArray();
        var result = tableId switch
        {
            "Contractors" => await api.ContractorColumnValues(companyId, new(new(SearchText.Trim(), Active: FilterActivity == 0 ? null : FilterActivity == 1,
                VisibleColumns: ContractorTable.VisibleColumns, Filters: others.Length == 0 ? null : others, IncludeOutside: ShowOutsideContractors), columnId, search)),
            "CurrencyRates" => await api.RateColumnValues(companyId, columnId, search, RateCurrencyFilter?.Code,
                RateTableFilter == 0 ? null : new[] { "A", "B", "C" }[RateTableFilter - 1], Date(RateFromFilter), Date(RateToFilter), others.Length == 0 ? null : others),
            "Documents" when documents != null => await documents.ColumnValues(columnId, search, others),
            "KsefInvoices" when ksef != null => await ksef.ColumnValues(columnId, search, others),
            "VatImports" when vatImport != null => vatImport.ColumnValues(columnId, search, others),
            DeclarationsViewModel.TableId when declarations != null => declarations.ColumnValues(columnId, search, others),
            VatRegistersViewModel.PendingTableId when vatRegisters != null => vatRegisters.PendingColumnValues(columnId, search, others),
            VatRegistersViewModel.BadDebtTableId when vatRegisters != null => vatRegisters.BadDebtColumnValues(columnId, search, others),
            _ when IsVatEntryTable(tableId) && vatRegisters != null && tableId == vatRegisters.TableId => await vatRegisters.ColumnValues(columnId, search, others),
            _ when tableId == DetailTableId && IsDetailTab => DetailColumnValues(columnId, search, others),
            _ when documentDictionaries != null && tableId == documentDictionaries.TableId => await documentDictionaries.ColumnValues(columnId, search, others),
            "Currencies" => LocalCurrencyValues(columnId, others, search),
            _ => throw new ApiException(409, "Tabela nie jest otwarta.")
        };
        if (profile?.CompanyId != companyId || result.Column != columnId) throw new ApiException(502, "Odpowiedź dotyczy innej firmy lub kolumny.");
        return result;
    }

    private TableColumnValuesResponse LocalCurrencyValues(string columnId, TableFilter[] others, string? search)
    {
        var column = CurrencyColumns.First(c => c.Id == columnId);
        var values = CurrencyRowsMatching(others).Select(row => TableFilters.Canonical(CurrencyValue(row, columnId)))
            .Where(v => string.IsNullOrWhiteSpace(search) || v != null && v.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(v => v).Select(g => new TableColumnValue(g.Key, g.Count())).OrderBy(v => v.Value == null).ThenBy(v => v.Value, StringComparer.CurrentCulture).ToArray();
        return new(column.Id, values, false);
    }

    private static object? CurrencyValue(CurrencyResponse row, string column) => column switch
    {
        "Code" => row.Code,
        "Name" => row.Name,
        "IsActive" => row.IsActive,
        _ => null
    };

    private IEnumerable<CurrencyResponse> CurrencyRowsMatching(TableFilter[] filters) =>
        CurrencyRows.Where(row => filters.All(f => TableFilters.Matches(f, CurrencyColumns.First(c => c.Id == f.Column), CurrencyValue(row, f.Column))));
}
