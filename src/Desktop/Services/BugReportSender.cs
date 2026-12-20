using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vatowiec.Desktop.Services;

public enum BugReportSendStatus
{
    /// <summary>Issue istnieje (utworzone teraz albo wcześniej).</summary>
    Created,
    /// <summary>Nie wiadomo, czy Issue powstało. Ponowienie z tym samym identyfikatorem jest bezpieczne.</summary>
    Unknown,
    /// <summary>Usługa odmówiła i w tym żądaniu niczego nie opublikowała.</summary>
    Rejected,
    /// <summary>Żądanie na pewno nie dotarło do usługi.</summary>
    NotSent
}

public sealed record BugReportField(string Path, string Kind);

public sealed record BugReportSendResult(BugReportSendStatus Status, int Number = 0, string? Url = null, string? Code = null, TimeSpan? RetryAfter = null,
    BugReportField[]? Fields = null);

public interface IBugReportSender
{
    Task<BugReportSendResult> Send(JsonObject report);
}

/// <summary>
/// ADR-090, krok 4: wysłanie zatwierdzonego zgłoszenia do usługi autora (contracts/bug-reports/v1/README.md §5). Jedyne połączenie
/// klienta z internetem: bez cookie, przekierowań i kotwicy CA instalacji, ze standardową walidacją certyfikatu. Powstaje dopiero
/// po wybraniu „Wyślij”. Odpowiedź spoza kontraktu oznacza wynik nieznany, nigdy niepowodzenie.
/// </summary>
public sealed partial class BugReportSender(Uri address, HttpMessageHandler handler) : IBugReportSender
{
    private const int MaxAnswerBytes = 65536;

    // Dłużej niż najdłuższe żądanie usługi: wynik ma ustalić ona, a nie limit czasu programu.
    private readonly HttpClient http = new(handler) { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = MaxAnswerBytes };

    /// <summary>Usługa z adresu zapisanego przy kompilacji (VatowiecBugReportUrl). Bez adresu program niczego nie wysyła.</summary>
    public static IBugReportSender? Of(Assembly assembly) =>
        Address(assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "VatowiecBugReportUrl")?.Value) is { } address
            ? new BugReportSender(address, new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) }) : null;

    public static Uri? Address(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0 ? address : null;

    public async Task<BugReportSendResult> Send(JsonObject report)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent(report.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("VATowiec", null));
        try
        {
            using var response = await http.SendAsync(request);
            return Read(await response.Content.ReadAsStringAsync(), response.Headers.RetryAfter?.Delta);
        }
        catch (HttpRequestException error) when (error.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError)
        {
            return new(BugReportSendStatus.NotSent);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or IOException)
        {
            return new(BugReportSendStatus.Unknown);
        }
    }

    private static BugReportSendResult Read(string text, TimeSpan? retryAfter)
    {
        JsonObject? answer;
        try { answer = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { answer = null; } // np. strona błędu pośrednika
        switch (Text(answer?["status"]))
        {
            case "created" when answer!["number"] is JsonValue value && value.TryGetValue<int>(out var number) && Text(answer["url"]) is { } url && IssueUrl().IsMatch(url):
                return new(BugReportSendStatus.Created, number, url);
            case "rejected" when Text(answer!["code"]) is { } code:
                var fields = (answer["fields"] as JsonArray)?.OfType<JsonObject>().Select(x => new BugReportField(Text(x["path"]) ?? "", Text(x["kind"]) ?? "")).ToArray();
                return new(BugReportSendStatus.Rejected, Code: code, RetryAfter: retryAfter, Fields: fields);
            default: return new(BugReportSendStatus.Unknown);
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    // Adres pokazujemy jako odsyłacz, więc przyjmujemy tylko adres Issue na GitHubie.
    [GeneratedRegex(@"\Ahttps://github\.com/[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}/issues/[1-9][0-9]{0,8}\z")]
    private static partial Regex IssueUrl();
}
