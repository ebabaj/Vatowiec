using System.Text;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-049 §7.3: forma płatności w importach — odczyt z FA(3), odpowiednik w słowniku i miejsce w dokumencie. Dane fikcyjne.
public sealed class ImportedPaymentsTests
{
    // Słownik startowy „Sposoby płatności”.
    internal static readonly PaymentMethodBook Book = new([new("CASH", "Gotówka", 1), new("CARD", "Karta", 2), new("BON", "Bon", 3), new("CHECK", "Czek", 4),
        new("CREDIT", "Kredyt", 5), new("TRANSFER", "Przelew", 6), new("MOBILE", "Płatność mobilna", 7), new("OFFSET", "Kompensata", null), new("OTHER", "Inny", null)]);

    private static KsefFaInvoice Read(string payment)
    {
        var xml = Encoding.UTF8.GetString(KsefApiSqlTests.Fa("1111111111", "Dostawca fikcyjny", KsefTests.CompanyNip, "Firma fikcyjna", "FV 1/2099", "2099-01-05"));
        var from = xml.IndexOf("<Platnosc>", StringComparison.Ordinal);
        var to = xml.IndexOf("</Platnosc>", StringComparison.Ordinal) + "</Platnosc>".Length;
        return KsefFa.Parse(Encoding.UTF8.GetBytes(xml[..from] + payment + xml[to..]));
    }

    [Theory]
    [InlineData("1", "CASH")]
    [InlineData("2", "CARD")]
    [InlineData("3", "BON")]
    [InlineData("4", "CHECK")]
    [InlineData("5", "CREDIT")]
    [InlineData("6", "TRANSFER")]
    [InlineData("7", "MOBILE")]
    public void Fa3Form_AloneInPayment_IsRead(string form, string method)
    {
        var fa = Read($"<Platnosc><FormaPlatnosci>{form}</FormaPlatnosci></Platnosc>");
        Assert.Equal((new KsefFaPaymentForm(form, null), 0, false, 0), (fa.PaymentForm, fa.Due.Count, fa.Paid, fa.PartialPayments.Count));
        Assert.Equal(new ImportedPaymentMethod(method), Book.Fa(fa.PaymentForm));
        Assert.Equal([new(DocumentPaymentKind.Method, PaymentMethodCode: method)], ImportedPayments.With([], method));
    }

    [Fact]
    public void Fa3OtherForm_KeepsIssuerDescription()
    {
        var fa = Read("<Platnosc><PlatnoscInna>1</PlatnoscInna><OpisPlatnosci>Barter fikcyjny</OpisPlatnosci></Platnosc>");
        Assert.Equal(new KsefFaPaymentForm(null, "Barter fikcyjny"), fa.PaymentForm);
        Assert.Equal(new ImportedPaymentMethod("OTHER", "Barter fikcyjny"), Book.Fa(fa.PaymentForm));
        Assert.Equal(new ImportedPaymentMethod("OFFSET"), Book.Fa(new(null, "kompensata")));
        // „Przelew” wpisany jako inna forma nie staje się formą 6.
        Assert.Equal(new ImportedPaymentMethod("OTHER", "przelew"), Book.Fa(new(null, "przelew")));
    }

    [Fact]
    public void Fa3PartialPayment_HasOnlyItsOwnForm()
    {
        var fa = Read("""
            <Platnosc><ZnacznikZaplatyCzesciowej>1</ZnacznikZaplatyCzesciowej>
              <ZaplataCzesciowa><KwotaZaplatyCzesciowej>10.00</KwotaZaplatyCzesciowej><DataZaplatyCzesciowej>2099-01-06</DataZaplatyCzesciowej><FormaPlatnosci>1</FormaPlatnosci></ZaplataCzesciowa>
              <ZaplataCzesciowa><KwotaZaplatyCzesciowej>20.00</KwotaZaplatyCzesciowej><DataZaplatyCzesciowej>2099-01-07</DataZaplatyCzesciowej></ZaplataCzesciowa>
              <ZaplataCzesciowa><KwotaZaplatyCzesciowej>30.00</KwotaZaplatyCzesciowej><DataZaplatyCzesciowej>2099-01-08</DataZaplatyCzesciowej><PlatnoscInna>1</PlatnoscInna><OpisPlatnosci>Barter</OpisPlatnosci></ZaplataCzesciowa>
              <FormaPlatnosci>6</FormaPlatnosci></Platnosc>
            """);
        Assert.Equal([new KsefFaPaymentForm("1", null), null, new KsefFaPaymentForm(null, "Barter")], fa.PartialPayments.Select(x => x.Form));
        Assert.Equal("6", fa.PaymentForm!.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Platnosc><TerminPlatnosci><Termin>2099-01-20</Termin></TerminPlatnosci></Platnosc>")]
    [InlineData("<Platnosc><Zaplacono>1</Zaplacono><DataZaplaty>2099-01-05</DataZaplaty></Platnosc>")]
    public void Fa3WithoutForm_StaysWithoutForm(string payment)
    {
        var fa = Read(payment);
        Assert.Null(fa.PaymentForm);
        Assert.Equal(ImportedPaymentMethod.None, Book.Fa(fa.PaymentForm));
        Assert.Empty(ImportedPayments.With([], null));
    }

    [Fact]
    public void Book_DoesNotGuess()
    {
        Assert.Equal(new ImportedPaymentMethod(null, "9"), Book.Fa(new("9", null)));
        Assert.Equal(new ImportedPaymentMethod("TRANSFER"), Book.Named(" przelew "));
        Assert.Equal(new ImportedPaymentMethod(null, "Przelewy24"), Book.Named("Przelewy24"));
        Assert.Equal(ImportedPaymentMethod.None, Book.Named(" "));
        // Dwie pozycje z tym samym kodem FA(3): decyduje jedyna aktywna; dwóch aktywnych program nie rozstrzyga.
        PaymentMethodBook Two(bool secondActive) => new([new("TRANSFER", "Przelew", 6), new("SPLIT", "Przelew MPP", 6, secondActive)]);
        Assert.Equal(new ImportedPaymentMethod("TRANSFER"), Two(false).Fa(new("6", null)));
        Assert.Equal(new ImportedPaymentMethod(null, "6"), Two(true).Fa(new("6", null)));
        Assert.Equal(new ImportedPaymentMethod(null, "Barter"), PaymentMethodBook.Empty.Fa(new(null, "Barter")));
    }

    [Fact]
    public void DocumentForm_GoesToTerms_OtherwiseToOwnRow()
    {
        DocumentPaymentData due = new(DocumentPaymentKind.Due, new(2099, 1, 20), 123m), second = due with { Date = new(2099, 2, 20) }, paid = new(DocumentPaymentKind.Paid, new(2099, 1, 6), 10m);
        Assert.Equal([due with { PaymentMethodCode = "TRANSFER" }, second with { PaymentMethodCode = "TRANSFER" }, paid], ImportedPayments.With([due, second, paid], "TRANSFER"));
        var own = ImportedPayments.With([paid with { PaymentMethodCode = "CASH" }], "TRANSFER");
        Assert.Equal([paid with { PaymentMethodCode = "CASH" }, new(DocumentPaymentKind.Method, PaymentMethodCode: "TRANSFER")], own);
        Assert.Equal("TRANSFER", ImportedPayments.Shown(own)!.PaymentMethodCode);
        Assert.Equal([due, paid], ImportedPayments.With([due, paid], null));
        Assert.Null(ImportedPayments.Shown([due, paid]));
        Assert.Null(ImportedPayments.Shown(null));
    }
}
