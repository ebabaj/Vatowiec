using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-081 §2.3a: kwoty składek ZUS do podpowiedzi. Rok 2026 — kwoty ze strony ZUS „Wysokość składek na ubezpieczenia społeczne” (odczyt 2026-12-26).
public sealed class ZusContributionTests
{
    private static decimal Amount(int period, string kind, string code) => ZusContributions.For(period, kind).Single(x => x.Code == code).Amount;

    [Theory]
    [InlineData(ZusContributions.FullSick, "1788.29")]    // 1926,76 zł bez Funduszu Pracy 138,47 zł
    [InlineData(ZusContributions.Full, "1649.82")]
    [InlineData(ZusContributions.ReducedSick, "456.18")]
    [InlineData(ZusContributions.Reduced, "420.86")]
    public void Social2026_AsPublishedByZus(string code, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Amount(202606, SocialContributionKinds.Social, code));

    [Theory]
    [InlineData(ZusContributions.LumpSumLow, "498.35")]
    [InlineData(ZusContributions.LumpSumMiddle, "830.58")]
    [InlineData(ZusContributions.LumpSumHigh, "1495.04")]
    [InlineData(ZusContributions.IncomeMinimum, "432.54")]
    public void Health2026_AsPublishedByZus(string code, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Amount(202602, SocialContributionKinds.Health, code));

    [Fact]
    public void HealthOfScale_ChangesInFebruary()
    {
        Assert.Equal(314.96m, Amount(202601, SocialContributionKinds.Health, ZusContributions.IncomeMinimum)); // rok składkowy 2025: 75% minimalnego wynagrodzenia
        Assert.Equal(432.54m, Amount(202701, SocialContributionKinds.Health, ZusContributions.IncomeMinimum));
        Assert.Equal(445.50m, Amount(202702, SocialContributionKinds.Health, ZusContributions.IncomeMinimum));
    }

    [Fact]
    public void UnknownAmounts_AreNeverTakenFromAnotherYear()
    {
        // Podstawa 2027: 60% z 10 033 zł = 6019,80 zł.
        Assert.Equal(1175.06m + 481.58m + 100.53m + 147.49m, Amount(202701, SocialContributionKinds.Social, ZusContributions.FullSick));
        Assert.Equal([ZusContributions.IncomeMinimum], ZusContributions.For(202703, SocialContributionKinds.Health).Select(x => x.Code)); // ryczałt 2027 — ogłoszenie w styczniu
        Assert.Empty(ZusContributions.For(202801, SocialContributionKinds.Social));
        Assert.Empty(ZusContributions.For(202412, SocialContributionKinds.Health));
        Assert.Empty(ZusContributions.For(202613, SocialContributionKinds.Social));
        Assert.Null(ZusContributions.Find(202606, SocialContributionKinds.Social, 830.58m));
        Assert.Equal(ZusContributions.LumpSumMiddle, ZusContributions.Find(202606, SocialContributionKinds.Health, 830.58m)?.Code);
    }

    [Fact]
    public void Payment_KeepsDeadlineOrDayOfMonth()
    {
        Assert.Equal(new DateOnly(2026, 12, 21), ZusContributions.Due(202611)); // 20 grudnia 2026 — niedziela
        Assert.Equal(new DateOnly(2027, 1, 20), ZusContributions.MovePayment(202611, new(2026, 12, 21), 202612));
        Assert.Equal(new DateOnly(2026, 6, 10), ZusContributions.MovePayment(202604, new(2026, 5, 10), 202605));
        Assert.Equal(new DateOnly(2027, 2, 28), ZusContributions.MovePayment(202612, new(2027, 1, 31), 202701));
    }
}
