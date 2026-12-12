using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-068: publiczne API Latarni KSeF (MF, bez autoryzacji). Wyłącznie dwa adresy z dokumentacji MF
// (CIRFMF/ksef-latarnia, srodowiska.md), bez przekierowań, 12 s, bez logowania treści. Tylko usługa Operations.
public static class KsefLighthouseEnvironments
{
    public const string Production = "Production", Test = "Test";

    public static Uri BaseAddress(string environment) => environment switch
    {
        Production => new("https://api-latarnia.ksef.mf.gov.pl/"),
        Test => new("https://api-latarnia-test.ksef.mf.gov.pl/"),
        _ => throw new ArgumentException("Nieznane środowisko Latarni KSeF (dozwolone: Production, Test).")
    };
}

public sealed record KsefLighthouseFeed(string Status, KsefLighthouseMessageResponse[] Messages);

public sealed class KsefLighthouseException(string message) : Exception(message);

public interface IKsefLighthouseClient
{
    Task<KsefLighthouseFeed> Fetch(string environment, CancellationToken ct);
}

public sealed class KsefLighthouseClient(IHttpClientFactory clients) : IKsefLighthouseClient
{
    public const string HttpClientName = "ksef-lighthouse";

    public async Task<KsefLighthouseFeed> Fetch(string environment, CancellationToken ct)
    {
        var root = KsefLighthouseEnvironments.BaseAddress(environment);
        using var http = clients.CreateClient(HttpClientName);
        using var status = await Get(http, new Uri(root, "status"), ct);
        var code = status.RootElement.ValueKind == JsonValueKind.Object && status.RootElement.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "";
        if (!KsefLighthouseCodes.Statuses.Contains(code)) throw new KsefLighthouseException("Latarnia KSeF: nieznany status.");
        using var messages = await Get(http, new Uri(root, "messages"), ct);
        if (messages.RootElement.ValueKind != JsonValueKind.Array) throw new KsefLighthouseException("Latarnia KSeF: nieoczekiwana odpowiedź /messages.");
        return new(code, [.. messages.RootElement.EnumerateArray().Select(Parse).OfType<KsefLighthouseMessageResponse>()]);
    }

    private static async Task<JsonDocument> Get(HttpClient http, Uri uri, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) throw new KsefLighthouseException($"Latarnia KSeF: HTTP {(int)response.StatusCode}.");
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            return await JsonDocument.ParseAsync(stream, default, timeout.Token);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new KsefLighthouseException("Latarnia KSeF niedostępna albo odpowiedź nieczytelna.");
        }
    }

    // Komunikat spoza znanych kodów albo bez wymaganych pól jest pomijany (nowe kody MF nie psują pobierania).
    internal static KsefLighthouseMessageResponse? Parse(JsonElement x)
    {
        if (x.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? Number(string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
        DateTimeOffset? Time(string name) => Text(name) is { } t && DateTimeOffset.TryParse(t, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToUniversalTime() : null;
        var (id, category, type, title, text) = (Text("id"), Text("category"), Text("type"), Text("title"), Text("text"));
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || Number("eventId") is not { } eventId || category is null || type is null
            || !KsefLighthouseCodes.Categories.Contains(category) || !KsefLighthouseCodes.Types.Contains(type)
            || Time("start") is not { } start || Time("published") is not { } published) return null;
        return new(id, eventId, category, type, Clip(title, 200), Clip(text, 4000), start, Time("end"), published, Number("version") ?? 1);
    }

    private static string Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? "" : value.Trim().Length <= length ? value.Trim() : value.Trim()[..length];
}

// Pobieranie co KsefLighthouse:Minutes (1–60, domyślnie 5); po udanym pobraniu baza odzwierciedla Latarnię.
public sealed class KsefLighthouseSyncService(SystemDbContext db, IKsefLighthouseClient client, TimeProvider clock, IConfiguration configuration)
{
    public string Environment => configuration["KsefLighthouse:Environment"] ?? KsefLighthouseEnvironments.Production;
    public TimeSpan Interval => TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("KsefLighthouse:Minutes", 5), 1, 60));

    public async Task<bool> RunIfDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var state = await db.KsefLighthouseSyncs.SingleOrDefaultAsync(ct);
        if (state is { LastAttemptUtc: { } last } && now - last < Interval && state.Environment == Environment) return false;
        if (state is null) { state = new KsefLighthouseSync(); db.KsefLighthouseSyncs.Add(state); }
        state.LastAttemptUtc = now;
        // Termin próby zapisany przed pobraniem: błąd dalej (np. zapisu kopii) nie skraca odstępu między zapytaniami do MF.
        await db.SaveChangesAsync(ct);
        KsefLighthouseFeed feed;
        try { feed = await client.Fetch(Environment, ct); }
        catch (KsefLighthouseException error)
        {
            state.ErrorText = error.Message;
            await db.SaveChangesAsync(ct);
            return true;
        }
        // Stabilizacja 2 (przegląd §5.1 A12): zastąpienie kopii w jednej transakcji — błąd w trakcie zostawia poprzedni
        // komplet komunikatów zamiast pustej Latarni do następnego obiegu. W transakcji zewnętrznej (testy) — punkt zapisu.
        var outer = db.Database.CurrentTransaction;
        await using var own = outer is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (outer is not null) await outer.CreateSavepointAsync("KsefLighthouse", ct);
        try
        {
            await Replace(state, feed, now, ct);
            if (own is not null) await own.CommitAsync(ct);
        }
        catch
        {
            db.ChangeTracker.Clear();
            if (outer is not null) await outer.RollbackToSavepointAsync("KsefLighthouse", CancellationToken.None);
            throw; // własna transakcja wycofuje się przy zwolnieniu
        }
        return true;
    }

    private async Task Replace(KsefLighthouseSync state, KsefLighthouseFeed feed, DateTimeOffset now, CancellationToken ct)
    {
        if (state.Environment != Environment)
            await db.KsefLighthouseMessages.ExecuteDeleteAsync(ct); // inne środowisko — inne komunikaty
        state.Environment = Environment;
        state.Status = feed.Status;
        state.LastSuccessUtc = now;
        state.ErrorText = null;
        var current = await db.KsefLighthouseMessages.ToDictionaryAsync(x => x.MessageId, StringComparer.Ordinal, ct);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in feed.Messages.GroupBy(x => x.Id).Select(g => g.OrderByDescending(x => x.Version).First()))
        {
            seen.Add(m.Id);
            if (!current.TryGetValue(m.Id, out var row)) { row = new KsefLighthouseMessage { MessageId = m.Id }; db.KsefLighthouseMessages.Add(row); }
            else if (row.Version > m.Version) { row.FetchedAtUtc = now; continue; }
            (row.EventId, row.Category, row.Type, row.Title, row.Text) = (m.EventId, m.Category, m.Type, m.Title, m.Text);
            (row.StartUtc, row.EndUtc, row.PublishedUtc, row.Version, row.FetchedAtUtc) = (m.Start, m.End, m.Published, m.Version, now);
        }
        db.KsefLighthouseMessages.RemoveRange(current.Values.Where(x => !seen.Contains(x.MessageId)));
        await db.SaveChangesAsync(ct);
    }

    public static async Task<KsefLighthouseResponse> Read(SystemDbContext db, CancellationToken ct)
    {
        var state = await db.KsefLighthouseSyncs.AsNoTracking().SingleOrDefaultAsync(ct);
        var messages = await db.KsefLighthouseMessages.AsNoTracking().OrderByDescending(x => x.PublishedUtc)
            .Select(x => new KsefLighthouseMessageResponse(x.MessageId, x.EventId, x.Category, x.Type, x.Title, x.Text, x.StartUtc, x.EndUtc, x.PublishedUtc, x.Version))
            .ToArrayAsync(ct);
        return new(state?.LastSuccessUtc is null ? null : state.Status, state?.LastSuccessUtc, messages);
    }
}

public static class KsefLighthouseRegistration
{
    // ADR-068: wyłącznie dla usługi VATowiec Operations.
    public static IServiceCollection AddKsefLighthouse(this IServiceCollection services)
    {
        services.AddScoped<IKsefLighthouseClient, KsefLighthouseClient>();
        services.AddScoped<KsefLighthouseSyncService>();
        services.AddHttpClient(KsefLighthouseClient.HttpClientName, http => { http.Timeout = TimeSpan.FromSeconds(15); http.MaxResponseContentBufferSize = 2_000_000; })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        return services;
    }
}
