using System.Text.Json.Nodes;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-086: zestawy reguł podatkowych — reguły programu 2018–2027, własne kroki i formuły, sposoby liczenia okresów, wzory ewidencji.
public sealed class TaxRuleTests
{
    private static LumpSumMonth M(int period, params (decimal Rate, decimal Amount)[] amounts) => new(period, [.. amounts.Select(x => new LumpSumAmount(x.Rate, x.Amount))]);

    private static IncomeTaxContribution Zus(string kind, int year, int month, decimal amount) => new(new DateOnly(year, month, 15), kind, amount);

    private static LumpSumPeriod[] LumpSum(TaxRuleBook book, int year, int last, LumpSumMonth[] months, IncomeTaxContribution[]? contributions = null, string? method = null,
        TaxOwnAmount[]? own = null, LumpSumRent[]? rents = null, string mode = AdvancePaymentModes.Monthly, LumpSumAdjustmentAmount[]? adjustments = null) =>
        LumpSumCalculator.Calculate(book, new(year, mode, year * 100 + 1, year * 100 + last, months, rents ?? [], false, contributions ?? [], adjustments ?? [], [], Method: method, Own: own));

    private static TaxRuleSet Set2027 => TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, 202701)!;

    [Fact]
    public void BuiltInSets_AreValidExamplesMatchAndMonthsAreCoveredOnce()
    {
        foreach (var set in TaxRuleDefaults.All)
        {
            Assert.Empty(TaxRuleValidator.Validate(set));
            Assert.Equal(set.Examples.Select(x => (decimal?)x.Tax), TaxRuleExamples.Run(set).Select(x => x.Tax));
        }
        foreach (var form in TaxRuleValidator.Forms.Where(x => x != AssetRules.Form))
            for (var year = 2018; year <= 2027; year++)
                for (var month = 1; month <= 12; month++)
                    Assert.Single(TaxRuleDefaults.All, x => x.Form == form && x.Covers(year * 100 + month));
        Assert.Equal(TaxRuleDefaults.All.Length, TaxRuleDefaults.All.Select(x => (x.Form, x.Version)).Distinct().Count());
        Assert.Equal(TaxRuleDefaults.All[0].Rates, TaxRuleStore.Read(TaxRuleStore.Write(TaxRuleDefaults.All[0]))!.Rates);
    }

    // Polski Ład: od stycznia do maja 2022 r. bez składki zdrowotnej, od czerwca połowa składek zapłaconych od stycznia.
    [Fact]
    public void LumpSum2022_HealthHalfFromJuneBackToJanuary()
    {
        var x = LumpSum(TaxRuleBook.BuiltIn, 2022, 6, [.. Enumerable.Range(1, 6).Select(m => M(202200 + m, (12, 10_000)))],
            [.. Enumerable.Range(1, 6).Select(m => Zus(SocialContributionKinds.Health, 2022, m, 500))]);
        Assert.Equal((0m, 6_000m), (x[4].HealthDeduction, x[4].Tax));
        Assert.Equal((1_500m, 7_020m, (decimal?)1_020m), (x[5].HealthDeduction, x[5].Tax, x[5].Due)); // (60 000 − 1 500) × 12%
    }

    // Do 2021 r. składka zdrowotna (7,75% z 9% podstawy) od podatku, nie od przychodu.
    [Fact]
    public void LumpSum2021_HealthFromTax()
    {
        var x = LumpSum(TaxRuleBook.BuiltIn, 2021, 1, [M(202101, (8.5m, 10_000))], [Zus(SocialContributionKinds.Health, 2021, 1, 381.81m)]).Single();
        Assert.Equal((850m, 328.78m, 521m, 0m), (x.GrossTax, x.TaxDeduction, x.Tax, x.HealthDeduction)); // 381,81 × 7,75 / 9
        // Podatek mniejszy od składki: nadwyżka niczego nie zwraca.
        var small = LumpSum(TaxRuleBook.BuiltIn, 2021, 1, [M(202101, (8.5m, 200))], [Zus(SocialContributionKinds.Health, 2021, 1, 381.81m)]).Single();
        Assert.Equal((17m, 0m), (small.TaxDeduction, small.Tax));
    }

    [Theory]
    [InlineData(201812, "2019-01-31")]
    [InlineData(201912, "2020-03-02")] // 29 lutego 2020 — sobota
    [InlineData(202012, "2021-03-01")] // 28 lutego 2021 — niedziela
    [InlineData(202312, "2024-01-22")] // 20 stycznia 2024 — sobota
    [InlineData(202311, "2023-12-20")]
    public void LumpSumDueDates_FollowRulesOfYear(int period, string date) =>
        Assert.Equal(DateOnly.Parse(date), TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, period)!.DueDate(period));

    // 2018: 18% do 85 528 zł, 32% od nadwyżki; w drugim progu zaliczka bez kwoty zmniejszającej.
    [Fact]
    public void Scale2018_ReductionOnlyInFirstBracket()
    {
        decimal Tax(decimal income) => IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, new(2018, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, 201801, 201801,
            [new(201801, income, 0)], [], [], [])).Single().Tax;
        Assert.Equal(20_026m, Tax(100_000)); // 15 395,04 + 14 472 × 32%
        Assert.Equal(1_244m, Tax(10_000)); // 1 800 − 556,02
    }

    // Skala bez składek, liczona ręcznie z przepisów: dochód miesiąca i zaliczka.
    [Theory]
    [InlineData(201909, 100_000, 20_026)] // jak w 2018
    [InlineData(201910, 100_000, 19_812)] // 85 528 · 17,75% + 14 472 · 32%
    [InlineData(201910, 10_000, 1_227)] // 1 775 − 548,30
    [InlineData(202001, 100_000, 19_171)] // 85 528 · 17% + 14 472 · 32%
    [InlineData(202101, 10_000, 1_175)] // 1 700 − 525,12
    [InlineData(202205, 130_000, 18_500)] // 20 400 + 3 200 − 5 100
    [InlineData(202206, 130_000, 14_000)] // 14 400 + 3 200 − 3 600
    [InlineData(202301, 130_000, 14_000)]
    [InlineData(202401, 100_000, 8_400)] // 12 000 − 3 600
    [InlineData(202501, 130_000, 14_000)]
    public void Scale_ReferenceExamples2019To2025(int period, int income, int expected) => Assert.Equal(expected, Pit(IncomeTaxForms.Scale, period, income).Tax);

    // Podatek liniowy: dochód 100 000 zł, składka zdrowotna 20 000 zł ponad roczny limit.
    [Theory]
    [InlineData(201801, 1_778)] // 19 000 − 20 000 · 7,75/9
    [InlineData(202101, 1_778)]
    [InlineData(202205, 19_000)] // bez odliczenia
    [InlineData(202206, 17_347)] // (100 000 − 8 700) · 19%
    [InlineData(202301, 17_062)] // limit 10 200
    [InlineData(202401, 16_796)] // limit 11 600
    [InlineData(202501, 16_549)] // limit 12 900
    public void Linear_HealthContribution2018To2025(int period, int expected) => Assert.Equal(expected, Pit(IncomeTaxForms.Linear, period, 100_000, 20_000).Tax);

    private static IncomeTaxPeriod Pit(string form, int period, decimal income, decimal health = 0) => IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn,
        new(period / 100, form, AdvancePaymentModes.Monthly, period, period, [new(period, income, 0)], health == 0 ? [] : [Zus(SocialContributionKinds.Health, period / 100, period % 100, health)], [], [])).Single();

    // Trzy sposoby liczenia: styczeń nie mieści składek (1 000 < 1 500), reszta 500 przechodzi albo przepada.
    [Fact]
    public void Methods_YearToDateCarryAndSeparate()
    {
        LumpSumMonth[] months = [M(202601, (8.5m, 1_000)), M(202602, (8.5m, 10_000))];
        IncomeTaxContribution[] zus = [Zus(SocialContributionKinds.Social, 2026, 1, 1_500), Zus(SocialContributionKinds.Social, 2026, 2, 1_500)];
        LumpSumPeriod Last(string? method) => LumpSum(TaxRuleBook.BuiltIn, 2026, 2, months, zus, method)[1];
        Assert.Equal((11_000m, 3_000m, 680m, (decimal?)680m), (Last(null).Revenue, Last(null).SocialDeduction, Last(null).Tax, Last(null).Due));
        Assert.Equal((10_000m, 2_000m, 680m, (decimal?)680m), (Last(LumpSumMethods.SeparateCarry).Revenue, Last(LumpSumMethods.SeparateCarry).SocialDeduction, Last(LumpSumMethods.SeparateCarry).Tax, Last(LumpSumMethods.SeparateCarry).Due));
        Assert.Equal((10_000m, 1_500m, 723m), (Last(LumpSumMethods.Separate).Revenue, Last(LumpSumMethods.Separate).SocialDeduction, Last(LumpSumMethods.Separate).Tax));
        // Kwartał osobno: trzy miesiące razem.
        var quarter = LumpSum(TaxRuleBook.BuiltIn, 2026, 6, [.. months, M(202604, (12, 1_000))], zus, LumpSumMethods.SeparateCarry, mode: AdvancePaymentModes.Quarterly);
        Assert.Equal([680m, 120m], quarter.Select(x => x.Tax));
    }

    // Odliczenie od podatku (zdrowotna do 2021 r.: 360 · 7,75/9 = 310) przechodzi dalej w obu sposobach: 85 − 310 → 0, potem 850 − 310 − 225.
    [Theory]
    [InlineData(LumpSumMethods.Separate)]
    [InlineData(LumpSumMethods.SeparateCarry)]
    public void Separate_CarriesUnusedTaxDeductionWithinYear(string method)
    {
        var x = LumpSum(TaxRuleBook.BuiltIn, 2021, 2, [M(202101, (8.5m, 1_000)), M(202102, (8.5m, 10_000))],
            [Zus(SocialContributionKinds.Health, 2021, 1, 360), Zus(SocialContributionKinds.Health, 2021, 2, 360)], method);
        Assert.Equal([0m, 315m], x.Select(p => p.Due!.Value));
    }

    // Własny zestaw: zdrowotna od podatku z limitem zależnym od podatku i ulga, której program nie zna.
    private static TaxRuleSet Own2028 => Set2027 with
    {
        FromPeriod = 202801,
        ToPeriod = 202812,
        Name = "Ryczałt 2028",
        Version = "WLASNE-1",
        Parameters = [.. Set2027.Parameters, new("czesc_podatku", "50%")],
        OwnData = [new("ulga_rodzinna", "Ulga rodzinna na rok"), new("dojazdy", "Koszty dojazdu w miesiącu", true)],
        Steps =
        [
            new("Składki społeczne", TaxRuleActions.Deduct, "spoleczne", Column: TaxRuleColumns.Social),
            new("Dojazdy", TaxRuleActions.Deduct, "dojazdy", Condition: "przychod_12 > 0"),
            new("Składka zdrowotna", TaxRuleActions.Deduct, "zdrowotna", TaxRulePlaces.Tax, Limit: "podatek * czesc_podatku", Column: TaxRuleColumns.Health),
            new("Ulga rodzinna", TaxRuleActions.Deduct, "ulga_rodzinna", TaxRulePlaces.Tax)
        ],
        Examples = []
    };

    [Fact]
    public void OwnSet_StepsLimitsConditionsAndOwnData()
    {
        Assert.Empty(TaxRuleValidator.Validate(Own2028));
        var book = new TaxRuleBook([Own2028]);
        Assert.Contains(2028, book.Years(IncomeTaxForms.LumpSum));
        IncomeTaxContribution[] zus = [Zus(SocialContributionKinds.Social, 2028, 1, 900), Zus(SocialContributionKinds.Health, 2028, 1, 700)];
        LumpSumPeriod Run(params TaxOwnAmount[] own) => LumpSum(book, 2028, 1, [M(202801, (12, 10_000))], zus, own: own).Single();
        var x = Run(new("ulga_rodzinna", null, 100), new("dojazdy", 1, 100));
        // 10 000 − 900 − 100 = 9 000 × 12% = 1 080; zdrowotna 700, limit 540; ulga 100.
        Assert.Equal((1_080m, 640m, 440m, (decimal?)440m), (x.GrossTax, x.TaxDeduction, x.Tax, x.Due));
        Assert.Equal((700m, (decimal?)540m, 540m), x.Steps!.Where(s => s.Name == "Składka zdrowotna").Select(s => (s.Amount, s.Limit, s.Used)).Single());
        Assert.Contains("160,00", Assert.Single(x.Info));
        // Brak własnych danych wstrzymuje wynik, zero jest wartością.
        Assert.Contains("Ulga rodzinna na rok", Assert.Single(Run(new TaxOwnAmount("dojazdy", 1, 0)).Blocking));
        Assert.Null(Run(new TaxOwnAmount("dojazdy", 1, 0)).Due);
        Assert.Equal(546m, Run(new("ulga_rodzinna", null, 0), new("dojazdy", 1, 0)).Tax); // 9 100 × 12% = 1 092 − 546
    }

    [Fact]
    public void OwnApprovedSet_ReplacesBuiltInOnlyInItsPeriods()
    {
        var half = Set2027 with { FromPeriod = 202606, ToPeriod = 202612, Rates = [new(20)], Version = "WLASNE-2" };
        var book = new TaxRuleBook([half]);
        Assert.Equal(("RYC-2026-1", "WLASNE-2", "RYC-2027-1"), (book.For(IncomeTaxForms.LumpSum, 202605)!.Version, book.For(IncomeTaxForms.LumpSum, 202606)!.Version, book.For(IncomeTaxForms.LumpSum, 202701)!.Version));
        // Przychody ze stawką spoza nowych reguł wstrzymują okres, zamiast wypaść z podatku.
        var x = LumpSum(book, 2026, 6, [M(202601, (12, 10_000))]);
        Assert.NotNull(x[4].Due);
        Assert.Contains("12%", Assert.Single(x[5].Blocking));
    }

    [Fact]
    public void Validator_ReportsPlaceAndReason()
    {
        string[] Problems(Func<TaxRuleSet, TaxRuleSet> change) => [.. TaxRuleValidator.Validate(change(Set2027)).Select(x => x.ToString())];
        Assert.Contains("Kroki obliczenia, wiersz 1: nieznana nazwa „skladki”.", Problems(x => x with { Steps = [new("A", TaxRuleActions.Deduct, "skladki * 2")] }));
        Assert.Contains(Problems(x => x with { Parameters = [.. x.Parameters, new("a", "b + 1"), new("b", "a")] }), x => x.Contains("sam do siebie"));
        Assert.Contains(Problems(x => x with { Parameters = [.. x.Parameters.Where(p => p.Name != TaxRuleNames.RentRate)] }), x => x.Contains("brakuje parametru „stawka_najmu”"));
        Assert.Contains(Problems(x => x with { Parameters = [.. x.Parameters, new("zdrowotna", "1")] }), x => x.Contains("używa program"));
        Assert.Contains(Problems(x => x with { Rates = [.. x.Rates, new(8.5m)] }), x => x.Contains("drugi raz"));
        Assert.Contains(Problems(x => x with { Steps = [new("A", TaxRuleActions.Deduct, "podatek / 2")] }), x => x.Contains("nie można użyć w tym polu"));
        Assert.Contains(Problems(x => x with { Source = "" }), x => x.Contains("źródło prawne"));
        Assert.Contains(Problems(x => x with { ToPeriod = 202601 }), x => x.Contains("przed pierwszym"));
        Assert.Contains(Problems(x => x with { Examples = [new("P", 1, "przychod = 5", 1)] }), x => x.Contains("nieznana dana „przychod”"));
    }

    [Fact]
    public void Examples_ReportDifferentResultAndMissingPeriod()
    {
        var set = Own2028 with { Examples = [new("A", 1, "przychod_12 = 10 000; spoleczne = 900; zdrowotna = 700; ulga_rodzinna = 100; dojazdy = 100", 440), new("B", 1, "przychod_12 = 10 000", 1)] };
        var results = TaxRuleExamples.Run(set);
        Assert.Equal(440m, results[0].Tax);
        Assert.Null(results[1].Tax); // brak ulgi i dojazdów
        Assert.Contains("brakuje danych", results[1].Problem);
        Assert.Contains("nie obejmuje", TaxRuleExamples.Run(set with { FromPeriod = 202806 })[0].Problem);
    }

    [Fact]
    public void OtherRates_TextRoundTripAndStrictPeriodCheck()
    {
        var draft = new RevenueEntryDraft(202801, new DateOnly(2028, 1, 5), [new(8.5m, 100)]).WithOtherRates("4%: 1 200,50; 2,5 : -300");
        Assert.Equal([(8.5m, 100m), (4m, 1_200.50m), (2.5m, -300m)], draft.Amounts!.Select(x => (x.Rate, x.Amount)));
        Assert.Equal("4%: 1 200,50; 2,5%: -300,00", RevenueRecordRules.OtherRatesText(draft.Amounts)!.Replace('\u00a0', ' ').Replace('\u202f', ' '));
        Assert.Throws<ArgumentException>(() => RevenueRecordRules.ParseOtherRates("8,5: 10")); // ma własną kolumnę
        Assert.Throws<ArgumentException>(() => RevenueRecordRules.ParseOtherRates("4: 1; 4: 2"));
        Assert.Contains("4%", RevenueRecordRules.Problem(TaxRuleBook.BuiltIn, 202701, [new(4, 1)]));
        Assert.Null(RevenueRecordRules.Problem(new TaxRuleBook([Own2028 with { Rates = [new(4)] }]), 202801, [new(4, 1)]));
        Assert.Contains("osobną ewidencję", RevenueRecordRules.Problem(TaxRuleBook.BuiltIn, 202701, [new(2, 1)]));
    }

    // Wzór do 2020 r.: bez kolumny KSeF i identyfikatora, zbycie składników majątku (10%) poza „Ogółem”; nieznana stawka ma dodatkową kolumnę.
    [Fact]
    public async Task RevenueRecordsPrint_UsesFormOfYear()
    {
        static PrintModel Build(int period, params LumpSumAmount[] amounts) => RevenuePrintModel.Build(new(new("Firma Fikcyjna", null, "0000000000"), period, period,
            [new(1, null, new(period, new DateOnly(period / 100, period % 100, 3), amounts, ProofNumber: "D1"), "", 1)], [], null, new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero)));
        static int?[] Numbers(JsonNode? list) => [.. list!.AsArray().Select(x => (int?)x!["numer"])];
        var template = PrintKinds.Find(PrintKindCodes.RevenueRecords)!.DefaultTemplate;

        var old = Build(202005, new(20, 100), new(8.5m, 50), new(10, 1_000));
        var records = old.Data["ewidencja"]!;
        Assert.Equal([5, 6, 7, 8, 9], Numbers(records["kolumny"]));
        Assert.Equal([11], Numbers(records["kolumny_po_ogolem"]));
        Assert.Equal(150m, (decimal)records["suma"]!["ogolem"]!);
        var html = await PrintEngine.Render(template, old, CancellationToken.None);
        Assert.DoesNotContain("Krajowym Systemie e-Faktur", html);
        Assert.Contains("<th>10</th><th>11</th><th>12</th>", html);
        Assert.Contains("Dz.U. 2014 poz. 701", html);

        var future = Build(202801, new(4, 70), new(3, 30));
        Assert.Equal([7, 8, 9, 10, 11, 12, 13, 14, 15, null], Numbers(future.Data["ewidencja"]!["kolumny"]));
        Assert.Equal(100m, (decimal)future.Data["ewidencja"]!["suma"]!["ogolem"]!);
        html = await PrintEngine.Render(template, future, CancellationToken.None);
        Assert.Contains("<th>15</th><th>—</th>", html);
        Assert.Contains("Krajowym Systemie e-Faktur", html);
    }
}
