using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-055: klient API KSeF 2.0 — logowanie i eksport paczek faktur; wysyłka faktur (ADR-099) w KsefClient.Sending.cs.
// Źródła: dokumentacja MF CIRFMF/ksef-docs (uwierzytelnianie.md, pobieranie-faktur/*, limity/limity-api.md)
// i OpenAPI środowisk TEST/DEMO/PROD. Stałe adresy, bez adresu podawanego przez klienta.
public sealed class KsefException(string code, string message, bool retryable = false) : Exception(message)
{
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
}

public sealed record KsefSession(string Environment, string AccessToken);

public interface IKsefClient
{
    Task<KsefSession> Authenticate(string environment, string nip, string token, CancellationToken ct);
    // ADR-099: logowanie certyfikatem KSeF (dokument AuthTokenRequest z podpisem XAdES).
    Task<KsefSession> Authenticate(string environment, string nip, X509Certificate2 certificate, CancellationToken ct);
    // null = brak nowych faktur powyżej punktu kontrolnego MF (początek okna późniejszy niż HWM).
    Task<KsefPackageResult?> Export(KsefSession session, string role, DateTimeOffset from, DateTimeOffset? to, CancellationToken ct);
}

public sealed partial class KsefClient(IHttpClientFactory factory, TimeProvider clock) : IKsefClient
{
    public const string HttpClientName = "ksef";
    public static readonly TimeSpan AuthTimeout = TimeSpan.FromMinutes(2), ExportTimeout = TimeSpan.FromMinutes(15);

    public static Uri BaseAddress(string environment) => environment switch
    {
        KsefEnvironments.Production => new("https://api.ksef.mf.gov.pl/v2/"),
        KsefEnvironments.Demo => new("https://api-demo.ksef.mf.gov.pl/v2/"),
        KsefEnvironments.Test => new("https://api-test.ksef.mf.gov.pl/v2/"),
        _ => throw new KsefException("ksef_environment", "Nieznane środowisko KSeF.")
    };

    public async Task<KsefSession> Authenticate(string environment, string nip, string token, CancellationToken ct)
    {
        var http = Http(environment);
        var challenge = await Send<JsonObject>(http, HttpMethod.Post, "auth/challenge", null, null, ct);
        var certificate = await Certificate(http, "KsefTokenEncryption", ct);
        var plain = Encoding.UTF8.GetBytes($"{token.Trim()}|{Required<long>(challenge["timestampMs"], "auth/challenge")}");
        byte[] encrypted;
        using (var rsa = certificate.GetRSAPublicKey() ?? throw new KsefException("ksef_public_key", "Nieprawidłowy klucz publiczny KSeF."))
            encrypted = rsa.Encrypt(plain, RSAEncryptionPadding.OaepSHA256);
        CryptographicOperations.ZeroMemory(plain);
        var init = await Send<JsonObject>(http, HttpMethod.Post, "auth/ksef-token", new
        {
            challenge = Required<string>(challenge["challenge"], "auth/challenge"),
            contextIdentifier = new { type = "Nip", value = nip },
            encryptedToken = Convert.ToBase64String(encrypted)
        }, null, ct);
        return await Finish(http, environment, init, "auth/ksef-token", false, ct);
    }

    public async Task<KsefSession> Authenticate(string environment, string nip, X509Certificate2 certificate, CancellationToken ct)
    {
        var http = Http(environment);
        var challenge = await Send<JsonObject>(http, HttpMethod.Post, "auth/challenge", null, null, ct);
        var document = KsefAuthDocument.Sign(Required<string>(challenge["challenge"], "auth/challenge"), nip, certificate, clock.GetUtcNow());
        var init = await Send<JsonObject>(http, HttpMethod.Post, "auth/xades-signature", document, null, ct);
        return await Finish(http, environment, init, "auth/xades-signature", true, ct);
    }

    private async Task<KsefSession> Finish(HttpClient http, string environment, JsonObject init, string method, bool certificate, CancellationToken ct)
    {
        var reference = Required<string>(init["referenceNumber"], method);
        var authToken = Required<string>(init["authenticationToken"]?["token"], method);
        var deadline = clock.GetUtcNow() + AuthTimeout;
        while (true)
        {
            var state = await Send<JsonObject>(http, HttpMethod.Get, $"auth/rev2/{Uri.EscapeDataString(reference)}", null, authToken, ct);
            var code = (int?)state["status"]?["code"] ?? 500;
            if (code == 200) break;
            if (code != 100) throw AuthFailure(code, state["status"], certificate);
            if (clock.GetUtcNow() > deadline) throw new KsefException("ksef_auth_timeout", "KSeF nie zakończył logowania w oczekiwanym czasie. Spróbujemy przy następnym pobraniu.", true);
            await Task.Delay(TimeSpan.FromSeconds(1), clock, ct);
        }
        var tokens = await Send<JsonObject>(http, HttpMethod.Post, "auth/token/redeem", null, authToken, ct);
        return new KsefSession(environment, Required<string>(tokens["accessToken"]?["token"], "auth/token/redeem"));
    }

    public async Task<KsefPackageResult?> Export(KsefSession session, string role, DateTimeOffset from, DateTimeOffset? to, CancellationToken ct)
    {
        var http = Http(session.Environment);
        var certificate = await Certificate(http, "SymmetricKeyEncryption", ct);
        var key = RandomNumberGenerator.GetBytes(32);
        var iv = RandomNumberGenerator.GetBytes(16);
        try
        {
            byte[] encryptedKey;
            using (var rsa = certificate.GetRSAPublicKey() ?? throw new KsefException("ksef_public_key", "Nieprawidłowy klucz publiczny KSeF."))
                encryptedKey = rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
            var range = new JsonObject
            {
                ["dateType"] = "PermanentStorage",
                ["from"] = Iso(from),
                ["restrictToPermanentStorageHwmDate"] = true
            };
            if (to is { } end) range["to"] = Iso(end);
            JsonObject started;
            try
            {
                started = await Send<JsonObject>(http, HttpMethod.Post, "invoices/exports", new JsonObject
                {
                    ["encryption"] = new JsonObject
                    {
                        ["encryptedSymmetricKey"] = Convert.ToBase64String(encryptedKey),
                        ["initializationVector"] = Convert.ToBase64String(iv)
                    },
                    ["filters"] = new JsonObject { ["subjectType"] = KsefSync.SubjectType(role), ["dateRange"] = range }
                }, session.AccessToken, ct);
            }
            catch (KsefException e) when (e.Code == "ksef_21183") { return null; }
            var reference = Required<string>(started["referenceNumber"], "invoices/exports");
            var deadline = clock.GetUtcNow() + ExportTimeout;
            JsonObject state;
            while (true)
            {
                state = await Send<JsonObject>(http, HttpMethod.Get, $"invoices/exports/{Uri.EscapeDataString(reference)}", null, session.AccessToken, ct);
                var code = (int?)state["status"]?["code"] ?? 500;
                if (code == 200) break;
                if (code == 420) return null; // początek okna późniejszy niż punkt kontrolny MF — brak nowych danych
                if (code != 100) throw new KsefException($"ksef_export_{code}", $"KSeF nie przygotował paczki faktur ({code}: {Description(state["status"])}).", code is 500 or 550);
                if (clock.GetUtcNow() > deadline) throw new KsefException("ksef_export_timeout", "KSeF nie przygotował paczki faktur w oczekiwanym czasie. Spróbujemy przy następnym pobraniu.", true);
                await Task.Delay(TimeSpan.FromSeconds(2), clock, ct);
            }
            var package = state["package"] as JsonObject ?? throw new KsefException("ksef_package", "KSeF nie podał paczki faktur.");
            var archive = new MemoryStream();
            foreach (var part in (package["parts"] as JsonArray ?? []).OfType<JsonObject>().OrderBy(x => (int?)x["ordinalNumber"] ?? 0))
            {
                var encryptedPart = await DownloadPart(part, ct);
                var plainPart = Decrypt(encryptedPart, key, iv);
                await archive.WriteAsync(plainPart, ct);
            }
            archive.Position = 0;
            return new KsefPackageResult(ReadArchive(archive), (bool?)package["isTruncated"] ?? false,
                Date(package["lastPermanentStorageDate"]), Date(package["permanentStorageHwmDate"]));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // ZIP z plikami {numer KSeF}.xml i _metadata.json. Faktura bez pliku XML w paczce jest błędem paczki.
    public static IReadOnlyList<(KsefMetadata, byte[])> ReadArchive(Stream stream)
    {
        if (stream.Length == 0) return [];
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        // Stabilizacja 2: uszkodzone archiwum (InvalidDataException) to błąd paczki z czytelnym kodem, nie awaria usługi.
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                using var content = entry.Open();
                using var copy = new MemoryStream();
                content.CopyTo(copy);
                files[entry.FullName] = copy.ToArray();
            }
        }
        catch (InvalidDataException)
        {
            throw new KsefException("ksef_package_invalid", "Paczka faktur z KSeF jest uszkodzona (nieprawidłowe archiwum ZIP). Spróbujemy przy następnym pobraniu.", true);
        }
        if (!files.TryGetValue("_metadata.json", out var metadata))
            return files.Count == 0 ? [] : throw new KsefException("ksef_package_metadata", "Paczka z KSeF nie zawiera pliku _metadata.json.");
        KsefMetadata[] list;
        try { list = JsonSerializer.Deserialize<KsefMetadataFile>(metadata, KsefSync.Json)?.Invoices ?? []; }
        catch (JsonException) { throw new KsefException("ksef_package_metadata", "Nieprawidłowe metadane paczki KSeF. Daty z godziną wymagają strefy czasowej."); }
        return [.. list.Select(m => (m, files.TryGetValue(m.KsefNumber + ".xml", out var xml) ? xml
            : throw new KsefException("ksef_package_file", $"Paczka z KSeF nie zawiera pliku faktury {m.KsefNumber}.")))];
    }

    public static byte[] Decrypt(byte[] data, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        try { return aes.DecryptCbc(data, iv, PaddingMode.PKCS7); }
        catch (CryptographicException)
        {
            throw new KsefException("ksef_package_decrypt", "Nie odszyfrowano paczki faktur z KSeF (uszkodzona część paczki). Spróbujemy przy następnym pobraniu.", true);
        }
    }

    private async Task<byte[]> DownloadPart(JsonObject part, CancellationToken ct)
    {
        if (!Uri.TryCreate(Required<string>(part["url"], "invoices/exports"), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps) throw new KsefException("ksef_part_url", "KSeF podał nieprawidłowy adres części paczki.");
        using var request = new HttpRequestMessage(new HttpMethod((string?)part["method"] ?? "GET"), url);
        // Adres części jest podpisany; nie wymaga i nie dostaje biletu dostępu (dokumentacja MF).
        using var response = await factory.CreateClient(HttpClientName).SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new KsefException("ksef_part_download", $"Nie pobrano części paczki z KSeF ({(int)response.StatusCode}).", true);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private HttpClient Http(string environment)
    {
        var http = factory.CreateClient(HttpClientName);
        http.BaseAddress = BaseAddress(environment);
        return http;
    }

    private static async Task<X509Certificate2> Certificate(HttpClient http, string usage, CancellationToken ct)
    {
        using var response = await http.GetAsync("security/public-key-certificates", ct);
        if (!response.IsSuccessStatusCode) throw new KsefException("ksef_public_key", $"Nie pobrano klucza publicznego KSeF ({(int)response.StatusCode}).", true);
        var list = await response.Content.ReadFromJsonAsync<JsonArray>(KsefSync.Json, ct) ?? [];
        var now = DateTimeOffset.UtcNow;
        var chosen = list.OfType<JsonObject>()
            .Where(x => (x["usage"] as JsonArray ?? []).Any(u => (string?)u == usage))
            .Where(x => Date(x["validFrom"]) <= now && now <= Date(x["validTo"]))
            .OrderByDescending(x => Date(x["validFrom"]))
            .FirstOrDefault() ?? throw new KsefException("ksef_public_key", "KSeF nie podał ważnego klucza publicznego.", true);
        return X509CertificateLoader.LoadCertificate(Convert.FromBase64String((string)chosen["certificate"]!));
    }

    // Wywołanie z obsługą limitu (429 + Retry-After, do 3 prób) i czytelnym błędem bez sekretów.
    private async Task<T> Send<T>(HttpClient http, HttpMethod method, string path, object? body, string? bearer, CancellationToken ct) where T : JsonNode
    {
        var content = await SendRaw(http, method, path, body, bearer, ct);
        try { return JsonNode.Parse(content) as T ?? throw new JsonException(); }
        catch (JsonException) { throw new KsefException("ksef_response", "KSeF zwrócił nieprawidłową odpowiedź.", true); }
    }

    private async Task<byte[]> SendRaw(HttpClient http, HttpMethod method, string path, object? body, string? bearer, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(path.EndsWith("/upo", StringComparison.Ordinal) ? "application/xml" : "application/json"));
            if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (body is byte[] xml) request.Content = new ByteArrayContent(xml) { Headers = { ContentType = new("application/xml") } };
            else if (body != null) request.Content = JsonContent.Create(body, body.GetType(), options: KsefSync.Json);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 3)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30);
                if (wait > TimeSpan.FromMinutes(5)) throw new KsefException("ksef_rate_limited", "KSeF chwilowo ogranicza liczbę zapytań. Spróbujemy przy następnym pobraniu.", true);
                await Task.Delay(wait, clock, ct);
                continue;
            }
            var content = await response.Content.ReadAsByteArrayAsync(ct);
            return response.IsSuccessStatusCode ? content : throw Failure(response.StatusCode, Encoding.UTF8.GetString(content));
        }
    }

    // Błędy KSeF: { exception: { exceptionDetailList: [ { exceptionCode, exceptionDescription } ] } } albo status.
    public static KsefException Failure(HttpStatusCode status, string body)
    {
        int? code = null; string? description = null;
        try
        {
            var root = JsonNode.Parse(body);
            var detail = root?["exception"]?["exceptionDetailList"]?[0];
            code = (int?)detail?["exceptionCode"] ?? (int?)root?["status"]?["code"];
            description = (string?)detail?["exceptionDescription"] ?? (string?)root?["status"]?["description"] ?? (string?)root?["title"];
        }
        catch (JsonException) { }
        return status switch
        {
            HttpStatusCode.Unauthorized => new("ksef_unauthorized", "KSeF odrzucił logowanie (401). Sprawdź certyfikat albo token KSeF."),
            HttpStatusCode.Forbidden => new("ksef_forbidden", "Certyfikat albo token KSeF nie ma uprawnienia do tej operacji (przeglądanie albo wystawianie faktur). Uprawnienia nadaje się w Aplikacji Podatnika KSeF."),
            HttpStatusCode.TooManyRequests => new("ksef_rate_limited", "KSeF chwilowo ogranicza liczbę zapytań. Spróbujemy przy następnym pobraniu.", true),
            >= HttpStatusCode.InternalServerError => new("ksef_unavailable", $"KSeF jest chwilowo niedostępny ({(int)status}). Spróbujemy przy następnym pobraniu.", true),
            _ => new(code is { } c ? $"ksef_{c}" : $"ksef_http_{(int)status}", $"KSeF odrzucił żądanie ({code?.ToString() ?? ((int)status).ToString()}: {Short(description)}).")
        };
    }

    private static KsefException AuthFailure(int code, JsonNode? status, bool certificate) => code switch
    {
        415 when certificate => new("ksef_auth_415", "Właściciel certyfikatu nie ma w KSeF uprawnień do firmy o tym NIP. Uprawnienia nadaje się w Aplikacji Podatnika KSeF."),
        460 => new("ksef_auth_460", $"KSeF odrzucił certyfikat: {Description(status)} Sprawdź, czy certyfikat jest z wybranego środowiska, nie wygasł i nie został unieważniony."),
        415 => new("ksef_auth_415", "Token KSeF nie ma uprawnień w kontekście NIP firmy."),
        425 => new("ksef_auth_425", "Logowanie do KSeF zostało unieważnione."),
        450 => new("ksef_auth_450", $"KSeF odrzucił token: {Description(status)}. Wygeneruj nowy token i wpisz go w ustawieniach firmy."),
        480 => new("ksef_auth_480", "KSeF zablokował uwierzytelnianie (incydent bezpieczeństwa)."),
        550 => new("ksef_auth_550", "KSeF anulował logowanie. Spróbujemy przy następnym pobraniu.", true),
        _ => new($"ksef_auth_{code}", $"Logowanie do KSeF nieudane ({code}: {Description(status)}).", code == 500)
    };

    private static string Description(JsonNode? status)
    {
        var text = (string?)status?["description"] ?? "";
        var details = (status?["details"] as JsonArray)?.Select(x => (string?)x).Where(x => !string.IsNullOrWhiteSpace(x));
        return Short(details?.Any() == true ? text + " — " + string.Join("; ", details) : text);
    }

    // Wymagane pole odpowiedzi KSeF; brak albo inny typ — błąd odpowiedzi (bez treści odpowiedzi w komunikacie).
    private static T Required<T>(JsonNode? node, string method)
    {
        try
        {
            if (node is JsonValue value && value.TryGetValue<T>(out var result) && result is not null && (result is not string text || text.Length > 0)) return result;
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException) { }
        throw new KsefException("ksef_response", $"KSeF zwrócił nieprawidłową odpowiedź ({method}). Spróbujemy przy następnym pobraniu.", true);
    }

    private static string Short(string? text) => string.IsNullOrWhiteSpace(text) ? "brak opisu" : text.Length <= 300 ? text : text[..300];
    private static string Iso(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffK", System.Globalization.CultureInfo.InvariantCulture);
    private static DateTimeOffset? Date(JsonNode? node) =>
        node is null ? null : KsefSync.TryTimestamp((string?)node ?? "", out var d) ? d
            : throw new KsefException("ksef_timestamp", "Nieprawidłowy znacznik czasu KSeF lub brak strefy czasowej.");
}

public static class KsefRegistration
{
    public static IServiceCollection AddKsef(this IServiceCollection services)
    {
        services.AddScoped<IKsefClient, KsefClient>();
        services.AddScoped<IKsefSendingClient, KsefClient>();
        services.AddHttpClient(KsefClient.HttpClientName, http =>
        {
            http.Timeout = TimeSpan.FromSeconds(120);
            http.MaxResponseContentBufferSize = 200_000_000;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }
}
