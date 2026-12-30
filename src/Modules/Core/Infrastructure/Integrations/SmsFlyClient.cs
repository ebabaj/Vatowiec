using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-105 §3.2: kody serwisu SMS-fly (REST API 2.5.1), porównywane dokładnie w jego pisowni.
public static class SmsFlyCodes
{
    public const string InsufficientFunds = "INSUFFICIENTFUNDS", Forbidden = "FORBIDDEN", UnknownMessage = "INVMSGID", System = "SYSTEM";

    // null — wartość nieznana: program pokazuje ją dosłownie i nie uznaje ani za sukces, ani za błąd.
    public static SmsSendState? Status(string code) => code switch
    {
        "ACCEPTD" or "NEW" or "PENDING" or "INPROGRESS" or "MODERATION" or "STOPFLAG" => SmsSendState.Accepted,
        "SENT" => SmsSendState.Sent,
        "DELIVRD" => SmsSendState.Delivered,
        "UNDELIV" or "EXPIRED" or "ERROR" or "STOPED" or "USERSTOPED" or "DELETED" or InsufficientFunds or "ALFANAMELIMITED" => SmsSendState.Failed,
        _ => null
    };

    // Błędy, przy których serwis na pewno nie wysłał wiadomości.
    public static bool IsRefusal(string code) => code is "INVRECIPIENT" or "ERRPHONES" or "INVROUTE" or "INVSOURCE" or "INVTEXT" or InsufficientFunds or Forbidden
        or "INVCHANNELS" or "INVSMSMESSAGE" or "INVSTARTDATETIME" or "EMPTYREQUEST" or "INVREQUEST" or "INVACTION" or "NODATA" or "NOTALLOWED";

    public static string? Describe(string? code) => code switch
    {
        null => null,
        "ACCEPTD" or "NEW" or "PENDING" or "INPROGRESS" or "SENT" or "DELIVRD" => null,
        "MODERATION" => "SMS-fly sprawdza treść wiadomości przed wysłaniem.",
        "STOPFLAG" => "Wiadomość jest zatrzymywana w koncie SMS-fly.",
        "UNDELIV" => "Operator nie doręczył wiadomości.",
        "EXPIRED" => "Telefon odbiorcy był niedostępny przez całą dobę.",
        "ERROR" => "SMS-fly zgłosił błąd wysyłki.",
        "STOPED" or "USERSTOPED" => "Wysyłkę zatrzymano w koncie SMS-fly.",
        "DELETED" => "Wiadomość usunięto w koncie SMS-fly.",
        "ALFANAMELIMITED" => "Operator odbiorcy nie przyjmuje tej nazwy nadawcy.",
        "INVRECIPIENT" => "SMS-fly nie przyjął numeru telefonu. Popraw go w kontakcie „Właściciel”.",
        "ERRPHONES" => "Numer jest na czarnej liście w koncie SMS-fly.",
        "INVROUTE" => "Konto SMS-fly nie ma włączonej wysyłki do kraju tego numeru.",
        "INVSOURCE" => "SMS-fly nie zna tej nazwy nadawcy albo nie jest ona aktywna. Popraw ją w ustawieniach.",
        "INVTEXT" => "SMS-fly nie przyjął treści wiadomości.",
        "INVSTARTDATETIME" => "SMS-fly nie przyjął zaplanowanej godziny.",
        InsufficientFunds => "Na koncie SMS-fly brakuje środków.",
        Forbidden => "SMS-fly odrzucił klucz API: jest błędny, protokół HTTP jest wyłączony albo konto jest zablokowane.",
        UnknownMessage => "SMS-fly nie zna już tej wiadomości. Jej stan możesz sprawdzić w koncie SMS-fly.",
        _ => $"SMS-fly podał kod „{code}”, którego program nie zna."
    };
}

// Zapytania do SMS-fly. Klucz, numer i treść są w treści zapytania, dlatego ani ona, ani odpowiedź nie trafia do logów i wyjątków.
public sealed class SmsFlyClient(IHttpClientFactory http)
{
    public const string HttpClientName = "SmsFly";
    public static readonly Uri Address = new("https://sms-fly.pl/api/v2/api.php");

    public static byte[] Body(string apiKey, string action, object data) => JsonSerializer.SerializeToUtf8Bytes(new { auth = new { key = apiKey }, action, data });

    // Error — kod błędu z odpowiedzi serwisu. null w obu polach — odpowiedzi nie da się rozpoznać (także HTTP 500/502 bez kodu).
    public sealed record Reply(JsonElement? Data, string? Error);

    public async Task<Reply> Post(byte[] body, CancellationToken ct)
    {
        using var client = http.CreateClient(HttpClientName);
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.PostAsync(Address, content, ct);
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("success", out var success) || !success.TryGetInt32(out var ok)) return new(null, null);
            if (ok == 1) return new(response.IsSuccessStatusCode && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? data.Clone() : null, null);
            return new(null, root.TryGetProperty("error", out var error) ? Text(error, "code") : null);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return new(null, null); }
    }

    // Kod pokazujemy dosłownie, ale tylko gdy wygląda jak kod — nie jak dowolna treść.
    internal static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 60 } text ? text : null;
}

public sealed class SmsFlyProvider(SmsFlyClient client, string apiKey, string senderName) : ISmsGatewayProvider
{
    public const string ProviderName = "SMS-fly", Connection = "CONNECTION", NoAnswer = "NOANSWER";
    public string Name => ProviderName;

    private byte[] SendBody(SmsMessage message)
    {
        var (recipient, channels, sms) = (message.PhoneNumberE164.TrimStart('+'), new[] { "sms" }, new { source = senderName, ttl = 1440, flash = 0, text = message.Text });
        return SmsFlyClient.Body(apiKey, "SENDMESSAGE", message.StartAt is { } start ? new { startDateTime = Start(start), recipient, channels, sms } : (object)new { recipient, channels, sms });
    }

    // Czas warszawski z przesunięciem („2026-12-17 09:00:00 +0100”), więc zmiana czasu niczego nie przestawi. Chwili z przeszłości serwis nie odrzuca, tylko wysyła od razu.
    public static string Start(DateTimeOffset at)
    {
        var local = PolishTime.Local(at);
        return local.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + local.ToString("zzz", CultureInfo.InvariantCulture).Replace(":", "", StringComparison.Ordinal);
    }

    public byte[] RequestHash(SmsMessage message) => SHA256.HashData(SendBody(message));

    public async Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken ct)
    {
        SmsFlyClient.Reply reply;
        try { reply = await client.Post(SendBody(message), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HttpRequestException error) when (NeverConnected(error)) { return new(SmsSendState.NotSent, null, Connection); }
        catch (Exception error) when (IsConnection(error)) { return new(SmsSendState.Unknown, null, NoAnswer); }
        if (reply.Error is { } code) return new(SmsFlyCodes.IsRefusal(code) ? SmsSendState.Rejected : SmsSendState.Unknown, null, code);
        if (reply.Data is not { } data || SmsFlyClient.Text(data, "messageID") is not { } id) return new(SmsSendState.Unknown, null, NoAnswer);
        var sms = data.TryGetProperty("sms", out var value) ? value : default;
        var status = SmsFlyClient.Text(sms, "status");
        // Numer wiadomości znaczy, że serwis ją przyjął; nieznany stan sprawdzamy dalej i pokazujemy dosłownie.
        return new(status is null ? SmsSendState.Accepted : SmsFlyCodes.Status(status) ?? SmsSendState.Accepted, id, status, Money(SmsFlyClient.Text(sms, "cost")));
    }

    public async Task<SmsDeliveryResult> GetStatusAsync(string providerMessageId, CancellationToken ct)
    {
        SmsFlyClient.Reply reply;
        try { reply = await client.Post(SmsFlyClient.Body(apiKey, "GETMESSAGESTATUS", new { messageID = providerMessageId }), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (IsConnection(error)) { return new(null, null, null, NoAnswer); }
        if (reply.Data is not { } data || !data.TryGetProperty("sms", out var sms) || SmsFlyClient.Text(sms, "status") is not { } status) return new(null, null, null, reply.Error ?? NoAnswer);
        return new(SmsFlyCodes.Status(status), status, Moment(SmsFlyClient.Text(sms, "date")));
    }

    // „Sprawdź połączenie”: saldo, nazwy nadawcy i cena. Nic nie wysyła.
    public async Task<SmsAvailability> CheckAsync(CancellationToken ct)
    {
        try
        {
            var balance = await client.Post(SmsFlyClient.Body(apiKey, "GETBALANCE", new { }), ct);
            if (balance.Error is { } refused) return new(refused == SmsFlyCodes.Forbidden ? SmsReadiness.NotPermitted : SmsReadiness.Unreachable, SmsFlyCodes.Describe(refused));
            if (balance.Data is not { } account) return Unreachable();
            var sources = await client.Post(SmsFlyClient.Body(apiKey, "GETSOURCES", new { }), ct);
            var prices = await client.Post(SmsFlyClient.Body(apiKey, "GETPRICELIST", new { }), ct);
            return new(SmsReadiness.Ready, null, account.TryGetProperty("balance", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var amount) ? amount : null,
                sources.Data is { } list && list.TryGetProperty("sms", out var names) && names.ValueKind == JsonValueKind.Array
                    ? [.. names.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => x.Length is > 0 and <= 20).Take(100)] : [],
                prices.Data is { } priced ? Price(priced) : null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (IsConnection(error)) { return Unreachable(); }
    }

    private static SmsAvailability Unreachable() => new(SmsReadiness.Unreachable, "SMS-fly nie odpowiada. Sprawdź połączenie serwera z internetem i spróbuj później.");

    // Polska (260); „00” to cena u pozostałych operatorów — operatora odbiorcy program nie zna.
    private static decimal? Price(JsonElement data) =>
        data.TryGetProperty("pricelist", out var list) && list.ValueKind == JsonValueKind.Object && list.TryGetProperty("sms", out var sms) && sms.ValueKind == JsonValueKind.Object &&
        sms.TryGetProperty("260", out var poland) ? Money(SmsFlyClient.Text(poland, "00")) : null;

    private static decimal? Money(string? text) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value < 100_000 ? value : null;

    // Czas stanu nie ma strefy — to czas warszawski. Godziny podwójnej ani nieistniejącej nie zgadujemy.
    private static DateTimeOffset? Moment(string? text) => DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) &&
        !PolishTime.IsAmbiguous(local) ? PolishTime.FromLocal(local).ToUniversalTime() : null;

    // Połączenia nie nawiązano, więc zapytanie nie mogło dotrzeć do serwisu.
    private static bool NeverConnected(HttpRequestException error) => error.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;

    private static bool IsConnection(Exception error) => error is HttpRequestException or OperationCanceledException or IOException;
}

public static class SmsFlyRegistration
{
    public static IServiceCollection AddSmsFly(this IServiceCollection services)
    {
        services.AddSingleton<SmsFlyClient>();
        services.AddHttpClient(SmsFlyClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.MaxResponseContentBufferSize = 4_000_000;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }
}
