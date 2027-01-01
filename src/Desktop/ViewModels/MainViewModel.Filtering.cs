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

    // Lista użytkowników instalacji i reguły podatkowe działają także bez otwartej firmy (ADR-057 krok 6b).
    private bool TableOpen(string tableId) => tableId == "Users" ? IsUsersSettings : IsTaxRuleTable(tableId) ? IsTaxRulesScreen : IsJpkDefinitionTable(tableId) ? IsJpkDefinitionsScreen : tableId == OwnFieldsViewModel.TableId ? IsOwnFieldsScreen : profile != null;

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
        SocialContributionsViewModel.TableId => SocialContributionColumns,
        KpirViewModel.TableId => KpirColumns,
        KpirViewModel.PendingTableId => KpirPendingColumns,
        KpirViewModel.InventoriesTableId => KpirInventoryColumns,
        KpirInventoryEditor.ItemsTableId => KpirInventoryItemColumns,
        RevenueViewModel.TableId => RevenueColumns,
        RevenueViewModel.PendingTableId => RevenuePendingColumns,
        TaxCalendarViewModel.TableId => TaxCalendarColumns,
        LedgerVatViewModel.TableId => LedgerVatColumns,
        VatYearViewModel.TableId => VatYearColumns,
        EuSummaryViewModel.TableId => EuSummaryColumns,
        TaxReturnViewModel.TableId => TaxReturnColumns,
        EuSummaryViewModel.DocumentsTableId => EuSummaryDocumentColumns,
        VatRegistersViewModel.PendingTableId => VatPendingColumns,
        VatRegistersViewModel.BadDebtTableId => VatBadDebtColumns,
        DocumentLinesTableId => DocumentLineColumns,
        _ when tableId == DocumentSummariesTableId => DocumentSummaryColumns,
        _ when tableId == DocumentAdvancesTableId => DocumentAdvanceColumns,
        VatSuppliersTableId => VatSupplierColumns,
        _ when IsVatEntryTable(tableId) || IsIncomeTaxTable(tableId) || IsLumpSumTable(tableId) || IsAssetTable(tableId) || IsJpkLedgerTable(tableId) || IsLegacyImportTable(tableId) || IsTaxRuleTable(tableId) || IsJpkDefinitionTable(tableId) => Visible(View(tableId)),
        OwnFieldsViewModel.TableId => OwnFieldsTableColumns,
        _ when tableId == DictionaryTableId => DictionaryColumns,
        _ when tableId == DetailTableId && card is { IsDetailTab: true } => DetailColumns,
        _ when tableId == CardHistoryTableId && card is { IsHistoryTab: true } => CardHistoryColumns,
        _ => []
    };

    // Ponowne wczytanie tabeli po zmianie sortowania, filtrów lub widocznych kolumn z filtrem.
    private Task ReloadTable(string tableId) => tableId switch
    {
        "Contractors" => LoadContractors(),
        "CurrencyRates" => currencies?.LoadRates() ?? Task.CompletedTask,
        "Currencies" => currencies?.Arrange() ?? Task.CompletedTask,
        "Documents" => documents?.Search() ?? Task.CompletedTask,
        "KsefInvoices" => ksef?.Show() ?? Task.CompletedTask,
        "Users" => users?.Arrange() ?? Task.CompletedTask,
        "VatImports" => vatImport?.Arrange() ?? Task.CompletedTask,
        DeclarationsViewModel.TableId => declarations?.Arrange() ?? Task.CompletedTask,
        SocialContributionsViewModel.TableId => socialContributions?.Arrange() ?? Task.CompletedTask,
        KpirViewModel.TableId => kpir?.Arrange() ?? Task.CompletedTask,
        KpirViewModel.PendingTableId => kpir?.ArrangePending() ?? Task.CompletedTask,
        KpirViewModel.InventoriesTableId or KpirInventoryEditor.ItemsTableId => kpir?.ArrangeInventories() ?? Task.CompletedTask,
        RevenueViewModel.TableId => revenue?.Arrange() ?? Task.CompletedTask,
        RevenueViewModel.PendingTableId => revenue?.ArrangePending() ?? Task.CompletedTask,
        LedgerVatViewModel.TableId => ledgerVat?.Arrange() ?? Task.CompletedTask,
        VatYearViewModel.TableId => vatYear?.Arrange() ?? Task.CompletedTask,
        TaxCalendarViewModel.TableId => taxCalendar?.Arrange() ?? Task.CompletedTask,
        EuSummaryViewModel.TableId => euSummary?.Arrange() ?? Task.CompletedTask,
        TaxReturnViewModel.TableId => taxReturn?.Arrange() ?? Task.CompletedTask,
        EuSummaryViewModel.DocumentsTableId => euSummary?.ArrangeDocuments() ?? Task.CompletedTask,
        VatRegistersViewModel.PendingTableId => vatRegisters?.ArrangePending() ?? Task.CompletedTask,
        VatRegistersViewModel.BadDebtTableId => vatRegisters?.ArrangeBadDebts() ?? Task.CompletedTask,
        DocumentLinesTableId => ArrangeDocumentLines(),
        _ when tableId == DocumentSummariesTableId => ArrangeDocumentSummaries(),
        _ when tableId == DocumentAdvancesTableId => ArrangeDocumentAdvances(),
        VatSuppliersTableId => ArrangeVatSuppliers(),
        _ when IsIncomeTaxTable(tableId) => incomeTax?.Arrange() ?? Task.CompletedTask,
        _ when IsLumpSumTable(tableId) => lumpSum?.Arrange() ?? Task.CompletedTask,
        _ when IsAssetTable(tableId) => assets?.Arrange() ?? Task.CompletedTask,
        _ when IsJpkLedgerTable(tableId) => jpkLedger?.Arrange() ?? Task.CompletedTask,
        _ when IsLegacyImportTable(tableId) => legacyImport?.Arrange() ?? Task.CompletedTask,
        _ when IsTaxRuleTable(tableId) => taxRules?.Arrange() ?? Task.CompletedTask,
        OwnFieldsViewModel.TableId => ownFields?.Arrange() ?? Task.CompletedTask,
        _ when IsJpkDefinitionTable(tableId) => jpkDefinitions?.Arrange() ?? Task.CompletedTask,
        _ when IsVatEntryTable(tableId) => vatRegisters?.Show() ?? Task.CompletedTask,
        _ when IsDictionaryTable(tableId) => documentDictionaries?.Search() ?? Task.CompletedTask,
        _ when tableId == DetailTableId && card is { IsDetailTab: true } open => open.ArrangeDetails(),
        _ when tableId == CardHistoryTableId && card is { IsHistoryTab: true } open => open.ArrangeHistory(),
        _ => Task.CompletedTask
    };

    private void NotifyTableState()
    {
        foreach (var name in new[] { nameof(ContractorSort), nameof(CurrencySort), nameof(RateSort), nameof(DocumentSort), nameof(KsefSort), nameof(DictionarySort), nameof(UserSort), nameof(VatImportSort), nameof(DetailSort),
            nameof(ContractorFilters), nameof(CurrencyFilters), nameof(RateFilters), nameof(DocumentFilters), nameof(KsefFilters), nameof(DictionaryFilters), nameof(UserFilters), nameof(VatImportFilters),
            nameof(DetailFilters), nameof(CardHistorySort), nameof(CardHistoryFilters), nameof(VatEntrySort), nameof(VatEntryFilters), nameof(VatPendingSort), nameof(VatPendingFilters), nameof(DeclarationSort), nameof(DeclarationFilters), nameof(DocumentLineSort), nameof(DocumentLineFilters), nameof(DocumentSummarySort), nameof(DocumentSummaryFilters), nameof(DocumentAdvanceSort), nameof(DocumentAdvanceFilters), nameof(VatSupplierSort), nameof(VatSupplierFilters), nameof(IncomeTaxSort), nameof(IncomeTaxFilters),
            nameof(RevenueSort), nameof(RevenueFilters), nameof(RevenuePendingSort), nameof(RevenuePendingFilters), nameof(LumpSumSort), nameof(LumpSumFilters), nameof(TaxRuleSort), nameof(TaxRuleFilters), nameof(AssetSort), nameof(AssetFilters), nameof(JpkLedgerSort), nameof(JpkLedgerFilters),
            nameof(LegacyImportSort), nameof(LegacyImportFilters), nameof(JpkDefinitionSort), nameof(JpkDefinitionFilters),
            nameof(LedgerVatSort), nameof(LedgerVatFilters), nameof(VatYearSort), nameof(VatYearFilters), nameof(TaxCalendarSort), nameof(TaxCalendarFilters), nameof(TaxReturnSort), nameof(TaxReturnFilters), nameof(EuSummarySort), nameof(EuSummaryFilters), nameof(EuSummaryDocumentSort), nameof(EuSummaryDocumentFilters) })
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

    // ADR-079 §19: „Filtruj według tej wartości” — zastępuje filtr tej kolumny, a filtry pozostałych, sortowanie i okres zostają.
    public Task FilterByCell(string tableId, TableColumn column, object row) => ApplyFilter(tableId, column.Id, TableFilters.For(column, FilterValue(row, column.Id)));

    // Wartość, według której tabela filtruje; w kilku miejscach komórka pokazuje co innego (np. „od zawsze” zamiast daty).
    private static object? FilterValue(object row, string column) => row switch
    {
        CardHistoryRow x => x.Value(column),
        CurrencySelection x => TableCells.Cell(x.Currency, column),
        _ => TableCells.Cell(row, column)
    };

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

    private void ResetTableFilters()
    {
        tableFilters.Clear();
        NotifyTableState();
    }

    private string FilterKey(string tableId) => JsonSerializer.Serialize(FiltersOf(tableId));

    // Wartości kolumny z liczbą wierszy przy pozostałych filtrach (jak w arkuszu).
    public async Task<TableColumnValuesResponse> ColumnValues(string tableId, string columnId, string? search)
    {
        if (tableId == "Users" && IsUsersSettings && users != null)
            return users.ColumnValues(columnId, search, FiltersOf(tableId).Where(f => f.Column != columnId).ToArray());
        if (IsTaxRulesScreen && taxRules != null && tableId == taxRules.TableId)
            return taxRules.ColumnValues(columnId, search, FiltersOf(tableId).Where(f => f.Column != columnId).ToArray());
        if (IsJpkDefinitionsScreen && jpkDefinitions != null && tableId == jpkDefinitions.TableId)
            return jpkDefinitions.ColumnValues(columnId, search, FiltersOf(tableId).Where(f => f.Column != columnId).ToArray());
        if (IsOwnFieldsScreen && ownFields != null && tableId == OwnFieldsViewModel.TableId)
            return ownFields.ColumnValues(columnId, search, FiltersOf(tableId).Where(f => f.Column != columnId).ToArray());
        if (api == null || profile == null) throw new ApiException(401, "Sesja wygasła.");
        var companyId = profile.CompanyId;
        var others = FiltersOf(tableId).Where(f => f.Column != columnId).ToArray();
        var result = tableId switch
        {
            "Contractors" => await api.ContractorColumnValues(companyId, new(new(SearchText.Trim(), Active: ActiveRows.Hides(ShowInactiveContractors, others, columnId) ? true : null,
                VisibleColumns: ContractorTable.VisibleColumns, Filters: others.Length == 0 ? null : others, IncludeOutside: ShowOutsideContractors), columnId, search)),
            "CurrencyRates" when currencies != null => await currencies.RateColumnValues(columnId, search, others),
            "Documents" when documents != null => await documents.ColumnValues(columnId, search, others),
            "KsefInvoices" when ksef != null => await ksef.ColumnValues(columnId, search, others),
            "VatImports" when vatImport != null => vatImport.ColumnValues(columnId, search, others),
            DeclarationsViewModel.TableId when declarations != null => declarations.ColumnValues(columnId, search, others),
            SocialContributionsViewModel.TableId when socialContributions != null => socialContributions.ColumnValues(columnId, search, others),
            KpirViewModel.TableId when kpir != null => kpir.ColumnValues(columnId, search, others),
            KpirViewModel.PendingTableId when kpir != null => kpir.PendingColumnValues(columnId, search, others),
            KpirViewModel.InventoriesTableId when kpir != null => kpir.InventoryColumnValues(columnId, search, others),
            KpirInventoryEditor.ItemsTableId when kpir?.Inventory is { } inventory => inventory.ItemColumnValues(columnId, search, others),
            RevenueViewModel.TableId when revenue != null => revenue.ColumnValues(columnId, search, others),
            RevenueViewModel.PendingTableId when revenue != null => revenue.PendingColumnValues(columnId, search, others),
            _ when jpkLedger != null && tableId == jpkLedger.TableId => jpkLedger.ColumnValues(columnId, search, others),
            _ when legacyImport != null && tableId == legacyImport.TableId => legacyImport.ColumnValues(columnId, search, others),
            _ when assets != null && tableId == assets.TableId => assets.ColumnValues(columnId, search, others),
            _ when lumpSum != null && tableId == lumpSum.TableId => lumpSum.ColumnValues(columnId, search, others),
            LedgerVatViewModel.TableId when ledgerVat != null => ledgerVat.ColumnValues(columnId, search, others),
            VatYearViewModel.TableId when vatYear != null => vatYear.ColumnValues(columnId, search, others),
            TaxCalendarViewModel.TableId when taxCalendar != null => taxCalendar.ColumnValues(columnId, search, others),
            TaxReturnViewModel.TableId when taxReturn != null => taxReturn.ColumnValues(columnId, search, others),
            EuSummaryViewModel.TableId when euSummary != null => euSummary.ColumnValues(columnId, search, others),
            EuSummaryViewModel.DocumentsTableId when euSummary != null => euSummary.DocumentColumnValues(columnId, search, others),
            VatRegistersViewModel.PendingTableId when vatRegisters != null => vatRegisters.PendingColumnValues(columnId, search, others),
            VatRegistersViewModel.BadDebtTableId when vatRegisters != null => vatRegisters.BadDebtColumnValues(columnId, search, others),
            DocumentLinesTableId when documents?.Editor is { } lines => lines.LineColumnValues(columnId, search, others),
            DocumentLinesTableId when ActiveDetails is { } details => details.LineValues(columnId, search, others),
            _ when ActiveDetails is { } details && tableId == DocumentSummariesTableId => details.SummaryValues(columnId, search, others),
            _ when ActiveDetails is { } details && tableId == DocumentAdvancesTableId => details.AdvanceValues(columnId, search, others),
            VatSuppliersTableId when jpkVat != null => jpkVat.Suppliers.ColumnValues(columnId, search, others),
            _ when incomeTax != null && tableId == incomeTax.TableId => incomeTax.ColumnValues(columnId, search, others),
            _ when IsVatEntryTable(tableId) && vatRegisters != null && tableId == vatRegisters.TableId => await vatRegisters.ColumnValues(columnId, search, others),
            _ when tableId == DetailTableId && card is { IsDetailTab: true } open => open.DetailColumnValues(columnId, search, others),
            _ when tableId == CardHistoryTableId && card is { IsHistoryTab: true } open => open.HistoryColumnValues(columnId, search, others),
            _ when documentDictionaries != null && tableId == documentDictionaries.TableId => await documentDictionaries.ColumnValues(columnId, search, others),
            "Currencies" when currencies != null => currencies.ColumnValues(columnId, search, others),
            _ => throw new ApiException(409, "Tabela nie jest otwarta.")
        };
        if (profile?.CompanyId != companyId || result.Column != columnId) throw new ApiException(502, "Odpowiedź dotyczy innej firmy lub kolumny.");
        return result;
    }

}
