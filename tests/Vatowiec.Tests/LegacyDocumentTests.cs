using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 krok 3: dokumenty starego programu z ewidencją VAT, plan ich przeniesienia i uzgodnienie VAT (bez bazy).
public sealed class LegacyDocumentTests
{
    private const int Sale = 1, Purchase = 2, Excluded = 4;
    private static readonly LegacyDocumentSetup Setup = new(
        new Dictionary<string, int> { ["FS|S"] = 1, ["FZ|Z"] = 8 },
        new Dictionary<int, string> { [1] = DocumentDirection.Sale, [8] = DocumentDirection.Purchase },
        new Dictionary<string, LegacyVatTarget> { ["S|N|23"] = new(1, 1, Sale), ["Z|A|23"] = new(1, 1, Purchase), ["Z|X|23"] = new(1, 1, Excluded), ["S|O|23"] = new(1, 1, null), ["S|R|23"] = new(11, 1, Sale) },
        new Dictionary<string, int> { ["0000"] = 0, ["0001"] = 11, ["0002"] = 12 },
        new HashSet<string> { "PLN", "EUR" },
        new Dictionary<int, VatRegisterSetup>
        {
            [Sale] = new(Sale, "Sprzedaż", VatRegisterKind.Sale, null, false, false, true, false),
            [Purchase] = new(Purchase, "Zakup", VatRegisterKind.Purchase, 100, false, false, true, false),
            [Excluded] = new(Excluded, "Bez odliczenia", VatRegisterKind.Purchase, 0, false, false, true, false)
        },
        [new(1, 1, "K_19", "K_20", null, null, null, null, false), new(11, null, "K_10", null, null, "K_31", "K_32", null, false)]);

    private static LegacyPackage Package(LegacyFixture data) => LegacyPackage.Read(data.Zip());
    private static LegacyDocument[] Read(LegacyFixture data) => LegacyDocuments.Read(Package(data), Setup);
    private static LegacyFixture Add(string date, string side, string vat) => LegacyFixture.Company().Document("X00001", date, side == "S" ? "FS" : "FZ", "X/1", side == "S" ? "0001" : "0002", side, "S1", vat, 100m, 23m);
    private static LegacyDocument Added(LegacyFixture data) => Read(data).Single(x => x.Key == "X00001");

    [Fact]
    public void SaleAndPurchase_KeepAmountsPartiesAndRegisterRow()
    {
        var all = Read(LegacyFixture.Company().Set("KD", 0, "DO_ZAPLATY", "-1230.00").Set("RV", 0, "LP", "7").Set("KD", 0, "D_TERMIN", "2023.05.24"));
        Assert.All(all, x => Assert.Empty(x.Waits));
        var sale = all[0];
        Assert.Equal(("S00001", 1230m, 202305, 1000m, 230m), (sale.Key, sale.Amount!.Value, sale.VatPeriod!.Value, sale.Net, sale.Vat));
        Assert.Equal((1, 0, 1230m, "PLN"), (sale.Data!.Header.DocumentKindId, sale.Data.Header.AuthorContractorId!.Value, sale.Data.Header.TotalAmount!.Value, sale.Data.Header.CurrencyCode));
        Assert.Equal([0, 11], sale.Data.Parties!.Select(x => x.ContractorId));
        Assert.Equal(new DateOnly(2023, 5, 24), Assert.Single(sale.Data.Payments!).Date);
        var entry = Assert.Single(sale.Entries);
        Assert.Equal((202305, 7, (string?)null, "S00001|S|1"), (entry.Period, entry.LineNumber!.Value, entry.ExclusionReason, entry.Key(sale.Key)));
        Assert.Equal([new("K_19", 1000m), new("K_20", 230m)], entry.Amounts);
        var purchase = all[1];
        Assert.Equal([12, 0], purchase.Data!.Parties!.Select(x => x.ContractorId));
        Assert.Equal((12, 100m), (purchase.Data.Header.AuthorContractorId!.Value, purchase.Entries[0].DeductionPercent!.Value));
        Assert.Equal([new("K_42", 200m), new("K_43", 46m)], purchase.Entries[0].Amounts);
    }

    [Theory]
    [InlineData("2020.09.30", "S", "N", "Archive", 0)]        // sprzed JPK_V7 — tylko kwoty według stawek
    [InlineData("2020.10.01", "S", "N", null, 2)]
    [InlineData("2023.01.10", "Z", "X", "NoDeduction", 0)]
    public void RegisterRow_OutsideJpk_KeepsOnlyAmountsByRate(string date, string side, string vat, string? reason, int amounts)
    {
        var entry = Assert.Single(Added(Add(date, side, vat)).Entries);
        Assert.Equal((reason, amounts), (entry.ExclusionReason, entry.Amounts.Length));
        Assert.Equal((100m, 23m), (Assert.Single(entry.Bases).NetAmount, entry.Bases[0].VatAmount));
    }

    [Fact]
    public void BuyerTaxedSale_UsesBuyerFields_AndAmountsOutsideRegisterAreNoted()
    {
        Assert.Equal([new("K_31", 100m), new("K_32", 23m)], Assert.Single(Added(Add("2023.06.01", "S", "R")).Entries).Amounts);
        var outside = Added(Add("2023.06.01", "S", "O"));
        Assert.Empty(outside.Entries);
        Assert.Contains("poza ewidencją", Assert.Single(outside.Remarks), StringComparison.Ordinal);
    }

    [Fact]
    public void MissingDecisionsAndDoubtfulData_HoldOnlyThatDocument()
    {
        static string Why(LegacyFixture data) => string.Join(" ", Added(data).Waits);
        Assert.Contains("kwoty VAT tego dokumentu", Why(Add("2023.06.01", "S", "ZZ")), StringComparison.Ordinal);
        Assert.Contains("rodzaj dokumentu", Why(Add("2023.06.01", "S", "N").Set("KD", 2, "RD", "??")), StringComparison.Ordinal);
        Assert.Contains("ten sam numer wewnętrzny", Why(Add("2023.06.01", "S", "N").Document("X00001", "2023.06.02", "FS", "X/2", "0001", "S", "S1", "N", 1m, 0m)), StringComparison.Ordinal);
        Assert.Contains("marży", Why(Add("2023.06.01", "S", "N").Set("RV", 2, "MARZA", "T")), StringComparison.Ordinal);
        Assert.Contains("przenieś kontrahenta 0003", Why(Add("2023.06.01", "S", "N").Set("KD", 2, "DST_KLI", "0003").Add("DK", ("DST_KLI", "0003"), ("NAZWA", "Trzecia"))), StringComparison.Ordinal);
        Assert.All(Read(Add("2023.06.01", "S", "ZZ")).Where(x => x.Key != "X00001"), x => Assert.Empty(x.Waits));
        var unknown = Added(Add("2023.06.01", "S", "N").Set("KD", 2, "DST_KLI", "0099"));
        Assert.Equal((0, true), (unknown.Waits.Length, unknown.Remarks.Any(x => x.Contains("będzie bez kontrahenta", StringComparison.Ordinal))));
    }

    [Fact]
    public void Hash_ChangesOnlyWithTransferredFields()
    {
        static string Hash(LegacyFixture data) => Convert.ToHexString(Added(data).Hash);
        var start = Hash(Add("2023.06.01", "S", "N"));
        Assert.Equal(start, Hash(Add("2023.06.01", "S", "N").Add("RD", ("RD", "ZZ"), ("ZN", "S"), ("OPIS", "Nowy rodzaj"))));
        Assert.NotEqual(start, Hash(Add("2023.06.01", "S", "N").Set("RVV", 2, "VAT", "24.00")));
        Assert.NotEqual(start, Hash(Add("2023.06.01", "S", "N").Set("KD", 2, "UWAGI", "dopisek")));
    }

    // --- Plan ---

    private static readonly Dictionary<string, LegacyDocumentChoice> NoDecisions = [];
    private static readonly HashSet<int> Open = [];
    private static LegacyKnownDocument Known(int id, string number = "FS/1/2023", int contractor = 11, DateOnly? date = null, string direction = DocumentDirection.Sale) =>
        new(id, direction, number, date ?? new(2023, 5, 10), null, new HashSet<int> { 0, contractor }, new HashSet<string>());
    private static LegacyDocumentPlan[] Plan(LegacyFixture data, LegacyKnownDocument[]? known = null, LegacyMovedDocument[]? moved = null, Dictionary<string, LegacyDocumentChoice>? decisions = null,
        HashSet<int>? closed = null, int? startYear = null) => LegacyDocumentPlanner.Plan(Read(data), known ?? [], moved ?? [], decisions ?? NoDecisions, closed ?? Open, startYear);

    [Fact]
    public void ExistingDocument_IsProposed_AndTwoCandidatesWaitForUser()
    {
        var data = LegacyFixture.Company();
        Assert.All(Plan(data), x => Assert.Equal((LegacyDocumentStates.Ready, LegacyDocumentActions.Create), (x.State, x.Choice!.Action)));
        // Inny kontrahent, data albo strona to inny dokument.
        Assert.All(Plan(data, [Known(1, contractor: 99), Known(2, date: new(2023, 5, 11)), Known(3, direction: DocumentDirection.Purchase)]), x => Assert.Equal(LegacyDocumentStates.Ready, x.State));
        var one = Plan(data, [Known(5)])[0];
        Assert.Equal((LegacyDocumentStates.Decision, new LegacyDocumentChoice(LegacyDocumentActions.Link, 5)), (one.State, one.Proposal));
        var two = Plan(data, [Known(5), Known(6)])[0];
        Assert.Equal((LegacyDocumentStates.Decision, (LegacyDocumentChoice?)null, 3), (two.State, two.Proposal, two.Options.Length));
        var decided = Plan(data, [Known(5), Known(6)], decisions: new() { ["S00001"] = new(LegacyDocumentActions.Link, 6) })[0];
        Assert.Equal((LegacyDocumentStates.Ready, 6, true), (decided.State, decided.Choice!.DocumentId!.Value, decided.IsDecided));
        var stale = Plan(data, [Known(5)], decisions: new() { ["S00001"] = new(LegacyDocumentActions.Link, 6) })[0];
        Assert.Equal((LegacyDocumentStates.Decision, true), (stale.State, stale.Remark!.Contains("nieaktualna", StringComparison.Ordinal)));
    }

    [Fact]
    public void StartYearAndClosedMonth_StopDocument()
    {
        Assert.All(Plan(LegacyFixture.Company(), startYear: 2024), x => Assert.Equal(LegacyDocumentStates.Outside, x.State));
        Assert.All(Plan(LegacyFixture.Company(), closed: [202305]), x => Assert.Equal((LegacyDocumentStates.Waiting, true), (x.State, x.Remark!.Contains("05.2023 jest zamknięty", StringComparison.Ordinal))));
    }

    [Fact]
    public void MovedDocument_FollowsChangesInBothPrograms()
    {
        var data = LegacyFixture.Company();
        var hash = Convert.ToHexString(Read(data)[0].Hash);
        LegacyDocumentPlan One(LegacyMovedDocument moved, Dictionary<string, LegacyDocumentChoice>? decisions = null) => Plan(data, [Known(5)], [moved], decisions)[0];
        Assert.Equal((LegacyDocumentStates.Moved, 5), (One(new("S00001", 5, hash, true, false, [202305])).State, One(new("S00001", 5, hash, true, false, [202305])).DocumentId!.Value));
        Assert.Equal(LegacyDocumentActions.Replace, One(new("S00001", 5, "00", true, false, [202305])).Choice!.Action);
        var both = One(new("S00001", 5, "00", true, true, [202305]));
        Assert.Equal((LegacyDocumentStates.Changed, (LegacyDocumentChoice?)null, 2), (both.State, both.Proposal, both.Options.Length));
        var linked = One(new("S00001", 5, "00", false, false, []));
        Assert.Equal((LegacyDocumentStates.Changed, LegacyDocumentActions.Keep), (linked.State, linked.Proposal!.Action));
        // Usunięty w Vatowcu nie wraca sam.
        var deleted = new LegacyMovedDocument("S00001", 5, hash, true, false, [], true);
        Assert.Equal((LegacyDocumentStates.Decision, (LegacyDocumentChoice?)null), (One(deleted).State, One(deleted).Proposal));
        Assert.Equal(LegacyDocumentStates.Ready, One(deleted, new() { ["S00001"] = new(LegacyDocumentActions.Create) }).State);
        var missing = Plan(data, moved: [new("DAWNY", 9, "00", true, false, [])])[^1];
        Assert.Equal(("DAWNY", LegacyDocumentStates.Missing, 9), (missing.Key, missing.State, missing.DocumentId!.Value));
    }

    [Fact]
    public void Correction_GoesAfterItsOriginal_OrWaitsWithIt()
    {
        LegacyFixture Data(string vat) => LegacyFixture.Company().Document("A00001", "2023.05.02", "FS", "FK/1", "0001", "S", "S1", "N", -10m, -2.3m).Set("KD", 2, "NR_DOKZ", "B00001")
            .Document("B00001", "2023.05.03", "FS", "FS/9", "0001", "S", "S1", vat, 10m, 2.3m);
        var plans = Plan(Data("N"));
        var correction = plans.Single(x => x.Key == "A00001");
        Assert.Equal(("B00001", "FS/9"), (correction.Source!.CorrectedKey, Assert.Single(correction.Source.Data!.Relations!).RelatedNumber));
        Assert.Equal(["B00001", "A00001"], LegacyDocumentPlanner.Portion(plans, 1).Select(x => x.Key));
        correction = Plan(Data("ZZ")).Single(x => x.Key == "A00001");
        Assert.Equal((LegacyDocumentStates.Waiting, true), (correction.State, correction.Remark!.Contains("Czeka na dokument B00001", StringComparison.Ordinal)));
    }

    // --- Uzgodnienie VAT ---

    [Fact]
    public void VatComparison_ExplainsDifferences()
    {
        var data = LegacyFixture.Company().Add("PVAT", ("ROK", "2023"), ("OKR", "M"), ("MSC", "05"), ("NALEZNY", "330.00"), ("ZAKUP_VAT", "46.00")).Add("PVAT", ("ROK", "2023"), ("OKR", "K"), ("MSC", "2"), ("PRZENIES", "5.00"));
        var plans = Plan(data, moved: [new("S00001", 5, Convert.ToHexString(Read(data)[0].Hash), true, false, [202305])]);
        LegacyVatCheckRow[] Compare(params LegacyVatNewEntry[] entries) => LegacyVatComparison.Compare(Package(data), plans, entries, null);
        var rows = Compare(new LegacyVatNewEntry(5, VatRegisterKind.Sale, 202305, 1000m, 230m));
        Assert.Equal([(VatRegisterKind.Sale, true, 330m), (VatRegisterKind.Purchase, false, 46m)], rows.Select(x => (x.Register, x.IsEqual, x.OldTax!.Value)));
        Assert.Contains("inny podatek niż jego rejestr", rows[0].Remark, StringComparison.Ordinal);
        Assert.Equal("Nieprzeniesione dokumenty: 1.", rows[1].Remark);
        rows = Compare(new(5, VatRegisterKind.Sale, 202305, 1000m, 231m), new(8, VatRegisterKind.Sale, 202305, 10m, 2m));
        Assert.Equal((10m, 3m), (rows[0].NetDifference, rows[0].VatDifference));
        Assert.Contains("Dokumenty tylko w Vatowcu: 1. Inna kwota albo inny miesiąc: FS/1/2023.", rows[0].Remark, StringComparison.Ordinal);
        Assert.Empty(LegacyVatComparison.Compare(Package(data), plans, [], 2024));
        Assert.Equal([new(202305, false, 330m, 46m, 0m), new(202306, true, 0m, 0m, 5m)], LegacyVatComparison.Settlements(Package(data)));
    }

    [Fact]
    public void RegisterAmounts_UseRatesWithExchangeRate_OrJpkFields()
    {
        Assert.Equal((430.5m, 0m), LegacyVatComparison.Amounts(VatRegisterKind.Sale, 4.305m, [(100m, 0m)], [new("K_21", 999m)]));
        Assert.Equal((110m, 22.5m), LegacyVatComparison.Amounts(VatRegisterKind.Sale, null, [], [new("K_11", 10m), new("K_12", 10m), new("K_19", 100m), new("K_20", 22.5m)]));
        Assert.Equal((200m, 46m), LegacyVatComparison.Amounts(VatRegisterKind.Purchase, null, [], [new("K_42", 200m), new("K_43", 46m)]));
    }
}
