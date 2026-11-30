using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-051: porównanie nazw odporne na przesunięcia i wskazanie jednego z kilku podmiotów z GUS.
public sealed class NameSimilarityTests
{
    [Fact]
    public void Percent_IgnoresCasePunctuationAndToleratesShifts()
    {
        Assert.Equal(100, NameSimilarity.Percent("Abc sp. z o.o.", "ABC SP Z OO"));
        Assert.Equal("ABC SP Z OO", NameSimilarity.Normalize("  abc   sp. z o.o. "));
        // Przykład z rozmowy z właścicielem: porównanie pozycja po pozycji dałoby 35%.
        Assert.InRange(NameSimilarity.Percent("ABC SP. Z O.O.", "ABC SPÓŁKA Z O.O."), 70, 80);
        Assert.True(NameSimilarity.Percent("Fikcyjny Dostawca", "ZUPEŁNIE INNA FIRMA") < 50);
        Assert.Equal(0, NameSimilarity.Percent("", "ABC"));
        Assert.Equal(0, NameSimilarity.Percent(null, null));
    }

    [Fact]
    public void Rank_SuggestsSingleMatchOrSingleMainUnitAmongMatches()
    {
        RegistryCandidate C(string name, string regon, string type) => new(name, regon, type);
        var withLocal = new RegistryData(Candidates: [C("FIKCYJNA FIRMA", "1", "P"), C("FIKCYJNA FIRMA", "2", "LP"), C("INNY PODMIOT", "3", "P")]);
        var ranked = NameSimilarity.Rank(withLocal, "Fikcyjna Firma", 50);
        Assert.Equal("1", NameSimilarity.Suggested(ranked)?.Regon);
        Assert.Equal(100, ranked.Candidates![1].Score);

        var twoMain = new RegistryData(Candidates: [C("FIKCYJNA FIRMA", "1", "P"), C("FIKCYJNA FIRMA", "2", "F")]);
        Assert.Null(NameSimilarity.Suggested(NameSimilarity.Rank(twoMain, "Fikcyjna Firma", 50)));

        var noMatch = new RegistryData(Candidates: [C("ALFA", "1", "P"), C("BETA", "2", "P")]);
        Assert.Null(NameSimilarity.Suggested(NameSimilarity.Rank(noMatch, "Fikcyjny Dostawca", 50)));
        // Próg jest parametrem: przy 50% pasuje pierwsza nazwa, przy 95% żadna.
        var close = new RegistryData(Candidates: [C("FIKCYJNY DOSTAWCA SA", "1", "P"), C("ZUPEŁNIE INNA FIRMA", "2", "P")]);
        Assert.Equal("1", NameSimilarity.Suggested(NameSimilarity.Rank(close, "Fikcyjny Dostawca", 50))?.Regon);
        Assert.Null(NameSimilarity.Suggested(NameSimilarity.Rank(close, "Fikcyjny Dostawca", 95)));
    }
}
