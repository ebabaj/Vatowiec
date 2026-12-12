using System.Text;
using Vatowiec.Core.Application;

namespace Vatowiec.Tests;

// ADR-052: odczyt pliku JPK_FA(4) i reguły zamiany faktur na dokumenty. Plik testowy jest fikcyjny.
public sealed class JpkFaTests
{
    public const string BuyerNip = "1234563218";

    // Cztery faktury: dwie dla tego samego nabywcy z różnymi adresami (przeprowadzka), korekta
    // pierwszej z nich i faktura dla nabywcy z UE. Sumy kontrolne zgodne.
    public static string Sample(string companyNip, string invoiceTotal = "2214.00")
    {
        string Invoice(string number, string issued, string? sold, string buyer, string address, string? prefix, string nip, string kind,
            string net23, string vat23, string total, string extra = "") =>
            $"<tns:Faktura><tns:KodWaluty>PLN</tns:KodWaluty><tns:P_1>{issued}</tns:P_1><tns:P_2A>{number}</tns:P_2A>" +
            $"<tns:P_3A>{buyer}</tns:P_3A><tns:P_3B>{address}</tns:P_3B><tns:P_3C>Fikcyjna firma</tns:P_3C><tns:P_3D>ul. Firmowa 1, 00-950 Warszawa</tns:P_3D>" +
            $"<tns:P_4B>{companyNip}</tns:P_4B>{(prefix is null ? "" : $"<tns:P_5A>{prefix}</tns:P_5A>")}<tns:P_5B>{nip}</tns:P_5B>" +
            (sold is null ? "" : $"<tns:P_6>{sold}</tns:P_6>") +
            $"<tns:P_13_1>{net23}</tns:P_13_1><tns:P_14_1>{vat23}</tns:P_14_1><tns:P_13_2>0</tns:P_13_2><tns:P_14_2>0</tns:P_14_2>" +
            "<tns:P_13_3>0</tns:P_13_3><tns:P_14_3>0</tns:P_14_3><tns:P_13_4>0</tns:P_13_4><tns:P_14_4>0</tns:P_14_4><tns:P_13_5>0</tns:P_13_5>" +
            extra +
            $"<tns:P_15>{total}</tns:P_15><tns:P_16>false</tns:P_16><tns:P_17>false</tns:P_17><tns:P_18>false</tns:P_18><tns:P_18A>{(number == "FV/2/2099" ? "true" : "false")}</tns:P_18A>" +
            "<tns:P_19>false</tns:P_19><tns:P_20>false</tns:P_20><tns:P_21>false</tns:P_21><tns:P_22>false</tns:P_22><tns:P_23>false</tns:P_23>" +
            $"<tns:P_106E_2>false</tns:P_106E_2><tns:P_106E_3>false</tns:P_106E_3><tns:RodzajFaktury>{kind}</tns:RodzajFaktury></tns:Faktura>";
        static string Line(string number, string name, string unit, string quantity, string price, string net, string rate) =>
            $"<tns:FakturaWiersz><tns:P_2B>{number}</tns:P_2B><tns:P_7>{name}</tns:P_7><tns:P_8A>{unit}</tns:P_8A><tns:P_8B>{quantity}</tns:P_8B>" +
            $"<tns:P_9A>{price}</tns:P_9A><tns:P_11>{net}</tns:P_11><tns:P_12>{rate}</tns:P_12></tns:FakturaWiersz>";
        var invoices = new[]
        {
            Invoice("FV/1/2099", "2099-04-10", "2099-04-09", "Fikcyjny Nabywca", "ul. Długa 5, 00-001 Miasto Testowe", null, BuyerNip, "VAT", "1000.00", "230.00", "1230.00"),
            Invoice("FV/2/2099", "2099-06-15", null, "Fikcyjny Nabywca", "ul. Krótka 2 00-002 Miasto Testowe", null, BuyerNip, "VAT", "500.00", "115.00", "615.00"),
            Invoice("KOR/1/2099", "2099-06-20", null, "Fikcyjny Nabywca", "ul. Krótka 2 00-002 Miasto Testowe", null, BuyerNip, "KOREKTA", "-100.00", "-23.00", "-123.00",
                "<tns:PrzyczynaKorekty>Rabat</tns:PrzyczynaKorekty><tns:NrFaKorygowanej>FV/1/2099</tns:NrFaKorygowanej>"),
            Invoice("FV/3/2099", "2099-05-05", "2099-05-05", "Fiktive GmbH", "Hauptstraße 1, Berlin", "DE", "123456789", "VAT", "0", "0", "492.00",
                "<tns:P_13_6>492.00</tns:P_13_6>"),
        };
        var lines = Line("FV/1/2099", "Usługa A", "szt.", "2", "500.00", "1000.00", "23") +
            Line("FV/2/2099", "Usługa B", "h", "5", "100.00", "500.00", "23") +
            Line("KOR/1/2099", "Rabat", "szt.", "1", "-100.00", "-100.00", "23") +
            Line("FV/3/2099", "Towar C", "szt.", "4", "123.00", "492.00", "0");
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <tns:JPK xmlns:tns="http://jpk.mf.gov.pl/wzor/2022/02/17/02171/" xmlns:etd="http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2018/08/24/eD/DefinicjeTypy/">
              <tns:Naglowek><tns:KodFormularza kodSystemowy="JPK_FA (4)" wersjaSchemy="1-0">JPK_FA</tns:KodFormularza><tns:WariantFormularza>4</tns:WariantFormularza>
                <tns:CelZlozenia>1</tns:CelZlozenia><tns:DataWytworzeniaJPK>2099-07-01T10:00:00</tns:DataWytworzeniaJPK><tns:DataOd>2099-04-01</tns:DataOd>
                <tns:DataDo>2099-06-30</tns:DataDo><tns:KodUrzedu>1471</tns:KodUrzedu></tns:Naglowek>
              <tns:Podmiot1><tns:IdentyfikatorPodmiotu><etd:NIP>{companyNip}</etd:NIP><etd:PelnaNazwa>Fikcyjna firma</etd:PelnaNazwa></tns:IdentyfikatorPodmiotu></tns:Podmiot1>
              {string.Concat(invoices)}
              <tns:FakturaCtrl><tns:LiczbaFaktur>4</tns:LiczbaFaktur><tns:WartoscFaktur>{invoiceTotal}</tns:WartoscFaktur></tns:FakturaCtrl>
              {lines}
              <tns:FakturaWierszCtrl><tns:LiczbaWierszyFaktur>4</tns:LiczbaWierszyFaktur><tns:WartoscWierszyFaktur>1892.00</tns:WartoscWierszyFaktur></tns:FakturaWierszCtrl>
            </tns:JPK>
            """;
    }

    private static JpkFaParseResult Parse(string xml) => JpkFaParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public void Parser_ReadsInvoicesLinesAndChecksControlSums()
    {
        var result = Parse(Sample("4444444444"));
        Assert.Empty(result.Errors);
        var file = result.File!;
        Assert.Equal(("JPK_FA (4)", 209904, new DateOnly(2099, 6, 30)), (file.FormCode, file.Period, file.DateTo));
        Assert.Equal(4, file.Invoices.Count);
        var first = file.Invoices[0];
        Assert.Equal((new DateOnly(2099, 4, 9), "PLN", 1230m), (first.SaleDate!.Value, first.Currency, first.Amount("P_15")));
        var line = Assert.Single(first.Lines);
        Assert.Equal(("Usługa A", "szt.", 2m, 500m, 1000m, "23"), (line.Name, line.Unit, line.Quantity!.Value, line.UnitNet!.Value, line.Net!.Value, line.Rate));
        Assert.Contains("P_18A", file.Invoices[1].Flags);
        Assert.Equal(("KOREKTA", "FV/1/2099", "Rabat"), (file.Invoices[2].Kind, file.Invoices[2].CorrectedNumber, file.Invoices[2].CorrectionReason));
        Assert.Equal("FA", JpkFile.Kind(Encoding.UTF8.GetBytes(Sample("1"))));
        Assert.Equal("V7", JpkFile.Kind(Encoding.UTF8.GetBytes(JpkVatTests.Sample("1"))));

        Assert.Contains(Parse(Sample("4444444444", invoiceTotal: "1.00")).Errors, x => x.Contains("sumą kontrolną", StringComparison.Ordinal));
        // Wariant 3 (schemat z 2019) — te same pola; wariant 2 odrzucamy.
        var v3 = Sample("4444444444").Replace("2022/02/17/02171", "2019/09/27/09271").Replace("JPK_FA (4)", "JPK_FA (3)").Replace("<tns:WariantFormularza>4<", "<tns:WariantFormularza>3<");
        Assert.Empty(Parse(v3).Errors); Assert.Equal(("JPK_FA (3)", 4), (Parse(v3).File!.FormCode, Parse(v3).File!.Invoices.Count));
        Assert.Contains(Parse(v3.Replace("<tns:WariantFormularza>3<", "<tns:WariantFormularza>2<")).Errors, x => x.Contains("wariantach 3 i 4", StringComparison.Ordinal));
        Assert.Contains(Parse(Sample("4444444444").Replace("<tns:P_2B>FV/3/2099</tns:P_2B>", "<tns:P_2B>FV/9/2099</tns:P_2B>")).Errors,
            x => x.Contains("FV/9/2099", StringComparison.Ordinal));
    }

    [Fact]
    public void Mapping_KindBuyerAddressSummaryAndDescriptions()
    {
        var file = Parse(Sample("4444444444")).File!;
        var (sale, split, correction, eu) = (file.Invoices[0], file.Invoices[1], file.Invoices[2], file.Invoices[3]);
        Assert.Equal(("FS", "FKS"), (JpkFaMapping.KindSymbol(sale), JpkFaMapping.KindSymbol(correction)));
        Assert.Equal("FZS", JpkFaMapping.KindSymbol(sale with { Kind = "ZAL" }));
        Assert.Equal("FRS", JpkFaMapping.KindSymbol(sale with { AdvanceNumbers = ["ZAL/1"] }));
        Assert.Equal(("PL", BuyerNip, (string?)null), JpkFaMapping.Buyer(sale)!.Value);
        Assert.Equal(("DE", (string?)null, "DE123456789"), JpkFaMapping.Buyer(eu)!.Value);
        Assert.Null(JpkFaMapping.Buyer(sale with { BuyerNumber = null }));

        Assert.Equal(new JpkFaAddress("ul. Długa 5", "00-001", "Miasto Testowe"), JpkFaMapping.Address(sale.BuyerAddress));
        Assert.Equal(new JpkFaAddress("ul. Krótka 2", "00-002", "Miasto Testowe"), JpkFaMapping.Address(split.BuyerAddress));
        Assert.Equal(new JpkFaAddress("Hauptstraße 1, Berlin", null, null), JpkFaMapping.Address(eu.BuyerAddress));
        // Postaci adresów z prawdziwych plików (dane zmienione): przecinki, województwo, powiat, gmina, poczta, kraj.
        Assert.Equal(new JpkFaAddress("Długa 81a", "32-700", "Bochnia", "małopolskie"), JpkFaMapping.Address("Długa 81a, 32-700, Bochnia, małopolskie, Polska"));
        Assert.Equal(new JpkFaAddress("Długa 81a", "32-700", "Bochnia", "małopolskie"), JpkFaMapping.Address("Długa 81a, 32-700, Bochnia małopolskie, Polska"));
        Assert.Equal(new JpkFaAddress("ul. Krótka 19", "43-600", "Jaworzno", "śląskie"),
            JpkFaMapping.Address("ul. Krótka 19, 43-600, Jaworzno śląskie powiat m. Jaworzno poczta Jawo, Polska"));
        Assert.Equal(new JpkFaAddress("ul. Krótka 11", "31-764", "Kraków", "małopolskie"),
            JpkFaMapping.Address("ul. Krótka 11, 31-764, Kraków, małopolskie, gmina m.Kraków, powiat Kraków, Polska"));
        Assert.Equal(new JpkFaAddress("UL. ŁĄKOWA 60", "30-417", "KRAKÓW"), JpkFaMapping.Address("UL. ŁĄKOWA 60, 30-417, KRAKÓW, Polska"));
        Assert.Equal(new JpkFaAddress("Góra 39", "30-444", "Kraków Libertów"), JpkFaMapping.Address("Góra 39, 30-444, Kraków Libertów, Polska"));

        Assert.Equal(("KR", "23", 1000m, (decimal?)230m), Single(JpkFaMapping.Summary(sale)));
        Assert.Equal(("WDT", "0", 492m, (decimal?)null), Single(JpkFaMapping.Summary(eu)));
        // Brak P_13_7 przy pozycjach „zw” (np. JPK_FA(3)) — wiersz stopki z sumy netto pozycji; z P_13_7 — tylko z pola.
        var zwLine = new JpkFaLine(2, "Zwolnione", "szt.", 4, 3m, null, null, 12m, null, "zw");
        var withoutField = sale with { Lines = [.. sale.Lines, zwLine] };
        Assert.Contains(("KR", "ZW", 12m, (decimal?)null, (decimal?)null), JpkFaMapping.Summary(withoutField));
        Assert.Equal(new[] { "ZW" }, JpkFaMapping.SummaryFilledFromLines(withoutField));
        var withField = withoutField with { Amounts = new Dictionary<string, decimal>(sale.Amounts) { ["P_13_7"] = 12m } };
        Assert.Single(JpkFaMapping.Summary(withField), x => x.Rate == "ZW");
        Assert.Empty(JpkFaMapping.SummaryFilledFromLines(withField));
        Assert.Equal(("SPLITPAY", "1"), Assert.Single(JpkFaMapping.Descriptions(split)));
        Assert.Empty(JpkFaMapping.Descriptions(sale));
        Assert.Equal("ZW", JpkFaMapping.RateCode("zw"));
    }

    private static (string, string?, decimal, decimal?) Single(IReadOnlyList<(string Category, string? Rate, decimal Net, decimal? Vat, decimal? VatPln)> lines)
    {
        var x = Assert.Single(lines);
        return (x.Category, x.Rate, x.Net, x.Vat);
    }

    // Lokalna próba na prawdziwych plikach właściciela (poza repozytorium): VATOWIEC_JPK_FA_SAMPLES=ścieżki;oddzielone.
    [LocalSampleFact("VATOWIEC_JPK_FA_SAMPLES")]
    public void OptionalLocalSamples_ParseWithoutErrors()
    {
        foreach (var path in (Environment.GetEnvironmentVariable("VATOWIEC_JPK_FA_SAMPLES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            using var stream = File.OpenRead(path);
            var result = JpkFaParser.Parse(stream);
            Assert.True(result.Errors.Count == 0, string.Join(" ", result.Errors));
        }
    }

    [Fact]
    public void Stability_AmbiguousSummaryDoesNotDefaultTo23()
    {
        var sale = Parse(Sample("1111111111")).File!.Invoices[0];
        var mixed = sale with { Lines = [sale.Lines[0], sale.Lines[0] with { Rate = "22" }] };
        Assert.Null(Assert.Single(JpkFaMapping.Summary(mixed)).Rate);
        var row = JpkVatParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(JpkVatTests.Sample("1111111111")))).File!.Sales[0];
        foreach (var (net, vat) in new[] { (0.01m, 0m), (100m, 21m) })
        {
            var amounts = new Dictionary<string, decimal> { ["K_19"] = net, ["K_20"] = vat };
            Assert.Null(Assert.Single(JpkVatMapping.SaleSummary(row with { Amounts = amounts })).RateCode);
        }
    }
}
