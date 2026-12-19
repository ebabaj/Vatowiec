using System.Globalization;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 krok 5: środki trwałe i wyposażenie starego programu (bez bazy).
public sealed class LegacyAssetsTests
{
    private static string N(decimal x) => x.ToString("0.00", CultureInfo.InvariantCulture);

    // Środek za 12 000 zł, 10% rocznie od czerwca 2023 r.; done — ile odpisów ma dokument kosztu, pozostałe są zaplanowane z góry.
    private static LegacyFixture Data(int done = 3, int planned = 6, decimal posted = 100m, string symbol = "412", params (string Field, string Value)[] extra)
    {
        var x = LegacyFixture.Company();
        (string, string)[] values = [("NR_ST", "001"), ("NR_INW", "7"), ("OPIS", "Frezarka fikcyjna"), ("KRST", symbol), ("DATA", "2023.05.20"), ("STAWKA", "10.00"), ("WAR_POCZ", "12000.00"), ("PODSTAWA", "12000.00"), ("NR_DOK", "Z00001")];
        x.Add("ST", [.. values.Where(v => extra.All(e => e.Field != v.Item1)), .. extra]);
        for (var i = 0; i < planned; i++)
        {
            var month = $"2023.{6 + i:00}";
            WriteOff(x, month, 100m, i < done ? $"M{i}" : "");
            if (i < done) Posted(x, $"M{i}", month, posted);
        }
        return x;
    }

    private static void WriteOff(LegacyFixture x, string month, decimal amount, string document, decimal basis = 12000m, decimal rate = 10m, string asset = "001") =>
        x.Add("STP", ("NR_ST", asset), ("RM", month), ("PODSTAWA", N(basis)), ("STAWKA", N(rate)), ("ODPIS", N(amount)), ("NR_DOK", document));

    private static void Posted(LegacyFixture x, string document, string month, decimal amount) => x
        .Add("KD", ("NR_DOK", document), ("DATA", month + ".28"), ("RD", "PK"), ("NDK", "AM/" + document), ("DST_KLI", "0000"), ("OPIS_ZG", "Amortyzacja"), ("KWOTA", N(-amount)), ("ZK", "K"))
        .Add("KP", ("NR_DOK", document), ("KAT_KP", "K1"), ("KWOTA", N(-amount)), ("RMD", month));

    private static LegacyAssetSetup Setup(string? form = IncomeTaxForms.Scale, string[]? without = null, params string[] numbers)
    {
        string[] keys = ["Z00001", "M0", "M1", "M2", "M3", "M4", "M5"];
        return new(_ => form is null ? null : new(form, 202301), keys.Except(without ?? []).Select((key, i) => (key, Value: new LegacyAssetDocument(101 + i, key == "Z00001" ? "ABC/7" : "AM/" + key, new(2023, 5, 12), null)))
            .ToDictionary(x => x.key, x => x.Value), numbers.ToHashSet(StringComparer.CurrentCultureIgnoreCase));
    }

    private static LegacyAssetPlan One(LegacyFixture data, LegacyAssetSetup? setup = null, LegacyMovedAsset? moved = null, int? startYear = null) =>
        Assert.Single(LegacyAssets.Plan(LegacyPackage.Read(data.Zip()), setup ?? Setup(), moved is null ? [] : [moved], startYear));

    private static AssetPlan Continue(LegacyAssetPlan plan) => AssetCard.Plan(plan.Card!.Data, plan.Card.Events, [.. plan.Card.Data.Openings!.Select(x => new DepreciationBooked(x.Period, AssetWriteOffKinds.Opening, x.Amount, x.Cost))],
        new(new TaxRuleBook([]), _ => IncomeTaxForms.Scale, (_, _) => 0));

    [Fact]
    public void OnlyWriteOffsWithCostDocument_AreMoved_AndPlanContinues()
    {
        var plan = One(Data());
        Assert.Equal((LegacyLedgerStates.Ready, 3, 300m, 300m, 202308, 11700m), (plan.Row.State, plan.Row.WriteOffs, plan.Row.Written, plan.Row.WrittenCost, plan.Row.LastPeriod!.Value, plan.Row.Net));
        Assert.Contains("Od 09.2023 odpisy są w starym programie tylko zaplanowane", plan.Row.Remark, StringComparison.Ordinal);
        var data = plan.Card!.Data;
        Assert.Equal(("7", "Frezarka fikcyjna", "412", 101, "ABC/7", new DateOnly(2023, 5, 12), new DateOnly(2023, 5, 20)),
            (data.InventoryNumber, data.Name, data.Symbol, data.DocumentId!.Value, data.DocumentNumber, data.AcquiredOn!.Value, data.EnteredOn!.Value));
        Assert.Equal(new AssetTerms(202305, DepreciationMethods.Linear, 10m), Assert.Single(data.Terms!));
        Assert.Equal([(202306, 102), (202307, 103), (202308, 104)], plan.Card.Documents.Select(x => (x.Key, x.Value)));
        var next = Continue(plan);
        Assert.Equal((202309, 100m, 0m, 0m), (next.Rows.First(x => !x.Booked).Period, next.Monthly!.Value, next.Difference, next.Rows[^1].Net));
    }

    [Fact]
    public void Cost_ComesFromLedger_AndLumpSumHasNone()
    {
        Assert.Equal((300m, 180m), (One(Data(posted: 60m)).Row.Written, One(Data(posted: 60m)).Row.WrittenCost)); // np. limit samochodu
        Assert.Equal((300m, 0m), (One(Data(), Setup(IncomeTaxForms.LumpSum)).Row.Written, One(Data(), Setup(IncomeTaxForms.LumpSum)).Row.WrittenCost));
        Assert.Contains("Nie da się ustalić", One(Data(posted: 150m)).Row.Remark, StringComparison.Ordinal);
        Assert.Contains("Nie ustalono formy opodatkowania", One(Data(), Setup(null)).Row.Remark, StringComparison.Ordinal);
        // Jeden dokument na dwa środki: suma się zgadza, więc koszt każdego jest pewny.
        var shared = Data(1, 1, 150m).Add("ST", ("NR_ST", "002"), ("NR_INW", "8"), ("OPIS", "Drugi"), ("KRST", "487"), ("DATA", "2023.05.20"), ("STAWKA", "30.00"), ("WAR_POCZ", "2000.00"));
        WriteOff(shared, "2023.06", 50m, "M0", 2000m, 30m, "002");
        Assert.All(LegacyAssets.Plan(LegacyPackage.Read(shared.Zip()), Setup(), [], null), x => Assert.Equal((LegacyLedgerStates.Ready, x.Row.Written), (x.Row.State, x.Row.WrittenCost)));
    }

    [Fact]
    public void Method_IsSetOnlyWhenEveryWriteOffProvesIt()
    {
        var gap = Data(0, 0);
        WriteOff(gap, "2023.06", 100m, "");
        WriteOff(gap, "2023.08", 100m, "");
        foreach (var data in new[] { Data(0, 0), gap, Data(0, 0, extra: [("MET", "D")]) })
        {
            var plan = One(data);
            Assert.Equal((LegacyLedgerStates.Ready, 0), (plan.Row.State, plan.Card!.Data.Terms!.Length));
            Assert.Contains("Wybierz na karcie metodę amortyzacji", plan.Row.Remark, StringComparison.Ordinal);
            Assert.Contains("Wybierz metodę amortyzacji.", Continue(plan).Blocking);
        }
        var rates = Data(2, 2);
        WriteOff(rates, "2023.08", 200m, "", rate: 20m);
        Assert.Equal([(202305, 10m), (202308, 20m)], One(rates).Card!.Data.Terms!.Select(x => (x.FromPeriod, x.Rate!.Value)));
        Assert.Contains("inna niż wartość początkowa", One(Data(extra: [("PODSTAWA", "9000.00")])).Row.Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void ValueChange_IsDifferenceFromNewValue()
    {
        var data = Data(2, 2);
        data.Add("STZ", ("NR_ST", "001"), ("DATA", "2023.07.15"), ("WARTOSC", "18000.00"), ("RM", "2023.08"), ("UWAGI", "modernizacja"));
        WriteOff(data, "2023.08", 150m, "M2", 18000m);
        Posted(data, "M2", "2023.08", 150m);
        var plan = One(data);
        var change = Assert.Single(plan.Card!.Events);
        Assert.Equal((AssetEventKinds.ValueCorrection, 6000m, 202308), (change.Kind, change.Amount!.Value, change.Effective));
        Assert.Contains("modernizacja", change.Notes, StringComparison.Ordinal);
        Assert.Equal((17650m, 150m, 0m), (plan.Row.Net, Continue(plan).Monthly!.Value, Continue(plan).Difference));
    }

    [Fact]
    public void End_NeedsKindFromUser_AndLeftValueIsNotCost()
    {
        var plan = One(Data(3, 3, extra: [("DATA_LIK", "2023.08.30"), ("PRZYCZ_LIK", "sprzedana")]));
        Assert.Equal((LegacyLedgerStates.Waiting, true, true, true), (plan.Row.State, plan.Row.NeedsEndKind, plan.Row.CanUseOld, plan.Row.NeedsDecision));
        Assert.Contains("nie będzie kosztem w Vatowcu", plan.Row.Remark, StringComparison.Ordinal);
        var end = Assert.Single(LegacyAssets.WithEnd(plan, AssetEventKinds.Sale).Events);
        Assert.Equal((AssetEventKinds.Sale, new DateOnly(2023, 8, 30), true), (end.Kind, end.Date!.Value, end.ResidualExcluded));
        Assert.Contains("po miesiącu likwidacji", One(Data(3, 3, extra: [("DATA_LIK", "2023.07.30")])).Row.Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void Waits_WhenDataIsMissing_AndUnknownSymbolIsLeftEmpty()
    {
        Assert.Contains("Najpierw przenieś dokumenty", One(Data(), Setup(without: ["M1"])).Row.Remark, StringComparison.Ordinal);
        Assert.Equal(LegacyLedgerStates.Waiting, One(Data(extra: [("OPIS", "")])).Row.State);
        Assert.Equal(LegacyLedgerStates.Waiting, One(Data(extra: [("DATA", "")])).Row.State);
        Assert.Equal(LegacyLedgerStates.Waiting, One(Data(extra: [("WAR_POCZ", "0.00")])).Row.State);
        var unknown = One(Data(symbol: "999"));
        Assert.Equal((LegacyLedgerStates.Ready, (string?)null), (unknown.Row.State, unknown.Card!.Data.Symbol));
        Assert.Contains("„999”", unknown.Row.Remark, StringComparison.Ordinal);
        Assert.Equal(LegacyLedgerStates.Existing, One(Data(), Setup(numbers: "7")).Row.State);
        Assert.Equal((LegacyLedgerStates.Ready, LegacyLedgerStates.Outside), (One(Data(), startYear: 2025).Row.State, One(Data(3, 3, extra: [("DATA_LIK", "2023.08.30")]), startYear: 2024).Row.State));
    }

    [Fact]
    public void Closing_ProposesOnlyEqualPastMonths_WithoutRemarks()
    {
        LegacyVatCheckRow Vat(int period, string register, decimal newVat = 23m, string? remark = null) => new(period, register, 1, 100m, 23m, null, 1, 100m, newVat, remark);
        var rows = LegacyClosing.Plan(
            [Vat(202610, VatRegisterSides.Sale), Vat(202610, VatRegisterSides.Purchase, 20m, "Inna kwota."), Vat(202611, VatRegisterSides.Sale), Vat(202612, VatRegisterSides.Sale)],
            [new(202610, IncomeTaxForms.Scale, 1m, 1m, 1m, 1m, 1m, 1m, null, null), new(202611, IncomeTaxForms.Scale, 1m, 1m, 1m, 1m, 1m, 1m, null, "Rozliczenie ma inny koszt.")],
            [new(ClosedPeriodAreas.Vat, 202611, "uwaga", "Anna")], 202612);
        Assert.Equal([("VAT", 202610, LegacyClosingStates.Differs), ("PIT", 202610, LegacyClosingStates.Proposed), ("VAT", 202611, LegacyClosingStates.Closed), ("PIT", 202611, LegacyClosingStates.Differs), ("VAT", 202612, LegacyClosingStates.Current)],
            rows.Select(x => (x.Area, x.Period, x.State)));
        Assert.Equal(("zakup VAT -3,00", "Zakup: Inna kwota."), (rows[0].Difference, rows[0].Remark));
        Assert.Equal(("uwaga", "Anna"), (rows[2].Notes, rows[2].ActorName));
    }

    [Fact]
    public void RepeatedInventoryNumbers_GetComputerNumber()
    {
        var data = Data(0, 0).Add("ST", ("NR_ST", "002"), ("NR_INW", "7"), ("OPIS", "Drugi"), ("KRST", "487"), ("DATA", "2023.05.21"), ("STAWKA", "30.00"), ("WAR_POCZ", "5000.00"));
        Assert.Equal(["7/001", "7/002"], LegacyAssets.Plan(LegacyPackage.Read(data.Zip()), Setup(), [], null).Select(x => x.Row.InventoryNumber));
    }

    [Fact]
    public void Equipment_TakesNameFromGoods_AndHasNoDepreciation()
    {
        var data = LegacyFixture.Company().Add("KTLG", ("KOD_TU", "T1"), ("NAZWA", "Krzesło fikcyjne"), ("JM", "szt"))
            .Add("WYPOSAZ", ("KOD_TU", "T1"), ("NR_DST", "D1"), ("LP", "3"), ("DATA", "2023.05.20"), ("CEN", "250.00"), ("IL", "4"), ("NR_DOKZ", "Z00001"), ("MIEJSCE", "Biuro"), ("NR_FABR", "F-1"));
        var plan = One(data);
        Assert.Equal((LegacyLedgerStates.Ready, AssetStatuses.Equipment, "W/3", "Krzesło fikcyjne", 1000m), (plan.Row.State, plan.Row.Status, plan.Row.InventoryNumber, plan.Row.Name, plan.Row.Value));
        Assert.Equal((101, "Biuro", 0), (plan.Card!.Data.DocumentId!.Value, plan.Card.Data.Place, plan.Card.Data.Terms?.Length ?? 0));
        Assert.Contains("Numer fabryczny: F-1", plan.Card.Data.Notes, StringComparison.Ordinal);
    }

    [Fact]
    public void Again_AddsOnlyNewWriteOffs_AndConflictsWaitForUser()
    {
        var first = One(Data());
        LegacyMovedAsset Moved(bool changed = false, bool locked = false, bool deleted = false, AssetOpening[]? openings = null) =>
            new("001", 5, first.Hash, deleted, changed, locked, openings ?? first.Card!.Data.Openings!, null);
        Assert.Equal((LegacyLedgerStates.Moved, 5), (One(Data(), moved: Moved(true)).Row.State, One(Data(), moved: Moved()).Row.AssetId!.Value));

        var next = One(Data(4), moved: Moved(true)); // karta uzupełniona w Vatowcu — dopisują się same odpisy
        Assert.Equal((LegacyLedgerStates.Ready, true, 4), (next.Row.State, next.OnlyWriteOffs, next.Row.WriteOffs));
        Assert.Equal((LegacyLedgerStates.Changed, true), (One(Data(4), moved: Moved(openings: [new(202306, 1m, 1m)])).Row.State, One(Data(4), moved: Moved(openings: [new(202306, 1m, 1m)])).Row.CanUseOld));
        var locked = One(Data(4), moved: Moved(locked: true));
        Assert.Equal((LegacyLedgerStates.Changed, false), (locked.Row.State, locked.Row.CanUseOld));

        var renamed = Data(extra: [("OPIS", "Inna nazwa")]);
        Assert.Equal((LegacyLedgerStates.Ready, LegacyLedgerStates.Changed, LegacyLedgerStates.Withdrawn),
            (One(renamed, moved: Moved()).Row.State, One(renamed, moved: Moved(true)).Row.State, One(Data(), moved: Moved(deleted: true)).Row.State));
        Assert.Equal(LegacyLedgerStates.Missing, One(LegacyFixture.Company(), moved: Moved()).Row.State);
    }
}
