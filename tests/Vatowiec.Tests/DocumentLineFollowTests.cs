using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.22: zmiana w „Pozycjach” pod listą przelicza pozycję, podsumowanie VAT i wartość brutto dokumentu (dane fikcyjne).
public sealed class DocumentLineFollowTests
{
    private static readonly Dictionary<int, decimal?> Rates = new() { [1] = 23, [2] = 8, [3] = null };
    private static readonly DocumentHeaderData Header = new(1);

    private readonly List<string> notes = [];
    private DocumentData Type(DocumentData data, params (int Line, string Column, string? Value)[] values) => values.Aggregate(data, (x, v) =>
        DocumentListAmounts.Follow(x, DocumentFieldEdits.Apply(x, v.Column == "VatCategory" ? v.Column : "Line." + v.Column, v.Value, v.Line, 2, Rates), Rates, notes));
    private static (decimal?, decimal?, decimal?) Amounts(DocumentLineData x) => (x.NetAmount, x.VatAmount, x.GrossAmount);
    private static DocumentLineData Line(int number, decimal net, decimal vat) => new(number, VatCategoryId: 5, VatRateId: 1, NetAmount: net, VatAmount: vat, GrossAmount: net + vat);

    [Fact]
    public void QuantityAndPrice_FillLineFooterAndTotal()
    {
        var data = Type(new(Header, Lines: [new(1, Name: "Odlew", VatCategoryId: 5, VatRateId: 1)]), (1, "Quantity", "25"), (1, "UnitPriceNet", "150"));
        Assert.Equal((3750m, 862.5m, 4612.5m), Amounts(data.Lines![0]));
        Assert.Equal((new DocumentVatSummaryData(5, 1, 3750, 862.5m), 4612.5m), (Assert.Single(data.VatSummaries!), data.Header.TotalAmount!.Value));
        data = Type(data, (1, "Discount", "750"));
        Assert.Equal((3000m, 690m, 3690m), Amounts(data.Lines![0]));
        data = Type(data, (1, "VatRate", "2"));
        Assert.Equal((3000m, 240m, 3240m), Amounts(data.Lines![0]));
        // Druga pozycja: bez kategorii VAT podsumowanie czeka, po jej wyborze obejmuje obie.
        data = Type(data, (2, "Name", "Transport"), (2, "VatRate", "1"), (2, "Quantity", "1"), (2, "UnitPriceGross", "123"));
        Assert.Equal(((100m, 23m, 123m), 3240m), (Amounts(data.Lines![1]), data.Header.TotalAmount!.Value));
        data = Type(data, (2, "VatCategory", "5"));
        Assert.Equal([new(5, 1, 100, 23), new DocumentVatSummaryData(5, 2, 3000, 240)], data.VatSummaries!);
        Assert.Equal(3363m, data.Header.TotalAmount);
        Assert.Empty(notes);
    }

    [Fact]
    public void TypedValue_Stays_AndTheRestFollows()
    {
        var data = Type(new(Header, Lines: [Line(1, 100, 23) with { Quantity = 1, UnitPriceNet = 100 }], VatSummaries: [new(5, 1, 100, 23)]), (1, "NetAmount", "200"));
        Assert.Equal(((200m, 46m, 246m), 200m), (Amounts(data.Lines![0]), data.Lines[0].UnitPriceNet!.Value)); // jedna sztuka: cena to wartość
        data = Type(data, (1, "GrossAmount", "123"));
        Assert.Equal((100m, 23m, 123m), Amounts(data.Lines![0]));
        data = Type(data, (1, "VatAmount", "22.99"));
        Assert.Equal((100m, 22.99m, 122.99m), Amounts(data.Lines![0]));
        Assert.Equal((22.99m, 122.99m), (data.VatSummaries![0].VatAmount!.Value, data.Header.TotalAmount!.Value));
        data = Type(data, (1, "VatAmount", null)); // wyczyszczona wraca do wyliczonej
        Assert.Equal((100m, 23m, 123m), Amounts(data.Lines![0]));
        // Cena brutto zastępuje cenę netto, więc kolejna ilość nie wraca do starej ceny.
        data = Type(data, (1, "UnitPriceGross", "61.50"), (1, "Quantity", "4"));
        Assert.Equal(((200m, 46m, 246m), (decimal?)null), (Amounts(data.Lines![0]), data.Lines[0].UnitPriceNet));
    }

    [Fact]
    public void ChangedByHand_AndKsef_AreLeftAlone()
    {
        DocumentLineData[] lines = [Line(1, 100, 23), Line(2, 50, 11.5m)];
        var own = new DocumentData(Header with { TotalAmount = 184.51m }, Lines: lines, VatSummaries: [new(5, 1, 150, 34.51m)]);
        var data = Type(own, (1, "NetAmount", "200"));
        Assert.Equal((246m, 34.51m, 184.51m), (data.Lines![0].GrossAmount!.Value, data.VatSummaries![0].VatAmount!.Value, data.Header.TotalAmount!.Value));
        Assert.Contains("Podsumowanie VAT", Assert.Single(notes));
        notes.Clear();
        // Kwota VAT w złotych (faktura w walucie) ma własny kurs — program jej nie zgaduje.
        var pln = own with { VatSummaries = [new(5, 1, 150, 34.5m, 138m)] };
        Assert.Equal(pln.VatSummaries, Type(pln, (1, "NetAmount", "200")).VatSummaries);
        Assert.Single(notes); notes.Clear();
        // Podsumowanie zgodne, ale wartość brutto dokumentu wpisana osobno.
        data = Type(own with { VatSummaries = [new(5, 1, 150, 34.5m)], Header = Header with { TotalAmount = 200 } }, (1, "NetAmount", "200"));
        Assert.Equal((57.5m, 200m), (data.VatSummaries![0].VatAmount!.Value, data.Header.TotalAmount!.Value));
        Assert.Contains("Wartość brutto dokumentu", Assert.Single(notes));
        var ksef = own with { Header = own.Header with { KsefNumber = "1111111111-20990307-ABCDEF123456-01" }, VatSummaries = [] };
        Assert.Same(ksef, DocumentListAmounts.Follow(own, ksef, Rates));
        Assert.Same(ksef, DocumentListAmounts.Complete(ksef, Rates));
    }

    // Wartość brutto wpisana z faktury nie zmienia się o grosz zaokrąglenia, gdy dokument dostaje podsumowanie.
    [Fact]
    public void Complete_AgreesWithTotalFromTheInvoice()
    {
        DocumentLineData[] lines = [Line(1, 0.03m, 0.01m), Line(2, 0.03m, 0.01m), Line(3, 0.03m, 0.01m)];
        Assert.Equal(0.11m, DocumentListAmounts.Complete(new(Header, Lines: lines), Rates).Header.TotalAmount); // 0,09 + 0,02 z sumy netto
        var invoice = DocumentListAmounts.Complete(new(Header with { TotalAmount = 0.12m }, Lines: lines), Rates);
        Assert.Equal((0.12m, new DocumentVatSummaryData(5, 1, 0.09m, 0.03m)), (invoice.Header.TotalAmount!.Value, Assert.Single(invoice.VatSummaries!)));
        Assert.Null(DocumentListAmounts.Complete(new(Header with { TotalAmount = 5 }, Lines: lines), Rates).VatSummaries);
    }
}
