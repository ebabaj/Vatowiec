using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-057 krok 3: autofiltr — kontrakt, tłumaczenie na SQL z parametrami i model widoku.
public sealed class TableFilterTests
{
    private static TableColumn Column(string id) => TableCatalog.Contractors.Columns.Single(c => c.Id == id);

    [Fact]
    public void Validation_AllowsValuesForListsAndRangesForDatesAndNumbers_Only()
    {
        var columns = TableCatalog.Contractors.Available([]);
        Assert.True(TableFilters.Valid([new("Name", ["Ala"]), new("IsActive", ["true"]), new("CreatedAtUtc", From: "2026-01-01", To: "2026-12-31")], columns));
        Assert.True(TableFilters.Valid([new("TaxId", Empty: true)], columns));
        Assert.False(TableFilters.Valid([new("Pesel", ["x"])], columns)); // bez prawa
        Assert.True(TableFilters.Valid([new("Pesel", ["x"])], TableCatalog.Contractors.Available(["ManageContractorPesel"])));
        Assert.False(TableFilters.Valid([new("Name")], columns)); // brak warunku
        Assert.False(TableFilters.Valid([new("Name", ["a"]), new("Name", ["b"])], columns));
        Assert.False(TableFilters.Valid([new("Name", From: "a")], columns)); // tekst bez zakresu
        Assert.False(TableFilters.Valid([new("CreatedAtUtc", ["2026-01-01"])], columns)); // data z godziną — tylko zakres
        Assert.False(TableFilters.Valid([new("IsActive", ["tak"])], columns));
        Assert.False(TableFilters.Valid([new("CreatedAtUtc", From: "01.01.2026")], columns));
        Assert.False(TableFilters.Valid([new("Removed", ["x"])], columns));
        Assert.False(TableFilters.Valid([new("Name", Enumerable.Repeat("x", TableFilters.MaxValues + 1).ToArray())], columns));
        var rates = TableCatalog.CurrencyRates.Columns;
        Assert.True(TableFilters.Valid([new("Mid", From: "4.1", To: "4.5"), new("EffectiveDate", ["2026-11-02"])], rates));
        Assert.False(TableFilters.Valid([new("Mid", From: "4,1")], rates));
    }

    [Fact]
    public void CanonicalValuesAndLocalMatching_AgreeWithServerRules()
    {
        Assert.Null(TableFilters.Canonical("")); Assert.Equal("true", TableFilters.Canonical(true));
        Assert.Equal("2026-11-02", TableFilters.Canonical(new DateOnly(2026, 11, 2))); Assert.Equal("4.1234", TableFilters.Canonical(4.1234m));
        var name = Column("Name");
        Assert.True(TableFilters.Matches(new("Name", ["Ala"]), name, "Ala"));
        Assert.False(TableFilters.Matches(new("Name", ["Ala"]), name, "Ola"));
        Assert.True(TableFilters.Matches(new("Name", ["Ala"], Empty: true), name, ""));
        Assert.False(TableFilters.Matches(new("Name", ["Ala"]), name, null));
        var mid = TableCatalog.CurrencyRates.Columns.Single(c => c.Id == "Mid");
        Assert.True(TableFilters.Matches(new("Mid", From: "4", To: "4.5"), mid, 4.25m));
        Assert.False(TableFilters.Matches(new("Mid", From: "4", To: "4.5"), mid, 4.51m));
        Assert.False(TableFilters.Matches(new("Mid", From: "4"), mid, null));
    }

    // ADR-079 §19: filtr z wartości komórki — każdy rodzaj kolumny, puste komórki i wartości, które zapisane inaczej są tą samą liczbą.
    [Fact]
    public void CellFilter_MatchesExactlyThatValue()
    {
        static string Shape(TableFilter f) => $"{string.Join("|", f.Values ?? [])};{f.Empty};{f.From};{f.To}";
        TableColumn text = new("T", "T", "Text", 0), money = new("M", "M", "Decimal", 0), whole = new("I", "I", "Integer", 0), yes = new("B", "B", "Boolean", 0),
            day = new("D", "D", "Date", 0), moment = new("C", "C", "DateTime", 0);
        Assert.Equal("Ala ma kota;False;;", Shape(TableFilters.For(text, "Ala ma kota")));
        Assert.Equal("100;False;;", Shape(TableFilters.For(money, 100.00m))); Assert.Equal("-0.5;False;;", Shape(TableFilters.For(money, -0.50m))); Assert.Equal("0;False;;", Shape(TableFilters.For(money, 0m)));
        Assert.Equal("7;False;;", Shape(TableFilters.For(whole, 7))); Assert.Equal("false;False;;", Shape(TableFilters.For(yes, false)));
        Assert.Equal("2026-11-02;False;;", Shape(TableFilters.For(day, new DateOnly(2026, 11, 2))));
        // Data z godziną: cały dzień czasu polskiego (31.12 23:30 UTC to już 1 stycznia).
        Assert.Equal(";False;2027-01-01;2027-01-01", Shape(TableFilters.For(moment, new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero))));
        foreach (var column in new[] { text, money, whole, yes, day, moment })
            foreach (var empty in new object?[] { null, "" })
                Assert.Equal(";True;;", Shape(TableFilters.For(column, empty)));
        Assert.True(TableFilters.Matches(TableFilters.For(money, 100m), money, 100.00m)); Assert.False(TableFilters.Matches(TableFilters.For(money, 100m), money, 100.01m));
        Assert.True(TableFilters.Matches(new("M", ["100.00"]), money, 100m));
        Assert.True(TableFilters.Matches(TableFilters.For(text, null), text, "")); Assert.False(TableFilters.Matches(TableFilters.For(text, null), text, "x"));
        // Tekst wyglądający jak liczba zostaje tekstem; długie uwagi też dają się wybrać.
        Assert.Equal("0100;False;;", Shape(TableFilters.For(text, "0100"))); Assert.False(TableFilters.Matches(TableFilters.For(text, "0100"), text, "100"));
        Assert.True(TableFilters.Valid([TableFilters.For(text, new string('x', TableFilters.MaxValueLength))], [text]));
        Assert.False(TableFilters.Valid([TableFilters.For(text, new string('x', TableFilters.MaxValueLength + 1))], [text]));
        // Pola własne (ADR-089 §12): kwota, tekst i data z osobnej tabeli wartości.
        OwnValue[] own = [new("kwota", Amount: 12.50m), new("opis", Text: "abc"), new("dzien", Date: new(2026, 5, 1))];
        object? Own(string name) => OwnColumns.Cell(own, OwnColumns.Id(name));
        Assert.Equal(["12.5;False;;", "abc;False;;", "2026-05-01;False;;", ";True;;"],
            new[] { TableFilters.For(money, Own("kwota")), TableFilters.For(text, Own("opis")), TableFilters.For(day, Own("dzien")), TableFilters.For(text, Own("brak")) }.Select(Shape));
    }

    [Fact]
    public void EveryContractorFilterTranslatesToParameterizedSql()
    {
        using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer().Options, new CompanyContext(Guid.NewGuid()));
        foreach (var column in TableCatalog.Contractors.Columns)
        {
            var value = column.DataType switch { "Boolean" => "true", "Date" => "2026-11-02", "Decimal" => "4.5", "Integer" => "7", _ => "fictional-filter" };
            TableFilter filter = TableFilters.HasValueList(column) ? new(column.Id, [value], Empty: true) : new(column.Id, From: "2026-11-01", To: "2026-11-30");
            Assert.True(TableFilters.Valid([filter], TableCatalog.Contractors.Columns));
            var sql = TableFiltering.Apply(ContractorTableQuery.Rows(db), [filter], ContractorTableQuery.SortKey).Take(101).ToQueryString();
            var body = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];
            Assert.DoesNotContain("fictional-filter", body); Assert.DoesNotContain("2026-11", body);
            Assert.Contains("@", body);
        }
        using var rates = new SystemDbContext(new DbContextOptionsBuilder<SystemDbContext>().UseSqlServer().Options);
        foreach (var column in TableCatalog.CurrencyRates.Columns)
        {
            TableFilter filter = column.DataType switch
            {
                "Decimal" => new(column.Id, ["4.5"], true, "4", "5"),
                "Date" => new(column.Id, ["2026-11-02"], true, "2026-11-01", "2026-11-30"),
                _ => new(column.Id, ["EUR"], true)
            };
            var sql = TableFiltering.Apply(rates.ExchangeRates.AsNoTracking(), [filter], ExchangeRateTableQuery.SortKey).Take(101).ToQueryString();
            Assert.Contains("WHERE", sql);
        }
    }

    [Fact]
    public async Task Model_SendsFilters_ValuesUseOtherFilters_HiddenColumnFilterWaits_CompanyChangeClears()
    {
        var api = new WorkspaceTestApi(); using var model = await TableViewTests.Open(api);
        await model.ApplyFilter("Contractors", "Code", new("Code", ["FIXTURE"]));
        Assert.Equal(new[] { new TableFilter("Code", ["FIXTURE"]) }.Select(f => (f.Column, string.Join(",", f.Values!))),
            api.LastSearch!.Filters!.Select(f => (f.Column, string.Join(",", f.Values!))));
        Assert.Equal(0, api.LastSearch.Offset); Assert.StartsWith("Kontrahenci: ", model.StatusCountText);
        await model.ApplyFilter("Contractors", "Name", new("Name", Empty: true));
        var values = await model.ColumnValues("Contractors", "Code", "FIX");
        Assert.Equal(3, values.Values.Length);
        Assert.Equal("FIX", api.LastValues!.Search); Assert.Equal("Code", api.LastValues.Column);
        Assert.Equal(new[] { "Name" }, api.LastValues.Table.Filters!.Select(f => f.Column)); // bez filtra tej kolumny
        // Filtr kolumny ukrytej czeka — nie trafia do zapytania, wraca po pokazaniu kolumny.
        await model.ChangeColumnVisibility("Contractors", "Name", false);
        await model.LoadContractors();
        Assert.Equal(new[] { "Code" }, api.LastSearch.Filters!.Select(f => f.Column));
        await model.ChangeColumnVisibility("Contractors", "Name", true); await model.LoadContractors();
        Assert.Equal(2, api.LastSearch.Filters!.Length);
        // Filtr niepoprawny albo dla kolumny spoza tabeli jest ignorowany.
        await model.ApplyFilter("Contractors", "Code", new("Code", From: "a"));
        await model.ApplyFilter("Contractors", "Pesel", new("Pesel", ["x"]));
        Assert.Equal(2, model.ContractorFilters.Length);
        await model.ApplyFilter("Contractors", "Code", null);
        Assert.Equal(new[] { "Name" }, api.LastSearch.Filters!.Select(f => f.Column));
        await model.ClearFilters("Contractors"); Assert.Null(api.LastSearch.Filters); Assert.Empty(model.ContractorFilters);
        await model.ApplyFilter("Contractors", "Code", new("Code", ["FIXTURE"]));
        await model.ChangeCompany(); model.SelectedCompany = model.Companies[1]; await model.OpenCompany(); await model.NavigateContractors();
        Assert.Empty(model.ContractorFilters); Assert.Null(api.LastSearch.Filters);
    }

    [Fact]
    public async Task CurrencyDictionary_FiltersAndCountsLocally()
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ManageCurrencies"],
            CurrencyData = [new(WorkspaceTestApi.A, "EUR", "euro", true, "AAAAAAAAAAE="), new(WorkspaceTestApi.A, "USD", "dolar", false, "AAAAAAAAAAE="),
                new(WorkspaceTestApi.A, "PLN", "złoty", true, "AAAAAAAAAAE=")]
        };
        using var model = await TableViewTests.Open(api);
        await model.OpenCurrencies(true);
        var activity = await model.ColumnValues("Currencies", "IsActive", null);
        Assert.Equal(new[] { ("false", 1), ("true", 2) }, activity.Values.Select(v => (v.Value!, v.Count)));
        await model.ApplyFilter("Currencies", "IsActive", new("IsActive", ["true"]));
        Assert.Equal(new[] { "EUR", "PLN" }, model.Currencies!.VisibleCurrencyRows.Select(x => x.Code).Order());
        var codes = await model.ColumnValues("Currencies", "Code", "u");
        Assert.Equal(new[] { "EUR" }, codes.Values.Select(v => v.Value)); // liczone przy filtrze statusu
        // Autofiltr stanu pokazuje nieaktywne mimo domyślnego ukrycia; bez filtra — tylko aktywne albo wszystkie z ptaszkiem.
        await model.ApplyFilter("Currencies", "IsActive", new("IsActive", ["false"]));
        Assert.Equal("USD", Assert.Single(model.Currencies!.VisibleCurrencyRows).Code);
        await model.ClearFilters("Currencies");
        Assert.Equal(2, model.Currencies!.VisibleCurrencyRows.Length);
        model.Currencies!.ShowInactive = true;
        Assert.Equal(3, model.Currencies!.VisibleCurrencyRows.Length);
    }

    // ADR-109: sortowanie w pamięci odczytuje wartość kolumny raz na wiersz (przy dużej księdze każde porównanie liczyło ją od nowa).
    [Fact]
    public void SortLocally_ReadsEachValueOnce_EmptyLastAndStable()
    {
        (int Id, string? Name, decimal? Amount)[] rows = [.. Enumerable.Range(0, 500).Select(i => (i, i % 7 == 0 ? null : $"ł{i % 5}", i % 11 == 0 ? (decimal?)null : i % 13))];
        var reads = 0;
        object? Value((int Id, string? Name, decimal? Amount) row, string column) { reads++; return column == "Name" ? row.Name : row.Amount; }
        var sorted = MainViewModel.SortLocally(rows, [new("Name", false), new("Amount", true)], Value);
        Assert.Equal(rows.Length * 2, reads);
        Assert.Equal(rows.OrderBy(x => x.Name is null).ThenBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Amount is null).ThenByDescending(x => x.Amount).ThenBy(x => x.Id), sorted);
    }

    // ADR-057 krok 6b: listy w pamięci — liczby na liście wartości po wartości, data z godziną po dniu lokalnym.
    [Fact]
    public void LocalTable_ValuesSortNumbersAndFilterDateTimeByLocalDay()
    {
        var day = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        VatImportRow Row(int id, int sale) => new(WorkspaceTestApi.ImportItem(id, false, 0) with { SaleRows = sale, ImportedAtUtc = day.AddDays(id) });
        VatImportRow[] rows = [Row(1, 9), Row(2, 10), Row(3, 10), Row(4, 100)];
        object? Cell(VatImportRow row, string column) => row.Cell(column);

        var values = LocalTable.Values(rows, TableCatalog.VatImports, "SaleRows", [], null, Cell);
        Assert.Equal(new[] { ("9", 1), ("10", 2), ("100", 1) }, values.Values.Select(v => (v.Value!, v.Count)));
        var local = DateOnly.FromDateTime(day.AddDays(2).ToLocalTime().DateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var matched = LocalTable.Apply(rows, TableCatalog.VatImports, [new("SaleRows", true)],
            [new("ImportedAtUtc", From: local, To: local)], Cell);
        Assert.Equal(new[] { 2 }, matched.Select(x => x.Item.Id));
        Assert.Equal(new[] { 4, 2, 3, 1 }, LocalTable.Apply(rows, TableCatalog.VatImports, [new("SaleRows", true)], [], Cell).Select(x => x.Item.Id));
        Assert.Equal(new[] { 3, 4 }, LocalTable.Apply(rows, TableCatalog.VatImports, [], [new("SaleRows", From: "10", To: "100"), new("Id", From: "3")], Cell).Select(x => x.Item.Id));
    }
}
