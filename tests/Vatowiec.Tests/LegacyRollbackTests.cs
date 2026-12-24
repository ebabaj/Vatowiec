using Vatowiec.Core.Application.Legacy;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 §10.11: wycofanie importu usuwa tylko to, co założył import i czego nikt w Vatowcu nie zmienił ani nie wskazał.
public sealed class LegacyRollbackTests
{
    private static LegacyRollbackDocument Doc(int id, bool touched = false, bool used = false) => new(id, $"FS {id}", touched, used);
    private static LegacyRollbackItem Vat(int id, int document, int period, bool imported = true, bool touched = false, int? related = null) =>
        new(LegacyRollbackKinds.VatEntry, id, $"VAT {id}", [document], ClosedPeriodAreas.Vat, [period], imported, touched, related);
    private static LegacyRollbackItem Kpir(int id, int document, int period, bool imported = true, bool touched = false) =>
        new(LegacyRollbackKinds.Kpir, id, $"KPiR {id}", [document], ClosedPeriodAreas.Pit, [period], imported, touched);

    [Fact]
    public void UntouchedImport_IsRemovedWithItsEntriesAndMonths()
    {
        var plan = LegacyRollback.Plan([Doc(1), Doc(2)], [Vat(10, 1, 202401), Vat(11, 2, 202402), Kpir(20, 1, 202401)], [new(2, 1)]);
        Assert.Equal([1, 2], plan.Documents);
        Assert.Equal([10, 11, 20], plan.Items.Select(x => x.Id).Order());
        Assert.Empty(plan.Kept);
        Assert.Equal([("PIT", 202401), ("VAT", 202401), ("VAT", 202402)], plan.Periods);
    }

    [Fact]
    public void DocumentChangedInVatowiec_StaysWholeWithItsEntries()
    {
        var plan = LegacyRollback.Plan([Doc(1, touched: true), Doc(2)], [Vat(10, 1, 202401), Kpir(20, 1, 202401), Vat(11, 2, 202402)], []);
        Assert.Equal([2], plan.Documents);
        Assert.Equal([11], plan.Items.Select(x => x.Id));
        // Wpisy dokumentu, który zostaje, nie mają osobnych pozycji.
        Assert.Equal([new LegacyRollbackKeptItem("FS 1", LegacyRollback.Touched)], plan.Kept);
        Assert.Equal([("VAT", 202402)], plan.Periods);
    }

    [Fact]
    public void OwnWorkInVatowiec_KeepsTheDocument()
    {
        // Wpis księgi dodany w Vatowcu, poprawiony wiersz ewidencji i wskazanie spoza importu.
        var plan = LegacyRollback.Plan([Doc(1), Doc(2), Doc(3, used: true)],
            [Vat(10, 1, 202401), Kpir(20, 1, 202401, imported: false), Vat(11, 2, 202401, touched: true), Vat(12, 3, 202401)], []);
        Assert.Empty(plan.Documents);
        Assert.Empty(plan.Items);
        Assert.Equal([LegacyRollback.HasOwn, LegacyRollback.HasOwn, LegacyRollback.Used, LegacyRollback.Touched], plan.Kept.Select(x => x.Reason));
        Assert.Equal("VAT 11", plan.Kept[^1].Label);
    }

    [Fact]
    public void Relations_KeepWhatAKeptDocumentPointsTo()
    {
        // 4 (spoza importu) wskazuje na 1; 2 zmieniony wskazuje na 3; 5 wskazuje na 6 i oba odchodzą.
        var plan = LegacyRollback.Plan([Doc(1), Doc(2, touched: true), Doc(3), Doc(5), Doc(6)], [], [new(4, 1), new(2, 3), new(5, 6)]);
        Assert.Equal([5, 6], plan.Documents);
        Assert.Equal([("FS 1", LegacyRollback.Referenced), ("FS 2", LegacyRollback.Touched), ("FS 3", LegacyRollback.Referenced)], plan.Kept.Select(x => (x.Label, x.Reason)));
    }

    [Fact]
    public void EntryPointedByRemainingEntry_StaysAndKeepsItsDocument()
    {
        // Zapłata po uldze na złe długi (wpis z Vatowca, dokument spoza importu) wskazuje na zmniejszenie z importu.
        var plan = LegacyRollback.Plan([Doc(1)], [Vat(10, 1, 202401), Vat(30, 9, 202405, imported: false, related: 10)], []);
        Assert.Empty(plan.Documents);
        Assert.Empty(plan.Items);
        Assert.Equal([("FS 1", LegacyRollback.HasOwn), ("VAT 10", LegacyRollback.EntryUsed)], plan.Kept.Select(x => (x.Label, x.Reason)));
    }

    [Fact]
    public void Assets_ChangedCardKeepsItsDocuments()
    {
        LegacyRollbackItem Asset(int id, int document, bool touched) => new(LegacyRollbackKinds.Asset, id, $"Środek {id}", [document], ClosedPeriodAreas.Pit, [202403], true, touched);
        var plan = LegacyRollback.Plan([Doc(1), Doc(2)], [Asset(40, 1, true), Asset(41, 2, false), Vat(10, 1, 202401)], []);
        Assert.Equal([2], plan.Documents);
        Assert.Equal([41], plan.Items.Select(x => x.Id));
        Assert.Equal([("FS 1", LegacyRollback.HasOwn), ("Środek 40", LegacyRollback.AssetTouched)], plan.Kept.Select(x => (x.Label, x.Reason)));
        Assert.Equal([("PIT", 202403)], plan.Periods);
    }
}
