using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §5.1: udział właściciela (ułamek), opodatkowanie od miesiąca i dodatkowe pola kontaktu „Właściciel”.
public sealed class OwnerTaxTests
{
    [Theory]
    [InlineData("1/3", 1, 3, "1/3")]
    [InlineData(" 2 / 4 ", 1, 2, "50%")]
    [InlineData("50%", 1, 2, "50%")]
    [InlineData("33,33 %", 3333, 10000, "33,33%")]
    [InlineData("33.33%", 3333, 10000, "33,33%")]
    [InlineData("100%", 1, 1, "100%")]
    [InlineData("0", 0, 1, "0%")]
    public void Share_IsExactFraction(string text, int numerator, int denominator, string shown)
    {
        Assert.Equal((numerator, denominator), OwnerTaxRules.ParseShare(text));
        Assert.Equal(shown, OwnerTaxRules.ShareText(numerator, denominator));
        Assert.Equal((numerator, denominator), OwnerTaxRules.ParseShare(shown)); // pokazany tekst czyta się tak samo
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("50")] // procent czy ułamek? — nie zgadujemy
    [InlineData("4/3")]
    [InlineData("1/0")]
    [InlineData("-1/3")]
    [InlineData("101%")]
    [InlineData("33,33333%")]
    [InlineData("1/3/2")]
    public void Share_UnclearText_IsRejected(string? text) => Assert.Null(OwnerTaxRules.ParseShare(text));

    [Fact]
    public void Terms_AreValidatedAndChosenByMonth()
    {
        OwnerTaxTerms[] terms = [new(202601, 1, 2), new(202707, 1, 3, IncomeTaxForms.Linear)];
        Assert.Null(OwnerTaxRules.Validate(terms));
        Assert.Null(OwnerTaxRules.EffectiveFor(terms, 202512));
        Assert.Equal(1, OwnerTaxRules.EffectiveFor(terms, 202706)!.ShareNumerator);
        Assert.Equal(2, OwnerTaxRules.EffectiveFor(terms, 202706)!.ShareDenominator);
        Assert.Equal(IncomeTaxForms.Linear, OwnerTaxRules.EffectiveFor(terms, 202707)!.IncomeTaxForm);
        Assert.NotNull(OwnerTaxRules.Validate([new(0, 1, 2)]));
        Assert.NotNull(OwnerTaxRules.Validate([new(202601, 0, 0)]));
        Assert.NotNull(OwnerTaxRules.Validate([new(202601, 1, 2), new(202601, 1, 3)]));
        Assert.NotNull(OwnerTaxRules.Validate([new(202601, 1, 2, IncomeTaxForms.LumpSum)]));
    }

    [Fact]
    public void Shares_ThreeThirdsAreWhole_OtherwiseWarning()
    {
        OwnerTaxTerms[] third = [new(202601, 1, 3)];
        Assert.Null(OwnerTaxRules.ShareWarning([third, third, third]));
        Assert.Null(OwnerTaxRules.ShareWarning([]));
        Assert.Null(OwnerTaxRules.ShareWarning([null])); // jeden właściciel bez wpisu ma całość
        Assert.Contains("udziały nie są wpisane", OwnerTaxRules.ShareWarning([null, null]));
        var warning = OwnerTaxRules.ShareWarning([third, [new(202601, 2, 3), new(202701, 1, 2)]])!;
        Assert.Contains("od 01.2027 — 83,3333%", warning);
        Assert.DoesNotContain("01.2026", warning);
    }

    [Fact]
    public void ContactEntity_KeepsTermsSorted_AndReplacesThemInPlace()
    {
        var contact = new ContractorContact(0, "Fikcyjny");
        ContractorDetailMapping.Apply(contact, new DetailValues { Name = "Fikcyjny", TaxOfficeCode = "1210", OwnerTerms = [new(202701, 1, 2), new(202601, 1, 3)] });
        var january = contact.OwnerTerms.Single(x => x.FromPeriod == 202601);
        Assert.Equal([new(202601, 1, 3), new(202701, 1, 2)], ContractorDetailMapping.Values(contact).OwnerTerms!);
        ContractorDetailMapping.Apply(contact, new DetailValues { Name = "Fikcyjny", OwnerTerms = [new(202601, 1, 4)] });
        Assert.Same(january, Assert.Single(contact.OwnerTerms));
        Assert.Equal(4, january.ShareDenominator);
        Assert.Null(ContractorDetailMapping.Values(new ContractorContact(0, "Bez wpisów")).OwnerTerms);
    }

    [Fact]
    public void Draft_CopiesTerms_AndUnreadableShareStopsSave()
    {
        var draft = new DetailEditor(new DetailResponse(5, Guid.NewGuid(), 0, "contacts",
            new() { Name = "Fikcyjny", PositionId = 1, TaxOfficeCode = "1210", OwnerTerms = [new(202601, 1, 3, IncomeTaxForms.Linear)] }, "AAAAAAAAAAE="));
        Assert.False(draft.IsDirty);
        Assert.Equal([new(202601, 1, 3, IncomeTaxForms.Linear)], draft.Request().Data.OwnerTerms!);
        draft.OwnerTermRows[0].Share = "trzecia część";
        Assert.True(draft.IsDirty);
        Assert.Contains("Udział", draft.Validate()["OwnerTerms"][0]);
        draft.OwnerTermRows[0].Share = "25%";
        Assert.Empty(draft.Validate());
        Assert.Equal(4, draft.Values().OwnerTerms![0].ShareDenominator);
    }
}
