using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-081 §2.4, ADR-082 §1–§2: wzory KPiR, stawki ryczałtu i kategorie księgowe — według tekstów z Dziennika Ustaw.
public sealed class IncomeTaxRulesTests
{
    [Fact]
    public void KpirLayouts_MatchRegulations()
    {
        // Dz.U. 2019 poz. 2544 (2020–2025): przychody kol. 7–8, koszty 10–13, razem 9 i 14, wolna 15, B+R 16, uwagi 17.
        var y2025 = IncomeTaxRules.KpirLayoutFor(2025)!;
        Assert.Equal("Dz.U. 2019 poz. 2544", y2025.Source);
        Assert.Equal(17, y2025.ColumnCount);
        Assert.Equal([7, 8, 10, 11, 12, 13, 15, 16], new[] { IncomeTaxRules.SalesRevenue, IncomeTaxRules.OtherRevenue, IncomeTaxRules.PurchaseGoods,
            IncomeTaxRules.IncidentalCosts, IncomeTaxRules.Salaries, IncomeTaxRules.OtherExpenses, IncomeTaxRules.FreeColumn, IncomeTaxRules.Research }
            .Select(x => y2025.Columns[x]));
        Assert.Null(y2025.KsefNumberColumn);
        Assert.Equal((9, 14, 17), (y2025.TotalRevenueColumn, y2025.TotalExpensesColumn, y2025.NotesColumn));
        // Dz.U. 2025 poz. 1299 (od 2026): KSeF kol. 3, identyfikator kontrahenta 5, przychody 9–10, koszty 12–15, wolna 17, B+R 18.
        var y2026 = IncomeTaxRules.KpirLayoutFor(2026)!;
        Assert.Equal("Dz.U. 2025 poz. 1299", y2026.Source);
        Assert.Equal(19, y2026.ColumnCount);
        Assert.Equal([9, 10, 12, 13, 14, 15, 17, 18], new[] { IncomeTaxRules.SalesRevenue, IncomeTaxRules.OtherRevenue, IncomeTaxRules.PurchaseGoods,
            IncomeTaxRules.IncidentalCosts, IncomeTaxRules.Salaries, IncomeTaxRules.OtherExpenses, IncomeTaxRules.FreeColumn, IncomeTaxRules.Research }
            .Select(x => y2026.Columns[x]));
        Assert.Equal((3, 4, 5, 8), (y2026.KsefNumberColumn, y2026.ProofNumberColumn, y2026.CounterpartyIdColumn, y2026.DescriptionColumn));
        Assert.Equal((11, 16, 19), (y2026.TotalRevenueColumn, y2026.TotalExpensesColumn, y2026.NotesColumn));
        Assert.Same(y2026, IncomeTaxRules.KpirLayoutFor(2031));
        Assert.Null(IncomeTaxRules.KpirLayoutFor(2019));
    }

    [Fact]
    public void LumpSumRates_MatchArticle12AndEvidenceForm2026()
    {
        // Art. 12 ust. 1 (t.j. Dz.U. 2025 poz. 843): dziesięć stawek; wzór ewidencji 2026 (Dz.U. 2025 poz. 1294) — kol. 7–15, bez 2 %.
        Assert.Equal([17m, 15m, 14m, 12.5m, 12m, 10m, 8.5m, 5.5m, 3m, 2m], TaxRuleBook.BuiltIn.LumpSumRates(202601).Select(x => x.Rate));
        Assert.Equal([7, 8, 9, 10, 11, 12, 13, 14, 15], TaxRuleBook.BuiltIn.LumpSumRates(202601).Where(x => x.Evidence).Select(x => RevenueRecordRules.LayoutFor(2026).Rates[x.Rate]));
        Assert.False(TaxRuleBook.BuiltIn.LumpSumRates(202601).Single(x => x.Rate == 2m).Evidence);
        Assert.Contains("20%", RevenueRecordRules.Problem(TaxRuleBook.BuiltIn, 202601, [new(20, 1)]));
        Assert.Null(RevenueRecordRules.Problem(TaxRuleBook.BuiltIn, 202012, [new(20, 1)]));
    }

    [Fact]
    public void AccountingCategoryDictionary_ValidatesFieldResearchAndRate()
    {
        var definition = DocumentDictionaries.Find("AccountingCategories")!;
        Dictionary<string, string[]> Check(params (string Key, string? Value)[] values) =>
            DocumentDictionaries.Validate(definition, values.ToDictionary(x => x.Key, x => x.Value));
        Assert.Empty(Check(("Code", "K1"), ("KpirField", IncomeTaxRules.OtherExpenses), ("ResearchCost", "true"), ("LumpSumRate", "8.5")));
        Assert.Contains("KpirField", Check(("Code", "K1"), ("KpirField", "TotalExpenses")).Keys);
        Assert.Contains("ResearchCost", Check(("Code", "K1"), ("KpirField", IncomeTaxRules.SalesRevenue), ("ResearchCost", "true")).Keys);
        Assert.Contains("ResearchCost", Check(("Code", "K1"), ("ResearchCost", "true")).Keys);
        Assert.Contains("LumpSumRate", Check(("Code", "K1"), ("LumpSumRate", "120")).Keys);
        // ADR-082 §9: procent kosztu tylko przy polu kosztu, od 0 (bez zera) do 100.
        Assert.Empty(Check(("Code", "K1"), ("KpirField", IncomeTaxRules.OtherExpenses), ("CostPercent", "79.9342")));
        Assert.Contains("CostPercent", Check(("Code", "K1"), ("KpirField", IncomeTaxRules.OtherExpenses), ("CostPercent", "0")).Keys);
        Assert.Contains("CostPercent", Check(("Code", "K1"), ("KpirField", IncomeTaxRules.OtherExpenses), ("CostPercent", "101")).Keys);
        Assert.Contains("CostPercent", Check(("Code", "K1"), ("KpirField", IncomeTaxRules.SalesRevenue), ("CostPercent", "75")).Keys);
        Assert.Equal("Wydatki — pozostałe wydatki", DocumentDictionaries.ChoiceLabel(IncomeTaxRules.OtherExpenses));
    }

    [Fact]
    public void Migration_SeedsCategoryForEveryKpirColumnAndLumpSumRate()
    {
        using var company = new CompanyDbContextFactory().CreateDbContext([]);
        var sql = company.GetService<IMigrator>().GenerateScript();
        var seed = sql[sql.IndexOf("('KPIR-SPRZEDAZ'", StringComparison.Ordinal)..];
        seed = seed[..seed.IndexOf("AS v (", StringComparison.Ordinal)];
        foreach (var field in IncomeTaxRules.KpirFields) Assert.Contains($"'{field}'", seed);
        Assert.Contains("'OtherExpenses', 1, NULL", seed); // koszt B+R — kolumna kosztu i kolumna B+R
        foreach (var rate in new[] { 17, 15, 14, 12.5m, 12, 10, 8.5m, 5.5m, 3, 2 }) Assert.Contains($", {rate.ToString("0.00", CultureInfo.InvariantCulture)})", seed);
        Assert.Contains("WHERE NOT EXISTS (SELECT 1 FROM [ref].[AccountingCategories] c WHERE c.[Code] = v.[Code])", sql);
        foreach (var code in Codes(seed)) Assert.True(code.Length <= 16, code);
    }

    private static IEnumerable<string> Codes(string seed) =>
        seed.Split('\n').Select(x => x.Trim()).Where(x => x.StartsWith("('", StringComparison.Ordinal)).Select(x => x[2..x.IndexOf('\'', 2)]);
}
