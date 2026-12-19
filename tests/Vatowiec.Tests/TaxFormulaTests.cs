using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-086 §4: formuły reguł podatkowych — zapis jak w polskim Excelu, decimal, błąd zamiast zera.
public sealed class TaxFormulaTests
{
    // zdrowotna: 100 zł w każdym miesiącu; miesiac: ostatni miesiąc zakresu; pozostałe nazwy — stałe.
    private sealed class Values(params (string Name, decimal Value)[] constants) : ITaxFormulaValues
    {
        public decimal Value(string name, int from, int to) => name switch
        {
            "zdrowotna" => 100 * (to - from + 1),
            "miesiac" => to,
            _ => constants.Where(x => x.Name == name).Select(x => (decimal?)x.Value).SingleOrDefault() ?? throw new TaxFormulaException($"Nieznana nazwa „{name}”.")
        };
    }

    private static decimal Result(string formula, int month = 12, params (string, decimal)[] constants) => TaxFormula.Parse(formula).Evaluate(new Values(constants), 1, month);

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("10 - 4 - 3", "3")]
    [InlineData("-5 + 2", "-3")]
    [InlineData("2 * -3", "-6")]
    [InlineData("100 000 * 8,5%", "8500")]
    [InlineData("1 234 567,89", "1234567.89")]
    [InlineData("1\u00a0000 + 1", "1001")]
    [InlineData("MIN(3; 1; 2) + max(4;5)", "6")]
    [InlineData("ZAOKR(2,345; 2)", "2.35")]
    [InlineData("JEŻELI(1 < 2; 10; 20)", "10")]
    [InlineData("jezeli(ORAZ(1 = 1; NIE(2 <> 2)); 10; 20)", "10")]
    [InlineData("JEŻELI(LUB(1 > 2; 3 <= 2); 10; 1/4)", "0.25")]
    [InlineData("zdrowotna", "1200")]
    [InlineData("SUMA(zdrowotna; 1; 6) * 20% + SUMA(zdrowotna; 7; 12) * 50%", "420")]
    [InlineData("SUMA(MIN(zdrowotna; 60); 2; 3)", "120")]
    public void Counts_like_a_polish_spreadsheet(string formula, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Result(formula));

    // SUMA obejmuje tylko miesiące już obliczane — późniejszych jeszcze nie ma.
    [Fact]
    public void Sum_is_limited_to_the_calculated_months() => Assert.Equal(400m, Result("SUMA(zdrowotna; 3; 12)", 6));

    // Przykłady z ADR-086 §4.
    [Fact]
    public void Examples_from_the_adr()
    {
        Assert.Equal(775m, Result("zdrowotna * 7,75 / 9", 9));
        Assert.Equal(600m, Result("ZDROWOTNA * Czesc_Zdrowotnej", 12, ("czesc_zdrowotnej", 0.5m)));
        Assert.Equal(8_000m, Result("JEŻELI(przychod <= 300 000; spoleczne; spoleczne * 50%)", 12, ("przychod", 300_000), ("spoleczne", 8_000)));
        Assert.Equal(4_000m, Result("MAX(0; przychod - 1 000 000) * 4%", 12, ("przychod", 1_100_000)));
        Assert.Equal(["przychod", "spoleczne"], TaxFormula.Parse("JEŻELI(przychod > 1; spoleczne; 0)").Names);
    }

    [Theory]
    [InlineData("", "pusta")]
    [InlineData("1,5,2", "znak 4")]
    [InlineData("7.75", "przecinkiem")]
    [InlineData("MIN(1,2;3", "nawiasu zamykającego")]
    [InlineData("MIN(1, 2)", "średnik")]
    [InlineData("(1 + 2", "nawiasu zamykającego")]
    [InlineData("1 + 2)", "Za dużo nawiasów")]
    [InlineData("1 +", "urywa się")]
    [InlineData("zdrowotna 50%", "brakuje działania")]
    [InlineData("2zdrowotna", "brakuje działania")]
    [InlineData("SREDNIA(1; 2)", "Nie ma funkcji „srednia”")]
    [InlineData("przychod > 1", "warunek, a nie kwota")]
    [InlineData("(1 < 2) + 3", "ma być kwota")]
    [InlineData("JEŻELI(1; 2; 3)", "ma być warunek")]
    [InlineData("JEŻELI(1 < 2; 3)", "Użycie: JEŻELI")]
    [InlineData("1 & 2", "Niezrozumiały znak")]
    public void Mistakes_are_explained_with_a_place(string formula, string expected) =>
        Assert.Contains(expected, Assert.Throws<TaxFormulaException>(() => TaxFormula.Parse(formula)).Text);

    [Fact]
    public void Failed_calculation_never_gives_zero()
    {
        Assert.Contains("Dzielenie przez zero. (znak 3)", Assert.Throws<TaxFormulaException>(() => Result("1 / (2 - 2)")).Text);
        Assert.Contains("„dzieci”. (znak 5)", Assert.Throws<TaxFormulaException>(() => Result("1 + dzieci")).Text);
        Assert.Contains("za duży", Assert.Throws<TaxFormulaException>(() => Result(string.Join(" * ", Enumerable.Repeat("999 999 999 999", 4)))).Text);
        Assert.Contains("od 1 do 12", Assert.Throws<TaxFormulaException>(() => Result("SUMA(zdrowotna; 0; 3)")).Text);
        // Nieużyta gałąź nie jest liczona.
        Assert.Equal(0m, Result("JEŻELI(zdrowotna = 0; 1 / 0; 0)"));
        Assert.Contains("zagnieżdżona", Assert.Throws<TaxFormulaException>(() => TaxFormula.Parse(new string('(', 60) + "1" + new string(')', 60))).Text);
        Assert.Contains("najwyżej", Assert.Throws<TaxFormulaException>(() => TaxFormula.Parse(new string('1', 1001))).Text);
    }

    [Fact]
    public void Conditions_and_names()
    {
        Assert.True(TaxFormula.Parse("miesiac >= 7", condition: true).IsTrue(new Values(), 1, 7));
        Assert.False(TaxFormula.Parse("miesiac >= 7", condition: true).IsTrue(new Values(), 1, 6));
        Assert.Contains("ma być warunek", Assert.Throws<TaxFormulaException>(() => TaxFormula.Parse("miesiac", condition: true)).Text);
        Assert.True(TaxFormula.IsName("liczba_dzieci"));
        Assert.True(TaxFormula.IsName("próg2"));
        foreach (var name in new[] { null, "", "2próg", "Próg", "próg najmu", "min", "suma", new string('a', 65) }) Assert.False(TaxFormula.IsName(name));
    }
}
