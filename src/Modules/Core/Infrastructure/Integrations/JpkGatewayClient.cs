using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-074: metoda Status bramki JPK MF — wyłącznie adresy ze „Specyfikacji interfejsów usług JPK” 5.8.0 (rozdz. 2.2),
// GET bez autoryzacji, bez przekierowań, 30 s, bez logowania treści (UPO zawiera NIP i dane podatnika).
// ADR-076: wysyłka (InitUploadSigned, Put Blob do magazynu MF, FinishUpload) — też bez logowania treści i adresów SAS.
// Tylko usługa VATowiec Operations.
public static class JpkGatewayEnvironments
{
    public const string Production = "Production", Test = "Test";

    public static Uri BaseAddress(string environment) => environment switch
    {
        Production => new("https://e-dokumenty.mf.gov.pl/"),
        Test => new("https://test-e-dokumenty.mf.gov.pl/"),
        _ => throw new ArgumentException("Nieznane środowisko bramki JPK (dozwolone: Production, Test).")
    };
}

public sealed class JpkGatewayException(string message) : Exception(message);

// ADR-076: bramka odrzuciła żądanie (400) — ponowienie tego samego żądania nic nie zmieni. Code — kod błędu MF (np. 120, 130, 170).
public sealed class JpkGatewayRejectedException(int? code, string message) : Exception(message)
{
    public int? Code { get; } = code;
}

public interface IJpkGatewayClient
{
    Task<JpkGatewayStatus> Status(string environment, string referenceNumber, CancellationToken ct);

    // ADR-076: wysyłka — InitUploadSigned (plik metadanych bajt w bajt), Put Blob (część zaszyfrowana), FinishUpload.
    Task<JpkUploadSession> InitUploadSigned(string environment, byte[] metadata, bool validateSignature, CancellationToken ct);
    Task PutBlob(string environment, JpkUploadTarget target, byte[] content, string md5Base64, CancellationToken ct);
    Task FinishUpload(string environment, string referenceNumber, IReadOnlyList<string> blobNames, CancellationToken ct);
}

public sealed class JpkGatewayClient(IHttpClientFactory clients) : IJpkGatewayClient
{
    public const string HttpClientName = "jpk-gateway";

    public async Task<JpkGatewayStatus> Status(string environment, string referenceNumber, CancellationToken ct)
    {
        if (!JpkGatewayRules.IsReference(referenceNumber)) throw new ArgumentException("Numer referencyjny: tylko litery i cyfry.", nameof(referenceNumber));
        var uri = new Uri(JpkGatewayEnvironments.BaseAddress(environment), "api/Storage/Status/" + referenceNumber);
        using var http = clients.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            // Spec. 5.8.0, rozdz. 2.2.4: Status zwraca 200 (także dla nieznanego numeru — kod 300 w treści), 400 „nieprawidłowe
            // zapytanie” i 500 „błędne przetwarzanie”. Stabilizacja 2: 400 dotyczy tego zapytania (numeru) — pozostałe deklaracje
            // sprawdzamy dalej; 500, inne kody HTTP, przekroczenie czasu i błąd sieci — bramka niedostępna (koniec obiegu).
            if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                throw new JpkGatewayRejectedException(null, "Bramka MF odrzuciła zapytanie o status tego numeru referencyjnego (HTTP 400" +
                    (await GatewayMessage(response, timeout.Token) is { } detail ? ": " + detail : "") + "). Sprawdź numer referencyjny.");
            if (!response.IsSuccessStatusCode) throw new JpkGatewayException($"Bramka JPK: HTTP {(int)response.StatusCode}.");
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var json = await JsonDocument.ParseAsync(stream, default, timeout.Token);
            return Parse(json.RootElement) ?? throw new JpkGatewayException("Bramka JPK: nieoczekiwana odpowiedź metody Status.");
        }
        catch (Exception error) when (error is HttpRequestException or JsonException || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new JpkGatewayException("Bramka JPK niedostępna albo odpowiedź nieczytelna.");
        }
    }

    // ADR-076 (spec. 5.8.0, rozdz. 2.2.1): plik metadanych wysyłany bez zmian (podpis obejmuje bajty). Na TEST z podpisem
    // — enableValidateQualifiedSignature=true, żeby bramka testowa sprawdziła podpis jak produkcyjna.
    public async Task<JpkUploadSession> InitUploadSigned(string environment, byte[] metadata, bool validateSignature, CancellationToken ct)
    {
        var path = "api/Storage/InitUploadSigned" + (validateSignature && environment == JpkGatewayEnvironments.Test ? "?enableValidateQualifiedSignature=true" : "");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(JpkGatewayEnvironments.BaseAddress(environment), path))
        {
            Content = new ByteArrayContent(metadata)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var json = await Send(request, TimeSpan.FromSeconds(60), "InitUploadSigned", ct);
        return ParseSession(json.RootElement) ?? throw new JpkGatewayException("Bramka JPK: nieoczekiwana odpowiedź metody InitUploadSigned.");
    }

    public static JpkUploadSession? ParseSession(JsonElement x)
    {
        if (x.ValueKind != JsonValueKind.Object || Text(x, "ReferenceNumber")?.Trim() is not { Length: > 0 } reference
            || !x.TryGetProperty("RequestToUploadFileList", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var timeout = x.TryGetProperty("TimeoutInSec", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var seconds) ? seconds : 900;
        var files = new List<JpkUploadTarget>();
        foreach (var item in list.EnumerateArray())
        {
            if (Text(item, "BlobName") is not { Length: > 0 } blob || Text(item, "Url") is not { Length: > 0 } url) return null;
            var headers = new List<KeyValuePair<string, string>>();
            if (item.TryGetProperty("HeaderList", out var h) && h.ValueKind == JsonValueKind.Array)
                foreach (var header in h.EnumerateArray())
                    if (Text(header, "Key") is { Length: > 0 } key) headers.Add(new(key, Text(header, "Value") ?? ""));
            files.Add(new(blob, Text(item, "FileName") ?? "", url, Text(item, "Method") ?? "PUT", headers));
        }
        return new(reference, timeout, files);
    }

    private static string? Text(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // Komunikat MF z odpowiedzi 400 ({Message, RequestId}) — skrócony; nieczytelna treść jest pomijana.
    private static async Task<string?> GatewayMessage(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            return json.RootElement.ValueKind == JsonValueKind.Object && Text(json.RootElement, "Message")?.Trim() is { Length: > 0 } message
                ? message.Length <= 300 ? message : message[..300] : null;
        }
        catch (JsonException) { return null; }
    }

    // Put Blob (Azure Storage): tylko oficjalny adres magazynu bramki i metoda PUT; adres z podpisem SAS nie trafia do logów.
    public async Task PutBlob(string environment, JpkUploadTarget target, byte[] content, string md5Base64, CancellationToken ct)
    {
        if (!target.Method.Equals("PUT", StringComparison.OrdinalIgnoreCase) || !JpkUploadRules.IsStorageUrl(target.Url, environment == JpkGatewayEnvironments.Test))
            throw new JpkGatewayRejectedException(null, "Bramka MF wskazała adres magazynu spoza oficjalnej listy — nie wysłano pliku.");
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(target.Url)) { Content = new ByteArrayContent(content) };
        foreach (var (key, value) in target.Headers.Where(x => JpkUploadRules.IsAllowedHeader(x.Key)))
        {
            if (key.Equals("Content-MD5", StringComparison.OrdinalIgnoreCase))
            {
                if (value != md5Base64) throw new JpkGatewayRejectedException(null, "Skrót MD5 części w odpowiedzi bramki różni się od przygotowanej paczki — nie wysłano pliku.");
                request.Content.Headers.ContentMD5 = Convert.FromBase64String(value);
            }
            else request.Headers.TryAddWithoutValidation(key, value);
        }
        if (!request.Headers.Contains("x-ms-blob-type")) request.Headers.TryAddWithoutValidation("x-ms-blob-type", "BlockBlob");
        using var http = clients.CreateClient(HttpClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.Created) return;
            // 4xx z Azure (np. wygasły SAS, zły MD5) — sesję trzeba zacząć od nowa; treści (XML Azure) nie zapisujemy.
            throw new JpkGatewayException($"Magazyn bramki JPK: HTTP {(int)response.StatusCode} przy wysyłaniu części.");
        }
        catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new JpkGatewayException("Magazyn bramki JPK niedostępny przy wysyłaniu części.");
        }
    }

    public async Task FinishUpload(string environment, string referenceNumber, IReadOnlyList<string> blobNames, CancellationToken ct)
    {
        if (!JpkGatewayRules.IsReference(referenceNumber)) throw new ArgumentException("Numer referencyjny: tylko litery i cyfry.", nameof(referenceNumber));
        var body = JsonSerializer.SerializeToUtf8Bytes(new { ReferenceNumber = referenceNumber, AzureBlobNameList = blobNames });
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(JpkGatewayEnvironments.BaseAddress(environment), "api/Storage/FinishUpload"))
        {
            Content = new ByteArrayContent(body)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var _ = await Send(request, TimeSpan.FromSeconds(60), "FinishUpload", ct, emptyOk: true);
    }

    // Odpowiedź 200 (JSON albo pusta), 400 — odrzucenie z kodem i komunikatem MF, inne — błąd przejściowy.
    private async Task<JsonDocument> Send(HttpRequestMessage request, TimeSpan limit, string method, CancellationToken ct, bool emptyOk = false)
    {
        using var http = clients.CreateClient(HttpClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                int? code = null;
                string? message = null;
                try
                {
                    using var error = JsonDocument.Parse(bytes);
                    var root = error.RootElement;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        if (root.TryGetProperty("Code", out var c))
                            code = c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n
                                : int.TryParse(c.GetString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : null;
                        message = Text(root, "Message");
                        if (root.TryGetProperty("Errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
                            message = string.Join(" ", new[] { message }.Concat(errors.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString())).Where(x => !string.IsNullOrWhiteSpace(x)));
                    }
                }
                catch (JsonException) { }
                var text = string.IsNullOrWhiteSpace(message) ? "żądanie odrzucone" : message.Trim();
                if (text.Length > 800) text = text[..800];
                throw new JpkGatewayRejectedException(code, $"Bramka MF ({method}): {(code is { } k ? $"kod {k} — " : "")}{text}");
            }
            if (!response.IsSuccessStatusCode) throw new JpkGatewayException($"Bramka JPK ({method}): HTTP {(int)response.StatusCode}.");
            if (bytes.Length == 0 && emptyOk) return JsonDocument.Parse("{}");
            return JsonDocument.Parse(bytes);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new JpkGatewayException($"Bramka JPK niedostępna albo odpowiedź metody {method} nieczytelna.");
        }
    }

    // Code bywa liczbą (przykład w specyfikacji: "Code": 200), opis tabeli podaje String — przyjmujemy oba.
    public static JpkGatewayStatus? Parse(JsonElement x)
    {
        if (x.ValueKind != JsonValueKind.Object || !x.TryGetProperty("Code", out var c)) return null;
        int? code = c.ValueKind switch
        {
            JsonValueKind.Number when c.TryGetInt32(out var n) => n,
            JsonValueKind.String when int.TryParse(c.GetString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) => n,
            _ => null
        };
        if (code is null) return null;
        string? Text(string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var timestamp = DateTimeOffset.TryParse(Text("Timestamp"), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var at) ? at : (DateTimeOffset?)null;
        return new(code.Value, Text("Description"), Text("Details"), timestamp, Text("Upo"));
    }
}

public static class JpkGatewayRegistration
{
    // ADR-074: wyłącznie dla usługi VATowiec Operations.
    public static IServiceCollection AddJpkGateway(this IServiceCollection services)
    {
        services.AddScoped<IJpkGatewayClient, JpkGatewayClient>();
        // Limit czasu ustawia każde wywołanie (Status 30 s, InitUploadSigned/FinishUpload 60 s, Put Blob 15 min).
        services.AddHttpClient(JpkGatewayClient.HttpClientName, http => { http.Timeout = Timeout.InfiniteTimeSpan; http.MaxResponseContentBufferSize = 5_000_000; })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        return services;
    }
}
