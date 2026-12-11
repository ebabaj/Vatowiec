using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;
using Xunit;

namespace Vatowiec.Tests;

// ADR-069 §8, §7.6: Lp. JPK robocza — kolejność według daty klucza i Id, od 1 w każdym miesiącu, łączenie części.
public sealed class VatJpkOrderTests
{
    private static VatJpkOrderRow Row(int id, int document, int period, int day, string kind = VatEntryEventKind.Regular, bool jpk = true,
        string? proof = null, string? ksef = null) =>
        new(id, document, period, new DateOnly(period / 100, period % 100, day), kind, jpk, proof, ksef);

    [Fact]
    public void NumbersEachMonthFromOneByDateThenId()
    {
        var positions = VatJpkOrder.Positions([Row(5, 1, 202611, 10), Row(3, 2, 202611, 10), Row(4, 3, 202611, 2), Row(7, 4, 202612, 1)], mergeParts: false);
        Assert.Equal(1, positions[4].Lp);
        Assert.Equal(2, positions[3].Lp); // ten sam dzień — niższe Id pierwsze
        Assert.Equal(3, positions[5].Lp);
        Assert.Equal(1, positions[7].Lp); // nowy miesiąc — od 1
    }

    [Fact]
    public void RowsOutsideFileHaveNoLpAndDoNotShiftOthers()
    {
        var positions = VatJpkOrder.Positions([Row(1, 1, 202611, 1, jpk: false), Row(2, 2, 202611, 2)], mergeParts: true);
        Assert.False(positions.ContainsKey(1));
        Assert.Equal(1, positions[2].Lp);
    }

    // §7.6: części jednego dokumentu w miesiącu — jedna Lp., miejsce według najpóźniejszej daty części.
    [Fact]
    public void MergedPartsShareLpPlacedByLatestDate()
    {
        VatJpkOrderRow[] rows = [Row(1, 10, 202611, 3), Row(2, 10, 202611, 25), Row(3, 20, 202611, 10), Row(4, 10, 202612, 1)];
        var merged = VatJpkOrder.Positions(rows, mergeParts: true);
        Assert.Equal(1, merged[3].Lp);
        Assert.Equal(2, merged[1].Lp);
        Assert.Equal(2, merged[2].Lp);
        Assert.Equal(1, merged[4].Lp); // grudniowa część — osobny miesiąc
        var separate = VatJpkOrder.Positions(rows, mergeParts: false);
        Assert.Equal([1, 2, 3], new[] { separate[1].Lp, separate[3].Lp, separate[2].Lp });
        Assert.Equal([3, 1, 2, 4], VatJpkOrder.Ordered(rows, merged).ToArray());
    }

    // Nie łączy się korekt, ulgi na złe długi ani wierszy o różnych oznaczeniach dowodu i KSeF.
    [Fact]
    public void DoesNotMergeCorrectionsOrDifferentMarkers()
    {
        var positions = VatJpkOrder.Positions([Row(1, 10, 202611, 3), Row(2, 10, 202611, 5, kind: VatEntryEventKind.BadDebt),
            Row(3, 10, 202611, 6, proof: "WEW"), Row(4, 10, 202611, 7, ksef: "BFK"), Row(5, 10, 202611, 8)], mergeParts: true);
        Assert.Equal(positions[1].Lp, positions[5].Lp);
        Assert.Equal(4, new[] { 1, 2, 3, 4 }.Select(id => positions[id].Lp).Distinct().Count());
    }

    [Fact]
    public void SearchValidationRejectsFilterOnLp()
    {
        var columns = TableCatalog.VatSaleEntries.Columns;
        Assert.False(TableFilters.Valid([new TableFilter(VatEntryTable.JpkLp, From: "1")], columns));
        Assert.True(TableFilters.Valid([new TableFilter("K_19", From: "1")], columns));
        Assert.DoesNotContain(TableCatalog.VatSaleEntries.Columns, c => c.Id == "K_40");
        Assert.Contains(TableCatalog.VatPurchaseEntries.Columns, c => c.Id == "K_40");
        Assert.True(TablePeriods.ValidVat(new TablePeriod(TablePeriods.VatPeriod, 202611, 202612)));
        Assert.False(TablePeriods.Valid(new TablePeriod(TablePeriods.VatPeriod, 202611, 202611)));
    }
}
