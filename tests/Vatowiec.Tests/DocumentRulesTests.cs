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
