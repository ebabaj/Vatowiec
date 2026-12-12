using System.Text;
using Vatowiec.Core.Application;

namespace Vatowiec.Tests;

// ADR-051: odczyt pliku JPK_V7M(3) i reguły zamiany wierszy rejestru na dokumenty.
// Plik testowy jest w całości fikcyjny.
public sealed class JpkVatTests
{
    public const string PlBuyerNip = "1234563218", PlSupplierNip = "9876543210";

    public static string Sample(string companyNip, int year = 2099, int month = 10, string saleTax = "253.00", string? extraSaleRow = null)
    {
        static string Sale(int lp, string? country, string number, string name, string document, string issued, string fields) =>
            $"<SprzedazWiersz><LpSprzedazy>{lp}</LpSprzedazy>{(country is null ? "" : $"<KodKrajuNadaniaTIN>{country}</KodKrajuNadaniaTIN>")}" +
            $"<NrKontrahenta>{number}</NrKontrahenta><NazwaKontrahenta>{name}</NazwaKontrahenta><DowodSprzedazy>{document}</DowodSprzedazy>" +
            $"<DataWystawienia>{issued}</DataWystawienia>{fields}</SprzedazWiersz>";
        var sales = new[]
        {
            Sale(1, null, PlBuyerNip, "Fikcyjny Nabywca", "FS 1/10/2099", "2099-10-05",
                "<DataSprzedazy>2099-10-04</DataSprzedazy><NrKSeF>1234563218-20991005-ABCDEF123456-01</NrKSeF><GTU_13>1</GTU_13><K_19>1000.00</K_19><K_20>230.00</K_20>"),
            Sale(2, null, "PL" + PlBuyerNip, "Fikcyjny Nabywca", "FKS 1/10/2099", "2099-09-28", "<BFK>1</BFK><K_19>-100.00</K_19><K_20>-23.00</K_20>"),
            Sale(3, "DE", "123456789", "Fiktive GmbH", "FS 2/10/2099", "2099-10-07", "<BFK>1</BFK><K_11>500.00</K_11><K_12>500.00</K_12>"),
            Sale(4, "IE", "1234567T", "Fictional Ltd", "INV-77", "2099-10-02", "<BFK>1</BFK><K_29>200.00</K_29><K_30>46.00</K_30>"),
        };
        var purchases =
            "<ZakupWiersz><LpZakupu>1</LpZakupu><KodKrajuNadaniaTIN>IE</KodKrajuNadaniaTIN><NrDostawcy>1234567T</NrDostawcy><NazwaDostawcy>Fictional Ltd</NazwaDostawcy>" +
            "<DowodZakupu>INV-77</DowodZakupu><DataZakupu>2099-10-02</DataZakupu><BFK>1</BFK><K_42>200.00</K_42><K_43>46.00</K_43></ZakupWiersz>" +
            $"<ZakupWiersz><LpZakupu>2</LpZakupu><NrDostawcy>{PlSupplierNip}</NrDostawcy><NazwaDostawcy>Fikcyjny Dostawca</NazwaDostawcy>" +
            "<DowodZakupu>FV/9/2099</DowodZakupu><DataZakupu>2099-09-30</DataZakupu><DataWplywu>2099-10-03</DataWplywu><BFK>1</BFK><K_42>100.00</K_42><K_43>23.00</K_43></ZakupWiersz>";
        var rows = string.Concat(sales) + (extraSaleRow ?? "");
        var count = sales.Length + (extraSaleRow is null ? 0 : 1);
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <JPK xmlns="http://crd.gov.pl/wzor/2025/12/19/14090/">
              <Naglowek><KodFormularza kodSystemowy="JPK_V7M (3)" wersjaSchemy="1-0E">JPK_VAT</KodFormularza><WariantFormularza>3</WariantFormularza>
                <DataWytworzeniaJPK>2099-11-20T10:00:00Z</DataWytworzeniaJPK><NazwaSystemu>Fikcyjny system</NazwaSystemu><CelZlozenia poz="P_7">1</CelZlozenia>
                <KodUrzedu>1471</KodUrzedu><Rok>{year}</Rok><Miesiac>{month}</Miesiac></Naglowek>
              <Podmiot1 rola="Podatnik"><OsobaNiefizyczna><NIP>{companyNip}</NIP><PelnaNazwa>Fikcyjna firma</PelnaNazwa></OsobaNiefizyczna></Podmiot1>
              <Deklaracja><PozycjeSzczegolowe><P_51>0</P_51></PozycjeSzczegolowe></Deklaracja>
              <Ewidencja>{rows}<SprzedazCtrl><LiczbaWierszySprzedazy>{count}</LiczbaWierszySprzedazy><PodatekNalezny>{saleTax}</PodatekNalezny></SprzedazCtrl>
                {purchases}<ZakupCtrl><LiczbaWierszyZakupow>2</LiczbaWierszyZakupow><PodatekNaliczony>69.00</PodatekNaliczony></ZakupCtrl></Ewidencja>
            </JPK>
            """;
    }

    private static JpkVatParseResult Parse(string xml) => JpkVatParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public void Parser_ReadsRowsMarkersAmountsAndChecksControlSums()
    {
        var result = Parse(Sample("4444444444"));
        Assert.Empty(result.Errors);
        var file = result.File!;
        Assert.Equal(209910, file.Period); Assert.Equal("JPK_V7M (3)", file.FormCode); Assert.Equal((byte)1, file.Purpose);
        Assert.Equal("4444444444", file.TaxId); Assert.Equal(4, file.Sales.Count); Assert.Equal(2, file.Purchases.Count);
        var first = file.Sales[0];
        Assert.Equal(new DateOnly(2099, 10, 4), first.SaleDate); Assert.Equal("1234563218-20991005-ABCDEF123456-01", first.KsefNumber);
        Assert.Equal(new[] { "GTU_13" }, first.Markers); Assert.Equal(1000m, first.Amounts["K_19"]); Assert.Equal(230m, first.Amounts["K_20"]);
        Assert.Equal(new DateOnly(2099, 10, 3), file.Purchases[1].ReceivedDate);
        Assert.Contains("BFK", file.Purchases[1].Markers);

        Assert.Contains(Parse(Sample("4444444444", saleTax: "250.00")).Errors, x => x.Contains("sumą kontrolną", StringComparison.Ordinal));
        Assert.Contains(Parse(Sample("4444444444", month: 13)).Errors, x => x.Contains("miesiąca", StringComparison.Ordinal));
        Assert.Contains(Parse("<JPK><Naglowek><KodFormularza kodSystemowy=\"JPK_FA (4)\">JPK_FA</KodFormularza></Naglowek></JPK>").Errors,
            x => x.Contains("JPK_V7M", StringComparison.Ordinal));
        Assert.NotEmpty(Parse("<JPK><nie-zamknięty").Errors);
        // Wariant 2 (JPK_V7K (2), okresy do stycznia 2026) — te same pola ewidencji; wariant 1 odrzucamy.
        var v7k2 = Sample("4444444444").Replace("JPK_V7M (3)", "JPK_V7K (2)").Replace("<WariantFormularza>3<", "<WariantFormularza>2<");
        Assert.Empty(Parse(v7k2).Errors); Assert.Equal("JPK_V7K (2)", Parse(v7k2).File!.FormCode);
        Assert.Contains(Parse(v7k2.Replace("<WariantFormularza>2<", "<WariantFormularza>1<")).Errors, x => x.Contains("wariant", StringComparison.Ordinal));
        // FP nie wchodzi do sumy podatku należnego (opis PodatekNalezny w XSD).
        var fp = "<SprzedazWiersz><LpSprzedazy>5</LpSprzedazy><NrKontrahenta>brak</NrKontrahenta><NazwaKontrahenta>Osoba</NazwaKontrahenta>" +
            "<DowodSprzedazy>P/1</DowodSprzedazy><DataWystawienia>2099-10-09</DataWystawienia><TypDokumentu>FP</TypDokumentu><K_19>10.00</K_19><K_20>2.30</K_20></SprzedazWiersz>";
        var withFp = Parse(Sample("4444444444", extraSaleRow: fp));
        Assert.Empty(withFp.Errors);
        Assert.Contains("FP", withFp.File!.Sales[4].Markers);
    }

    [Fact]
    public void Mapping_DirectionKindContractorAndSaleSummary()
    {
        var file = Parse(Sample("4444444444")).File!;
        var (sale, correction, service, import) = (file.Sales[0], file.Sales[1], file.Sales[2], file.Sales[3]);
        Assert.False(JpkVatMapping.IsPurchaseDocument(sale)); Assert.True(JpkVatMapping.IsPurchaseDocument(import));
        Assert.True(JpkVatMapping.IsPurchaseDocument(file.Purchases[0]));
        Assert.Equal("FS", JpkVatMapping.KindSymbol(sale)); Assert.Equal("FKS", JpkVatMapping.KindSymbol(correction));
        Assert.Equal("FZ", JpkVatMapping.KindSymbol(import)); Assert.Equal("FZ", JpkVatMapping.KindSymbol(file.Purchases[1]));

        static string Key(JpkVatRow row) => JpkVatMapping.Contractor(row) is { } k ? $"{k.Country}|{k.TaxId}|{k.VatEuId}" : "brak";
        Assert.Equal($"PL|{PlBuyerNip}|", Key(sale));
        Assert.Equal($"PL|{PlBuyerNip}|", Key(correction)); // prefiks PL zdjęty
        Assert.Equal("DE||DE123456789", Key(service));
        Assert.Equal("GR||EL123456789", Key(service with { CountryCode = "GR" }));
        Assert.Equal("US|987654321|", Key(service with { CountryCode = "US", ContractorNumber = "98-7654321" }));
        Assert.Equal("brak", Key(sale with { ContractorNumber = "brak" }));

        Assert.Equal(new JpkVatSummaryLine[] { new("KR", "23", 1000m, 230m) }, JpkVatMapping.SaleSummary(sale));
        Assert.Equal(new JpkVatSummaryLine[] { new("EU_SERV", "NP", 500m, null) }, JpkVatMapping.SaleSummary(service));
        var mixed = sale with { Amounts = new Dictionary<string, decimal> { ["K_11"] = 300m, ["K_12"] = 100m, ["K_17"] = 100m, ["K_18"] = 7m } };
        Assert.Equal(new JpkVatSummaryLine[] { new("EU_SERV", "NP", 100m, null), new("OUTSIDE", "NP", 200m, null), new("KR", "7", 100m, 7m) },
            JpkVatMapping.SaleSummary(mixed));
        Assert.Equal("RF", JpkVatMapping.KindSymbol(sale with { Markers = ["RO"] }));
        Assert.Equal("FRR", JpkVatMapping.KindSymbol(file.Purchases[1] with { Markers = ["VAT_RR"] }));
    }

    // Lokalna próba na prawdziwym pliku właściciela (poza repozytorium): VATOWIEC_JPK_SAMPLE=ścieżka.
    [Fact]
    public void OptionalLocalSample_ParsesWithoutErrors()
    {
        var path = Environment.GetEnvironmentVariable("VATOWIEC_JPK_SAMPLE");
        if (string.IsNullOrWhiteSpace(path)) return;
        using var stream = File.OpenRead(path);
        var result = JpkVatParser.Parse(stream);
        Assert.Empty(result.Errors);
        Assert.True(result.File!.Sales.Count + result.File.Purchases.Count > 0);
    }
}
