using System.Text;
using Vatowiec.Core.Application;

namespace Vatowiec.Tests;

// ADR-049 §7.4: odczyt faktur zaliczkowych rozliczanych fakturą końcową (FA(3), element FakturaZaliczkowa).
public sealed class AdvanceLinksTests
{
    private static KsefFaInvoice Read(string kind, string advances) => KsefFa.Parse(Encoding.UTF8.GetBytes(
        Encoding.UTF8.GetString(KsefApiSqlTests.Fa("5555555555", "Fikcyjny Dostawca", KsefTests.CompanyNip, "Firma testowa", "ROZ/1", "2099-03-05", kind))
            .Replace($"<RodzajFaktury>{kind}</RodzajFaktury>", $"<RodzajFaktury>{kind}</RodzajFaktury>{advances}")));

    [Theory]
    [InlineData("ROZ")]
    [InlineData("KOR_ROZ")]
    [InlineData("ZAL")]
    public void Parse_ReadsEveryAdvance_ByKsefNumberOrOwnNumber(string kind)
    {
        var fa = Read(kind, "<FakturaZaliczkowa><NrKSeFFaZaliczkowej>5555555555-20990105-AAAAAAAAAAAA-01</NrKSeFFaZaliczkowej></FakturaZaliczkowa>" +
            "<FakturaZaliczkowa><NrKSeFZN>1</NrKSeFZN><NrFaZaliczkowej> ZAL/2/2099 </NrFaZaliczkowej></FakturaZaliczkowa>" +
            "<FakturaZaliczkowa><NrKSeFZN>1</NrKSeFZN><NrFaZaliczkowej>ZAL/2/2099</NrFaZaliczkowej></FakturaZaliczkowa>" +
            "<FakturaZaliczkowa><NrKSeFZN>1</NrKSeFZN></FakturaZaliczkowa>");
        Assert.Equal([new KsefFaAdvance(null, "5555555555-20990105-AAAAAAAAAAAA-01"), new KsefFaAdvance("ZAL/2/2099", null)], fa.Advances);
        Assert.Equal(123m, fa.Total);
    }

    [Fact]
    public void Parse_InvoiceWithoutAdvances_HasNone() => Assert.Empty(Read("VAT", "").Advances);
}
