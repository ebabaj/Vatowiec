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

    [Fact]
    public void UpoHtml_ShowsReceiptInOfficialLayout_WithOfficeNameAndHashCheck()
    {
        var document = Encoding.UTF8.GetBytes("<JPK/>");
        var xml = Upo("abc123", document).Replace("<Przyjeto>", "<NowePole>a&lt;b</NowePole><Przyjeto>", StringComparison.Ordinal)
            .Replace("<ds:SignedInfo/>", "<ds:SignedInfo/><xades:SigningTime xmlns:xades=\"http://uri.etsi.org/01903/v1.3.2#\">2026-11-24T13:50:00+01:00</xades:SigningTime>", StringComparison.Ordinal);
        var html = JpkUpoHtml.Render("﻿" + xml, SHA256.HashData(document), "UPO_abc123.xml")!;

        Assert.Contains("URZĘDOWE POŚWIADCZENIE ODBIORU", html);
        Assert.Contains("abc123", html);
        Assert.Contains("2026-11-24T13:40:05+01:00", html); // bez ułamków sekund
        Assert.Contains("MAŁOPOLSKI URZĄD SKARBOWY W KRAKOWIE", html); // 1271 ze słownika MF
        Assert.Contains("złożenie po raz pierwszy dokumentu za dany okres", html);
        Assert.Contains("Część deklaracyjna: 10/2026<br>Część ewidencyjna: --", html);
        Assert.Contains("zgodny ze skrótem pliku deklaracji", html);
        Assert.Contains("Data i czas wystawienia dokumentu: 2026-11-24T13:50:00+01:00", html);
        Assert.Contains("UPO<sub>(7)</sub>", html);
        Assert.Contains("JPK_V7M (3)", html); // elementy spoza układu MF — pod formularzem, nic nie ginie
        Assert.Contains("NowePole:</td><td>a&lt;b", html); // treść z pliku zawsze kodowana
        Assert.Contains("UPO_abc123.xml", html);

        Assert.Contains("NIEZGODNY", JpkUpoHtml.Render(xml, SHA256.HashData(Encoding.UTF8.GetBytes("<inny/>"))));
        Assert.Null(JpkUpoHtml.Render("<a>bez potwierdzenia</a>"));
        Assert.Null(JpkUpoHtml.Render("<!DOCTYPE a [<!ENTITY x 'y'>]><a>&x;</a>"));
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
        // Stabilizacja 2: 400 odrzuca zapytanie o ten numer (pozostałe deklaracje sprawdzamy dalej), nie oznacza niedostępnej bramki.
        Assert.Contains("HTTP 400: Żądanie jest nieprawidłowe", (await Assert.ThrowsAsync<JpkGatewayRejectedException>(() => failing.Status(JpkGatewayEnvironments.Production, "abc", default))).Message);
    }

    // ADR-076: odpowiedź InitUploadSigned w układzie ze specyfikacji 5.8.0 (rozdz. 2.2.1), dane fikcyjne.
    internal const string Session = """
        {"ReferenceNumber":"a1b2c3d4e5","TimeoutInSec":900,"RequestToUploadFileList":[
          {"BlobName":"blob-1","FileName":"jpk.zip.001.aes","Url":"https://taxdocumentstorage09tst.blob.core.windows.net/jpk/blob-1?sig=x",
           "Method":"PUT","HeaderList":[{"Key":"Content-MD5","Value":"kAFQmDzST7DWlj99KOF/cg=="},{"Key":"x-ms-blob-type","Value":"BlockBlob"},{"Key":"Host","Value":"inny"}]}]}
        """;

    [Fact]
    public async Task Upload_UsesDocumentedAddresses_AndOnlyTheGatewayStorage()
    {
        var requests = new List<HttpRequestMessage>();
        var bodies = new List<byte[]>();
        var headers = new List<(string? ContentType, byte[]? Md5, string? BlobType, string? Host)>();
        HttpResponseMessage Reply(HttpRequestMessage request)
        {
            requests.Add(request);
            bodies.Add(request.Content?.ReadAsByteArrayAsync().Result ?? []);
            headers.Add((request.Content?.Headers.ContentType?.MediaType, request.Content?.Headers.ContentMD5,
                request.Headers.TryGetValues("x-ms-blob-type", out var type) ? type.Single() : null, request.Headers.Host));
            return request.RequestUri!.AbsolutePath switch
            {
                "/api/Storage/InitUploadSigned" => new(HttpStatusCode.OK) { Content = new StringContent(Session, Encoding.UTF8, "application/json") },
                "/api/Storage/FinishUpload" => new(HttpStatusCode.OK),
                _ => new(HttpStatusCode.Created)
            };
        }
        var client = new JpkGatewayClient(new ProductionRegistryTests.Factory(Reply));
        var metadata = Encoding.UTF8.GetBytes("<InitUpload/>");
        var session = await client.InitUploadSigned(JpkGatewayEnvironments.Test, metadata, true, default);
        Assert.Equal(new Uri("https://test-e-dokumenty.mf.gov.pl/api/Storage/InitUploadSigned?enableValidateQualifiedSignature=true"), requests[0].RequestUri);
        Assert.Equal(metadata, bodies[0]); // bajt w bajt — podpis obejmuje plik
        Assert.Equal("application/xml", headers[0].ContentType);
        Assert.Equal(("a1b2c3d4e5", 900), (session.ReferenceNumber, session.TimeoutInSec));
        var target = Assert.Single(session.Files);
        Assert.Equal(("blob-1", "jpk.zip.001.aes", "PUT"), (target.BlobName, target.FileName, target.Method));
        await client.InitUploadSigned(JpkGatewayEnvironments.Production, metadata, true, default);
        Assert.Equal(new Uri("https://e-dokumenty.mf.gov.pl/api/Storage/InitUploadSigned"), requests[1].RequestUri); // parametr tylko na TEST

        await client.PutBlob(JpkGatewayEnvironments.Test, target, [1, 2, 3], "kAFQmDzST7DWlj99KOF/cg==", default);
        Assert.Equal(HttpMethod.Put, requests[2].Method);
        Assert.Equal(new Uri(target.Url), requests[2].RequestUri);
        Assert.Equal(("BlockBlob", "kAFQmDzST7DWlj99KOF/cg=="), (headers[2].BlobType, Convert.ToBase64String(headers[2].Md5!)));
        Assert.NotEqual("inny", headers[2].Host); // nagłówki spoza Content-MD5 i x-ms-* pomijane
        // Skrót MD5 inny niż w paczce, adres spoza magazynu MF albo magazyn produkcyjny na TEST — bez wysyłki.
        await Assert.ThrowsAsync<JpkGatewayRejectedException>(() => client.PutBlob(JpkGatewayEnvironments.Test, target, [1], "AAAAAAAAAAAAAAAAAAAAAA==", default));
        await Assert.ThrowsAsync<JpkGatewayRejectedException>(() => client.PutBlob(JpkGatewayEnvironments.Test, target with { Url = "https://example.com/blob-1?sig=x" }, [1], "kAFQmDzST7DWlj99KOF/cg==", default));
        await Assert.ThrowsAsync<JpkGatewayRejectedException>(() => client.PutBlob(JpkGatewayEnvironments.Production, target, [1], "kAFQmDzST7DWlj99KOF/cg==", default));
        Assert.Equal(3, requests.Count);

        await client.FinishUpload(JpkGatewayEnvironments.Test, "a1b2c3d4e5", ["blob-1"], default);
        Assert.Equal(new Uri("https://test-e-dokumenty.mf.gov.pl/api/Storage/FinishUpload"), requests[3].RequestUri);
        Assert.Equal("""{"ReferenceNumber":"a1b2c3d4e5","AzureBlobNameList":["blob-1"]}""", Encoding.UTF8.GetString(bodies[3]));
    }

    [Fact]
    public async Task Upload_Rejection_CarriesTheGatewayCode_OtherErrorsAreTransient()
    {
        var rejected = new JpkGatewayClient(new ProductionRegistryTests.Factory(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        { Content = new StringContent("""{"Message":"Błąd weryfikacji podpisu","Code":130,"Errors":["Podpis nieważny"]}""") }));
        var error = await Assert.ThrowsAsync<JpkGatewayRejectedException>(() => rejected.InitUploadSigned(JpkGatewayEnvironments.Test, [1], false, default));
        Assert.Equal(130, error.Code);
        Assert.Contains("Błąd weryfikacji podpisu Podpis nieważny", error.Message);
        var down = new JpkGatewayClient(new ProductionRegistryTests.Factory(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        await Assert.ThrowsAsync<JpkGatewayException>(() => down.InitUploadSigned(JpkGatewayEnvironments.Test, [1], false, default));
        await Assert.ThrowsAsync<JpkGatewayException>(() => down.FinishUpload(JpkGatewayEnvironments.Test, "abc", ["b"], default));
    }

    [Theory]
    [InlineData("https://taxdocumentstorage09tst.blob.core.windows.net/c/b?sig=x", true, true)]
    [InlineData("https://taxdocumentstorage09.blob.core.windows.net/c/b?sig=x", false, true)]
    [InlineData("https://taxdocumentstorage09.blob.core.windows.net/c/b?sig=x", true, false)]
    [InlineData("https://taxdocumentstorage09tst.blob.core.windows.net/c/b?sig=x", false, false)]
    [InlineData("http://taxdocumentstorage09.blob.core.windows.net/c/b?sig=x", false, false)]
    [InlineData("https://taxdocumentstorage09.blob.core.windows.net/c/b", false, false)]
    [InlineData("https://taxdocumentstorage09.blob.core.windows.net:8443/c/b?sig=x", false, false)]
    [InlineData("https://taxdocumentstorageXX.blob.core.windows.net/c/b?sig=x", false, false)]
    [InlineData("https://evil.com/taxdocumentstorage09.blob.core.windows.net?sig=x", false, false)]
    public void StorageUrl_OnlyTheGatewayStorageOfTheEnvironment(string url, bool test, bool expected) =>
        Assert.Equal(expected, JpkUploadRules.IsStorageUrl(url, test));

    [Fact]
    public void Session_RequiresReferenceAndFiles_StatusCodesFromSpecification()
    {
        using var ok = System.Text.Json.JsonDocument.Parse(Session);
        Assert.NotNull(JpkGatewayClient.ParseSession(ok.RootElement));
        using var noReference = System.Text.Json.JsonDocument.Parse("""{"RequestToUploadFileList":[]}""");
        Assert.Null(JpkGatewayClient.ParseSession(noReference.RootElement));
        using var noUrl = System.Text.Json.JsonDocument.Parse("""{"ReferenceNumber":"a","RequestToUploadFileList":[{"BlobName":"b"}]}""");
        Assert.Null(JpkGatewayClient.ParseSession(noUrl.RootElement));
        // 100/101 — sesja otwarta (plik nie dotarł); od 120 — dotarł; 300 — nieznany numer.
        Assert.False(JpkUploadRules.IsDelivered(100));
        Assert.False(JpkUploadRules.IsDelivered(101));
        Assert.True(JpkUploadRules.IsDelivered(120));
        Assert.True(JpkUploadRules.IsDelivered(200));
        Assert.False(JpkUploadRules.IsDelivered(300));
        Assert.True(JpkUploadRules.IsDelivered(401));
    }

    // Przegląd 98c977d, R11: porównywalny jest tylko skrót SHA-256; dawny albo uszkodzony zapis nie jest „innym plikiem”.
    [Fact]
    public void UpoHash_OnlySha256IsComparable()
    {
        byte[] file = [1, 2, 3];
        var upo = JpkUpoReader.Read(Upo("ref1", file))!;
        Assert.Equal(SHA256.HashData(file), JpkUpoReader.HashOf(upo));
        Assert.Null(JpkUpoReader.HashOf(upo with { DocumentHash = "AAAA" }));
        Assert.Null(JpkUpoReader.HashOf(upo with { DocumentHash = "nie base64" }));
        Assert.False(JpkUpoReader.Matches(upo with { DocumentHash = null }, SHA256.HashData(file)));
    }
}
