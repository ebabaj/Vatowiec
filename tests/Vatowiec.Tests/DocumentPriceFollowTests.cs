using Vatowiec.Core.Application;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.31: cena jednostkowa idzie za wpisaną wartością pozycji — w formularzu, w „Pozycjach” i na liście (dane fikcyjne).
public sealed class DocumentPriceFollowTests
{
    private static readonly Dictionary<int, decimal?> Rates = new() { [1] = 23, [2] = 8, [3] = null };
    private static DocumentLineData Line(decimal quantity, decimal? priceNet, decimal? net, decimal? vat, decimal? gross, decimal? priceGross = null, decimal? discount = null, int rate = 1) =>
        new(1, VatCategoryId: 5, VatRateId: rate, Quantity: quantity, UnitPriceNet: priceNet, UnitPriceGross: priceGross, Discount: discount, NetAmount: net, VatAmount: vat, GrossAmount: gross);

    private static DocumentEditor Editor(DocumentLineData line)
    {
        var choices = new DocumentChoices(new DocumentLookups([new(1, "RF", "Raport fiskalny", "Sale", null, null, null, true)], [], [], [], [],
            [new(1, "23", 23m, "23%", true), new(2, "8", 8m, "8%", true), new(3, "ZW", null, "zw", true)], [new(5, "TAXABLE", "Opodatkowana", true)], [], [], [], [], [], ["PLN"]));
        return new DocumentEditor(choices, new DocumentResponse(7, Guid.Empty, new(new DocumentHeaderData(1, TotalAmount: line.GrossAmount), [line],
            [new DocumentVatSummaryData(5, line.VatRateId, line.NetAmount, line.VatAmount, null)]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AA=="));
    }

    // Zgłoszenie użytkowniczki: raport fiskalny, 1 szt., zmiana wartości brutto. Także wtedy, gdy zapisana cena nie zgadzała się z wartością.
    [Theory]
    [InlineData(100)]
    [InlineData(81.3)]
    public void FiscalReport_GrossTyped_NetPriceFollowsEverywhere(decimal storedPrice)
    {
        var line = Line(1, storedPrice, 100, 23, 123);
        var editor = Editor(line);
        editor.Lines[0].GrossAmount = "246";
        var form = editor.Data().Lines![0];
        var row = DocumentListAmounts.Line(line, "GrossAmount", "246", Rates);
        var list = DocumentListAmounts.Set(new(new DocumentHeaderData(1, TotalAmount: 123), [line], [new(5, 1, 100, 23)]), DocumentFields.TotalAmount, "246", Rates).Lines![0];
        foreach (var x in new[] { form, row, list }) Assert.Equal((200m, null, 200m, 46m, 246m), (x.UnitPriceNet, x.UnitPriceGross, x.NetAmount, x.VatAmount, x.GrossAmount));
    }

    [Fact]
    public void QuantityDiscountRateAndRounding()
    {
        decimal? Net(DocumentLineData line, string column, string value) => DocumentListAmounts.Line(line, column, value, Rates).UnitPriceNet;
        Assert.Equal(50m, Net(Line(4, 25, 100, 23, 123), "GrossAmount", "246"));
        Assert.Equal(33.333m, Net(Line(3, 10, 30, 6.9m, 36.9m), "NetAmount", "100"));      // 3 × 33,33 to 99,99, więc trzecie miejsce
        Assert.Equal(0.00012m, Net(Line(100000, 0.001m, 100, 23, 123), "NetAmount", "12"));
        Assert.Equal(55m, Net(Line(2, 100, 190, 43.7m, 233.7m, discount: 10), "GrossAmount", "123"));   // (100 + 10) / 2
        Assert.Equal(113.89m, Net(Line(1, 100, 100, 8, 108, rate: 2), "GrossAmount", "123"));
        Assert.Equal(123m, Net(Line(1, 100, 100, 0, 100, rate: 3), "GrossAmount", "123"));  // „zw”
        Assert.Equal(100m, Net(Line(-1, 50, -50, -11.5m, -61.5m), "GrossAmount", "-123")); // korekta: ujemna ilość, dodatnia cena
        Assert.Equal(-100m, Net(Line(1, 50, 50, 11.5m, 61.5m), "NetAmount", "-100"));
        Assert.Equal(25m, Net(Line(0, 25, 0, 0, 0), "NetAmount", "100"));                 // zero sztuk: ceny nie da się ustalić
        // Cena z faktury, z której wynika wpisana wartość, zostaje co do cyfry.
        Assert.Equal(33.33333333m, Net(Line(3, 33.33333333m, 99, 22.77m, 121.77m), "NetAmount", "100"));
    }

    [Fact]
    public void GrossPriceFollows_AndEmptyPriceStaysEmpty()
    {
        var x = DocumentListAmounts.Line(Line(2, null, 100, 23, 123, priceGross: 61.5m), "GrossAmount", "246", Rates);
        Assert.Equal((null, 123m, 200m), (x.UnitPriceNet, x.UnitPriceGross, x.NetAmount));
        x = DocumentListAmounts.Line(Line(2, null, 100, 23, 123, priceGross: 61.5m), "NetAmount", "200", Rates);
        Assert.Equal((null, 123m, 246m), (x.UnitPriceNet, x.UnitPriceGross, x.GrossAmount));
        x = DocumentListAmounts.Line(Line(2, null, 100, 23, 123), "GrossAmount", "246", Rates);
        Assert.Equal(((decimal?)null, (decimal?)null), (x.UnitPriceNet, x.UnitPriceGross));
        // Kwota VAT zmienia brutto, więc zmienia też cenę brutto, a cenę netto zostawia.
        Assert.Equal(61.495m, DocumentListAmounts.Line(Line(2, null, 100, 23, 123, priceGross: 61.5m), "VatAmount", "22.99", Rates).UnitPriceGross);
        Assert.Equal(50m, DocumentListAmounts.Line(Line(2, 50, 100, 23, 123), "VatAmount", "22.99", Rates).UnitPriceNet);
        // Nowa stawka liczy od wartości netto: niezgodnej ceny wystawcy program przy tym nie rusza.
        Assert.Equal(49m, DocumentListAmounts.Line(Line(2, 49, 100, 23, 123), "VatRate", "2", Rates).UnitPriceNet);
    }

    // Po wpisaniu wartości brutto kolejna zmiana ilości liczy dalej od ceny netto, którą pozycja ma.
    [Fact]
    public void Form_ReadChangesNothing_AndNextQuantityUsesTheNewPrice()
    {
        var editor = Editor(Line(1, 90, 100, 23, 123)); // cena niezgodna z wartością, jak u wystawcy
        Assert.False(editor.IsDirty);
        Assert.Equal(90m, editor.Data().Lines![0].UnitPriceNet);
        editor.Lines[0].GrossAmount = "246";
        editor.Lines[0].Quantity = "3";
        var x = editor.Data();
        Assert.Equal((200m, 600m, 138m, 738m), (x.Lines![0].UnitPriceNet, x.Lines[0].NetAmount, x.Lines[0].VatAmount, x.Lines[0].GrossAmount));
        Assert.Equal((600m, 738m), (x.VatSummaries![0].NetAmount, x.Header.TotalAmount));
    }
}
