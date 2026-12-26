using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-049: numer ewidencyjny ze wzoru serii i walidacja słowników/dokumentów bez bazy.
public sealed class DocumentRulesTests
{
    [Theory]
    [InlineData("RZ/{RRRR}/{NR:5}", 42, "RZ/2026/00042")]
    [InlineData("{SYMBOL}/{NR}/{MM}/{RR}", 7, "FZ/7/03/26")]
    [InlineData(null, 12, "12")]
    [InlineData("{NIEZNANY}-{NR}", 1, "{NIEZNANY}-1")]
    public void Numbering_FormatsPatternTokens(string? pattern, int number, string expected) =>
        Assert.Equal(expected, DocumentNumbering.Format(pattern, number, new DateOnly(2026, 3, 9), "FZ"));

    // ADR-092 §11.23: następny numer dokumentu ze wzoru użytkownika — licznik z dokumentów, które już mają taki numer.
    [Fact]
    public void Numbering_NextContinuesIssuedNumbers()
    {
        static string Next(string? pattern, string? reset, string date, params (string Number, string Date)[] issued) =>
            DocumentNumbering.Next(pattern, reset, issued.Select(x => new NumberedDocument(x.Number, DateOnly.Parse(x.Date), "FS")), DateOnly.Parse(date), "FS");
        (string, string)[] year = [("14/2026", "2026-12-15"), ("9/2026", "2026-09-15"), ("FV/77/2026", "2026-12-20"), ("200/2025", "2025-12-30")];
        Assert.Equal("15/2026", Next("{NR}/{RRRR}", "Year", "2026-12-26", year));
        Assert.Equal("1/2027", Next("{NR}/{RRRR}", "Year", "2027-01-02", year));
        Assert.Equal("78/2026", Next("fv/{NR}/{RRRR}", "Year", "2026-12-26", year)[3..]);
        Assert.Equal("201/2026", Next("{NR}/{RRRR}", "None", "2026-12-26", year));
        Assert.Equal("FS 003/12/26", Next("{SYMBOL} {NR:3}/{MM}/{RR}", "Month", "2026-12-26", ("FS 002/12/26", "2026-12-01"), ("FS 040/11/26", "2026-11-30")));
        Assert.Equal("6", Next(null, null, "2026-12-26", ("5", "2024-01-01"), ("abc", "2026-01-01")));
        // Znaki wzoru, które w wyrażeniu regularnym mają znaczenie specjalne.
        Assert.Equal("A.(3)", Next("A.({NR})", null, "2026-12-26", ("A.(2)", "2026-01-01"), ("AX(9)", "2026-01-01")));
    }

    // ADR-092 §11.24: miejsce numeru w serii, ten sam numer z innym licznikiem i brakujące numery.
    [Fact]
    public void Numbering_ReadsPlaceAndFindsMissingNumbers()
    {
        static NumberPlace? Read(string pattern, string reset, string number, string date) => DocumentNumbering.Read(pattern, reset, new(number, DateOnly.Parse(date), "FS"));
        var place = Read("FV/{NR:3}/{RRRR}", "Year", "FV/016/2026", "2026-12-26")!;
        Assert.Equal((2026, 16), (place.Period, place.Counter));
        Assert.Equal("FV/015/2026", DocumentNumbering.With("FV/{NR:3}/{RRRR}", "FV/016/2026", place, 15));
        // Okres podaje numer, nie data dokumentu.
        Assert.Equal(2026, Read("{NR}/{RRRR}", "Year", "16/2026", "2027-01-02")!.Period);
        Assert.Null(Read("{NR}/{RRRR}", "Year", "ABC", "2026-12-26"));
        Assert.Equal([15, 17], DocumentNumbering.Missing([14, 16, 18], []));
        // Seria zaczęta od 14: wcześniejsze numery to luka tylko wtedy, gdy program je kiedyś wydał.
        Assert.Equal([13, 15], DocumentNumbering.Missing([14, 16], [13]));
        Assert.Empty(DocumentNumbering.Missing([], []));
    }

    [Fact]
    public void Numbering_PatternNeedsCounterAndKnownTokens()
    {
        Assert.Null(DocumentNumbering.PatternProblem(null)); Assert.Null(DocumentNumbering.PatternProblem("FV/{NR:4}/{MM}/{RRRR}"));
        Assert.Contains("{NR}", DocumentNumbering.PatternProblem("FV/{RRRR}"));
        Assert.NotNull(DocumentNumbering.PatternProblem("{NR}/{ROK}")); Assert.NotNull(DocumentNumbering.PatternProblem("{NR}/{RRRR"));
    }

    [Fact]
    public void Numbering_PeriodKeyFollowsReset()
    {
        var date = new DateOnly(2026, 11, 29);
        Assert.Equal(0, DocumentNumbering.PeriodKey(null, date));
        Assert.Equal(0, DocumentNumbering.PeriodKey("None", date));
        Assert.Equal(2026, DocumentNumbering.PeriodKey("Year", date));
        Assert.Equal(202611, DocumentNumbering.PeriodKey("Month", date));
    }

    [Fact]
    public void Dictionaries_ValidateTypesChoicesAndRequiredColumns()
    {
        var rates = DocumentDictionaries.Find("VatRates")!;
        Assert.Empty(DocumentDictionaries.Validate(rates, new Dictionary<string, string?> { ["Code"] = "12", ["Rate"] = "12.50", ["IsActive"] = "true" }));
        var errors = DocumentDictionaries.Validate(rates, new Dictionary<string, string?> { ["Rate"] = "12,5", ["IsActive"] = "tak", ["Inna"] = "x" });
        Assert.Contains("Code", errors.Keys); Assert.Contains("Rate", errors.Keys); Assert.Contains("IsActive", errors.Keys); Assert.Contains("Inna", errors.Keys);
        var series = DocumentDictionaries.Find("NumberingSeries")!;
        Assert.Contains("ResetPeriod", DocumentDictionaries.Validate(series, new Dictionary<string, string?> { ["Code"] = "A", ["ResetPeriod"] = "Weekly" }).Keys);
        Assert.Null(DocumentDictionaries.Find("Contractors"));
    }

    [Fact]
    public void Document_RequiresOnlyKindAndChecksColumnLimits()
    {
        Assert.Empty(DocumentValidation.Validate(new DocumentData(new DocumentHeaderData(1))));
        Assert.Contains("Header.DocumentKindId", DocumentValidation.Validate(new DocumentData(new DocumentHeaderData(0))).Keys);
        var errors = DocumentValidation.Validate(new DocumentData(new DocumentHeaderData(1, TotalAmount: 1.005m, CurrencyCode: "pln"),
            Lines: [new(Quantity: 1.1234567m)], Payments: [new("LATER")], Descriptions: [new(1, LineIndex: 3)]));
        Assert.Contains("Header.TotalAmount", errors.Keys); Assert.Contains("Header.CurrencyCode", errors.Keys);
        Assert.Contains("Lines[0].Quantity", errors.Keys); Assert.Contains("Payments[0].PaymentKind", errors.Keys);
        Assert.Contains("Descriptions[0].LineIndex", errors.Keys);
        // Zgodności kwot nie sprawdzamy: dokument zapisujemy tak, jak go wystawiono.
        Assert.Empty(DocumentValidation.Validate(new DocumentData(new DocumentHeaderData(1, TotalAmount: 123m),
            VatSummaries: [new(1, NetAmount: 100m, VatAmount: 22m)])));
    }
}
