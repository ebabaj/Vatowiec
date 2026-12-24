using System.IO.Compression;
using System.Xml.Linq;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-094: zapis tabeli do arkusza XLSX — zawartość pliku i zakres danych z ekranu.
public sealed class SheetExportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "vatowiec-arkusze-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> opened = [];
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public SheetExportTests() => ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    private async Task<MainViewModel> Open(WorkspaceTestApi api)
    {
        api.AdditionalPermissions = ["ViewDocuments", "EditDocuments"];
        var model = await TableViewTests.Open(api);
        model.FileOpener = path => { opened.Add(path); return Task.CompletedTask; };
        return model;
    }

    // Komórki arkusza: adres → (tekst albo liczba, kod formatu).
    private static Dictionary<string, (string Value, bool IsText, string? Format, bool Bold)> Read(byte[] content, out XDocument sheet)
    {
        using var zip = new ZipArchive(new MemoryStream(content));
        XDocument Part(string name) { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
        sheet = Part("xl/worksheets/sheet1.xml");
        var styles = Part("xl/styles.xml");
        var formats = styles.Descendants(Main + "numFmt").ToDictionary(x => (string)x.Attribute("numFmtId")!, x => (string)x.Attribute("formatCode")!);
        var cells = styles.Descendants(Main + "cellXfs").Single().Elements().Select(x => (Format: formats.GetValueOrDefault((string)x.Attribute("numFmtId")!), Bold: (string)x.Attribute("fontId")! == "1")).ToArray();
        return sheet.Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!, c =>
        {
            var text = (string?)c.Attribute("t") == "inlineStr";
            var style = cells[(int?)c.Attribute("s") ?? 0];
            return (text ? c.Descendants(Main + "t").Single().Value : c.Element(Main + "v")!.Value, text, style.Format, style.Bold);
        });
    }

    [Fact]
    public void Build_KeepsNumbersDatesAndText()
    {
        TableColumn[] columns = [new("NIP", "NIP", "Text", 0), new("Netto", "Netto", "Decimal", 1, Format: "N2"), new("Data", "Data", "Date", 2, Format: "dd.MM.yyyy"),
            new("Ilosc", "Ilość", "Decimal", 3, Format: "0.####"), new("Okres", "Miesiąc", "Integer", 4, Format: "0000-00"), new("Jpk", "W pliku JPK", "Boolean", 5, Format: "YesNo"), new("Lp", "Lp.", "Integer", 6)];
        object?[] Row(params object?[] values) => [.. values.Select((value, i) => TableSheets.Value(value, columns[i]))];
        var content = SpreadsheetFile.Build("Rejestr: VAT/zakup", [.. columns.Select(c => new SheetColumn(c.Label, c.Format))],
            [Row("0012345678", 1234.50m, new DateOnly(2026, 11, 2), 5m, 202611, true, 1), Row("=1+1\u0001 <&>", -0.01m, new DateOnly(1890, 1, 1), null, null, false, 2)],
            ["Razem", 1234.49m]);
        var cells = Read(content, out var sheet);
        Assert.Equal(("NIP", true, null, true), cells["A1"]);
        Assert.Equal(("0012345678", true, null, false), cells["A2"]);
        Assert.Equal(("1234.50", false, "#,##0.00", false), cells["B2"]);
        // 2.11.2026 r. — 46328. dzień kalendarza arkusza.
        Assert.Equal(("46328", false, @"dd\.mm\.yyyy", false), cells["C2"]);
        Assert.Equal(new DateOnly(2026, 11, 2), DateOnly.FromDateTime(DateTime.FromOADate(46328)));
        Assert.Equal(("5", false, null, false), cells["D2"]);
        Assert.Equal(("2026-11", true, null, false), cells["E2"]);
        Assert.Equal(("Tak", true, null, false), cells["F2"]);
        Assert.Equal(("1", false, null, false), cells["G2"]);
        Assert.Equal("=1+1 <&>", cells["A3"].Value); Assert.True(cells["A3"].IsText);
        Assert.True(cells["C3"].IsText); Assert.Contains("1890", cells["C3"].Value);
        Assert.False(cells.ContainsKey("D3"));
        Assert.Equal(("1234.49", false, "#,##0.00", true), cells["B4"]);
        Assert.Empty(sheet.Descendants(Main + "f"));
        Assert.Equal("A1:G3", (string)sheet.Descendants(Main + "autoFilter").Single().Attribute("ref")!);
        // Kolumny za „Z” mają adresy dwuliterowe.
        var wide = Read(SpreadsheetFile.Build("", [.. Enumerable.Range(1, 53).Select(i => new SheetColumn("K" + i))], []), out _);
        Assert.Equal(("K27", "K53"), (wide["AA1"].Value, wide["BA1"].Value));
    }

    [Fact]
    public async Task Documents_SaveAllRowsWithVisibleColumns_NeverOverwrite()
    {
        var api = new WorkspaceTestApi();
        api.DocumentList = [.. Enumerable.Range(1, 250).Select(i => api.DocumentList[0] with { Id = i, Number = $"FV {i}/2026" })];
        using var model = await Open(api);
        await model.OpenDocuments();
        Assert.Equal(100, model.Documents!.Rows.Count);
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        Assert.Equal(2, opened.Distinct().Count());
        Assert.StartsWith(Path.Combine(ReportFolders.Reports(model.CurrentCompany), "Arkusze", "Dokumenty_"), opened[0]);
        Assert.Contains(opened[1], model.Message);
        var cells = Read(await File.ReadAllBytesAsync(opened[0]), out var sheet);
        Assert.Equal(251, sheet.Descendants(Main + "row").Count()); // nagłówek i wszystkie dokumenty, bez sumy różnych walut
        Assert.Equal(model.DocumentColumns.Select(c => c.Label), sheet.Descendants(Main + "row").First().Descendants(Main + "t").Select(t => t.Value));
        Assert.Contains(cells.Values, c => c.Value == "FV 250/2026");
    }

    [Fact]
    public async Task IncompleteOrEmptyTable_IsNotSaved()
    {
        var api = new FailingChunkApi();
        api.DocumentList = [.. Enumerable.Range(1, 150).Select(i => api.DocumentList[0] with { Id = i })];
        using var model = await Open(api);
        await model.OpenDocuments();
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        Assert.Empty(opened); Assert.Contains("Serwer niedostępny", model.Message);
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => []);
        Assert.Empty(opened);
        Assert.False(Directory.Exists(root));
    }

    // Przegląd 98c977d, R24: ktoś dodał albo usunął dokument między porcjami — wiersze się przesunęły, więc arkusz byłby niepełny.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ListChangedBetweenChunks_IsNotSaved(bool added)
    {
        var api = new ChangingApi();
        api.DocumentList = [.. Enumerable.Range(1, 250).Select(i => api.DocumentList[0] with { Id = i })];
        using var model = await Open(api);
        await model.OpenDocuments();
        api.DocumentList = added ? [api.DocumentList[0] with { Id = 999 }, .. api.DocumentList] : [.. api.DocumentList.Skip(1)];
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        Assert.Empty(opened);
        Assert.Contains("tabela zmieniła się w trakcie wczytywania", model.Message);
        // Po odświeżeniu lista jest spójna i arkusz powstaje.
        await model.Documents!.Load();
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        Assert.Single(opened);
        Assert.Equal(api.DocumentList.Select(x => x.Id), model.Documents!.Rows.Select(x => x.Id));
    }

    // Weryfikacja przeglądu 98c977d, R24: dwa wiersze zamieniły się miejscami po dwóch stronach granicy porcji — ostatni wczytany wiersz jest
    // ten sam, więc widać to po powtórzeniu (103 wiersze) albo dopiero po ponownym odczycie (zmiana w porcji już wczytanej).
    [Theory]
    [InlineData(0, 102, 103)]
    [InlineData(3, 7, 103)]
    [InlineData(0, 249, 250)]
    public async Task RowsSwappedBetweenChunks_AreNotSaved(int first, int second, int count)
    {
        var api = new ChangingApi();
        api.DocumentList = [.. Enumerable.Range(1, count).Select(i => api.DocumentList[0] with { Id = i })];
        using var model = await Open(api);
        await model.OpenDocuments();
        var changed = api.DocumentList.ToArray();
        (changed[first], changed[second]) = (changed[second], changed[first]);
        api.DocumentList = changed;
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        Assert.Empty(opened);
        Assert.Contains("tabela zmieniła się w trakcie wczytywania", model.Message);
        Assert.Equal(model.Documents!.Rows.Count, model.Documents.Rows.Select(x => x.Id).Distinct().Count());
        await model.Documents.Load();
        await model.SaveTableToSheet("Documents", model.DocumentColumns, () => model.Documents!.Rows);
        Assert.Single(opened);
        Assert.Equal(changed.Select(x => x.Id), model.Documents.Rows.Select(x => x.Id));
    }

    // Suma ewidencji VAT jest osobnym odczytem — zmieniona po wczytaniu listy nie trafia do arkusza.
    [Fact]
    public async Task VatRegister_TotalChangedOnServer_IsNotSaved()
    {
        var item = new VatEntryTableItem(1, 7, "Sale", 1, "Sprzedaż", 202611, 1, null, "FS", "FS 1", new(2026, 11, 2), new(2026, 11, 2), null, "Klient fikcyjny", null,
            "Regular", true, null, false, null, "AAAAAAAAAAE=", [new("K_19", 100m), new("K_20", 23m)], [], 23m);
        var api = new VatApi { VatEntryRows = [item], Sums = new(1, 1, [new("K_19", 100m), new("K_20", 23m)], 23m) };
        using var model = await Open(api);
        await model.OpenVatRegisters();
        api.Sums = new(2, 2, [new("K_19", 200m), new("K_20", 46m)], 46m);
        await model.SaveTableToSheet(model.VatEntryTableId, model.VatEntryColumns, () => model.VatRegisters!.Rows);
        Assert.Empty(opened);
        Assert.Contains("tabela zmieniła się w trakcie wczytywania", model.Message);
    }

    // Domknięcie przeglądu 98c977d, R24: wiersz zmieniony między odczytem wierszy a pierwszym odczytem sum — sumy są już nowe i drugi raz
    // takie same, więc rozjazd pokazują dopiero ponownie odczytane wiersze.
    [Fact]
    public async Task VatRegister_RowChangedBeforeFirstTotals_IsNotSaved()
    {
        var item = new VatEntryTableItem(1, 7, "Sale", 1, "Sprzedaż", 202611, 1, null, "FS", "FS 1", new(2026, 11, 2), new(2026, 11, 2), null, "Klient fikcyjny", null,
            "Regular", true, null, false, null, "AAAAAAAAAAE=", [new("K_19", 100m), new("K_20", 23m)], [], 23m);
        var changed = item with { Amounts = [new("K_19", 200m), new("K_20", 46m)], RowVersion = "AAAAAAAAAAI=" };
        var api = new VatApi { VatEntryRows = [item], Sums = new(1, 1, [new("K_19", 200m), new("K_20", 46m)], 46m) };
        api.BeforeTotals = () => api.VatEntryRows = [changed];
        using var model = await Open(api);
        await model.OpenVatRegisters();
        await model.SaveTableToSheet(model.VatEntryTableId, model.VatEntryColumns, () => model.VatRegisters!.Rows);
        Assert.Empty(opened);
        Assert.Contains("tabela zmieniła się w trakcie wczytywania", model.Message);
        await model.VatRegisters!.Load();
        await model.SaveTableToSheet(model.VatEntryTableId, model.VatEntryColumns, () => model.VatRegisters!.Rows);
        Assert.Single(opened);
    }

    [Fact]
    public async Task VatRegister_TotalComesFromServer_AndNamesReceiptInvoices()
    {
        var item = new VatEntryTableItem(1, 7, "Sale", 1, "Sprzedaż", 202611, 1, null, "FS", "FS 1", new(2026, 11, 2), new(2026, 11, 2), null, "Klient fikcyjny", null,
            "Regular", true, null, false, null, "AAAAAAAAAAE=", [new("K_19", 100m), new("K_20", 23m)], [], 23m);
        var api = new VatApi { VatEntryRows = [item, item with { Id = 2, DocumentId = 8, DocumentNumber = "FP 1", Markers = ["FP"] }], Sums = new(2, 2, [new("K_19", 100m), new("K_20", 23m)], 23m) };
        using var model = await Open(api);
        await model.OpenVatRegisters();
        await model.SaveTableToSheet(model.VatEntryTableId, model.VatEntryColumns, () => model.VatRegisters!.Rows);
        var cells = Read(await File.ReadAllBytesAsync(Assert.Single(opened)), out _);
        var net = cells.Single(c => c.Value.Value == VatEntryTable.Label("K_19")).Key[..^1];
        Assert.Equal(("100", "100", "100"), (cells[net + "2"].Value, cells[net + "3"].Value, cells[net + "4"].Value)); // suma bez FP, nie 200
        Assert.Equal("Razem (bez faktur do paragonów — FP)", cells["A4"].Value);
    }

    [Fact]
    public async Task Kpir_HasTotalOfShownEntries()
    {
        var api = new WorkspaceTestApi { KpirRows = [Entry(1, 100m), Entry(2, 50.5m)] };
        using var model = await Open(api);
        await model.OpenKpir();
        await model.SaveTableToSheet("KpirEntries", model.KpirColumns, () => model.Kpir!.Rows);
        var cells = Read(await File.ReadAllBytesAsync(Assert.Single(opened)), out _);
        var column = cells.Single(c => c.Value.Value == "Pozostałe wydatki").Key[..^1];
        Assert.Equal(("150.5", true), (cells[column + "4"].Value, cells[column + "4"].Bold));
        Assert.Equal("Razem", cells["A4"].Value);
        Assert.Contains(model.KpirOperations, x => x.AutomationId == "KpirSheet");
    }

    private static KpirEntryItem Entry(int id, decimal amount) =>
        new(id, id, new KpirEntryDraft(202611, new DateOnly(2026, 11, 2)) { OtherExpenses = amount }, "AAAAAAAAAAE=", id, "FZ");

    private sealed class VatApi : WorkspaceTestApi
    {
        public VatEntryTotals Sums = new(0, 0, [], 0);
        public Action? BeforeTotals;
        public override Task<VatEntryTotals> VatEntryTotals(Guid companyId, VatEntrySearchRequest value) { BeforeTotals?.Invoke(); return Task.FromResult(Sums); }
    }

    private sealed class ChangingApi : WorkspaceTestApi;

    private sealed class FailingChunkApi : WorkspaceTestApi
    {
        public override Task<DocumentListItem[]> SearchDocuments(Guid companyId, DocumentSearchRequest value) =>
            value.Offset > 0 ? throw new ApiException(503, "Serwer niedostępny.") : base.SearchDocuments(companyId, value);
    }
}
