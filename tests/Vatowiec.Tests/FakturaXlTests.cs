using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Integrations;

namespace Vatowiec.Tests;

// ADR-053: odczyt odpowiedzi API FakturaXL, reguły zamiany i klient HTTP (atrapa serwera, dane fikcyjne).
public sealed class FakturaXlTests
{
    public const string CompanyNip = "4444444444", BuyerNip = "1234563218", SupplierNip = "9876543210";

    // Dokument w kształcie odpowiedzi dokument_odczytaj.php z dokumentacji producenta. FakturaXL zapisuje
    // kontrahenta w <nabywca> także w kosztach, a firmę w <sprzedawca>.
    public static string Document(int type, bool cost, string number, string counterparty, string counterpartyNip, decimal net, string rate = "23",
        string issued = "2099-10-05", string? ksef = null, string? correctedNumber = null, string street = "ul. Długa 5", int idKind = 0, string country = "PL",
        string ksefAt = "2099-10-05T14:30:00+02:00", string? account = null)
    {
        var gross = rate == "zw" ? net : Math.Round(net * (1 + decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture) / 100m), 2);
        return $"""
            <dokument><kod>5</kod><typ_faktury>{type}</typ_faktury><numer_faktury>{number}</numer_faktury><rodzaj_faktury_koszty>{(cost ? 2 : 1)}</rodzaj_faktury_koszty>
            <data_wystawienia>{issued}</data_wystawienia><data_sprzedazy>{issued}</data_sprzedazy><termin_platnosci_data>2099-10-19</termin_platnosci_data>
            <data_oplacenia>2099-10-10</data_oplacenia><kwota_oplacona>{gross:0.00}</kwota_oplacona><uwagi></uwagi><waluta>PLN</waluta><kurs>1.00000000</kurs>
            <rodzaj_platnosci>Przelew</rodzaj_platnosci><miejsce_wystawienia>Miasto</miejsce_wystawienia>
            <wartosc_netto>{net:0.00}</wartosc_netto><wartosc_vat>{gross - net:0.00}</wartosc_vat><wartosc_brutto>{gross:0.00}</wartosc_brutto>
            <id_faktury_korygowanej></id_faktury_korygowanej><numer_faktury_korygowanej>{correctedNumber}</numer_faktury_korygowanej><przyczyna_korekty>{(correctedNumber is null ? "" : "Rabat")}</przyczyna_korekty>
            <sprzedawca><nazwa>Fikcyjna firma</nazwa><nip>{CompanyNip}</nip><rodzaj_identyfikatora>0</rodzaj_identyfikatora><ulica_i_numer>ul. Firmowa 1</ulica_i_numer>
              <kod_pocztowy>00-950</kod_pocztowy><miejscowosc>Warszawa</miejscowosc><kraj_id>PL</kraj_id></sprzedawca>
            <nabywca><firma_lub_osoba_prywatna>0</firma_lub_osoba_prywatna><nazwa>{counterparty}</nazwa><nip>{counterpartyNip}</nip><rodzaj_identyfikatora>{idKind}</rodzaj_identyfikatora>
              <ulica_i_numer>{street}</ulica_i_numer><kod_pocztowy>00-001</kod_pocztowy><miejscowosc>Miasto Testowe</miejscowosc><kraj_id>{country}</kraj_id><klient_id>77</klient_id>{(account is null ? "" : $"<nr_konta_bankowego>{account}</nr_konta_bankowego>")}</nabywca>
            <faktura_pozycje><nazwa>Usługa testowa</nazwa><kod_produktu>U1</kod_produktu><pkwiu></pkwiu><symbol_gtu>13</symbol_gtu><rabat>0.00</rabat><ilosc>2.000</ilosc>
              <jm>szt.</jm><netto>{net / 2:0.00}</netto><brutto>{gross / 2:0.00}</brutto><vat>{rate}</vat><wartosc_netto>{net:0.00}</wartosc_netto><wartosc_brutto>{gross:0.00}</wartosc_brutto></faktura_pozycje>
            <faktura_pozycje><opis>dowolny opis</opis></faktura_pozycje>
            <ksef><status>1</status><numer_ksef>{ksef}</numer_ksef><data_nadania_numeru>{ksefAt}</data_nadania_numeru></ksef>
            </dokument>
            """;
    }

    [Fact]
    public void Xml_DocumentListAndKsefListAreRead()
    {
        var doc = FakturaXlXml.Document(FakturaXlXml.Load(Document(0, false, "FV 1/10/2099", "Fikcyjny Nabywca", BuyerNip, 100m, ksef: "1234563218-20991005-ABCDEF123456-01")), 11);
        Assert.Equal((11L, 0, false, "FV 1/10/2099", 123m, "Przelew"), (doc.Id!.Value, doc.Type, doc.IsCost, doc.Number, doc.Gross!.Value, doc.PaymentForm));
        var line = Assert.Single(doc.Lines); // wiersz opisowy pomijamy
        Assert.Equal(("Usługa testowa", 13, 2m, 100m, 123m, "23"), (line.Name, line.Gtu!.Value, line.Quantity!.Value, line.Net!.Value, line.Gross!.Value, line.Rate));
        Assert.Equal(("Fikcyjny Nabywca", BuyerNip, "ul. Długa 5", "00-001", 77L), (doc.Buyer.Name, doc.Buyer.TaxId, doc.Buyer.Street, doc.Buyer.PostalCode, doc.Buyer.ClientId!.Value));
        Assert.Equal("1234563218-20991005-ABCDEF123456-01", doc.KsefNumber);

        var list = FakturaXlXml.List(FakturaXlXml.Load("""
            <dokumenty><dokument><id>12345</id><numer_faktury>FV 1/1/2099</numer_faktury><typ_faktury>0</typ_faktury><rodzaj_faktury_koszty>1</rodzaj_faktury_koszty>
            <data_wystawienia>2099-01-01</data_wystawienia><data_wplywu>2099-01-03</data_wplywu><wartosc_brutto>123.00</wartosc_brutto><waluta_str>EUR</waluta_str></dokument>
            <paginacja><strona>1</strona><na_stronie>500</na_stronie><wszystkie_strony>2</wszystkie_strony><wszystkie_wyniki>501</wszystkie_wyniki></paginacja></dokumenty>
            """));
        Assert.Equal((2, 12345L, new DateOnly(2099, 1, 3)), (list.Pages, list.Items[0].Id, list.Items[0].ReceivedDate!.Value));
        var (ksef, pages) = FakturaXlXml.KsefList(FakturaXlXml.Load("""
            <dokumenty><dokument><id>123456</id><numer_ksef>1111111111-20990105-ABCD1234EF56-78</numer_ksef><numer_faktury>FV 1/01/2099</numer_faktury>
            <rodzaj_faktury>VAT</rodzaj_faktury><sprzedawca_nazwa>Fikcyjny Dostawca</sprzedawca_nazwa><sprzedawca_nip>9876543210</sprzedawca_nip>
            <data_wystawienia>2099-01-05</data_wystawienia><wartosc_netto>100.00</wartosc_netto><wartosc_vat>23.00</wartosc_vat><wartosc_brutto>123.00</wartosc_brutto>
            <waluta_str>PLN</waluta_str></dokument><paginacja><wszystkie_strony>1</wszystkie_strony></paginacja></dokumenty>
            """));
        Assert.Equal((1, "Fikcyjny Dostawca", 123m), (pages, Assert.Single(ksef).SellerName, ksef[0].Gross!.Value));
    }

    [Fact]
    public void Mapping_TypesCounterpartyContractorKindsAndSummary()
    {
        Assert.True(FakturaXlMapping.IsWanted(0, false)); Assert.False(FakturaXlMapping.IsWanted(1, true)); // proforma nigdy
        Assert.False(FakturaXlMapping.IsWanted(30, true)); // WZ — magazyn
        Assert.False(FakturaXlMapping.IsWanted(14, false)); Assert.True(FakturaXlMapping.IsWanted(14, true)); // paragon na żądanie

        var cost = FakturaXlXml.Document(FakturaXlXml.Load(Document(0, true, "FZ 9/2099", "Fikcyjny Dostawca", SupplierNip, 100m)), 12);
        Assert.Equal(SupplierNip, FakturaXlMapping.Counterparty(cost, CompanyNip).TaxId);
        // Gdyby FakturaXL podał dostawcę w <sprzedawca>, a firmę w <nabywca> — rozpoznanie po NIP firmy.
        var swapped = cost with { Seller = cost.Buyer, Buyer = cost.Seller };
        Assert.Equal(SupplierNip, FakturaXlMapping.Counterparty(swapped, CompanyNip).TaxId);
        Assert.Equal(("FZ", "FKZ", "FS", "RF", "FRR"), (FakturaXlMapping.KindSymbol(cost), FakturaXlMapping.KindSymbol(cost with { Type = 4 }),
            FakturaXlMapping.KindSymbol(cost with { IsCost = false }), FakturaXlMapping.KindSymbol(cost with { Type = 14 }), FakturaXlMapping.KindSymbol(cost with { Type = 16 })));

        Assert.Equal(("PL", SupplierNip, (string?)null), FakturaXlMapping.Contractor(cost.Buyer)!.Value);
        Assert.Equal(("DE", (string?)null, "DE123456789"), FakturaXlMapping.Contractor(cost.Buyer with { TaxId = "DE123456789", IdKind = 1, Country = "DE" })!.Value);
        Assert.Equal(("US", "987654321", (string?)null), FakturaXlMapping.Contractor(cost.Buyer with { TaxId = "98-7654321", IdKind = 2, Country = "US" })!.Value);
        Assert.Null(FakturaXlMapping.Contractor(cost.Buyer with { TaxId = null }));

        var summary = Assert.Single(FakturaXlMapping.Summary(cost));
        Assert.Equal(("KR", "23", 100m, 23m), summary);
        var wdt = FakturaXlXml.Document(FakturaXlXml.Load(Document(22, false, "WDT 1", "Fiktive GmbH", "DE123456789", 100m, rate: "0", idKind: 1, country: "DE")), 13);
        Assert.Equal(("WDT", "0", 100m, 0m), Assert.Single(FakturaXlMapping.Summary(wdt)));
        Assert.Equal("ZW", FakturaXlMapping.RateCode("zw")); Assert.Equal("NP", FakturaXlMapping.RateCode("np I")); Assert.Equal("0", FakturaXlMapping.RateCode("0 WDT"));
    }

    // Korekta z FakturaXL ma pozycje w <faktura_pozycje_bylo> i <faktura_pozycje_powinno_byc> (nie <faktura_pozycje>).
    public static string Correction(string number, string corrected, string counterpartyNip, decimal before, decimal after, string ksefAt = "2099-10-05T14:30:00+02:00")
    {
        static string Line(string block, decimal net) => FormattableString.Invariant($"""
            <{block}><nazwa>Usługa testowa</nazwa><ilosc>1.000</ilosc><jm>szt.</jm><vat>23</vat><wartosc_netto>{net:0.00}</wartosc_netto>
              <wartosc_brutto>{net * 1.23m:0.00}</wartosc_brutto></{block}><{block}><opis>dowolny opis</opis></{block}>
            """);
        var xml = System.Text.RegularExpressions.Regex.Replace(
            Document(4, true, number, "Fikcyjny Dostawca", counterpartyNip, after - before, correctedNumber: corrected, ksefAt: ksefAt),
            "<faktura_pozycje>.*?</faktura_pozycje>", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        return xml.Replace("</dokument>", Line("faktura_pozycje_bylo", before) + Line("faktura_pozycje_powinno_byc", after) + "</dokument>", StringComparison.Ordinal);
    }

    [Fact]
    public void BankAccount_NumberBankAndCurrency_PayeeIsSeller()
    {
        var cost = FakturaXlXml.Document(FakturaXlXml.Load(Document(0, true, "FZ 9/2099", "Fikcyjny Dostawca", SupplierNip, 100m,
            account: "39114021050000561640001001\nFikcyjny Bank\nPLN")), 15);
        var payee = FakturaXlMapping.PaymentParty(cost, CompanyNip);
        Assert.Equal((SupplierNip, "39114021050000561640001001", "Fikcyjny Bank", "PLN"), (payee.TaxId, payee.BankAccount, payee.BankName, payee.BankCurrency));
        // Przychód: rachunek do zapłaty to rachunek firmy (sekcja sprzedawcy), nie nabywcy.
        Assert.Equal(CompanyNip, FakturaXlMapping.PaymentParty(cost with { IsCost = false }, CompanyNip).TaxId);
        Assert.Null(FakturaXlXml.Document(FakturaXlXml.Load(Document(0, true, "FZ 9/2099", "Fikcyjny Dostawca", SupplierNip, 100m)), 16).Buyer.BankAccount);
    }

    [Fact]
    public void Correction_LinesBeforeAndAfter_SummaryIsDifference()
    {
        var xml = Correction("KFZ 1/2099", "FZ 9/2099", SupplierNip, 100m, 0m);
        var doc = FakturaXlXml.Document(FakturaXlXml.Load(xml), 14);
        Assert.Collection(doc.Lines,
            x => Assert.Equal((1, true, 100m, 123m), (x.Index, x.BeforeCorrection, x.Net!.Value, x.Gross!.Value)),
            x => Assert.Equal((1, false, 0m, 0m), (x.Index, x.BeforeCorrection, x.Net!.Value, x.Gross!.Value)));
        Assert.Equal(("KR", "23", -100m, -23m), Assert.Single(FakturaXlMapping.Summary(doc)));
        Assert.Equal(("FKZ", "FZ 9/2099"), (FakturaXlMapping.KindSymbol(doc), doc.CorrectedNumber));
    }

    private sealed class Handler(Func<HttpRequestMessage, string, string> respond) : HttpMessageHandler
    {
        public List<(Uri Uri, string Body)> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request, body), Encoding.UTF8, "text/xml") };
        }
    }

    [Fact]
    public async Task Client_PostsXmlWithTokenToFixedAddressAndMapsCodes()
    {
        var handler = new Handler((request, body) => request.RequestUri!.AbsolutePath switch
        {
            "/api/dokument_odczytaj.php" when body.Contains("<dokument_id>4</dokument_id>") => "<dokument><kod>4</kod></dokument>",
            "/api/dokument_odczytaj.php" => Document(0, false, "FV 1", "Fikcyjny Nabywca", BuyerNip, 100m),
            "/api/dodanie_faktury_pobranej_z_ksef.php" => "<dokument><kod>329</kod><dokument_id>654321</dokument_id></dokument>",
            _ => "<dokument><kod>3</kod></dokument>"
        });
        var services = new ServiceCollection();
        services.AddHttpClient(FakturaXlClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var provider = services.BuildServiceProvider();
        var client = new FakturaXlClient(provider.GetRequiredService<IHttpClientFactory>(), new FakturaXlGate(), TimeProvider.System);

        var xml = await client.ReadDocument("token-fikcyjny", 11, default);
        Assert.Contains("FV 1", xml);
        var (uri, body) = handler.Requests[0];
        Assert.Equal("https://program.fakturaxl.pl/api/dokument_odczytaj.php", uri.ToString());
        Assert.Contains("<api_token>token-fikcyjny</api_token>", body);
        Assert.Contains("<dokument_id>11</dokument_id>", body);
        Assert.Equal("document_missing", (await Assert.ThrowsAsync<FakturaXlException>(() => client.ReadDocument("token-fikcyjny", 4, default))).Code);
        Assert.Equal(654321L, await client.AddKsefToCosts("token-fikcyjny", 77, 1, default)); // 329 — już dodana
        Assert.Contains("<kpir_rodzaje_kosztow>1</kpir_rodzaje_kosztow>", handler.Requests[^1].Body);
        Assert.Equal("token_invalid", (await Assert.ThrowsAsync<FakturaXlException>(() => client.ListDocuments("zly", new(2099, 10, 1), new(2099, 10, 31), true, 1, default))).Code);
        Assert.Contains("<pokazuj_wedlug_daty>2</pokazuj_wedlug_daty>", handler.Requests[^1].Body); // koszty według daty wpływu
        Assert.Contains("<rodzaj_faktury_koszty>2</rodzaj_faktury_koszty>", handler.Requests[^1].Body);
    }

    // Decyzja właściciela 2026-12-13: FakturaXL podaje datę nadania numeru KSeF bez strefy — to czas polski (nie strefa
    // serwera). Godzina podwójna/nieistniejąca przy zmianie czasu i tekst nieczytelny: bez daty, z uwagą — bez wyjątku,
    // żeby jeden dokument nie zatrzymał pobrania.
    [Theory]
    [InlineData("2026-11-04 15:03:44", "2026-11-04T15:03:44+01:00")]
    [InlineData("2026-07-10 03:02:30", "2026-07-10T03:02:30+02:00")]
    [InlineData("2026-12-31 23:59:00", "2026-12-31T23:59:00+01:00")]
    [InlineData("2026-04-09T23:20:33.5", "2026-04-09T23:20:33.5+02:00")]
    [InlineData("2026-11-04T15:03:44Z", "2026-11-04T15:03:44+00:00")]
    public void KsefAssignment_WithoutZone_IsPolishTime(string value, string expected)
    {
        var xml = FakturaXlXml.Load($"<dokument><ksef><data_nadania_numeru>{value}</data_nadania_numeru></ksef></dokument>");
        var doc = FakturaXlXml.Document(xml, 12);
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), doc.KsefAssignedAt);
        Assert.Equal(TimeSpan.Parse(expected[^6..].TrimStart('+'), System.Globalization.CultureInfo.InvariantCulture), doc.KsefAssignedAt!.Value.Offset);
        Assert.Null(doc.Remark);
    }

    [Theory]
    [InlineData("2026-03-29 02:30:00")] // nie istnieje (przestawienie na czas letni)
    [InlineData("2026-10-25 02:30:00")] // występuje dwa razy (powrót do czasu zimowego)
    [InlineData("04.11.2026 15:03")]
    public void KsefAssignment_AmbiguousOrUnreadable_NoDateWithRemark(string value)
    {
        var xml = FakturaXlXml.Load($"<dokument><ksef><data_nadania_numeru>{value}</data_nadania_numeru></ksef></dokument>");
        var doc = FakturaXlXml.Document(xml, 12);
        Assert.Null(doc.KsefAssignedAt);
        Assert.Contains(value, doc.Remark);
    }
}
