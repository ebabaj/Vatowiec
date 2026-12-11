using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-074: metoda Status bramki JPK MF — wyłącznie adresy ze „Specyfikacji interfejsów usług JPK” 5.8.0 (rozdz. 2.2),
// GET bez autoryzacji, bez przekierowań, 30 s, bez logowania treści (UPO zawiera NIP i dane podatnika).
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

public interface IJpkGatewayClient
{
    Task<JpkGatewayStatus> Status(string environment, string referenceNumber, CancellationToken ct);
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
            // 400 i 500 według specyfikacji mają {Message, RequestId}; treści nie zapisujemy — tylko kod HTTP.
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
        services.AddHttpClient(JpkGatewayClient.HttpClientName, http => { http.Timeout = TimeSpan.FromSeconds(35); http.MaxResponseContentBufferSize = 5_000_000; })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        return services;
    }
}
