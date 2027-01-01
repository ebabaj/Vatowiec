using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.19: kwoty wpisywane w wierszu listy dokumentów (dane fikcyjne).
public sealed class DocumentListAmountsTests
{
    private const string Net = DocumentFields.NetTotal, Rate = DocumentFields.VatRate, Vat = DocumentFields.VatTotal, Gross = DocumentFields.TotalAmount, Category = DocumentFields.VatCategory;
    private static readonly Dictionary<int, decimal?> Rates = new() { [1] = 23, [2] = 8, [3] = null };
    private static readonly DocumentData Empty = new(new DocumentHeaderData(1));

    private static DocumentData Type(DocumentData data, params (string Field, string? Value)[] values) => values.Aggregate(data, (x, v) =>
        DocumentFields.Amounts.Contains(v.Field) ? DocumentListAmounts.Set(x, v.Field, v.Value, Rates) : DocumentFieldEdits.Apply(x, v.Field, v.Value, null, 2));
    // netto, stawka, VAT, brutto — to, co widać w wierszu.
    private static string Shown(DocumentData data) => string.Join(" ", new[] { Net, Rate, Vat, Gross }.Select(x => DocumentListAmounts.Current(data, x) ?? "–"));
    private static string? Refused(Action action) => Assert.Throws<DocumentFieldException>(action).Code;

    [Fact]
    public void AnyOrderOfTyping_GivesTheSameDocument()
    {
        (string, string?)[][] orders =
        [
            [(Net, "100"), (Rate, "1"), (Category, "5")], [(Rate, "1"), (Net, "100"), (Category, "5")], [(Category, "5"), (Rate, "1"), (Net, "100")],
            [(Net, "100"), (Vat, "23"), (Rate, "1"), (Category, "5")], [(Vat, "23"), (Net, "100"), (Category, "5"), (Rate, "1")],
            [(Net, "100"), (Gross, "123"), (Rate, "1"), (Category, "5")], [(Gross, "123"), (Net, "100"), (Rate, "1"), (Category, "5")]
        ];
        foreach (var order in orders)
        {
            var data = Type(Empty, order);
            Assert.Equal("100 1 23 123", Shown(data));
            Assert.Equal(new DocumentLineData(1, VatCategoryId: 5, VatRateId: 1, NetAmount: 100, VatAmount: 23, GrossAmount: 123), Assert.Single(data.Lines!));
            Assert.Equal(new DocumentVatSummaryData(5, 1, 100, 23), Assert.Single(data.VatSummaries!));
        }
    }

    // Wpisana wartość brutto zostaje brutto: zmiana stawki liczy od niej netto i VAT.
    [Fact]
    public void GrossTyped_StaysTheBasis()
    {
        var data = Type(Empty, (Gross, "123"));
        Assert.Equal("– – – 123", Shown(data));
        data = Type(data, (Rate, "1"));
        Assert.Equal("100 1 23 123", Shown(data)); Assert.Empty(data.VatSummaries!); // bez kategorii VAT program podsumowania nie zakłada
        data = Type(data, (Category, "5"));
        Assert.Equal(new DocumentVatSummaryData(5, 1, 100, 23), Assert.Single(data.VatSummaries!));
        data = Type(data, (Rate, "2"));
        Assert.Equal("113.89 2 9.11 123", Shown(data));
        Assert.Equal((113.89m, 9.11m), (data.VatSummaries![0].NetAmount, data.VatSummaries[0].VatAmount));
        Assert.Equal("200 2 16 216", Shown(Type(data, (Net, "200"))));
        Assert.Equal("123 3 0 123", Shown(Type(data, (Rate, "3")))); // „zw”: bez podatku
    }

    // Dokument zapisuje się tak, jak go wystawiono: kwotę VAT wpisaną ręcznie program zostawia, a brutto jest sumą.
    [Fact]
    public void VatTyped_IsKept_AndClearedGoesBackToTheRate()
    {
        var data = Type(Empty, (Net, "100"), (Vat, "22"), (Rate, "1"), (Category, "5"));
        Assert.Equal("100 1 22 122", Shown(data));
        Assert.Equal("100 1 23 123", Shown(Type(data, (Vat, null))));
        Assert.Equal("– 1 – –", Shown(Type(data, (Net, null))));
        Assert.Empty(Type(data, (Net, null)).VatSummaries!);
        Assert.Equal("100 – – –", Shown(Type(data, (Rate, null))));
    }

    [Fact]
    public void UnclearAmounts_AreRefused_NotGuessed()
    {
        // Bez stawki nie wiadomo, jak podzielić nową wartość brutto.
        Assert.Equal("validation_failed", Refused(() => Type(Empty, (Net, "100"), (Vat, "23"), (Gross, "246"))));
        Assert.Equal("validation_failed", Refused(() => Type(Empty, (Rate, "9"))));
        Assert.Equal("validation_failed", Refused(() => Type(Empty, (Net, "sto"))));
        DocumentLineData line = new(1, VatCategoryId: 5, VatRateId: 1, NetAmount: 100, VatAmount: 23, GrossAmount: 123);
        var good = Empty with { Header = Empty.Header with { TotalAmount = 123 }, Lines = [line], VatSummaries = [new(5, 1, 100, 23)] };
        Assert.Null(DocumentListAmounts.Lock(good));
        DocumentData[] locked =
        [
            good with { Lines = [line, line] }, good with { VatSummaries = [new(5, 1, 60, 13.8m), new(6, 1, 40, 9.2m)] }, good with { Lines = [] },
            good with { Lines = [line with { IsBeforeCorrection = true }] },
            good with { VatSummaries = [new(5, 1, 100, 23, 92)] }, good with { VatSummaries = [new(5, 1, 100, 22)] }, good with { Header = good.Header with { TotalAmount = 122 } }
        ];
        foreach (var data in locked) Assert.Equal(DocumentListAmounts.Code, Refused(() => Type(data, (Net, "5"))));
    }

    // §11.22 i §11.31: ilość, cenę i kwoty jedynej pozycji zmienia się w wierszu; wpisana wartość zostaje, a cena idzie za nią.
    [Fact]
    public void PricedLine_IsNoLongerLocked_PriceFollowsTypedAmount()
    {
        DocumentLineData line = new(1, VatCategoryId: 5, VatRateId: 1, Quantity: 2, UnitPriceNet: 50, NetAmount: 100, VatAmount: 23, GrossAmount: 123);
        var data = Empty with { Header = Empty.Header with { TotalAmount = 123 }, Lines = [line], VatSummaries = [new(5, 1, 100, 23)] };
        Assert.Null(DocumentListAmounts.PriceNote(line));
        var typed = Type(data, (Net, "90"));
        Assert.Equal("90 1 20.7 110.7", Shown(typed));
        Assert.Equal(45m, typed.Lines![0].UnitPriceNet);
        Assert.Null(DocumentListAmounts.PriceNote(typed.Lines[0]));
        Assert.Contains("100,00 netto", DocumentListAmounts.PriceNote(line with { NetAmount = 90 })); // zapisane wcześniej — program tylko mówi
        var gross = Type(data, (Gross, "61.50")).Lines![0];
        Assert.Equal((50m, 11.5m, 61.5m, 25m), (gross.NetAmount, gross.VatAmount, gross.GrossAmount, gross.UnitPriceNet));
        // Rabat zostaje, nowa ilość liczy od ceny.
        var many = Type(data with { Lines = [line with { Discount = 10, NetAmount = 90, VatAmount = 20.7m, GrossAmount = 110.7m }], VatSummaries = [new(5, 1, 90, 20.7m)], Header = Empty.Header with { TotalAmount = 110.7m } }, (DocumentFields.ItemQuantity, "4"));
        Assert.Equal("190 1 43.7 233.7", Shown(many));
        Assert.Equal(new DocumentVatSummaryData(5, 1, 190, 43.7m), Assert.Single(many.VatSummaries!));
    }

    // Kategoria VAT wybrana po kwotach zakłada podsumowanie tylko wtedy, gdy zgadza się ono z wartością brutto dokumentu.
    [Fact]
    public void CategoryAfterAmounts_BuildsSummaryOnlyWhenTotalsAgree()
    {
        var data = Empty with { Header = Empty.Header with { TotalAmount = 200 }, Lines = [new(1, NetAmount: 100, VatAmount: 23, VatRateId: 1)] };
        Assert.Null(Type(data, (Category, "5")).VatSummaries);
        Assert.Single(Type(data with { Header = Empty.Header }, (Category, "5")).VatSummaries!);
    }

    [Fact]
    public void KindOfOtherDirection_SwapsOwnCompanyAndCounterparty()
    {
        const int seller = 1, buyer = 2;
        var sale = Empty with { Parties = [new(seller, 0), new(buyer, 10)] };
        Assert.Equal([new(buyer, 0), new DocumentPartyData(seller, 10)], DocumentFieldEdits.Turn(sale, DocumentDirection.Purchase, seller, buyer).Parties!);
        Assert.Empty(DocumentFieldEdits.Turn(sale with { Parties = [new(seller, 0)] }, DocumentDirection.Internal, seller, buyer).Parties!);
        Assert.Equal([new DocumentPartyData(buyer, 0)], DocumentFieldEdits.Turn(Empty, DocumentDirection.Purchase, seller, buyer).Parties!);
        foreach (var other in new[] { sale with { Parties = [.. sale.Parties!, new(3, 11)] }, sale with { Descriptions = [new(1)] } })
            Assert.Equal("document_field_form", Refused(() => DocumentFieldEdits.Turn(other, DocumentDirection.Purchase, seller, buyer)));
        Assert.Equal("document_field_form", Refused(() => DocumentFieldEdits.Turn(sale, DocumentDirection.Internal, seller, buyer)));
    }
}
