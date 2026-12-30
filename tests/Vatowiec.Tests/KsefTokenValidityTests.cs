using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;

namespace Vatowiec.Tests;

// ADR-099 §1: ostatni dzień ważności tokenu KSeF odczytany z tokenu (tokeny i NIP fikcyjne).
public sealed class KsefTokenValidityTests
{
    private const string Hash = "|0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", Nip = "|nip-0000000000";

    [Theory]
    [InlineData("20270115-EC-0000000000-0000000000-00" + Nip + "|exp-20270414" + Hash, "2027-04-14")] // nowy: data w treści
    [InlineData("20261202-EC-0000000000-0000000000-00" + Nip + "|exp-20270301" + Hash, "2027-03-01")] // data w treści ma pierwszeństwo
    [InlineData("20270115-EC-0000000000-0000000000-00" + Nip + "|exp-20270414|x1-abc" + Hash, "2027-04-14")]
    [InlineData("  20261010-EC-0000000000-0000000000-00" + Nip + Hash + " ", "2027-11-30")] // dawny, sprzed 1 stycznia 2027
    [InlineData("20261231-EC-0000000000-0000000000-00" + Nip + Hash, "2027-11-30")]
    [InlineData("20270101-EC-0000000000-0000000000-00" + Nip + Hash, null)] // z tokenu nie wynika, kiedy traci ważność
    [InlineData("20270115-EC-0000000000-0000000000-00" + Nip + "|exp-20271399" + Hash, null)]
    [InlineData("20270115-EC-0000000000-0000000000-00" + Nip + "|exp-20270414|exp-20270501" + Hash, null)]
    [InlineData("20261010-CR-0000000000-0000000000-00" + Nip + Hash, null)]
    [InlineData("token-fikcyjny", null)]
    [InlineData("", null)]
    public void ValidTo_ReadsOnlyWhatTheTokenSays(string token, string? expected) =>
        Assert.Equal(expected is null ? null : DateOnly.Parse(expected), KsefTokenValidity.ValidTo(token, KsefEnvironments.Production));

    // Termin 30 listopada 2027 wynika z rozporządzenia i dotyczy produkcji; środowiska próbne mają własne zasady.
    [Fact]
    public void ValidTo_OldTokenOutsideProduction_IsUnknown()
    {
        Assert.Null(KsefTokenValidity.ValidTo("20261010-EC-0000000000-0000000000-00" + Nip + Hash, KsefEnvironments.Test));
        Assert.Equal(new DateOnly(2027, 2, 1), KsefTokenValidity.ValidTo("20261203-EC-0000000000-0000000000-00" + Nip + "|exp-20270201" + Hash, KsefEnvironments.Demo));
    }
}
