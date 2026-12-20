using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 krok 4: księga, ewidencja przychodów i remanenty starego programu oraz uzgodnienie podatku dochodowego (bez bazy).
public sealed class LegacyLedgerTests
{
    private static readonly KpirCategory Sales = new(1, "KPIR-7", null, IncomeTaxRules.SalesRevenue, false), Costs = new(2, "KPIR-13", null, IncomeTaxRules.OtherExpenses, false),
        Research = new(3, "BR", null, IncomeTaxRules.OtherExpenses, true), Rate85 = new(4, "R-8,5", null, null, false, 8.5m), Goods = new(5, "KPIR-10", null, IncomeTaxRules.PurchaseGoods, false);
    private static readonly Dictionary<string, KpirCategory?> Categories = new()
    {
        ["S1|202301"] = Sales,
        ["K1|202301"] = Costs,
        ["U1|202301"] = Rate85,
        ["B1|202301"] = Research,
        ["T1|202301"] = Goods,
        ["N1|202301"] = null
    };

    private static LegacyFixture Data() => LegacyFixture.Company()
        .Add("KPK", ("KAT_KP", "U1"), ("RM", "2023.01"), ("OPIS", "Usługi 8,5%"), ("KP", "P"), ("RE", "8.50"))
        .Add("KPK", ("KAT_KP", "B1"), ("RM", "2023.01"), ("OPIS", "Badania"), ("KP", "K"), ("KPIR", "13"))
        .Add("KPK", ("KAT_KP", "T1"), ("RM", "2023.01"), ("OPIS", "Towary"), ("KP", "K"), ("KPIR", "10"))
        .Add("KPK", ("KAT_KP", "N1"), ("RM", "2023.01"), ("OPIS", "Bez kosztów"), ("KP", "N"))
        .Add("KPK", ("KAT_KP", "M"), ("RM", "2023.01"), ("OPIS", "Remanent końcowy"), ("KP", "R"));

    private static LegacyLedgerSetup Setup(string? form = IncomeTaxForms.Scale, int from = 202301) => new(Categories, _ => form is null ? null : new(form, from), new TaxRuleBook([]), new HashSet<int>(),
        new Dictionary<string, int> { ["S00001"] = 101, ["Z00001"] = 102, ["X"] = 103, ["Y"] = 104 }, new Dictionary<string, int> { ["0000"] = 0, ["0001"] = 11, ["0002"] = 12 },
        new Dictionary<int, string>(), new HashSet<DateOnly>());

    private static LegacyPackage Package(LegacyFixture data) => LegacyPackage.Read(data.Zip());
    private static LegacyLedgerPlan[] Plan(LegacyFixture data, LegacyLedgerSetup? setup = null, LegacyMovedEntry[]? moved = null, int? startYear = null) =>
        LegacyLedger.Plan(Package(data), setup ?? Setup(), moved ?? [], startYear);
    private static LegacyLedgerPlan One(LegacyFixture data, string key, LegacyLedgerSetup? setup = null, params LegacyMovedEntry[] moved) => Plan(data, setup, moved).Single(x => x.Key == key);

    private static LegacyFixture Document(string key, string date, params (string Category, string Amount)[] amounts)
    {
        var data = Data().Add("KD", ("NR_DOK", key), ("DATA", date), ("RD", "FZ"), ("NDK", "X/1"), ("DST_KLI", "0002"), ("OPIS_ZG", "Opis"), ("D_WYST", date), ("ZK", "Z"), ("LP", "3"));
        foreach (var (category, amount) in amounts) data.Add("KP", ("NR_DOK", key), ("KAT_KP", category), ("KWOTA", amount), ("RMD", date[..7]));
        return data;
    }

    [Fact]
    public void RevenueAndCost_GoToLedgerColumns_WithOldNumber()
    {
        var plans = Plan(Data().Set("KD", 0, "LP", "7"));
        Assert.All(plans, x => Assert.Equal((LegacyLedgerStates.Ready, LegacyLedgerTargets.Kpir), (x.State, x.Target)));
        var sale = plans[0].Entry!;
        Assert.Equal((202305, 7, "FS/1/2023", "Opis", 11, 1000m), (sale.Period, sale.Number, sale.ProofNumber, sale.Description, sale.ContractorId!.Value, sale.Kpir!.SalesRevenue!.Value));
        var cost = plans[1];
        Assert.Equal((0, (int?)null, 200m, 200m, 102), (cost.Entry!.Number, cost.Number, cost.Cost, cost.Entry.Kpir!.OtherExpenses!.Value, cost.DocumentId!.Value));
        Assert.Contains("brak Lp.", cost.Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void ManyCategories_AreOneEntry_ResearchCostAlsoInItsColumn()
    {
        var entry = One(Document("X", "2023.06.02", ("K1", "-10.00"), ("B1", "-5.50"), ("T1", "-100.00"), ("N1", "-7.00")), "X").Entry!.Kpir!;
        Assert.Equal((15.5m, 5.5m, 100m), (entry.OtherExpenses!.Value, entry.ResearchAmount!.Value, entry.PurchaseGoods!.Value));
        // Korekta kosztu zostaje z minusem, a kwoty znoszące się do zera nie są wpisem.
        Assert.Equal(-4m, One(Document("X", "2023.06.02", ("K1", "4.00")), "X").Entry!.Kpir!.OtherExpenses);
        Assert.Equal(LegacyLedgerStates.Waiting, One(Document("X", "2023.06.02", ("K1", "-4.00"), ("K1", "4.00")), "X").State);
        Assert.Equal(LegacyLedgerStates.Skipped, One(Document("X", "2023.06.02", ("N1", "-4.00")), "X").State);
    }

    [Fact]
    public void LumpSum_TakesRevenueByRate_AndSkipsCosts()
    {
        var setup = Setup(IncomeTaxForms.LumpSum, 202305);
        var revenue = One(Document("X", "2023.06.02", ("U1", "300.00")), "X", setup);
        Assert.Equal((LegacyLedgerStates.Ready, LegacyLedgerTargets.Revenue, 300m), (revenue.State, revenue.Target, revenue.Revenue));
        Assert.Equal([new(8.5m, 300m)], revenue.Entry!.Amounts!);
        Assert.Equal((LegacyLedgerStates.Skipped, 0m), (One(Data(), "Z00001", setup).State, One(Data(), "Z00001", setup).Cost));
        // Przychód bez stawki na ryczałcie i stawka ryczałtu w księdze — program nie wybiera za użytkownika.
        Assert.Contains("bez stawki", One(Data(), "S00001", setup).Remark, StringComparison.Ordinal);
        Assert.Contains("prowadzi księgę", One(Document("X", "2023.06.02", ("U1", "300.00")), "X").Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void TaxForm_IsNeverGuessed()
    {
        Assert.All(Plan(Data(), Setup(null)), x => Assert.Contains("Nie ustalono formy", x.Remark, StringComparison.Ordinal));
        Assert.All(Plan(Data(), Setup(IncomeTaxForms.Accounts)), x => Assert.Equal((LegacyLedgerStates.Skipped, ""), (x.State, x.Target)));
        // Stary program zmienił formę po miesiącu, od którego obowiązuje wpis Vatowca.
        var changed = Data().Set("PD", 4, "FD", "ST");
        Assert.Contains("od tego miesiąca", One(changed, "S00001").Remark, StringComparison.Ordinal);
        Assert.Equal(LegacyLedgerStates.Ready, One(changed, "S00001", Setup(from: 202305)).State);

        // Po ostatnim dokumencie form już nie pokazujemy.
        var forms = LegacyLedger.Forms(Package(changed.Set("PD", 5, "FD", "RE")), null, _ => null);
        Assert.Equal([(202301, IncomeTaxForms.Scale, true), (202305, null, false)], forms.Select(x => (x.Period, x.Form, x.IsMissing)));
        Assert.False(Assert.Single(LegacyLedger.Forms(Package(Data()), null, _ => new(IncomeTaxForms.Linear, 202301))).IsMissing);
    }

    [Fact]
    public void Waiting_ExplainsWhatIsMissing()
    {
        Assert.Contains("„Dokumenty”", One(Document("W", "2023.06.02", ("K1", "-4.00")), "W").Remark, StringComparison.Ordinal);
        Assert.Contains("„Słowniki”", One(Document("X", "2023.06.02", ("??", "-4.00")), "X").Remark, StringComparison.Ordinal);
        Assert.Contains("zamknięty", One(Data(), "S00001", Setup() with { ClosedPeriods = new HashSet<int> { 202305 } }).Remark, StringComparison.Ordinal);
        Assert.Contains("kilku miesiącach", One(Document("X", "2023.06.02", ("K1", "-4.00")).Add("KP", ("NR_DOK", "X"), ("KAT_KP", "K1"), ("KWOTA", "-1.00"), ("RMD", "2023.07")), "X").Remark, StringComparison.Ordinal);
        Assert.Equal(LegacyLedgerStates.Existing, One(Data(), "S00001", Setup() with { ExistingDocuments = new Dictionary<int, string> { [101] = "księga" } }).State);
        Assert.All(Plan(Data(), startYear: 2024), x => Assert.Equal(LegacyLedgerStates.Outside, x.State));
    }

    [Fact]
    public void SkippedDocument_HasNoEntry_AndMonthShowsWhy()
    {
        var setup = Setup() with { SkippedDocuments = new HashSet<string> { "S00001" } };
        Assert.Equal(LegacyLedgerStates.Omitted, One(Data(), "S00001", setup).State);
        Assert.Equal(LegacyLedgerStates.Omitted, One(Data(), "S00001", Setup(null) with { SkippedDocuments = setup.SkippedDocuments }).State); // nie każemy ustalać formy podatku
        var month = Assert.Single(LegacyLedger.Compare(Package(Data()), Plan(Data(), setup), [(202305, 102, 0, 200m)], _ => new(IncomeTaxForms.Scale, 202301)));
        Assert.Equal(-1000m, month.RevenueDifference);
        Assert.Contains("Dokumenty z decyzją „nie przenoś”: 1.", month.Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void Inventory_IsSeparate_OnlyOnYearBoundary()
    {
        var key = "X" + LegacyLedger.InventorySuffix;
        var data = Document("X", "2023.12.31", ("M", "1500.00"), ("K1", "-10.00"));
        var plan = One(data, key);
        Assert.Equal((LegacyLedgerStates.Ready, LegacyLedgerTargets.Inventory, 1500m, new DateOnly(2023, 12, 31)), (plan.State, plan.Target, plan.Entry!.InventoryValue, plan.Entry.Date));
        Assert.Equal(10m, One(data, "X").Cost); // remanent nie jest kosztem
        Assert.Equal(LegacyLedgerStates.Waiting, One(Document("X", "2023.10.31", ("M", "1500.00")), key).State);
        Assert.Equal(LegacyLedgerStates.Existing, One(data, key, Setup() with { ExistingInventories = new HashSet<DateOnly> { new(2023, 12, 31) } }).State);
        Assert.Equal(LegacyLedgerStates.Skipped, One(data, key, Setup(IncomeTaxForms.LumpSum)).State);
    }

    [Fact]
    public void MovedEntry_IsRefreshedOrWaitsForDecision()
    {
        var first = One(Data(), "S00001");
        LegacyMovedEntry Moved(bool deleted = false, bool changed = false) => new("S00001", LegacyLedgerTargets.Kpir, 55, first.Hash, deleted, changed);
        Assert.Equal(LegacyLedgerStates.Moved, One(Data(), "S00001", null, Moved(changed: true)).State);
        Assert.Equal(LegacyLedgerStates.Withdrawn, One(Data(), "S00001", null, Moved(deleted: true)).State);
        var newer = Data().Set("KP", 0, "KWOTA", "1001.00");
        Assert.Equal(LegacyLedgerStates.Ready, One(newer, "S00001", null, Moved()).State);
        var conflict = One(newer, "S00001", null, Moved(changed: true));
        Assert.Equal((LegacyLedgerStates.Changed, true), (conflict.State, conflict.Entry is not null));
        // Dokument przestał dawać wpis: przywrócić nie ma czego.
        var skipped = One(Data(), "S00001", Setup(IncomeTaxForms.Accounts), Moved());
        Assert.Equal((LegacyLedgerStates.Changed, true), (skipped.State, skipped.Entry is null));
        Assert.Equal(LegacyLedgerStates.Missing, One(Data(), "INNY", null, new LegacyMovedEntry("INNY", LegacyLedgerTargets.Kpir, 9, "", false, false)).State);
    }

    [Fact]
    public void Compare_ShowsMonthsAndOldSettlements()
    {
        var data = Data().Set("PD", 4, "PRZYCHOD", "1000.00").Set("PD", 4, "KOSZT", "200.00").Set("PD", 4, "DOCHOD", "800.00").Set("PD", 4, "ZALICZKA", "96.00").Set("PD", 4, "D_ZAPLATY", "2023.06.20");
        LegacyMovedEntry Moved(string key, int id) => new(key, LegacyLedgerTargets.Kpir, id, One(data, key).Hash, false, false);
        var plans = Plan(data, null, [Moved("S00001", 1), Moved("Z00001", 2)]);
        LegacyTaxCheckRow Check(LegacyFixture source, params (int, int?, decimal, decimal)[] current) =>
            Assert.Single(LegacyLedger.Compare(Package(source), plans, current, _ => new(IncomeTaxForms.Scale, 202301)));
        var equal = Check(data, (202305, 101, 1000m, 0), (202305, 102, 0, 200m));
        Assert.Equal((true, null, 800m, 96m, new DateOnly(2023, 6, 20)), (equal.IsEqual, equal.Remark, equal.Settlement!.Income, equal.Settlement.Advance, equal.Settlement.PaidOn!.Value));
        var different = Check(data, (202305, 101, 990m, 0), (202305, 102, 0, 200m), (202305, 999, 1m, 0));
        Assert.Equal((false, -9m), (different.IsEqual, different.RevenueDifference));
        Assert.Contains("Inna kwota albo inny miesiąc: FS/1/2023.", different.Remark, StringComparison.Ordinal);
        Assert.Contains("tylko w Vatowcu: 1", different.Remark, StringComparison.Ordinal);
        Assert.Contains("inny przychód albo koszt", Check(Data(), (202305, 101, 1000m, 0), (202305, 102, 0, 200m)).Remark, StringComparison.Ordinal);
    }
}
