using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-066: wybór domyślnego rachunku sprzedawcy dla waluty dokumentu — wspólna reguła formularza i pliku FA(3)/PDF.
public sealed class BankAccountDefaultsTests
{
    private sealed record Account(string Number, string? Currency, bool IsDefault = true, bool IsActive = true);

    private static string? Choose(string? documentCurrency, params Account[] accounts) =>
        BankAccountDefaults.Choose(accounts, x => x.IsActive && x.IsDefault, x => x.Currency, documentCurrency)?.Number;

    [Fact]
    public void Pln_PrefersPlnDefault_ThenDefaultWithoutCurrency()
    {
        Account[] all = [new("bez waluty", null), new("PLN", "PLN"), new("EUR", "EUR"), new("PLN niedomyślny", "PLN", IsDefault: false)];
        Assert.Equal("PLN", Choose("PLN", all));
        Assert.Equal("PLN", Choose(null, all)); // dokument bez waluty = PLN
        Assert.Equal("PLN", Choose(" pln ", all));
        Assert.Equal("bez waluty", Choose("PLN", all[0], all[2], all[3]));
        Assert.Equal("EUR", Choose("EUR", all));
    }

    [Fact]
    public void OtherCurrency_OnlyItsOwnDefault_InactiveIgnored_AmbiguousGivesNothing()
    {
        Assert.Null(Choose("USD", new Account("bez waluty", null), new Account("PLN", "PLN")));
        Assert.Null(Choose("PLN", new Account("PLN nieaktywny", "PLN", IsActive: false)));
        Assert.Null(Choose("PLN", new Account("A", "PLN"), new Account("B", "PLN"))); // dwa domyślne — program nie wybiera
        Assert.Null(Choose("PLN"));
    }
}
