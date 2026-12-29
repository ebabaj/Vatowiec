using System.Xml.Linq;
using Vatowiec.Core.Application;

namespace Vatowiec.Tests;

// ADR-065: plik FA(3) z tabel dokumentów — zgodność z oficjalnym XSD MF i lista braków. Dane fikcyjne.
public sealed class KsefFaWriterTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly XNamespace Ns = KsefFaSchema.Namespace;

    // Kategorie: 1 KR, 2 WDT, 11 RC; stawki: 1 23, 3 8, 7 0, 8 ZW, 10 OO (jak dane startowe ADR-049).
    internal static FaDictionaries Dictionaries() => new(
        [
            new(1, 1, "P_13_1", "P_14_1", "P_14_1W", "23", null),
            new(1, 3, "P_13_2", "P_14_2", "P_14_2W", "8", null),
            new(2, 7, "P_13_6_2", null, null, "0 WDT", null),
            new(1, 8, "P_13_7", null, null, "zw", "P_19"),
            new(11, 10, "P_13_10", null, null, "oo", "P_18"),
        ],
        new HashSet<int> { 2 },
        new Dictionary<int, string> { [1] = "KR", [2] = "WDT", [11] = "RC" },
        new Dictionary<int, string> { [1] = "23", [3] = "8", [7] = "0", [8] = "ZW", [10] = "OO" },
        new Dictionary<string, FaPaymentMethod> { ["TRANSFER"] = new(6, "Przelew"), ["OFFSET"] = new(null, "Kompensata") });

    private static FaContractor Company() => new("PL", "1111111111", "PL1111111111", null, null, "Firma fikcyjna sp. z o.o.",
        new("PL", "Testowa", "1", "2", "00-001", "Warszawa"), null, "123456785", "0000123456", null);

    private static FaContractor Customer() => new("PL", "222-222-22-22", null, null, null, "Odbiorca fikcyjny",
        new("PL", null, "15", null, "11-222", "Wólka"), null);

    internal static FaDocument Sale(string kind = "VAT", IReadOnlyList<FaParty>? parties = null, IReadOnlyList<FaDescription>? descriptions = null,
        IReadOnlyList<FaRelation>? relations = null, IReadOnlyList<FaLine>? lines = null, IReadOnlyList<FaVatSummary>? summaries = null) => new(
        "FS", kind, "PLN", new DateOnly(2026, 11, 30), "Warszawa", "FS 1/11/2026", new DateOnly(2026, 11, 28), null, null, 1231.00m,
        lines ??
        [
            new(1, "Usługa fikcyjna", "szt.", 2m, 400m, null, 1, 1, 800m, 184m, null),
            new(2, "Towar fikcyjny", "kg", 1.5m, 166.666667m, null, 1, 3, 250m, 20m, null, Gtu: "GTU_06"),
        ],
        summaries ?? [new(1, 1, 800m, 184m, null), new(1, 3, 250m, 20m, null)],
        parties ?? [new("Sprzedawca", "Podmiot1", null, Company()), new("Nabywca", "Podmiot2", null, Customer())],
        relations ?? [], descriptions ?? [new("Stopka/Informacje", "Informacja w stopce", Value: "Dziękujemy."), new("Stopka/Rejestry", "Numery w rejestrach", Key: "KRS")],
        [new("12345678901234567890123456", "BPKOPLPW", "Bank fikcyjny", "Rachunek główny", false)],
        [new("DUE", new DateOnly(2026, 12, 14), 1231m, "TRANSFER")],
        []);

    private static XElement Root(FaBuildResult result)
    {
        Assert.True(result.Problems.Count == 0, string.Join(Environment.NewLine, result.Problems));
        Assert.NotNull(result.Xml);
        return XDocument.Parse(System.Text.Encoding.UTF8.GetString(result.Xml)).Root!;
    }

    [Fact]
    public void DomesticSale_IsValidAgainstOfficialSchema_AndReadsBack()
    {
        var root = Root(KsefFaWriter.Build(Sale(), Dictionaries(), Created));
        var fa = root.Element(Ns + "Fa")!;
        Assert.Equal("FA (3)", root.Element(Ns + "Naglowek")!.Element(Ns + "KodFormularza")!.Attribute("kodSystemowy")!.Value);
        Assert.Equal("VATowiec", root.Element(Ns + "Naglowek")!.Element(Ns + "SystemInfo")!.Value);
        Assert.Equal("2222222222", root.Element(Ns + "Podmiot2")!.Element(Ns + "DaneIdentyfikacyjne")!.Element(Ns + "NIP")!.Value);
        // Adres bez ulicy: miejscowość i numer w pierwszej linii.
        Assert.Equal("Wólka 15", root.Element(Ns + "Podmiot2")!.Element(Ns + "Adres")!.Element(Ns + "AdresL1")!.Value);
        Assert.Equal("Testowa 1/2", root.Element(Ns + "Podmiot1")!.Element(Ns + "Adres")!.Element(Ns + "AdresL1")!.Value);
        Assert.Equal("2", root.Element(Ns + "Podmiot2")!.Element(Ns + "JST")!.Value);
        Assert.Equal(["800.00", "184.00", "250.00", "20.00"], fa.Elements().Where(x => x.Name.LocalName.StartsWith("P_1", StringComparison.Ordinal) &&
            x.Name.LocalName.Length > 3 && x.Name.LocalName[3] is '3' or '4').Select(x => x.Value));
        Assert.Equal("0000123456", root.Element(Ns + "Stopka")!.Element(Ns + "Rejestry")!.Element(Ns + "KRS")!.Value);
        Assert.Equal("6", fa.Element(Ns + "Platnosc")!.Element(Ns + "FormaPlatnosci")!.Value);

        // Ten sam plik czyta import z KSeF (KsefFa) — numer, strony, pozycje i kwoty wracają bez zmian.
        var parsed = KsefFa.Parse(KsefFaWriter.Bytes(new XDocument(root)));
        Assert.Equal("FS 1/11/2026", parsed.Number);
        Assert.Equal("1111111111", parsed.Seller.TaxId);
        Assert.Equal(1231.00m, parsed.Total);
        Assert.Equal(2, parsed.Lines.Count);
        Assert.Equal("8", parsed.Lines[1].Rate);
        Assert.Equal(166.666667m, parsed.Lines[1].UnitNet);
        Assert.Equal("GTU_06", parsed.Lines[1].Gtu);
        Assert.Equal(new DateOnly(2026, 12, 14), Assert.Single(parsed.Due).Date);
    }

    [Fact]
    public void NonInvoiceKind_IsReportedAlone()
    {
        var result = KsefFaWriter.Build(Sale() with { KindSymbol = "DW", InvoiceKind = null }, Dictionaries(), Created);
        Assert.Null(result.Xml);
        Assert.Equal(["Rodzaj dokumentu „DW” nie jest fakturą FA(3) (słownik rodzajów: pusty „Rodzaj faktury FA(3)”)."], result.Problems);
    }

    [Fact]
    public void MissingData_IsListedInPolish()
    {
        var document = Sale(parties: [new("Sprzedawca", "Podmiot1", null, Company() with { TaxId = null, Address = null })],
            summaries: [new(1, 1, 800m, null, null), new(1, 4, 10m, 1m, null)]) with
        { Currency = null, Number = " ", Total = null };
        var result = KsefFaWriter.Build(document, Dictionaries(), Created);
        Assert.Null(result.Xml);
        Assert.Contains("Brak waluty dokumentu (KodWaluty).", result.Problems);
        Assert.Contains("Brak numeru faktury (P_2).", result.Problems);
        Assert.Contains("Brak kwoty należności ogółem (P_15).", result.Problems);
        Assert.Contains("Brak nabywcy (strona dokumentu w roli „Nabywca”).", result.Problems);
        Assert.Contains("Brak polskiego NIP sprzedawcy — FA(3) wymaga go w tej części faktury.", result.Problems);
        Assert.Contains("Brak adresu sprzedawcy (adres rejestrowy w kartotece na dzień wystawienia).", result.Problems);
        Assert.Contains("Stopka VAT: brak kwoty w polu P_14_1.", result.Problems);
        Assert.Contains(result.Problems, x => x.StartsWith("Stopka VAT: brak przypisania do pól FA(3) dla kategorii „KR” i stawki „4”", StringComparison.Ordinal));
    }

    [Fact]
    public void IntraCommunitySupply_UsesVatEuNumbersAndPrefix()
    {
        var buyer = new FaContractor("DE", "DE-123", "DE 123456789", null, null, "Kunde fiktiv GmbH", new("DE", "Teststraße", "5", null, "10115", "Berlin"), null);
        var root = Root(KsefFaWriter.Build(Sale(
            parties: [new("Sprzedawca", "Podmiot1", null, Company()), new("Nabywca", "Podmiot2", null, buyer)],
            lines: [new(1, "Towar fikcyjny", "szt.", 1m, 1000m, null, 2, 7, 1000m, null, null)],
            summaries: [new(2, 7, 1000m, null, null)]) with
        { Total = 1000m }, Dictionaries(), Created));
        Assert.Equal("PL", root.Element(Ns + "Podmiot1")!.Element(Ns + "PrefiksPodatnika")!.Value);
        var id = root.Element(Ns + "Podmiot2")!.Element(Ns + "DaneIdentyfikacyjne")!;
        Assert.Equal(("DE", "123456789"), (id.Element(Ns + "KodUE")!.Value, id.Element(Ns + "NrVatUE")!.Value));
        Assert.Equal("0 WDT", root.Element(Ns + "Fa")!.Element(Ns + "FaWiersz")!.Element(Ns + "P_12")!.Value);
    }

    [Fact]
    public void Exemption_NeedsLegalBasis()
    {
        FaDocument Exempt(params FaDescription[] descriptions) => Sale(descriptions: descriptions,
            lines: [new(1, "Usługa zwolniona", null, null, null, null, 1, 8, 500m, null, null)], summaries: [new(1, 8, 500m, null, null)]) with
        { Total = 500m };
        Assert.Contains("Zwolnienie z VAT bez podstawy prawnej (opis „Podstawa zwolnienia”).", KsefFaWriter.Build(Exempt(), Dictionaries(), Created).Problems);
        var root = Root(KsefFaWriter.Build(Exempt(new FaDescription("Adnotacje/Zwolnienie/P_19A", "Podstawa zwolnienia – przepis ustawy", Value: "art. 43 ust. 1 pkt 37")),
            Dictionaries(), Created));
        var exemption = root.Element(Ns + "Fa")!.Element(Ns + "Adnotacje")!.Element(Ns + "Zwolnienie")!;
        Assert.Equal(["P_19", "P_19A"], exemption.Elements().Select(x => x.Name.LocalName));
    }

    [Fact]
    public void ReverseChargeAndDescriptions_SetAnnotationsAndAdditionalData()
    {
        var root = Root(KsefFaWriter.Build(Sale(
            lines: [new(1, "Usługa budowlana", null, null, null, null, 11, 10, 1000m, null, null)], summaries: [new(11, 10, 1000m, null, null)],
            descriptions:
            [
                new("Adnotacje/P_18A", "Mechanizm podzielonej płatności", Value: "1"),
                new(null, "Numer projektu", 0, null, "PRJ-7"),
                new("WarunkiTransakcji/Zamowienia", "Numer zamówienia", Value: "ZAM/1", Date: new DateOnly(2026, 11, 2)),
                new("WZ", "Numer WZ", Value: "WZ 5/2026"),
            ]) with
        { Total = 1000m }, Dictionaries(), Created));
        var fa = root.Element(Ns + "Fa")!;
        var annotations = fa.Element(Ns + "Adnotacje")!;
        Assert.Equal("1", annotations.Element(Ns + "P_18")!.Value);
        Assert.Equal("1", annotations.Element(Ns + "P_18A")!.Value);
        Assert.Equal("2", annotations.Element(Ns + "P_16")!.Value);
        var extra = fa.Element(Ns + "DodatkowyOpis")!;
        Assert.Equal(("1", "Numer projektu", "PRJ-7"), (extra.Element(Ns + "NrWiersza")!.Value, extra.Element(Ns + "Klucz")!.Value, extra.Element(Ns + "Wartosc")!.Value));
        Assert.Equal("ZAM/1", fa.Element(Ns + "WarunkiTransakcji")!.Element(Ns + "Zamowienia")!.Element(Ns + "NrZamowienia")!.Value);
        Assert.Equal("WZ 5/2026", fa.Element(Ns + "WZ")!.Value);
    }

    [Fact]
    public void Correction_BuildsCorrectedInvoiceData()
    {
        Assert.Contains("Korekta bez wskazania faktury korygowanej (powiązanie „Korekta dokumentu”).",
            KsefFaWriter.Build(Sale("KOR"), Dictionaries(), Created).Problems);
        var root = Root(KsefFaWriter.Build(Sale("KOR", relations:
        [
            new("COR", "FS 1/10/2026", new DateOnly(2026, 10, 31), "1111111111-20261031-0123456789AB-03", "Błędna cena", 1, TotalBefore: 2000m),
            new("COR", "FS 2/10/2026", new DateOnly(2026, 10, 31)),
        ]), Dictionaries(), Created));
        var fa = root.Element(Ns + "Fa")!;
        Assert.Equal("KOR", fa.Element(Ns + "RodzajFaktury")!.Value);
        Assert.Equal("Błędna cena", fa.Element(Ns + "PrzyczynaKorekty")!.Value);
        var corrected = fa.Elements(Ns + "DaneFaKorygowanej").ToList();
        Assert.Equal("1111111111-20261031-0123456789AB-03", corrected[0].Element(Ns + "NrKSeFFaKorygowanej")!.Value);
        Assert.Equal("1", corrected[1].Element(Ns + "NrKSeFN")!.Value);
        Assert.Equal("2000.00", fa.Element(Ns + "P_15ZK")!.Value);
    }

    [Fact]
    public void SchemaViolation_IsReportedWithElementPath()
    {
        // Numer faktury ponad 256 znaków nie mieści się w typie TZnakowy (do 256) — wychodzi dopiero w XSD.
        var result = KsefFaWriter.Build(Sale() with { Number = new string('A', 300) }, Dictionaries(), Created);
        Assert.Null(result.Xml);
        Assert.Contains(result.Problems, x => x.StartsWith("Niezgodność ze schematem FA(3) (Faktura/Fa/P_2)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Nie")]
    [InlineData("NIE")]
    [InlineData("nie")]
    [InlineData("False")]
    public void Stability_NegativeFlag(string value)
    {
        var doc = Sale(descriptions: [new("Adnotacje/P_16", "Metoda kasowa", Value: value)]);
        Assert.Equal("2", Root(KsefFaWriter.Build(doc, Dictionaries(), Created)).Descendants(Ns + "P_16").Single().Value);
    }

    [Fact]
    public void Stability_ExcessFooterIsRejected()
    {
        var doc = Sale(descriptions: Enumerable.Range(1, 4).Select(i => new FaDescription("Stopka/Informacje", "Opis", Value: $"Tekst {i}")).ToArray());
        var result = KsefFaWriter.Build(doc, Dictionaries(), Created);
        Assert.Null(result.Xml);
        Assert.Contains(result.Problems, p => p.Contains("informacje", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Stability_ExcessAccountsCannotDisappear()
    {
        var sale = Sale();
        var result = KsefFaWriter.Build(sale with { BankAccounts = Enumerable.Repeat(sale.BankAccounts.First(), 101).ToArray() }, Dictionaries(), Created);
        Assert.Null(result.Xml);
        Assert.Contains(result.Problems, p => p.Contains("RachunekBankowy"));
    }

    // ADR-049 §7.3: sama forma płatności bez terminu — kod albo inna forma z opisem — wraca do pliku i da się z niego odczytać.
    [Theory]
    [InlineData("TRANSFER", "6", null)]
    [InlineData("OFFSET", null, "Kompensata")]
    public void PaymentMethodWithoutTerm_IsWrittenAndReadsBack(string method, string? code, string? description)
    {
        var file = KsefFaWriter.Build(Sale() with { Payments = [new("METHOD", MethodCode: method)] }, Dictionaries(), Created);
        Root(file);
        var read = KsefFa.Parse(file.Xml!);
        Assert.Equal(new KsefFaPaymentForm(code, description), read.PaymentForm);
        Assert.Empty(read.Due);
        Assert.False(read.Paid);
    }

    [Theory]
    [InlineData("1,234")]
    [InlineData("1,23.4")]
    [InlineData("4.1234567")]
    public void Stability_UnclearRateCannotChangeValue(string rate)
    {
        var doc = Sale(descriptions: [new("WarunkiTransakcji/KursUmowny", "Kurs", Value: rate),
            new("WarunkiTransakcji/WalutaUmowna", "Waluta", Value: "EUR")]);
        Assert.Contains(KsefFaWriter.Build(doc, Dictionaries(), Created).Problems, p => p.Contains("Kurs"));
    }

    [Fact]
    public void Stability_ConflictingValuesCannotSelectFirst()
    {
        var doc = Sale(descriptions: [new("Platnosc/IPKSeF", "Id", Value: "A"), new("Platnosc/IPKSeF", "Id", Value: "B"),
            new("Adnotacje/P_16", "Metoda", Value: "Tak"), new("Adnotacje/P_16", "Metoda", Value: "Nie")]);
        var file = KsefFaWriter.Build(doc, Dictionaries(), Created);
        Assert.Null(file.Xml);
        Assert.Contains(file.Problems, x => x.Contains("IPKSeF"));
        Assert.Contains(file.Problems, x => x.Contains("P_16"));
    }
}
