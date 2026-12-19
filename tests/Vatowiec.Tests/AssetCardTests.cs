using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-087 §3–§7: plan z karty i zdarzeń, limity z zestawu okresu i uwagi z ustawy (art. 22a–22m, 23 ustawy o PIT).
public sealed class AssetCardTests
{
    private static AssetContext Context(string form = IncomeTaxForms.Linear, decimal oneOff = 0) => new(TaxRuleBook.BuiltIn, _ => form, (_, _) => oneOff);

    private static AssetData Data(string symbol, decimal value, params AssetTerms[] terms) => new("1", "Środek", Symbol: symbol, AcquiredOn: new(2026, 3, 1), AcceptedOn: new(2026, 3, 2),
        EnteredOn: new(2026, 3, 2), AcquisitionKind: AssetAcquisitions.Invoice, DocumentNumber: "F 1", Items: [new("Cena", value)], Terms: terms);

    private static AssetTerms Linear(decimal rate, decimal factor = 1) => new(202603, DepreciationMethods.Linear, rate, factor);

    private static string[] Warnings(AssetData data, AssetContext? context = null, params AssetEventDraft[] events) => AssetCard.Check(data, events, context ?? Context()).Warnings;

    [Fact]
    public void Car_LimitFollowsMonthOfEntryAndKind()
    {
        var car = Data("741", 200_000, Linear(20));
        Assert.Contains("wybierz jego rodzaj", Assert.Single(AssetCard.Plan(car, [], [], Context()).Blocking));
        var row = AssetCard.Plan(car with { CarKind = AssetCarKinds.Other }, [], [], Context()).Rows[0];
        Assert.Equal((3_333.33m, 1_666.67m), (row.Amount, row.Cost)); // limit 100 000 zł
        Assert.Equal(150_000m, AssetCard.CarLimit(car with { CarKind = AssetCarKinds.Other, EnteredOn = new(2025, 12, 30) }, TaxRuleBook.BuiltIn).Limit);
        Assert.Equal(225_000m, AssetCard.CarLimit(car with { CarKind = AssetCarKinds.Electric }, TaxRuleBook.BuiltIn).Limit);
        Assert.Null(AssetCard.CarLimit(car with { CarKind = AssetCarKinds.Rented }, TaxRuleBook.BuiltIn).Limit);
        var old = car with { CarKind = AssetCarKinds.Other, EnteredOn = new(2018, 5, 1) };
        Assert.Contains("limit kosztu", AssetCard.CarLimit(old, TaxRuleBook.BuiltIn).Problem);
        Assert.Equal((86_000m, (string?)null), (AssetCard.CarLimit(old with { CarLimit = 86_000 }, TaxRuleBook.BuiltIn).Limit, AssetCard.CarLimit(old with { CarLimit = 86_000 }, TaxRuleBook.BuiltIn).Problem));
    }

    [Theory]
    [InlineData("431", 7, 1.0, null)]
    [InlineData("431", 5, 1.0, null)] // obniżenie wolno (art. 22i ust. 5)
    [InlineData("431", 20, 1.0, "wyższa niż w Wykazie")]
    [InlineData("431", 7, 2.0, null)] // grupa 4: postęp techniczny do 2,0
    [InlineData("431", 7, 2.1, "wyższy niż dozwolony")]
    [InlineData("742", 20, 1.4, null)]
    [InlineData("742", 20, 1.5, "wyższy niż dozwolony")]
    [InlineData("105", 2.5, 1.5, "wyższy niż dozwolony")]
    [InlineData("030", 2.5, 1.0, "Grunty")]
    [InlineData("122", 1.5, 1.0, "mieszkalne")]
    public void Linear_RateAndFactorOfGroup(string symbol, double rate, double factor, string? warning)
    {
        var found = Warnings(Data(symbol, 60_000, Linear((decimal)rate, (decimal)factor)));
        if (warning is null) Assert.Empty(found);
        else Assert.Contains(found, x => x.Contains(warning));
    }

    // Porównanie z zapisami starego programu: środek za 13 050 zł, 14%, przyjęty w maju 2019 r. — 86 odpisów do lipca 2026 r. (ADR-087 §11).
    [Fact]
    public void Linear_MatchesWriteOffsOfOldProgram()
    {
        var rows = AssetCard.Plan(Data("431", 13_050, new AssetTerms(201906, DepreciationMethods.Linear, 14)) with { AcquiredOn = new(2019, 6, 10), AcceptedOn = new(2019, 6, 10), EnteredOn = new(2019, 6, 10) },
            [], [], Context()).Rows;
        Assert.Equal((86, 201907, 202608), (rows.Length, rows[0].Period, rows[^1].Period));
        Assert.All(rows[..^1], x => Assert.Equal(152.25m, x.Amount));
        Assert.Equal((108.75m, 0m), (rows[^1].Amount, rows[^1].Net));
    }

    [Fact]
    public void LumpSum_ForbidsLoweringAndProgress_AndCostsNothing()
    {
        var ryc = Context(IncomeTaxForms.LumpSum);
        Assert.Contains(Warnings(Data("431", 60_000, Linear(5)), ryc), x => x.Contains("ryczałcie nie można obniżać"));
        Assert.Contains(Warnings(Data("431", 60_000, Linear(7, 2)), ryc), x => x.Contains("postępu technicznego"));
        Assert.Empty(Warnings(Data("431", 60_000, Linear(7, 1.4m)), ryc));
        Assert.All(AssetCard.Plan(Data("431", 60_000, Linear(7)), [], [], ryc).Rows, x => Assert.Equal(0m, x.Cost));
    }

    [Fact]
    public void IndividualDecliningAndIntangible_ShortestPeriods()
    {
        AssetTerms Months(int months) => new(202603, DepreciationMethods.Individual, Months: months);
        Assert.Contains(Warnings(Data("491", 20_000, Months(24))), x => x.Contains("używanych albo ulepszonych"));
        Assert.Empty(Warnings(Data("491", 25_000, Months(24)) with { IsUsed = true }));
        Assert.Contains(Warnings(Data("491", 25_001, Months(24)) with { IsUsed = true }), x => x.Contains("36 miesięcy"));
        Assert.Contains(Warnings(Data("491", 60_000, Months(36)) with { IsUsed = true }), x => x.Contains("60 miesięcy"));
        Assert.Contains(Warnings(Data("742", 60_000, Months(24)) with { IsUsed = true }), x => x.Contains("30 miesięcy"));
        Assert.Empty(Warnings(Data("103", 60_000, Months(36)) with { IsUsed = true }));

        AssetTerms Declining(decimal factor) => new(202603, DepreciationMethods.Declining, 7, factor);
        Assert.Empty(Warnings(Data("431", 60_000, Declining(2))));
        Assert.Contains(Warnings(Data("431", 60_000, Declining(3))), x => x.Contains("w gminie"));
        Assert.Contains(Warnings(Data("741", 60_000, Declining(2) with { Rate = 20 }) with { CarKind = AssetCarKinds.Other }), x => x.Contains("bez samochodów osobowych"));

        var licence = Data("", 9_000, Months(12)) with { Symbol = null, Status = AssetStatuses.Intangible, IntangibleKind = IntangibleKinds.Licence };
        Assert.Contains("24 miesięcy", Assert.Single(Warnings(licence)));
        Assert.Empty(Warnings(licence with { IntangibleKind = IntangibleKinds.Development }));
    }

    [Fact]
    public void OneOff_LimitsOfYearAndConditions()
    {
        AssetTerms OneOff(string limit, decimal? amount = null, int? period = null) => new(202603, DepreciationMethods.OneOff, 7, OneOffLimit: limit, OneOffAmount: amount, OneOffPeriod: period, RestMethod: DepreciationMethods.Linear);
        Assert.Empty(Warnings(Data("431", 9_999, OneOff(OneOffLimits.LowValue, period: 202604))));
        Assert.Contains(Warnings(Data("431", 10_001, OneOff(OneOffLimits.LowValue))), x => x.Contains("większa niż"));
        Assert.Contains(Warnings(Data("431", 9_000, OneOff(OneOffLimits.LowValue, period: 202605))), x => x.Contains("w następnym"));
        Assert.Empty(Warnings(Data("431", 200_000, OneOff(OneOffLimits.DeMinimis)), Context(oneOff: 13_000)));
        Assert.Contains(Warnings(Data("431", 200_000, OneOff(OneOffLimits.DeMinimis)), Context(oneOff: 13_001)), x => x.Contains("przekroczą limit"));
        Assert.Contains(Warnings(Data("741", 50_000, OneOff(OneOffLimits.DeMinimis)) with { CarKind = AssetCarKinds.Other }), x => x.Contains("bez samochodów"));
        Assert.Contains(Warnings(Data("431", 50_000, OneOff(OneOffLimits.DeMinimis, period: 202701))), x => x.Contains("w roku wprowadzenia"));
        Assert.Contains(Warnings(Data("431", 50_000, OneOff(OneOffLimits.New))), x => x.Contains("fabrycznie nowych"));
        Assert.Empty(Warnings(Data("431", 100_000, OneOff(OneOffLimits.New)) with { IsNew = true }));
        Assert.Contains(Warnings(Data("431", 3_500, OneOff(OneOffLimits.New)) with { IsNew = true }), x => x.Contains("większa niż"));
        Assert.Contains(Warnings(Data("742", 50_000, OneOff(OneOffLimits.New)) with { IsNew = true }), x => x.Contains("grup 3–6 i 8"));
    }

    [Fact]
    public void Events_ImprovementThresholdReversalAndState()
    {
        var data = Data("431", 60_000, Linear(7));
        AssetEventDraft Improvement(decimal amount) => new(AssetEventKinds.Improvement, new(2026, 6, 10), Amount: amount);
        Assert.Contains(Warnings(data, null, Improvement(6_000), Improvement(4_000)), x => x.Contains("kosztem od razu"));
        Assert.Empty(Warnings(data, null, Improvement(6_000), Improvement(4_001)));

        var sale = new AssetEventDraft(AssetEventKinds.Sale, new(2026, 8, 20));
        AssetEventItem Item(int id, AssetEventDraft x, int? reverses = null, int? by = null) => new(id, x, reverses, by, "", default);
        Assert.Equal([sale], AssetCard.Active([Item(1, Improvement(20_000), by: 2), Item(2, new(AssetEventKinds.Reversal, new(2026, 7, 1)), 1), Item(3, sale)]));
        var plan = AssetCard.Plan(data, [sale], [], Context());
        Assert.Equal((AssetStates.Ended, 202608, AssetWriteOffKinds.Residual), (AssetCard.State([sale], plan), plan.LastPeriod!.Value, plan.Rows[^1].Kind));
        Assert.Equal(58_250m, plan.Rows[^1].Cost); // 60 000 − 5 · 350
        Assert.Equal(0m, AssetCard.Plan(data, [sale with { Kind = AssetEventKinds.PrivateUse }], [], Context()).Rows[^1].Cost);

        DepreciationBooked[] all = [.. AssetCard.Plan(data, [], [], Context()).Rows.Select(x => new DepreciationBooked(x.Period, x.Kind, x.Amount, x.Cost))];
        Assert.Equal(AssetStates.Depreciated, AssetCard.State([], AssetCard.Plan(data, [], all, Context())));
        Assert.Equal(AssetStates.Used, AssetCard.State([], AssetCard.Plan(data, [], all[..^1], Context())));
    }

    [Fact]
    public void Equipment_HasNoPlanAndValidatesOwnershipAndTerms()
    {
        var equipment = new AssetData("1", "Fotel", AssetStatuses.Equipment, EnteredOn: new(2026, 3, 1), Items: [new("Cena", 900)]);
        Assert.Empty(equipment.Validate());
        Assert.Empty(AssetCard.Plan(equipment, [], [], Context()).Rows);
        Assert.Contains("Terms", (equipment with { Terms = [Linear(20)] }).Validate().Keys);
        Assert.Contains("środkiem trwałym", Assert.Single(AssetCard.Check(equipment with { Items = [new("Cena", 10_001)] }, [], Context()).Info));
        Assert.Equal(333.33m, (equipment with { Items = [new("Cena", 1_000)], OwnershipShare = 33.3333m }).InitialValue);
        var two = Data("431", 60_000, Linear(7), new(202701, DepreciationMethods.Declining, 7));
        Assert.Contains("Terms[1].Method", two.Validate().Keys);
        Assert.Contains("Terms[1].FromPeriod", (two with { Terms = [Linear(7), Linear(6)] }).Validate().Keys);
    }
}
