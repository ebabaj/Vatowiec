using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-081: reguły formy opodatkowania w czasie, okresów i składek bez bazy.
public sealed class TaxPeriodRulesTests
{
    private static TaxYearSettingResponse Row(int year, int month, string form) => new(year, month, form, null, null, null, "AA==");

    [Fact]
    public void EffectiveFor_TakesLatestEntryNotAfterMonth()
    {
        TaxYearSettingResponse[] rows = [Row(2025, 1, IncomeTaxForms.Scale), Row(2026, 1, IncomeTaxForms.LumpSum), Row(2026, 7, IncomeTaxForms.Linear)];
        Assert.Null(TaxYearSettingRules.EffectiveFor(rows, x => x.Period, 202412));
        Assert.Equal(IncomeTaxForms.Scale, TaxYearSettingRules.EffectiveFor(rows, x => x.Period, 202512)!.IncomeTaxForm);
        Assert.Equal(IncomeTaxForms.LumpSum, TaxYearSettingRules.EffectiveFor(rows, x => x.Period, 202606)!.IncomeTaxForm);
        Assert.Equal(IncomeTaxForms.Linear, TaxYearSettingRules.EffectiveFor(rows, x => x.Period, 202607)!.IncomeTaxForm);
        Assert.Equal(IncomeTaxForms.Linear, TaxYearSettingRules.EffectiveFor(rows, x => x.Period, 203001)!.IncomeTaxForm);
        Assert.True(IncomeTaxForms.KeepsKpir(IncomeTaxForms.Scale) && IncomeTaxForms.KeepsKpir(IncomeTaxForms.Linear));
        Assert.False(IncomeTaxForms.KeepsKpir(IncomeTaxForms.LumpSum) || IncomeTaxForms.KeepsKpir(null));
    }

    [Fact]
    public void Validate_RejectsUnknownCodesAndMonths()
    {
        Assert.Empty(TaxYearSettingRules.Validate(2026, 1, new(IncomeTaxForms.Scale, AdvancePaymentModes.Quarterly, VatStatuses.Exempt, null)));
        Assert.Contains("FromMonth", TaxYearSettingRules.Validate(2026, 0, new(IncomeTaxForms.Scale, null, null, null)).Keys);
        Assert.Contains("IncomeTaxForm", TaxYearSettingRules.Validate(2026, 1, new("Guess", null, null, null)).Keys);
        Assert.Contains("AdvancePayments", TaxYearSettingRules.Validate(2026, 1, new(IncomeTaxForms.Scale, "Yearly", null, null)).Keys);
        Assert.Contains("IncomeTaxForm", TaxYearSettingRules.Validate(2026, 1, null).Keys);
    }

    [Fact]
    public void SocialContribution_ValidatesAmountKindAndPeriod()
    {
        var ok = new SocialContributionRequest(202611, new DateOnly(2026, 12, 10), SocialContributionKinds.Social, 1773.96m, null, null);
        Assert.Empty(ok.Validate());
        Assert.Contains("Amount", (ok with { Amount = 0 }).Validate().Keys);
        Assert.Contains("Amount", (ok with { Amount = 1.001m }).Validate().Keys);
        Assert.Contains("Kind", (ok with { Kind = "Other" }).Validate().Keys);
        Assert.Contains("Period", (ok with { Period = 202613 }).Validate().Keys);
        Assert.Contains("PaidOn", (ok with { PaidOn = null }).Validate().Keys);
    }

    [Fact]
    public void ClosedPeriodMonths_ParseAndRangeAcrossYear()
    {
        Assert.Equal(202601, CompanyTaxSettingsViewModel.ParseMonth("01.2026"));
        Assert.Equal(202612, CompanyTaxSettingsViewModel.ParseMonth("2026-12"));
        Assert.Equal(202603, CompanyTaxSettingsViewModel.ParseMonth(" 3/2026 "));
        Assert.Null(CompanyTaxSettingsViewModel.ParseMonth("13.2026"));
        Assert.Null(CompanyTaxSettingsViewModel.ParseMonth("2026"));
        Assert.Equal([202511, 202512, 202601, 202602], CompanyTaxSettingsViewModel.MonthRange(202511, 202602));
        Assert.Equal("03.2026", ClosedPeriodAreas.Month(202603));
        Assert.Contains("03.2026", ClosedPeriodAreas.Message(ClosedPeriodAreas.Vat, 202603));
    }
}
