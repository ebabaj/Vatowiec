using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-094: „Zapisz do arkusza” — każda tabela programu (menu nagłówka), a w ewidencjach i na liście dokumentów także operacja po prawej.
public sealed partial class MainViewModel
{
    private const string SheetHint = "Tabela z ekranu — widoczne kolumny, filtry i kolejność, wszystkie wiersze — jako plik XLSX dla LibreOffice, OpenOffice i Excela. Kwoty są liczbami, daty datami. Plik w Dokumenty\\[Firma]\\Raporty\\Arkusze.";

    private WorkspaceOperation SheetOperation(string id, string tableId, Func<TableColumn[]> columns, Func<IEnumerable<object>> rows, bool gap = false) =>
        DocumentOperation("Zapisz do arkusza", id, () => Fire(() => SaveTableToSheet(tableId, columns(), rows)), () => FileOpener != null, gap, SheetHint);

    // rows — bieżące wiersze ekranu; lista doczytywana porcjami jest najpierw wczytywana do końca. Niepełnej tabeli program nie zapisuje.
    public async Task SaveTableToSheet(string tableId, TableColumn[] columns, Func<IEnumerable<object>> rows)
    {
        if (!CanInteract || FileOpener is not { } open) return;
        var company = selectedCompany?.CompanyId;
        while (!IsShifted(tableId) && HasMoreRows(tableId))
        {
            var before = rows().Count();
            await LoadMoreRows(tableId);
            if (selectedCompany?.CompanyId != company) return;
            if (rows().Count() > before) continue;
            // Powód (np. brak połączenia) pokazała już sama operacja doczytania.
            if (message.Length == 0) Report("Nie zapisano arkusza — nie udało się wczytać wszystkich wierszy tabeli. Spróbuj ponownie.");
            return;
        }
        await Run(async () =>
        {
            if (IsShifted(tableId) || !await IsCurrent(tableId))
            {
                Report("Nie zapisano arkusza — tabela zmieniła się w trakcie wczytywania, więc część wierszy mogłaby się powtórzyć albo zniknąć. Odśwież tabelę i zapisz ją ponownie.");
                return;
            }
            var shown = rows().ToArray();
            if (shown.Length == 0) { Report("Nie zapisano arkusza — tabela nie ma wierszy."); return; }
            if (shown.Length > SpreadsheetFile.MaxRows) { Report($"Nie zapisano arkusza — tabela ma {shown.Length} wierszy, a arkusz mieści najwyżej {SpreadsheetFile.MaxRows}. Zawęź ją filtrem."); return; }
            var name = SheetTitle(tableId);
            var (totals, label) = SheetTotals(tableId, columns, shown);
            shown = [.. shown.Where(x => x is not VatYearTableRow { IsTotal: true })]; // suma roku jest wierszem „Razem” arkusza
            var content = await Task.Run(() => TableSheets.Build(name, columns, shown, totals, label));
            var directory = Path.Combine(profile is { } opened ? ReportFolders.Reports(opened.Name) : Path.Combine(ReportFolders.DocumentsRoot, "VATowiec"), TableSheets.Folder);
            string path;
            try { path = await TableSheets.Save(directory, name + SheetPeriod(tableId), content, DateTime.Now); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Report("Nie udało się zapisać arkusza w " + directory + " — sprawdź, czy na dysku jest miejsce i czy masz prawo zapisu w tym katalogu."); return; }
            Report($"Arkusz zapisano w {path} (wierszy: {shown.Length}).");
            await open(path);
        });
    }

    private bool HasMoreRows(string tableId) => tableId switch
    {
        "Contractors" => hasNextPage && contractorsLoaded,
        "CurrencyRates" => Currencies?.HasNextRates == true,
        "Documents" => documents?.HasMore == true,
        "KsefInvoices" => Ksef?.HasMore == true,
        _ when IsVatEntryTable(tableId) => vatRegisters?.HasMore == true,
        _ when tableId.StartsWith(TableCatalog.DictionaryPrefix, StringComparison.Ordinal) => DocumentDictionaries?.HasMore == true,
        _ => false
    };

    // Wiersze przesunęły się na serwerze między porcjami (TableChunks) — lista może mieć powtórzenia albo braki.
    private bool IsShifted(string tableId) => tableId switch
    {
        "Contractors" => contractorChunks.Shifted,
        "CurrencyRates" => Currencies?.IsRatesShifted == true,
        "Documents" => documents?.IsShifted == true,
        "KsefInvoices" => Ksef?.IsShifted == true,
        _ when IsVatEntryTable(tableId) => vatRegisters?.IsShifted == true,
        _ when tableId.StartsWith(TableCatalog.DictionaryPrefix, StringComparison.Ordinal) => DocumentDictionaries?.IsShifted == true,
        _ => false
    };

    // Przed zapisem: wczytana lista (i jej suma) jest taka sama jak na serwerze. Tabele czytane w całości są jedną odpowiedzią serwera.
    private Task<bool> IsCurrent(string tableId) => tableId switch
    {
        "Contractors" => contractorChunks.IsCurrent(contractors),
        "CurrencyRates" => Currencies?.AreRatesCurrent(),
        "Documents" => documents?.IsCurrent(),
        "KsefInvoices" => Ksef?.IsCurrent(),
        _ when IsVatEntryTable(tableId) => vatRegisters?.IsCurrent(),
        _ when tableId.StartsWith(TableCatalog.DictionaryPrefix, StringComparison.Ordinal) => DocumentDictionaries?.IsCurrent(),
        _ => null
    } ?? Task.FromResult(true);

    // ADR-057: kolejna porcja listy — przy przewinięciu tabeli do końca i przed zapisem do arkusza.
    public Task LoadMoreRows(string? tableId) => tableId switch
    {
        "Contractors" => LoadMoreContractors(),
        "CurrencyRates" => Currencies?.LoadMoreRates() ?? Task.CompletedTask,
        "Documents" => documents?.LoadMore() ?? Task.CompletedTask,
        "KsefInvoices" => Ksef?.LoadMore() ?? Task.CompletedTask,
        VatEntryTable.SaleTableId or VatEntryTable.PurchaseTableId => vatRegisters?.LoadMore() ?? Task.CompletedTask,
        { } id when id.StartsWith(TableCatalog.DictionaryPrefix, StringComparison.Ordinal) => DocumentDictionaries?.LoadMore() ?? Task.CompletedTask,
        _ => Task.CompletedTask
    };

    // Suma tylko tam, gdzie jej znaczenie jest jednoznaczne. Ewidencja VAT — sumy serwera (te same, co pod tabelą): faktury do paragonów (FP) są
    // w wierszach, ale nie w sumie. Lista dokumentów miesza waluty oraz sprzedaż z zakupem, więc sumy nie ma.
    private (IReadOnlyDictionary<string, decimal>? Totals, string Label) SheetTotals(string tableId, TableColumn[] columns, object[] rows)
    {
        if (tableId is KpirViewModel.TableId or RevenueViewModel.TableId) return (TableSheets.Sum(columns, rows), "Razem");
        if (tableId == VatYearViewModel.TableId) return VatYearViewModel.SheetTotals(columns, rows);
        if (tableId == IncomeTaxViewModel.TableOf(IncomeTaxViewModel.Periods) || tableId == IncomeTaxViewModel.EveryoneTable) return IncomeTaxViewModel.SheetTotals(columns, rows);
        if (tableId is IncomeTaxViewModel.CompanyTable or LumpSumViewModel.CompanyTable) return TaxYearViewModel.CompanySheetTotals(columns, rows);
        if (tableId == LumpSumViewModel.EveryoneTable) return LumpSumViewModel.SheetTotals(columns, rows);
        if (!IsVatEntryTable(tableId) || vatRegisters?.Totals is not { } sums) return (null, "");
        var totals = VatEntryTable.Fields(tableId == VatEntryTable.SaleTableId).ToDictionary(field => field, field => sums.Amounts.FirstOrDefault(x => x.Field == field)?.Amount ?? 0m);
        totals[VatEntryTable.TaxTotal] = sums.TaxTotal; totals[VatEntryTable.RateNet] = sums.RateNet; totals[VatEntryTable.RateVat] = sums.RateVat;
        return (totals, rows.OfType<VatEntryTableRowView>().Any(x => x.Item.Markers.Contains("FP")) ? "Razem (bez faktur do paragonów — FP)" : "Razem");
    }

    private string SheetTitle(string tableId) => tableId.StartsWith(TableCatalog.DictionaryPrefix, StringComparison.Ordinal) && DocumentDictionaries?.Definition is { } dictionary
        ? dictionary.Label : TableDisplayNames.For(tableId);

    private string SheetPeriod(string tableId)
    {
        (int From, int To)? period = tableId switch
        {
            VatYearViewModel.TableId => vatYear is { } y ? (y.Year * 100 + 1, y.Year * 100 + 12) : null,
            TaxReturnViewModel.TableId => taxReturn is { } t ? (t.Year * 100 + 1, t.Year * 100 + 12) : null,
            "Documents" => documents is { } d ? (d.Period.Value.From, d.Period.Value.To) : null,
            "KsefInvoices" => Ksef is { } k ? (k.Period.Value.From, k.Period.Value.To) : null,
            KpirViewModel.TableId => kpir is { } b ? (b.Period.From, b.Period.To) : null,
            RevenueViewModel.TableId => revenue is { } r ? (r.Period.From, r.Period.To) : null,
            EuSummaryViewModel.TableId or EuSummaryViewModel.DocumentsTableId => euSummary is { } e ? (e.Period.From, e.Period.To) : null,
            _ when IsVatEntryTable(tableId) => vatRegisters is { } v ? (v.Period.Value.From, v.Period.Value.To) : null,
            _ => null
        };
        return period is not { } p ? "" : $"_{p.From / 100}-{p.From % 100:00}" + (p.To == p.From ? "" : $"_{p.To / 100}-{p.To % 100:00}");
    }
}
