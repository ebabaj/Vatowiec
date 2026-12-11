using System.Net;
using System.Security.Cryptography;
using System.Text;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;

namespace Vatowiec.Tests;

// ADR-074: metoda Status bramki JPK i UPO — wyłącznie atrapy (bez połączeń z MF), dane fikcyjne.
public sealed class JpkGatewayTests
{
    // Fikcyjne UPO w układzie UPO z bramki (podpis XAdES, Potwierdzenie wersjaSchemy 7.0); podpis nieistotny.
    internal static string Upo(string reference, byte[] document, bool accepted = true) => $"""
        <?xml version="1.0" encoding="UTF-8"?><ds:Signature xmlns:ds="http://www.w3.org/2000/09/xmldsig#" Id="id-1"><ds:SignedInfo/>
        <ds:Object><Potwierdzenie wersjaSchemy="7.0"><NazwaPodmiotuPrzyjmujacego>Ministerstwo Finansów</NazwaPodmiotuPrzyjmujacego>
        <NumerReferencyjny>{reference}</NumerReferencyjny><SkrotDokumentu>[{Convert.ToBase64String(SHA256.HashData(document))}]</SkrotDokumentu>
        <SkrotZlozonejStruktury>00000000000000000000000000000000</SkrotZlozonejStruktury><NazwaStrukturyLogicznej>Schemat_JPK_V7M(3)_v1-0E.xsd</NazwaStrukturyLogicznej>
        <DataWplyniecia>2026-11-24T13:40:05.1234567+01:00</DataWplyniecia><CelZlozenia>1</CelZlozenia><RokCD>2026</RokCD><MiesiacCD>10</MiesiacCD>
        <StempelCzasu>AA==</StempelCzasu><NIP1>1111111111</NIP1><KodUrzedu>1271</KodUrzedu><KodFormularza>JPK_V7M (3)</KodFormularza>
        <Przyjeto>{(accepted ? "true" : "false")}</Przyjeto></Potwierdzenie></ds:Object></ds:Signature>
        """;

    [Fact]
    public void UpoReader_ReadsReceipt_AndChecksDocumentHash()
    {
        var document = Encoding.UTF8.GetBytes("<JPK/>");
        var upo = JpkUpoReader.Read(Upo("abc123", document))!;
        Assert.Equal(("abc123", "1271", "JPK_V7M (3)", (byte?)1, "1111111111", true), (upo.ReferenceNumber, upo.TaxOfficeCode, upo.FormCode, upo.Purpose, upo.TaxId, upo.Accepted));
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 13, 40, 5, 123, TimeSpan.FromHours(1)).AddTicks(4567), upo.ReceivedAt);
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(document)), upo.DocumentHash);
        Assert.True(JpkUpoReader.Matches(upo, SHA256.HashData(document)));
        Assert.False(JpkUpoReader.Matches(upo, SHA256.HashData(Encoding.UTF8.GetBytes("<inny/>"))));
        Assert.Null(JpkUpoReader.Read("<a>bez potwierdzenia</a>"));
        Assert.Null(JpkUpoReader.Read("<!DOCTYPE a [<!ENTITY x 'y'>]><a>&x;</a>")); // DTD odrzucone
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(120, false)]
    [InlineData(200, true)]
    [InlineData(300, true)]
    [InlineData(310, false)]
    [InlineData(401, true)]
    [InlineData(433, true)]
    [InlineData(500, true)]
    public void FinalCodes_StopChecking(int code, bool final) => Assert.Equal(final, JpkGatewayRules.IsFinal(code));

    [Fact]
    public void StatusFollowsGatewayCodes_AndIsDueRespectsBackoff()
    {
        Assert.Equal(DeclarationStatus.Sent, JpkGatewayRules.StatusFor(100, DeclarationStatus.Created, false));
        Assert.Null(JpkGatewayRules.StatusFor(101, DeclarationStatus.Processing, false));
        Assert.Equal(DeclarationStatus.Processing, JpkGatewayRules.StatusFor(120, DeclarationStatus.Sent, false));
        Assert.Equal(DeclarationStatus.Accepted, JpkGatewayRules.StatusFor(200, DeclarationStatus.Processing, true));
        Assert.Null(JpkGatewayRules.StatusFor(200, DeclarationStatus.Processing, false)); // UPO niezgodne z plikiem
        Assert.Null(JpkGatewayRules.StatusFor(300, DeclarationStatus.Sent, false)); // błędny numer — status bez zmian
        Assert.Equal(DeclarationStatus.Rejected, JpkGatewayRules.StatusFor(408, DeclarationStatus.Processing, false));

        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var interval = TimeSpan.FromMinutes(2);
        Assert.True(JpkGatewayRules.IsDue(null, null, now, now, interval));
        Assert.False(JpkGatewayRules.IsDue(120, now.AddMinutes(-1), now.AddHours(-1), now, interval));
        Assert.True(JpkGatewayRules.IsDue(120, now.AddMinutes(-3), now.AddHours(-1), now, interval));
        Assert.False(JpkGatewayRules.IsDue(120, now.AddMinutes(-30), now.AddDays(-2), now, interval)); // po dobie — co godzinę
        Assert.True(JpkGatewayRules.IsDue(120, now.AddMinutes(-61), now.AddDays(-2), now, interval));
        Assert.False(JpkGatewayRules.IsDue(200, null, now, now, interval));
        Assert.True(JpkGatewayRules.IsReference("94001940034dacdf000000ee01fa2a81"));
        Assert.False(JpkGatewayRules.IsReference("../x"));
    }

    [Fact]
    public async Task Client_CallsOnlyTheDocumentedStatusAddress_AndReadsCodeAsNumberOrText()
    {
        var requests = new List<Uri>();
        var body = """{"Code":200,"Description":"Przetwarzanie dokumentu zakończone poprawnie. Wygenerowano UPO","Details":"abc","Timestamp":"2026-11-24T12:40:22.88+00:00","Upo":"<x/>"}""";
        var client = new JpkGatewayClient(new ProductionRegistryTests.Factory(request =>
        {
            requests.Add(request.RequestUri!);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));
        var status = await client.Status(JpkGatewayEnvironments.Production, "abc123", default);
        Assert.Equal(new Uri("https://e-dokumenty.mf.gov.pl/api/Storage/Status/abc123"), Assert.Single(requests));
        Assert.Equal((200, "<x/>"), (status.Code, status.Upo));
        await client.Status(JpkGatewayEnvironments.Test, "abc123", default);
        Assert.Equal(new Uri("https://test-e-dokumenty.mf.gov.pl/api/Storage/Status/abc123"), requests[^1]);
        await Assert.ThrowsAsync<ArgumentException>(() => client.Status(JpkGatewayEnvironments.Production, "a/b", default));

        body = """{"Code":"120","Description":"Trwa weryfikacja dokumentu"}""";
        Assert.Equal(120, (await client.Status(JpkGatewayEnvironments.Production, "abc123", default)).Code);

        var failing = new JpkGatewayClient(new ProductionRegistryTests.Factory(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        { Content = new StringContent("""{"Message":"Żądanie jest nieprawidłowe"}""") }));
        Assert.Equal("Bramka JPK: HTTP 400.", (await Assert.ThrowsAsync<JpkGatewayException>(() => failing.Status(JpkGatewayEnvironments.Production, "abc", default))).Message);
    }
}
