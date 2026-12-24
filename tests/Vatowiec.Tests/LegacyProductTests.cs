using Vatowiec.Core.Application.Legacy;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 §10.12: towary i usługi starego programu — odczyt, propozycja pozycji kartoteki i pytania (bez bazy). Dane fikcyjne.
public sealed class LegacyProductTests
{
    private static LegacyProductTargets Targets(params ((string Kind, string Key) Key, LegacyTarget Target)[] mappings) => new(
        [new(1, "23", true), new(3, "8", true), new(5, "5", true), new(8, "ZW", true)],
        [new(1, "TAXABLE", true)],
        [new(1, "KPIR-SPRZEDAZ", "SalesRevenue", false, null, true), new(2, "KPIR-TOWARY", "PurchaseGoods", false, null, true)],
        [new(1, "GTU_01", true), new(12, "GTU_12", true)],
        mappings.ToDictionary(x => x.Key, x => x.Target));

    private static LegacyProduct[] Read(LegacyFixture data) => LegacyProducts.Read(LegacyPackage.Read(data.Zip()));

    private static LegacyFixture Item(string key, string name, params (string Field, string Value)[] more) =>
        LegacyFixture.Company().Add("KTLG", [("KOD_TU", key), ("NAZWA", name), .. more]);

    [Fact]
    public void Read_SkipsPlaceholdersAndJoinsNameLines()
    {
        var data = Item("1", "! NIEZNANY TOWAR").Add("KTLG", ("KOD_TU", "2"), ("NAZWA", "Usługa"), ("NAZWA_CD", "próbna"), ("NAZWA_CDD", "długa"), ("J", "N"))
            .Add("KTLG", ("KOD_TU", ""), ("NAZWA", "Bez klucza"));
        var item = Assert.Single(Read(data));
        Assert.Equal(("2", "Usługa próbna długa", false), (item.Key, item.Name, item.IsActive));
    }

    [Fact]
    public void Plan_ProposesFromOldValues_WithoutQuestions()
    {
        var data = Item("1", "Towar próbny", ("KOD", "TP-1"), ("KTU", "T"), ("JM", "szt"), ("SV", "23"), ("PKWIU", "10.11"), ("EAN", "5900000000001"), ("JPK_VAT", "GTU_12"));
        var plan = Assert.Single(LegacyProducts.Plan(Read(data), [], [], Targets()));
        Assert.Equal((LegacyProductStates.Ready, (string?)null), (plan.State, plan.Remark));
        Assert.Equal(new LegacyProductTarget("Towar próbny", "TP-1", "Goods", "szt", 1, null, null, null, 12, "10.11", "5900000000001"), plan.Proposal);
    }

    [Theory]
    [InlineData("KTU", "M", LegacyProductFields.Type)]           // marża — towar czy usługa, decyduje użytkownik
    [InlineData("SV", "17", LegacyProductFields.VatRate)]         // stawki nie ma w słowniku
    [InlineData("KAT_RVS", "K", LegacyProductFields.VatCategory)] // kategoria rejestru bez odpowiednika
    [InlineData("KAT_KDZ", "Z1", LegacyProductFields.PurchaseCategory)]
    [InlineData("JPK_VAT", "GTU_01 GTU_12", LegacyProductFields.Gtu)] // kilka GTU, kartoteka ma jedno
    [InlineData("JPK_VAT", "GTU_07", LegacyProductFields.Gtu)]        // kodu nie ma w słowniku
    public void Plan_AsksInsteadOfGuessing(string field, string value, string question)
    {
        var plan = Assert.Single(LegacyProducts.Plan(Read(Item("1", "Pozycja", field == "SV" ? [(field, value)] : [("SV", "23"), (field, value)])), [], [], Targets()));
        Assert.Equal(LegacyProductStates.Decision, plan.State);
        Assert.Equal(question, Assert.Single(plan.Questions).Field);
    }

    [Fact]
    public void Plan_UsesApprovedMappings_AndRemarksOtherMarks()
    {
        var data = Item("1", "Usługa", ("KTU", "U"), ("SV", "23"), ("KAT_RVS", "K"), ("KAT_KDS", "S1"), ("JPK_VAT", "MPP 12"), ("KWIU", "74.1"));
        var targets = Targets(((LegacyMappingKinds.Vat, LegacyDictionaries.VatKey("S", "K", "23")), new(VatCategoryId: 1)),
            ((LegacyMappingKinds.Category, "S1|201801"), new(AccountingCategoryId: 2)), ((LegacyMappingKinds.Category, "S1|202301"), new(AccountingCategoryId: 1)));
        var plan = Assert.Single(LegacyProducts.Plan(Read(data), [], [], targets));
        Assert.Equal((LegacyProductStates.Ready, "Service", 1, 1, 12), (plan.State, plan.Proposal.Type, plan.Proposal.VatCategoryId, plan.Proposal.SaleCategoryId, plan.Proposal.GtuCodeId));
        Assert.Contains("MPP", plan.Remark, StringComparison.Ordinal);
        Assert.Contains("KWIU", plan.Remark, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_SameNameOrCodeInCatalogue_NeedsDecision_LinkedIsMoved()
    {
        var data = Item("1", "Krzesło  FIKCYJNE").Add("KTLG", ("KOD_TU", "2"), ("NAZWA", "Stół"), ("KOD", "st-1")).Add("KTLG", ("KOD_TU", "3"), ("NAZWA", "Szafa"));
        var plans = LegacyProducts.Plan(Read(data), [new(7, null, "krzesło fikcyjne"), new(8, "ST-1", "Inny stół")], [new("3", 9)], Targets());
        Assert.Equal([LegacyProductStates.Decision, LegacyProductStates.Decision, LegacyProductStates.Moved], plans.Select(x => x.State));
        Assert.Equal(LegacyProductFields.Name, plans[0].Questions[0].Field);
        Assert.Equal(9, plans[2].ProductId);
    }

    [Fact]
    public void Check_AcceptsOnlyCompanyDictionariesAndFieldLengths()
    {
        var targets = Targets();
        Assert.Null(LegacyProducts.Check(new("Pozycja", Type: "Service", VatRateId: 3, GtuCodeId: 1), targets));
        Assert.NotNull(LegacyProducts.Check(new(" "), targets));
        Assert.NotNull(LegacyProducts.Check(new("Pozycja", Type: "Margin"), targets));
        Assert.NotNull(LegacyProducts.Check(new("Pozycja", VatRateId: 99), targets));
        Assert.NotNull(LegacyProducts.Check(new("Pozycja", Gtin: new string('1', 21)), targets));
    }
}
