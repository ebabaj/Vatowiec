using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §4.1 i §4.4: dane kalkulatora ryczałtu z ustawień firmy, udziałów, ewidencji i składek oraz przeszkody. Dane fikcyjne.
public sealed class LumpSumSetupTests
{
    private static readonly IncomeTaxOwner Jan = new(1, "Jan Fikcyjny", []);

    private static IncomeTaxFirmTerms Firm(int from, string form, string? mode = AdvancePaymentModes.Monthly) => new(from, form, mode);

    private static LumpSumMonth Record(int period, decimal amount = 1_000) => new(period, [new(12, amount)]);

    private static IncomeTaxOwnedContribution Zus(int month, int? contact, string treatment = SocialContributionTreatments.Deduct) =>
        new(contact, new(new DateOnly(2026, month, 15), SocialContributionKinds.Social, 100, treatment));

    private static LumpSumSource Source(IncomeTaxFirmTerms[] firm, IncomeTaxOwner[]? owners = null, int contact = 1, LumpSumMonth[]? records = null, LumpSumRent[]? rents = null,
        IncomeTaxOwnedContribution[]? contributions = null, LumpSumAdjustmentAmount[]? adjustments = null, decimal loss = 0, string? mode = null, int last = 202612, int year = 2026) =>
        new(year, last, contact, owners ?? [Jan], firm, records ?? [], rents ?? [], contributions ?? [], adjustments ?? [], [], loss, mode, false);

    private static LumpSumInput Input(LumpSumSource source)
    {
        var (problem, input) = LumpSumSetup.Build(TaxRuleBook.BuiltIn, source);
        Assert.Null(problem);
        return input!;
    }

    [Fact]
    public void WholeYearOnLumpSum()
    {
        var x = Input(Source([Firm(202601, IncomeTaxForms.LumpSum)], records: [Record(202602)], contributions: [Zus(2, null), Zus(3, 1, SocialContributionTreatments.Elsewhere)], loss: 500, last: 202603));
        Assert.Equal((AdvancePaymentModes.Monthly, 202601, 202603, 500m), (x.Mode, x.FirstPeriod, x.LastPeriod, x.LossDeduction));
        Assert.Equal([0m, 1_000m, 0m], x.Months.Select(m => m.Amounts.Sum(a => a.Amount)));
        Assert.Single(x.Contributions); // „Odliczona gdzie indziej” bez zmiany formy zostaje poza ryczałtem
        Assert.Empty(x.Problems!);
    }

    [Fact]
    public void MissingDataIsNamed()
    {
        void Problem(LumpSumSource source, string text) => Assert.Contains(text, LumpSumSetup.Build(TaxRuleBook.BuiltIn, source).Problem);
        IncomeTaxFirmTerms[] lumpSum = [Firm(202601, IncomeTaxForms.LumpSum)];
        Problem(Source(lumpSum, year: 2028), "Nie ma reguł");
        Problem(Source(lumpSum, owners: []), "Właściciel");
        Problem(Source([]), "Nie ustalono formy");
        Problem(Source([Firm(202601, IncomeTaxForms.Scale)]), "nie ma najmu prywatnego");
        Problem(Source([Firm(202601, IncomeTaxForms.LumpSum, null)]), "miesięcznie czy kwartalnie");
        Problem(Source([Firm(202601, IncomeTaxForms.LumpSum, AdvancePaymentModes.Simplified)]), "uproszczonych");
        Problem(Source([Firm(202601, IncomeTaxForms.LumpSum), Firm(202605, IncomeTaxForms.LumpSum, AdvancePaymentModes.Quarterly)]), "zmienia się");
        Assert.Equal(AdvancePaymentModes.Quarterly, Input(Source([Firm(202601, IncomeTaxForms.LumpSum), Firm(202605, IncomeTaxForms.LumpSum, AdvancePaymentModes.Quarterly)],
            mode: AdvancePaymentModes.Quarterly)).Mode); // wybór właściciela na rok rozstrzyga
    }

    [Fact]
    public void PrivateRentWhenCompanyKeepsLedger()
    {
        LumpSumRent[] rents = [new(new(2026, 4, 10), 2_000)];
        Assert.Contains("miesięcznie czy kwartalnie", LumpSumSetup.Build(TaxRuleBook.BuiltIn, Source([Firm(202601, IncomeTaxForms.Scale)], rents: rents)).Problem);
        var x = Input(Source([Firm(202601, IncomeTaxForms.Scale)], rents: rents, contributions: [Zus(4, 1)], loss: 500, mode: AdvancePaymentModes.Quarterly));
        Assert.Equal((202604, 202612, 0m, 0, 0), (x.FirstPeriod, x.LastPeriod, x.LossDeduction, x.Months.Length, x.Contributions.Length));
        Assert.Equal(170m, LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, x)[^1].Tax);
    }

    [Fact]
    public void FormChangeDuringYear()
    {
        // Styczeń–czerwiec ryczałt, od lipca skala: składki z miesięcy ryczałtu (także „gdzie indziej”), strata w zaliczkach z księgi.
        var x = Input(Source([Firm(202601, IncomeTaxForms.LumpSum), Firm(202607, IncomeTaxForms.Scale)], records: [Record(202606), Record(202608)],
            contributions: [Zus(5, 1, SocialContributionTreatments.Elsewhere), Zus(8, 1)], loss: 500));
        Assert.Equal((202601, 202606, 0m), (x.FirstPeriod, x.LastPeriod, x.LossDeduction));
        Assert.Equal(5, Assert.Single(x.Contributions).PaidOn.Month);
        Assert.Contains(x.Problems!, p => p.Blocking && p.Text.Contains("08.2026"));
        Assert.Contains(x.Problems!, p => !p.Blocking && p.Text.Contains("stratę"));
    }

    [Fact]
    public void PartnersSharesAndUnassignedContributions()
    {
        IncomeTaxOwner[] owners = [new(1, "Jan", [new(202601, 1, 3)]), new(2, "Anna", [new(202601, 2, 3)])];
        var x = Input(Source([Firm(202601, IncomeTaxForms.LumpSum)], owners, 2, [Record(202601)], contributions: [Zus(2, null), Zus(3, 1)], last: 202603));
        Assert.Equal((2, 3), (x.Months[0].ShareNumerator, x.Months[0].ShareDenominator));
        Assert.Empty(x.Contributions);
        Assert.Contains(x.Problems!, p => p is { Blocking: true, FromPeriod: 202602 } && p.Text.Contains("bez wskazanego właściciela"));
        var wrong = Input(Source([Firm(202601, IncomeTaxForms.LumpSum)], [owners[0], new(2, "Anna", [new(202601, 1, 3)])], last: 202601));
        Assert.Contains(wrong.Problems!, p => p.Blocking && p.Text.Contains("100%"));
    }
}
