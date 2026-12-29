using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-082 §11: zestawienie sum pod księgą pokazuje dokładnie kwoty KpirTotals z serwera. Układ w oknie sprawdza DocumentWindowChecks.KpirSumsMatchServer.
public sealed class KpirSummaryTests
{
    // Każda kwota inna, więc zamiana kolumn albo wierszy od razu wychodzi.
    internal static readonly KpirTotals Month = new(12345.67m, 201.02m, 12546.69m, 4003.04m, 105.06m, 3007.08m, 1409.10m, 4416.18m, 11.12m, 13.14m);
    internal static readonly KpirTotals Year = new(1234567.89m, 2201.02m, 1236768.91m, 440003.04m, 1105.06m, 33007.08m, 14009.10m, 47016.18m, 111.12m, 113.14m);
    private static AmountTable Table(KpirTotals month, KpirTotals year, int from = 202611, int? to = null) => KpirViewModel.TotalsOf(new(from, [], month, year, null, null, to));
    private static AmountColumn[] Columns(AmountTable table) => [.. table.Groups.SelectMany(x => x)];

    [Fact]
    public void EveryAmount_IsTakenFromServer()
    {
        var columns = Columns(Table(Month, Year));
        (string Label, Func<KpirTotals, decimal> Amount, bool IsTotal)[] expected =
        [
            ("Sprzedaż", x => x.SalesRevenue, false), ("Pozostałe", x => x.OtherRevenue, false), ("Razem przychód", x => x.TotalRevenue, true),
            ("Zakup towarów", x => x.PurchaseGoods, false), ("Koszty uboczne", x => x.IncidentalCosts, false),
            ("Wynagrodzenia", x => x.Salaries, false), ("Pozostałe", x => x.OtherExpenses, false), ("Razem wydatki", x => x.TotalExpenses, true),
            ("Kolumna wolna", x => x.FreeAmount, false), ("Koszty B+R", x => x.ResearchAmount, false)
        ];
        Assert.Equal(expected.Select(x => (x.Label, x.Amount(Month), x.Amount(Year), x.IsTotal)), columns.Select(x => (x.Label, x.Values[0], x.Values[1], x.IsTotal)));
        // Żadna kwota KpirTotals nie zostaje pominięta — także dodana w przyszłości.
        Assert.Equal(typeof(KpirTotals).GetProperties().Where(x => x.PropertyType == typeof(decimal)).Select(x => (decimal)x.GetValue(Year)!).Order(), columns.Select(x => x.Values[1]).Order());
    }

    [Fact]
    public void TotalsAreShownAsServerCounted_NotRecalculated()
    {
        var columns = Columns(Table(Month with { TotalRevenue = 1m, TotalExpenses = 2m }, Year));
        Assert.Equal([1m, 2m], columns.Where(x => x.IsTotal).Select(x => x.Values[0]));
    }

    [Fact]
    public void RareColumns_AreShownOnlyWithAmount()
    {
        var none = Table(Month with { FreeAmount = 0, ResearchAmount = 0 }, Year with { FreeAmount = 0, ResearchAmount = 0 });
        Assert.Equal((3, 8), (none.Groups.Length, Columns(none).Length));
        // Kwota tylko od początku roku też się liczy.
        var yearOnly = Table(Month with { FreeAmount = 0, ResearchAmount = 0 }, Year with { FreeAmount = 0 });
        Assert.Equal((0m, 113.14m), (Assert.Single(yearOnly.Groups[^1]).Values[0], yearOnly.Groups[^1][0].Values[1]));
    }

    [Fact]
    public void Rows_NameThePeriod_AndHintsNameTheColumn()
    {
        Assert.Equal(["11.2026", "Od początku roku"], Table(Month, Year).Rows);
        var quarter = Table(Month, Year, 202610, 202612);
        Assert.Equal(["10–12.2026", "Od początku roku"], quarter.Rows);
        Assert.EndsWith("od początku roku do 12.2026.", quarter.Hint);
        var columns = Columns(Table(Month, Year));
        var catalog = TableCatalog.KpirEntries.Columns;
        Assert.Equal(catalog.Single(x => x.Id == "SalesRevenue").Hint, columns[0].Hint);
        Assert.StartsWith("Zakup towarów i materiałów. ", columns[3].Hint);
        // Dwa skrócone nagłówki „Pozostałe” rozróżnia pełna nazwa w dymku.
        Assert.Equal(["Pozostałe przychody", "Pozostałe wydatki"], columns.Where(x => x.Label == "Pozostałe").Select(x => x.Name));
        Assert.StartsWith("Pozostałe przychody. ", columns[1].Hint);
        Assert.All(columns, x => Assert.False(string.IsNullOrWhiteSpace(x.Hint)));
    }
}
