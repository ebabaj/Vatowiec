using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;

namespace Vatowiec.Tests;

// ADR-055: pobieranie z KSeF — logika okien, szyfrowanie tokenu, klient na atrapie serwera MF (dane fikcyjne).
public sealed class KsefTests
{
    public const string CompanyNip = "4444444444";
    private static readonly DateTimeOffset Now = new(2099, 5, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Start_UsesCheckpointOrMidnightInPolandOfDownloadFrom()
    {
        var checkpoint = new DateTimeOffset(2099, 3, 1, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(checkpoint, KsefSync.Start(checkpoint, new DateOnly(2099, 1, 1)));
        Assert.Equal(new DateTimeOffset(2026, 1, 31, 23, 0, 0, TimeSpan.Zero), KsefSync.Start(null, null)); // 1 lutego 2026, CET
        Assert.Equal(new DateTimeOffset(2099, 6, 30, 22, 0, 0, TimeSpan.Zero), KsefSync.Start(null, new DateOnly(2099, 7, 1))); // CEST
    }

    [Fact]
    public void WindowEnd_LimitsBacklogTo100Days()
    {
        Assert.Null(KsefSync.WindowEnd(Now.AddDays(-10), Now));
        Assert.Equal(Now.AddDays(-200) + KsefSync.MaxWindow, KsefSync.WindowEnd(Now.AddDays(-200), Now));
    }

    [Fact]
    public void Next_FollowsTruncationHighWaterMarkAndWindowEnd()
    {
        var from = Now.AddDays(-1);
        var last = Now.AddHours(-5);
        var hwm = Now.AddMinutes(-3);
        Assert.Equal((last, true), KsefSync.Next(from, null, Package(true, last, hwm)));
        Assert.Equal((hwm, false), KsefSync.Next(from, null, Package(false, null, hwm)));
        var to = from.AddHours(2);
        Assert.Equal((to, true), KsefSync.Next(from, to, Package(false, null, hwm))); // okno skończone przed HWM — dalej
        Assert.Equal((hwm, false), KsefSync.Next(from, Now, Package(false, null, hwm))); // HWM przed końcem okna — koniec
        Assert.Equal((from, false), KsefSync.Next(from, null, Package(false, null, null)));
    }

    [Fact]
    public void ToInvoice_MapsMetadataAndKeepsOriginalBytes()
    {
        var content = "<Faktura>ą</Faktura>"u8.ToArray();
        var invoice = KsefSync.ToInvoice(Metadata("5555555555-20990105-0123456789AB-01", "FV 1/2099"), KsefRoles.Seller, content, 7);
        Assert.Same(content, invoice.Content);
        Assert.Equal(("FV 1/2099", "Vat", "FA (3)", new DateOnly(2099, 1, 5)), (invoice.InvoiceNumber, invoice.InvoiceType, invoice.FormCode, invoice.IssueDate));
        Assert.Equal((CompanyNip, "Nip", "1111111111", 100.12m, 23.03m, 123.15m, "PLN"),
            (invoice.SellerNip, invoice.BuyerIdType, invoice.BuyerId, invoice.NetAmount, invoice.VatAmount, invoice.GrossAmount, invoice.Currency));
        Assert.Equal(new DateTimeOffset(2099, 1, 6, 10, 0, 0, TimeSpan.Zero), invoice.AcquisitionAtUtc);
        Assert.Equal(7, invoice.DownloadId);
    }

    // §13: 17–22 grudnia 2026 metadane paczki miały datę trwałego zapisu zamiast daty wystawienia — rozstrzyga P_1 z faktury.
    [Fact]
    public void ToInvoice_TakesIssueDateFromInvoiceAndChecksHash()
    {
        var content = KsefApiSqlTests.Fa("1111111111", "Dostawca fikcyjny", CompanyNip, "Firma fikcyjna", "FV 1/2099", "2099-01-02", "VAT", null);
        var metadata = Metadata("5555555555-20990105-0123456789AB-01", "FV 1/2099");
        Assert.Equal(new DateOnly(2099, 1, 2), KsefSync.ToInvoice(metadata, KsefRoles.Buyer, content, 1).IssueDate);
        Assert.Equal(new DateOnly(2099, 1, 5), KsefSync.ToInvoice(metadata, KsefRoles.Buyer, "uszkodzony"u8.ToArray(), 1).IssueDate);

        Assert.False(KsefSync.ToInvoice(metadata, KsefRoles.Buyer, content, 1).HashMatches);
        Assert.True(KsefSync.ToInvoice(metadata with { InvoiceHash = Convert.ToBase64String(SHA256.HashData(content)) }, KsefRoles.Buyer, content, 1).HashMatches);
        Assert.Null(KsefSync.ToInvoice(metadata with { InvoiceHash = null }, KsefRoles.Buyer, content, 1).HashMatches);
    }

    [Theory]
    [InlineData("PL 444-444-44-44", CompanyNip)]
    [InlineData("444444444", null)]
    [InlineData(null, null)]
    public void Nip_KeepsOnlyTenDigits(string? value, string? expected) => Assert.Equal(expected, KsefSync.Nip(value));

    [Fact]
    public void TokenSeal_OnlyOperationsKeyOpensTokenAndKeyChangeIsDetected()
    {
        var directory = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        try
        {
            var store = Store(directory);
            var key = new ServiceKey { PublicKey = store.PublicKey, KeyId = KsefTokenSeal.KeyId(store.PublicKey) };
            var sealedToken = KsefTokenSeal.Seal(key, "  token-fikcyjny-ksef  ");
            Assert.DoesNotContain("token-fikcyjny", Encoding.UTF8.GetString(sealedToken));
            Assert.Equal("token-fikcyjny-ksef", store.Unseal(sealedToken));
            Assert.Equal(store.PublicKey, Store(directory).PublicKey); // klucz trwały między uruchomieniami
            var other = Store(Path.Combine(directory, "inny"));
            Assert.Equal("ksef_token_key", Assert.Throws<KsefException>(() => other.Unseal(sealedToken)).Code);
            Assert.Equal("ksef_token_format", Assert.Throws<KsefException>(() => store.Unseal([1, 2, 3])).Code);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Client_LogsInWithEncryptedTokenAndReadsTwoPartEncryptedPackage()
    {
        var mf = new FakeKsef();
        mf.Invoices.Add((Metadata("5555555555-20990105-0123456789AB-01", "FV 1/2099"), "<Faktura>1</Faktura>"u8.ToArray()));
        mf.Invoices.Add((Metadata("5555555555-20990105-0123456789AB-02", "FV 2/2099"), "<Faktura>2</Faktura>"u8.ToArray()));
        mf.Hwm = Now.AddMinutes(-5);
        await using var provider = Services(mf);
        var client = provider.GetRequiredService<IKsefClient>();

        var session = await client.Authenticate(KsefEnvironments.Test, CompanyNip, " token-fikcyjny ", default);
        Assert.Equal("access-jwt", session.AccessToken);
        Assert.Equal($"token-fikcyjny|{FakeKsef.TimestampMs}", mf.DecryptedToken);
        Assert.Equal(CompanyNip, (string?)mf.AuthRequest!["contextIdentifier"]!["value"]);
        Assert.All(mf.Requests.Where(x => x.Host == "api-test.ksef.mf.gov.pl"), x => Assert.StartsWith("/v2/", x.AbsolutePath));

        var package = await client.Export(session, KsefRoles.Buyer, Now.AddDays(-3), null, default);
        Assert.NotNull(package);
        Assert.Equal(["FV 1/2099", "FV 2/2099"], package.Invoices.Select(x => x.Metadata.InvoiceNumber));
        Assert.Equal("<Faktura>2</Faktura>", Encoding.UTF8.GetString(package.Invoices[1].Content));
        Assert.Equal(mf.Hwm, package.PermanentStorageHwmDate);
        var filters = mf.ExportRequest!["filters"]!;
        Assert.Equal("Subject2", (string?)filters["subjectType"]);
        Assert.Equal("PermanentStorage", (string?)filters["dateRange"]!["dateType"]);
        Assert.True((bool?)filters["dateRange"]!["restrictToPermanentStorageHwmDate"]);
        Assert.Null(filters["dateRange"]!["to"]);
        Assert.Equal("Bearer access-jwt", mf.ExportAuthorization);
        Assert.Null(mf.PartAuthorization); // część paczki bez biletu dostępu
    }

    // ADR-099 §4: faktura idzie zaszyfrowana kluczem sesji, ze skrótem pliku jawnego i zaszyfrowanego; stan i UPO czytane po numerach referencyjnych.
    [Fact]
    public async Task Client_SendsEncryptedInvoiceInSessionAndReadsStateAndUpo()
    {
        List<(string Method, string Path, string Body)> calls = [];
        var state = """{"referenceNumber":"INV-1","invoiceHash":"HASH","status":{"code":440,"description":"Duplikat faktury","details":["Numer fikcyjny"],"extensions":{"originalKsefNumber":"KSEF-0"}}}""";
        var mf = new FakeKsef();
        mf.Override = path => path switch
        {
            "/v2/sessions/online" => Answer("""{"referenceNumber":"SES-1","validUntil":"2099-01-01T12:00:00Z"}"""),
            "/v2/sessions/online/SES-1/invoices" => Answer("""{"referenceNumber":"INV-1"}"""),
            "/v2/sessions/online/SES-1/close" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/v2/sessions/SES-1/invoices/INV-1" => Answer(state),
            "/v2/sessions/SES-1/invoices" => Answer($$"""{"invoices":[{{state}}]}"""),
            "/v2/sessions/SES-1/invoices/INV-1/upo" => Answer("<UPO/>"),
            "/v2/invoices/query/metadata" => Answer("""{"invoices":[{"ksefNumber":"KSEF-7","invoiceHash":"HASH","acquisitionDate":"2099-01-01T10:00:00+01:00"}],"hasMore":false}"""),
            _ => null
        };
        mf.Seen = (method, path, body) => calls.Add((method, path, body));
        await using var provider = Services(mf);
        var client = provider.GetRequiredService<IKsefSendingClient>();
        var session = new KsefSession(KsefEnvironments.Test, "access-jwt");
        var sending = await client.OpenSession(session, default);
        var invoice = "<Faktura>ą fikcyjna</Faktura>"u8.ToArray();
        Assert.Equal("INV-1", await client.SendInvoice(session, sending, invoice, default));
        var opened = JsonNode.Parse(calls.Single(x => x.Path.EndsWith("/online")).Body)!;
        Assert.Equal(("FA (3)", "1-0E", "FA"), ((string)opened["formCode"]!["systemCode"]!, (string)opened["formCode"]!["schemaVersion"]!, (string)opened["formCode"]!["value"]!));
        var body = JsonNode.Parse(calls.Single(x => x.Path.EndsWith("/online/SES-1/invoices")).Body)!;
        var encrypted = Convert.FromBase64String((string)body["encryptedInvoiceContent"]!);
        using var aes = Aes.Create();
        aes.Key = mf.Decrypt((string)opened["encryption"]!["encryptedSymmetricKey"]!);
        Assert.Equal(invoice, aes.DecryptCbc(encrypted, Convert.FromBase64String((string)opened["encryption"]!["initializationVector"]!), PaddingMode.PKCS7));
        Assert.Equal((KsefSending.Hash(invoice), invoice.Length, KsefSending.Hash(encrypted), encrypted.Length, false), ((string)body["invoiceHash"]!, (int)body["invoiceSize"]!,
            (string)body["encryptedInvoiceHash"]!, (int)body["encryptedInvoiceSize"]!, (bool)body["offlineMode"]!));
        await client.CloseSession(session, "SES-1", default);
        Assert.Equal("POST", calls[^1].Method);

        var read = await client.InvoiceState(session, "SES-1", "INV-1", default);
        Assert.Equal((440, "KSEF-0", null), (read.Code, read.OriginalKsefNumber, read.KsefNumber));
        Assert.Contains("Duplikat faktury", read.Text);
        Assert.Equal("INV-1", (await client.FindInSession(session, "SES-1", "HASH", default))!.Reference);
        Assert.Null(await client.FindInSession(session, "SES-1", "INNY", default));
        var found = Assert.Single(await client.FindSales(session, "FV 1/2099", Now, default));
        Assert.Equal(("KSEF-7", "HASH"), (found.KsefNumber, found.Hash));
        Assert.Contains("\"Subject1\"", calls[^1].Body); Assert.Contains("FV 1/2099", calls[^1].Body);
        Assert.Equal("<UPO/>", Encoding.UTF8.GetString(await client.Upo(session, "SES-1", "INV-1", default)));

        // Odmowa przed przyjęciem pliku i awaria KSeF to różne wyniki: po awarii nie wiadomo, czy plik dotarł.
        mf.Override = path => path.EndsWith("/invoices") ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : null;
        Assert.True((await Assert.ThrowsAsync<KsefException>(() => client.SendInvoice(session, sending, invoice, default))).Retryable);

        static HttpResponseMessage Answer(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task Client_ReportsNoDataAboveHighWaterMarkAndReadableErrors()
    {
        var mf = new FakeKsef { ExportStatus = 420 };
        await using var provider = Services(mf);
        var client = provider.GetRequiredService<IKsefClient>();
        var session = await client.Authenticate(KsefEnvironments.Test, CompanyNip, "token-fikcyjny", default);
        Assert.Null(await client.Export(session, KsefRoles.Seller, Now, null, default));

        mf.AuthStatus = 450;
        var error = await Assert.ThrowsAsync<KsefException>(() => client.Authenticate(KsefEnvironments.Test, CompanyNip, "token-fikcyjny", default));
        Assert.Equal("ksef_auth_450", error.Code);
        Assert.Contains("Token poza okresem ważności", error.Message);
        Assert.DoesNotContain("token-fikcyjny", error.Message);
    }

    [Fact]
    public void Failure_ReadsKsefExceptionCode()
    {
        var error = KsefClient.Failure(HttpStatusCode.BadRequest,
            """{"exception":{"exceptionDetailList":[{"exceptionCode":21183,"exceptionDescription":"Data od późniejsza niż HWM."}]}}""");
        Assert.Equal("ksef_21183", error.Code);
        Assert.Contains("21183", error.Message);
        Assert.True(KsefClient.Failure(HttpStatusCode.ServiceUnavailable, "").Retryable);
    }

    [Fact]
    public void Fa3_ReadsPartiesLinesFooterPaymentAndCorrection()
    {
        var fa = KsefFa.Parse(KsefApiSqlTests.Fa("1111111111", "Dostawca fikcyjny", CompanyNip, "Firma fikcyjna", "KOR 1/2099", "2099-01-06", "KOR", "4444444444-20990107-0123456789AB-03"));
        Assert.Equal(("KOR", "KOR 1/2099", new DateOnly(2099, 1, 6), "Warszawa", "PLN", 123m), (fa.Kind, fa.Number, fa.IssueDate!.Value, fa.IssuePlace, fa.Currency, fa.Total!.Value));
        Assert.Equal(("Dostawca fikcyjny", "1111111111", 0, "ul. Testowa 1", "00-001", "Warszawa", "PL"),
            (fa.Seller.Name, fa.Seller.TaxId, fa.Seller.IdKind, fa.Seller.Street, fa.Seller.PostalCode, fa.Seller.City, fa.Seller.Country));
        Assert.Equal((CompanyNip, "00-002", "Kraków"), (fa.Buyer.TaxId, fa.Buyer.PostalCode, fa.Buyer.City));
        var line = Assert.Single(fa.Lines);
        Assert.Equal((1, "Usługa testowa", "szt.", 2m, 50m, 100m, "23", "GTU_12"), (line.Index, line.Name, line.Unit, line.Quantity!.Value, line.UnitNet!.Value, line.Net!.Value, line.Rate, line.Gtu));
        Assert.Equal((100m, 23m, 123m), (fa.Amounts["P_13_1"], fa.Amounts["P_14_1"], fa.Amounts["P_15"]));
        Assert.Contains("P_18A", fa.Annotations);
        Assert.DoesNotContain("P_16", fa.Annotations); // 2 = nie
        Assert.Equal((new DateOnly(2099, 1, 20), "6", false, "73111111111111111111111111"), (Assert.Single(fa.Due).Date!.Value, fa.PaymentForm!.Code, fa.Paid, fa.BankAccount));
        Assert.Equal(("FV 0/2099", "4444444444-20990107-0123456789AB-03", "Rabat"), (Assert.Single(fa.Correction.Invoices).Number, fa.Correction.Invoices[0].KsefNumber, fa.Correction.Reason));
        Assert.Equal(("Zamówienie", "ZAM/7"), Assert.Single(fa.Descriptions));
        Assert.Equal("Kapitał zakładowy fikcyjny", fa.Footer);
        Assert.Equal(("FKZ", "FS", "FUZ"), (KsefFa.KindSymbol("KOR", true), KsefFa.KindSymbol("VAT", false), KsefFa.KindSymbol("UPR", true)));
    }

    [Fact]
    public void Fa3_RejectsDtdAndOtherDocuments()
    {
        Assert.Throws<System.Xml.XmlException>(() => KsefFa.Parse("<!DOCTYPE x [<!ENTITY a 'b'>]><Faktura/>"u8.ToArray()));
        Assert.Throws<System.Xml.XmlException>(() => KsefFa.Parse("<Inny/>"u8.ToArray()));
    }

    internal static KsefMetadata Metadata(string number, string invoiceNumber) => new(number, invoiceNumber, "2099-01-05",
        new DateTimeOffset(2099, 1, 6, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2099, 1, 6, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2099, 1, 6, 10, 5, 0, TimeSpan.Zero), new(CompanyNip, "Sprzedawca fikcyjny"),
        new(new("Nip", "1111111111"), "Nabywca fikcyjny"), 100.123m, 123.149m, 23.03m, "PLN", "Vat", new("FA (3)", "1-0E", "FA"), false, false,
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(number))));

    private static KsefPackageResult Package(bool truncated, DateTimeOffset? last, DateTimeOffset? hwm) => new([], truncated, last, hwm);

    internal static KsefTokenKeyStore Store(string directory) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ksef:KeyDirectory"] = directory }).Build(),
        new TestHost());

    internal static ServiceProvider Services(FakeKsef mf)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddKsef();
        services.AddHttpClient(KsefClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => mf);
        return services.BuildServiceProvider();
    }

    private sealed class TestHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Vatowiec.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    // Atrapa API KSeF 2.0 według OpenAPI MF: własny certyfikat, szyfrowanie jak w dokumentacji.
    internal sealed class FakeKsef : HttpMessageHandler
    {
        public const long TimestampMs = 4_070_908_800_000;
        private readonly RSA rsa = RSA.Create(2048);
        private readonly byte[] certificate;
        private int statusCalls;
        public List<(KsefMetadata, byte[])> Invoices { get; } = [];
        public List<Uri> Requests { get; } = [];
        public DateTimeOffset? Hwm { get; set; }
        public int ExportStatus { get; set; } = 200;
        public int AuthStatus { get; set; } = 200;
        public string? DecryptedToken { get; private set; }
        public JsonNode? AuthRequest { get; private set; }
        public string? SignedLogin { get; private set; }
        public string? SignedLoginType { get; private set; }
        private HttpResponseMessage SignedInit(HttpRequestMessage request, string body)
        {
            (SignedLogin, SignedLoginType) = (body, request.Content?.Headers.ContentType?.MediaType);
            return Json(new JsonObject { ["referenceNumber"] = "AU-1", ["authenticationToken"] = new JsonObject { ["token"] = "auth-jwt" } });
        }
        public JsonNode? ExportRequest { get; private set; }
        public string? ExportAuthorization { get; private set; }
        public string? PartAuthorization { get; private set; } = "not-called";
        // Stabilizacja 2: wstrzykiwanie błędów — podmiana odpowiedzi dla ścieżki i treść „ZIP” przed zaszyfrowaniem.
        public Func<string, HttpResponseMessage?>? Override { get; set; }
        public Action<string, string, string>? Seen { get; set; }
        public byte[] Decrypt(string value) => rsa.Decrypt(Convert.FromBase64String(value), RSAEncryptionPadding.OaepSHA256);
        public byte[]? PlainOverride { get; set; }
        public byte[]? PartOverride { get; set; }
        private byte[] parts1 = [], parts2 = [];

        public FakeKsef()
        {
            var request = new CertificateRequest("CN=KSeF test fikcyjny", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30)).Export(X509ContentType.Cert);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = uri.AbsolutePath;
            Seen?.Invoke(request.Method.Method, path, body);
            if (Override?.Invoke(path) is { } replaced) return replaced;
            if (uri.Host == "parts.ksef.test")
            {
                PartAuthorization = request.Headers.Authorization?.ToString();
                if (PartOverride is { } broken) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(broken) };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(path.EndsWith("p1") ? parts1 : parts2) };
            }
            return path switch
            {
                "/v2/security/public-key-certificates" => Json(new JsonArray(Cert("KsefTokenEncryption"), Cert("SymmetricKeyEncryption"))),
                "/v2/auth/challenge" => Json(new JsonObject { ["challenge"] = "20990101-CR-FIKCYJNY", ["timestamp"] = "2099-01-01T00:00:00Z", ["timestampMs"] = TimestampMs, ["clientIp"] = "127.0.0.1" }),
                "/v2/auth/ksef-token" => AuthInit(body),
                "/v2/auth/xades-signature" => SignedInit(request, body),
                "/v2/auth/rev2/AU-1" => Json(new JsonObject { ["status"] = new JsonObject { ["code"] = statusCalls++ == 0 && AuthStatus == 200 ? 100 : AuthStatus, ["description"] = AuthStatus == 450 ? "Token poza okresem ważności" : "OK" } }),
                "/v2/auth/token/redeem" => Json(new JsonObject { ["accessToken"] = new JsonObject { ["token"] = "access-jwt", ["validUntil"] = "2099-01-01T01:00:00Z" }, ["refreshToken"] = new JsonObject { ["token"] = "refresh-jwt", ["validUntil"] = "2099-01-08T00:00:00Z" } }),
                "/v2/invoices/exports" => ExportInit(body, request),
                "/v2/invoices/exports/EX-1" => Json(new JsonObject
                {
                    ["status"] = new JsonObject { ["code"] = ExportStatus, ["description"] = "Eksport" },
                    ["package"] = ExportStatus != 200 ? null : new JsonObject
                    {
                        ["invoiceCount"] = Invoices.Count,
                        ["size"] = 1,
                        ["isTruncated"] = false,
                        ["compressionType"] = "Zip",
                        ["permanentStorageHwmDate"] = Hwm?.ToString("O"),
                        ["parts"] = new JsonArray(Part(2, "p2"), Part(1, "p1"))
                    }
                }),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }

        private HttpResponseMessage AuthInit(string body)
        {
            AuthRequest = JsonNode.Parse(body);
            DecryptedToken = Encoding.UTF8.GetString(rsa.Decrypt(Convert.FromBase64String((string)AuthRequest!["encryptedToken"]!), RSAEncryptionPadding.OaepSHA256));
            statusCalls = 0;
            return Json(new JsonObject { ["referenceNumber"] = "AU-1", ["authenticationToken"] = new JsonObject { ["token"] = "auth-jwt", ["validUntil"] = "2099-01-01T00:10:00Z" } }, HttpStatusCode.Accepted);
        }

        private HttpResponseMessage ExportInit(string body, HttpRequestMessage request)
        {
            ExportRequest = JsonNode.Parse(body);
            ExportAuthorization = request.Headers.Authorization?.ToString();
            var key = rsa.Decrypt(Convert.FromBase64String((string)ExportRequest!["encryption"]!["encryptedSymmetricKey"]!), RSAEncryptionPadding.OaepSHA256);
            var iv = Convert.FromBase64String((string)ExportRequest["encryption"]!["initializationVector"]!);
            using var zip = new MemoryStream();
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
            {
                foreach (var (m, xml) in Invoices)
                    using (var entry = archive.CreateEntry(m.KsefNumber + ".xml").Open()) entry.Write(xml);
                using var meta = archive.CreateEntry("_metadata.json").Open();
                JsonSerializer.Serialize(meta, new KsefMetadataFile([.. Invoices.Select(x => x.Item1)]), KsefSync.Json);
            }
            var plain = PlainOverride ?? zip.ToArray();
            var half = plain.Length / 2;
            using var aes = Aes.Create();
            aes.Key = key;
            parts1 = aes.EncryptCbc(plain[..half], iv, PaddingMode.PKCS7);
            parts2 = aes.EncryptCbc(plain[half..], iv, PaddingMode.PKCS7);
            return Json(new JsonObject { ["referenceNumber"] = "EX-1" }, HttpStatusCode.Created);
        }

        private static JsonObject Part(int ordinal, string name) => new()
        {
            ["ordinalNumber"] = ordinal,
            ["partName"] = name,
            ["method"] = "GET",
            ["url"] = $"https://parts.ksef.test/{name}",
            ["partSize"] = 1,
            ["partHash"] = "x",
            ["encryptedPartSize"] = 1,
            ["encryptedPartHash"] = "x",
            ["expirationDate"] = "2099-01-02T00:00:00Z"
        };

        private JsonObject Cert(string usage) => new()
        {
            ["certificate"] = Convert.ToBase64String(certificate),
            ["certificateId"] = "id",
            ["publicKeyId"] = "pk",
            ["validFrom"] = DateTimeOffset.UtcNow.AddDays(-1).ToString("O"),
            ["validTo"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["usage"] = new JsonArray(usage)
        };

        private static HttpResponseMessage Json(JsonNode node, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    [Fact]
    public void Stability_KsefTimestampRequiresOffset()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<KsefMetadata>(
            """{"acquisitionDate":"2026-12-31T23:15:00"}""", KsefSync.Json));
        var parsed = JsonSerializer.Deserialize<KsefMetadata>("""{"acquisitionDate":"2026-12-31T23:15:00Z"}""", KsefSync.Json)!;
        Assert.Equal(new DateOnly(2027, 1, 1), Vatowiec.SharedContracts.PolishTime.Date(parsed.AcquisitionDate!.Value));
    }
}
