using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §4.7 B: dopasowanie pozycji do kartoteki i uzupełnianie pustych pól — bez bazy.
public sealed class ProductCatalogTests
{
    private static readonly ProductCandidate[] Products =
    [
        new(1, "Śruba M8", "05901234123457"), new(2, "Nakrętka M8", null), new(3, "Podkładka", null), new(4, "Podkładka", null), new(5, "Kołek", "96385074"), new(6, "Kołek duży", "96385074")
    ];

    [Theory]
    [InlineData("Dowolna nazwa", "5901234123457", 1, ProductMatches.Gtin)] // GTIN-13 i GTIN-14 tego samego towaru
    [InlineData("  nakrętka m8 ", null, 2, ProductMatches.Name)]
    [InlineData("Nakrętka M8", "4006381333931", 2, ProductMatches.Name)] // towar bez GTIN w kartotece
    [InlineData("Nakrętka M8 ocynk", null, null, null)] // podobna nazwa to nie zgodność
    [InlineData("Podkładka", null, null, null)] // dwa towary o tej nazwie
    [InlineData("Kołek", "96385074", null, null)] // dwa towary o tym GTIN — nazwa nie rozstrzyga
    [InlineData("Śruba M8", "4006381333931", null, null)] // ta sama nazwa, inny GTIN
    [InlineData(null, "12", null, null)]
    public void OnlyUnambiguousGtinOrWholeNameIsProposed(string? name, string? gtin, int? product, string? match) =>
        Assert.Equal((product, match), ProductMatching.Find(name, gtin, Products) is { } found ? (found.ProductId, found.Match) : ((int?)null, (string?)null));

    [Fact]
    public void GtinFormsCoverEveryStoredLength()
    {
        Assert.Equal(["05901234123457", "5901234123457"], ProductMatching.GtinForms("05901234123457"));
        Assert.Equal(4, ProductMatching.GtinForms(ProductMatching.Gtin("96385074")!).Count());
    }

    private static readonly ProductDefaults Product = new(7, "SR", "Śruba", "szt.", "5901234123457", "25.94", null, null, VatRateId: 1, VatCategoryId: 2, SaleAccountingCategoryId: 3, PurchaseAccountingCategoryId: 4, GtuCodeId: 5);

    [Fact]
    public void EmptyFieldsAreFilledForDocumentSide()
    {
        var sale = ProductFill.Line(new(1), Product, "Sale", false, true);
        Assert.Equal(("Śruba", "szt.", 1, 3, 5), (sale.Name, sale.Unit, sale.VatRateId, sale.AccountingCategoryId, sale.GtuCodeId));
        Assert.Null(sale.VatCategoryId); // wpisuje wywołujący, razem z podsumowaniem VAT
        var purchase = ProductFill.Line(new(1), Product, "Purchase", false, true);
        Assert.Equal((4, null), (purchase.AccountingCategoryId, purchase.GtuCodeId));
        // Dokument wewnętrzny nie ma strony — różnych kategorii program nie wybiera.
        Assert.Null(ProductFill.Line(new(1), Product, "Internal", false, true).AccountingCategoryId);
        Assert.Equal(3, ProductFill.Line(new(1), Product with { PurchaseAccountingCategoryId = 3 }, "Internal", false, true).AccountingCategoryId);
    }

    [Fact]
    public void FilledFieldsAndInvoiceContentStay()
    {
        var line = new DocumentLineData(1, Name: "Jak na fakturze", AccountingCategoryId: 9, VatAmount: 23, GtuCodeId: 8);
        Assert.Equal(line, ProductFill.Line(line, Product, "Sale", false, true)); // stawka pozycji z kwotą VAT wynika z dokumentu
        Assert.Equal(new DocumentLineData(1, AccountingCategoryId: 3), ProductFill.Line(new(1), Product, "Sale", true, true));
        Assert.Null(ProductFill.Line(new(1), Product, "Sale", false, false).VatRateId);
    }
}
