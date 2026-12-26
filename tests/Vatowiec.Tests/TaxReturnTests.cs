using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-103: zeznania PIT-28, PIT-36 i PIT-36L — obliczenie i plik zgodny z wzorem MF. Dane wyłącznie fikcyjne.
public sealed class TaxReturnTests
{
    private static readonly TaxReturnPerson Person = new("1234563218", "Jan", "Przykładowy", new(1980, 5, 17), new("Wymyślona", "1", null, "00-001", "Przykładowo", "PL"),
        "jan@example.test", "600000000", "1210");
    private static readonly TaxReturnFirm Sole = new("Firma Przykładowa", "1234563218", true, 100), Partnership = new("Spółka Przykładowa s.c.", "1111111111", false, 60);

    private static TaxReturnLedger Ledger(string form, TaxReturnFirm? firm = null) => new(2026, Person, firm ?? Sole, Rules: TaxRuleBook.BuiltIn.For(form, 202612));

    private static TaxReturnResult Run(string form, TaxReturnLedger ledger, bool correction = false, params (string Key, string Value)[] entered) =>
        TaxReturnCalculator.Calculate(form, ledger, (form == TaxReturnForms.Linear ? entered : [.. entered, .. Home]).ToDictionary(x => x.Key, x => x.Value), correction);

    // Kartoteka nie zna województwa, powiatu i gminy — podaje je użytkownik.
    private static readonly (string Key, string Value)[] Home = [.. new[] { "Wojewodztwo", "Powiat", "Gmina" }.Select(x => ($"Podmiot1.AdresZamieszkania.AdresPol.{x}", "Przykładowo"))];

    private static XDocument File(TaxReturnResult result)
    {
        Assert.Empty(result.Sheet.Errors);
        var build = TaxReturnWriter.Build(result.Sheet, 2026);
        Assert.Empty(build.Errors);
        using var stream = new MemoryStream(build.Content!);
        return XDocument.Load(stream);
    }

    private static string? Text(XDocument file, string name) => file.Descendants().FirstOrDefault(x => x.Name.LocalName == name)?.Value;

    private static decimal?[] Due(decimal month) => [.. Enumerable.Repeat((decimal?)month, 12)];
    private static decimal[] Paid(decimal month) => [.. Enumerable.Repeat(month, 12)];

    [Fact]
    public void Linear_SoleOwner_CountsTaxAndBuildsValidFile()
    {
        var result = Run(TaxReturnForms.Linear, Ledger(IncomeTaxForms.Linear) with
        {
            FirmRevenue = 250_000,
            FirmCosts = 100_000,
            OwnRevenue = 250_000,
            OwnCosts = 100_000,
            Loss = 5_000,
            Social = 12_000.40m,
            Health = 9_000,
            Due = Due(1_800),
            Paid = Paid(1_800)
        });
        // 150 000 − 5 000 − 12 000,40 − 9 000 = 123 999,60 → 124 000 × 19% = 23 560; zapłacone 21 600.
        Assert.Equal((123_999.60m, 124_000m, 23_560m, 1_960m), (result.Sheet[50], result.Sheet[73], result.Tax!.Value, result.ToPay!.Value));
        var file = File(result);
        Assert.Equal(("150000.00", "23560", "1960.00", null), (Text(file, "P_30"), Text(file, "P_81"), Text(file, "P_145"), Text(file, "P_146")));
        var info = TaxReturnWriter.ReadInfo(file);
        Assert.Empty(info.Errors);
        Assert.True(info.Info is { Period: 202612, TaxId: "1234563218", TaxOfficeCode: "1210" });
    }

    [Fact]
    public void Linear_Loss_IsChangedByUnpaidInvoices()
    {
        var ledger = Ledger(IncomeTaxForms.Linear) with { FirmRevenue = 100, FirmCosts = 1_100, OwnRevenue = 100, OwnCosts = 1_100, UnpaidIncrease = 1_300, UnpaidDecrease = 200, Paid = Paid(0), Due = Due(0) };
        var result = Run(TaxReturnForms.Linear, ledger);
        // Strata 1 000 + 200 − 1 300 = 100 do podstawy opodatkowania.
        Assert.Equal((1_200m, 100m, 19m), (result.Sheet[58], result.Sheet[61], result.Tax!.Value));
        File(result);
    }

    [Fact]
    public void Linear_Partner_UsesShareAndAttachment()
    {
        var result = Run(TaxReturnForms.Linear, Ledger(IncomeTaxForms.Linear, Partnership) with
        {
            FirmRevenue = 100_000,
            FirmCosts = 40_000,
            OwnRevenue = 60_000,
            OwnCosts = 24_000,
            Due = Due(570),
            Paid = Paid(570)
        });
        Assert.Equal((36_000m, 6_840m, 0m), (result.Sheet[30], result.Tax!.Value, result.ToPay!.Value));
        var file = File(result);
        Assert.Equal(("60", "60000.00", "36000.00"), (Text(file, "P_C12"), Text(file, "P_C14") is null ? null : Text(file, "P_C15"), Text(file, "P_C19")));
    }

    [Fact]
    public void Linear_OtherBusinessInAdvances_StopsUntilUserAddsIt()
    {
        var ledger = Ledger(IncomeTaxForms.Linear) with { FirmRevenue = 1_000, OwnRevenue = 1_000, OtherRevenue = 500, Due = Due(0), Paid = Paid(0) };
        Assert.Contains(Run(TaxReturnForms.Linear, ledger).Sheet.Errors, x => x.Contains("poza tą firmą", StringComparison.Ordinal));
        Assert.Empty(Run(TaxReturnForms.Linear, ledger, entered: ("PIT/B:P_7", "1500.00")).Sheet.Errors);
    }

    [Fact]
    public void Linear_Correction_NeedsKind_AndCharityIsLimited()
    {
        var ledger = Ledger(IncomeTaxForms.Linear) with { FirmRevenue = 100_000, OwnRevenue = 100_000, Due = Due(0), Paid = Paid(0) };
        Assert.Contains(Run(TaxReturnForms.Linear, ledger, true).Sheet.Errors, x => x.Contains("Podaj pozycję 7", StringComparison.Ordinal));
        var result = Run(TaxReturnForms.Linear, ledger, true, ("P_7", "1"), ("P_172", "0000000000"));
        Assert.Equal(285m, result.Sheet[173]);
        Assert.NotEmpty(Run(TaxReturnForms.Linear, ledger, true, ("P_7", "1"), ("P_172", "0000000000"), ("P_173", "285.10")).Sheet.Errors);
        Assert.Equal("2", Text(File(result), "CelZlozenia"));
    }

    [Fact]
    public void Linear_WithoutOwnerData_SaysWhatIsMissing()
    {
        var result = Run(TaxReturnForms.Linear, Ledger(IncomeTaxForms.Linear) with { Person = new(null, null, null, null, new(null, null, null, null, null, null), null, null, null), Due = Due(0), Paid = Paid(0) });
        var build = TaxReturnWriter.Build(result.Sheet, 2026);
        Assert.Null(build.Content);
        Assert.Contains("Naglowek.KodUrzedu", build.Missing);
        Assert.Contains("Podmiot1.OsobaFizyczna.Nazwisko", build.Missing);
    }

    [Fact]
    public void Scale_JointReturn_HalvesIncome_AndRefundsChildRelief()
    {
        var result = Run(TaxReturnForms.Scale, Ledger(IncomeTaxForms.Scale) with { FirmRevenue = 100_000, FirmCosts = 30_000, OwnRevenue = 100_000, OwnCosts = 30_000, Social = 6_000, Due = Due(300), Paid = Paid(300) }, entered:
        [
            ("P_6", "2"), ("Podmiot2.OsobaFizyczna.NIP", "1111111111"), ("Podmiot2.OsobaFizyczna.ImiePierwsze", "Anna"), ("Podmiot2.OsobaFizyczna.Nazwisko", "Przykładowa"),
            ("Podmiot2.OsobaFizyczna.DataUrodzenia", "1982-02-03"), ("P_139", "20000.00"), ("P_140", "3000.00"), ("P_143", "500")
        ]);
        // (70 000 − 6 000 + 17 000) / 2 = 40 500 → 12% − 3 600 = 1 260 × 2.
        Assert.Equal((40_500m, 2_520m, 0m, 1_580m), (result.Sheet[295], result.Tax!.Value, result.ToPay!.Value, result.Overpaid!.Value));
        File(result);
    }

    [Fact]
    public void Scale_Individual_ChildReliefAboveTax_IsReturnedFromContributions()
    {
        var ledger = Ledger(IncomeTaxForms.Scale) with { FirmRevenue = 40_000, OwnRevenue = 40_000, Due = Due(0), Paid = Paid(0) };
        (string, string)[] child = [("P_6", "1"), ("PIT/O:P_E[1].P_E1", "02270812345"), ("PIT/O:P_E[1].P_E7", "1112.04")];
        // Podatek 1 200: ulga mieści się w całości.
        var whole = Run(TaxReturnForms.Scale, ledger, entered: child);
        Assert.Equal((1_112.04m, 88m), (whole.Sheet[302], whole.Tax!.Value));
        var part = Run(TaxReturnForms.Scale, ledger with { FirmRevenue = 35_000, OwnRevenue = 35_000 }, entered: [.. child, ("P_414", "9000.00")]);
        // Podatek 600: reszta 512,04 zwracana, bo jest mniejsza od składek.
        Assert.Equal((600m, 0m, 512.04m, 512.04m), (part.Sheet[302], part.Tax!.Value, part.Sheet[418], part.Overpaid!.Value));
    }

    [Fact]
    public void Scale_WithoutTaxationKind_AsksForIt()
    {
        var build = TaxReturnWriter.Build(Run(TaxReturnForms.Scale, Ledger(IncomeTaxForms.Scale) with { Due = Due(0), Paid = Paid(0) }).Sheet, 2026);
        Assert.Contains("P_6", build.Missing);
        File(Run(TaxReturnForms.Scale, Ledger(IncomeTaxForms.Scale) with { Due = Due(0), Paid = Paid(0) }, entered: ("P_6", "1")));
    }

    [Fact]
    public void LumpSum_SplitsDeductionsBetweenRates()
    {
        var result = Run(TaxReturnForms.LumpSum, Ledger(IncomeTaxForms.LumpSum) with
        {
            OwnRevenue = 100_000,
            FirmRevenue = 100_000,
            Rates = [new(8.5m, 60_000, 60_000), new(3, 40_000, 40_000)],
            Rents = [new(8.5m, 20_000)],
            Social = 12_000,
            Health = 3_000,
            Due = Due(500),
            Paid = Paid(500)
        });
        var s = result.Sheet;
        Assert.Equal((120_000m, 12_000m, 4_000m, 2_000m, 6_000m), (s[63], s[104], s[109], s[111], s[112]));
        Assert.Equal((1_200m, 1_800m, 105_000m), (s[121], s[123], s[144]));
        // 3%: 34 800 → 1 044; 8,5%: 52 200 → 4 437; najem 18 000 → 1 530.
        Assert.Equal((1_044m, 1_530m, 4_437m, 7_011m, 1_011m), (s[212], s[214], s[215], result.Tax!.Value, result.ToPay!.Value));
        Assert.Equal("7011", Text(File(result), "P_232"));
    }

    [Fact]
    public void LumpSum_Partner_FillsAttachment_AndUnpaidInvoicesChangeBase()
    {
        var result = Run(TaxReturnForms.LumpSum, Ledger(IncomeTaxForms.LumpSum, Partnership) with
        {
            OwnRevenue = 60_000,
            FirmRevenue = 100_000,
            Rates = [new(12, 100_000, 60_000)],
            UnpaidIncrease = 1_000,
            UnpaidDecrease = 5_000,
            Due = Due(500),
            Paid = Paid(500)
        });
        Assert.Equal((60_000m, 56_000m, 6_720m), (result.Sheet[57], result.Sheet[183], result.Tax!.Value));
        var file = File(result);
        Assert.Equal(("Spółka Przykładowa s.c.", "1"), (Text(file, "P_C7"), Text(file, "P_262")));
    }

    [Fact]
    public void LumpSum_RateOutsideForm_Stops() =>
        Assert.Contains(Run(TaxReturnForms.LumpSum, Ledger(IncomeTaxForms.LumpSum) with { OwnRevenue = 10, Rates = [new(20, 10, 10)] }).Sheet.Errors, x => x.Contains("20", StringComparison.Ordinal));

    [Fact]
    public void Schema_ExplainsPositionsOutsideProgram()
    {
        foreach (var form in TaxReturnForms.All)
        {
            var schema = TaxReturnSchema.For(form);
            Assert.All(schema.Fields, x => Assert.False(string.IsNullOrWhiteSpace(x.Name)));
            Assert.Contains(schema.Fields, x => x.Unsupported is not null);
        }
        Assert.NotNull(TaxReturnSchema.Problem(TaxReturnSchema.For(TaxReturnForms.Linear).Find("P_41")!, "14100.01"));
        Assert.Null(TaxReturnSchema.Problem(TaxReturnSchema.For(TaxReturnForms.Linear).Find("P_41")!, "14100.00"));
    }
}
