using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Vatowiec.Core.Application;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-053: klient API FakturaXL. Każda metoda to POST z treścią XML (jak w przykładach producenta —
// curl z POSTFIELDS) na stały adres https://program.fakturaxl.pl/api/<metoda>.php. Token jest
// w treści, nigdy w adresie ani w dzienniku. Bramka trzyma limity producenta per token i metodę.
public sealed class FakturaXlException(string code, string message, bool retryable = false) : Exception(message)
{
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
}

public interface IFakturaXlClient
{
    Task<FxlListPage> ListDocuments(string token, DateOnly from, DateOnly to, bool costs, int page, CancellationToken ct);
    Task<string> ReadDocument(string token, long id, CancellationToken ct);
    Task<(IReadOnlyList<FxlKsefItem> Items, int Pages)> ListKsef(string token, DateOnly from, DateOnly to, int page, CancellationToken ct);
    Task<long> AddKsefToCosts(string token, long ksefId, int? kpirKind, CancellationToken ct);
}

public sealed class FakturaXlGate
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> locks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> last = new(StringComparer.Ordinal);

    // Odstępy z dokumentacji („Jak często można odpytać API”).
    public static TimeSpan Interval(string method) => method switch
    {
        "lista_dokumentow" => TimeSpan.FromSeconds(5),
        "lista_dokumentow_z_ksef" => TimeSpan.FromSeconds(10),
        "dodanie_faktury_pobranej_z_ksef" => TimeSpan.FromSeconds(2),
        _ => TimeSpan.FromSeconds(1)
    };

    public async Task<T> Run<T>(string token, string method, Func<Task<T>> call, TimeProvider clock, CancellationToken ct)
    {
        // Jeden wywołujący na token naraz; klucz to skrót tokenu, nie sam token.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var gate = locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var slot = key + "|" + method;
            if (last.TryGetValue(slot, out var previous) && clock.GetUtcNow() - previous is var elapsed && elapsed < Interval(method))
                await Task.Delay(Interval(method) - elapsed, clock, ct);
            try { return await call(); }
            finally { last[slot] = clock.GetUtcNow(); }
        }
        finally { gate.Release(); }
    }
}

public sealed class FakturaXlClient(IHttpClientFactory clients, FakturaXlGate gate, TimeProvider clock) : IFakturaXlClient
{
    public const string HttpClientName = "fakturaxl";
    public static readonly Uri BaseAddress = new("https://program.fakturaxl.pl/api/");
    private const int MaxLimitRetries = 5;

    public async Task<FxlListPage> ListDocuments(string token, DateOnly from, DateOnly to, bool costs, int page, CancellationToken ct)
    {
        // Decyzja 3: przychody według daty wystawienia (0), koszty według daty wpływu (2).
        var xml = await Call(token, "lista_dokumentow", new XElement("dokument",
            new XElement("data_od", D(from)), new XElement("data_do", D(to)), new XElement("rodzaj_faktury_koszty", costs ? "2" : "1"),
            new XElement("pokazuj_wedlug_daty", costs ? "2" : "0"), new XElement("strona", page), new XElement("na_stronie", 500)), ct);
        return FakturaXlXml.List(xml);
    }

    public async Task<string> ReadDocument(string token, long id, CancellationToken ct)
    {
        var xml = await Call(token, "dokument_odczytaj", new XElement("dokument", new XElement("dokument_id", id)), ct);
        if (FakturaXlXml.Code(xml) is not 5) throw Fail(FakturaXlXml.Code(xml));
        return xml.ToString(SaveOptions.DisableFormatting);
    }

    public async Task<(IReadOnlyList<FxlKsefItem> Items, int Pages)> ListKsef(string token, DateOnly from, DateOnly to, int page, CancellationToken ct)
    {
        var xml = await Call(token, "lista_dokumentow_z_ksef", new XElement("dokument",
            new XElement("data_od", D(from)), new XElement("data_do", D(to)), new XElement("strona", page), new XElement("na_stronie", 100)), ct);
        return FakturaXlXml.KsefList(xml);
    }

    public async Task<long> AddKsefToCosts(string token, long ksefId, int? kpirKind, CancellationToken ct)
    {
        var xml = await Call(token, "dodanie_faktury_pobranej_z_ksef", new XElement("dokument", new XElement("id", ksefId),
            new XElement("kpir_rodzaje_kosztow", kpirKind?.ToString(CultureInfo.InvariantCulture) ?? "")), ct);
        // 1 — dodano; 329 — już wcześniej dodana do kosztów (zwraca id istniejącej faktury kosztowej).
        if (FakturaXlXml.Code(xml) is 1 or 329 && long.TryParse(xml.Root?.Element("dokument_id")?.Value, out var id)) return id;
        throw Fail(FakturaXlXml.Code(xml));
    }

    private async Task<XDocument> Call(string token, string method, XElement body, CancellationToken ct)
    {
        body.AddFirst(new XElement("api_token", token));
        for (var attempt = 0; ; attempt++)
        {
            var xml = await gate.Run(token, method, async () =>
            {
                using var http = clients.CreateClient(HttpClientName);
                // Jak curl z CURLOPT_POSTFIELDS w przykładach: surowy XML w treści.
                using var content = new StringContent(body.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/x-www-form-urlencoded");
                using var response = await http.PostAsync(new Uri(BaseAddress, method + ".php"), content, ct);
                if (response.StatusCode is HttpStatusCode.TooManyRequests) return null;
                if (!response.IsSuccessStatusCode) throw new FakturaXlException("http_" + (int)response.StatusCode, "FakturaXL nie odpowiedział poprawnie. Spróbuj później.", true);
                var text = await response.Content.ReadAsStringAsync(ct);
                if (text.Contains(token, StringComparison.Ordinal)) throw new FakturaXlException("invalid_response", "Odpowiedź FakturaXL jest nieprawidłowa.");
                try { return FakturaXlXml.Load(text); }
                catch (XmlException) { throw new FakturaXlException("invalid_response", "Odpowiedź FakturaXL nie jest poprawnym XML."); }
            }, clock, ct);
            // Kod 2: przekroczony limit zapytań — odczekanie i ponowienie.
            if (xml is null || FakturaXlXml.Code(xml) == 2)
            {
                if (attempt >= MaxLimitRetries) throw new FakturaXlException("rate_limited", "FakturaXL odrzuca zapytania z powodu limitu. Spróbuj za kilka minut.", true);
                await Task.Delay(FakturaXlGate.Interval(method) * (attempt + 2), clock, ct);
                continue;
            }
            if (FakturaXlXml.Code(xml) is 3 or 42 or 70 or 73 or 900 or 28 or 13 or 68) throw Fail(FakturaXlXml.Code(xml));
            return xml;
        }
    }

    // Komunikaty dla kodów z dokumentacji („Zwracane kody”).
    public static FakturaXlException Fail(int? code) => code switch
    {
        3 => new("token_invalid", "FakturaXL nie zna tego tokenu API. Sprawdź token w ustawieniach firmy."),
        4 => new("document_missing", "FakturaXL nie ma dokumentu o tym id."),
        13 or 68 => new("date_invalid", "FakturaXL odrzucił format daty."),
        28 => new("range_invalid", "FakturaXL przyjmuje zakres najwyżej 31 dni."),
        42 => new("api_misuse", "FakturaXL zgłasza nieprawidłowe wykorzystanie API (kod 42) — kontakt z pomocą FakturaXL."),
        70 => new("token_blocked", "Token API został zablokowany przez FakturaXL — kontakt z biurem obsługi FakturaXL."),
        73 or 900 => new("unavailable", "FakturaXL jest chwilowo niedostępny (prace albo przerwa). Spróbuj później.", true),
        326 => new("ksef_missing", "FakturaXL nie ma faktury z KSeF o tym id."),
        327 => new("ksef_pending", "FakturaXL jeszcze nie pobrał tej faktury z KSeF. Spróbuj później.", true),
        328 => new("ksef_rejected", "Faktura jest oznaczona w FakturaXL jako „Nie dodawaj”."),
        330 => new("ksef_unsupported", "FakturaXL nie obsługuje tego rodzaju faktury z KSeF."),
        332 => new("ksef_failed", "FakturaXL nie wystawił faktury kosztowej z KSeF."),
        _ => new("error_" + (code?.ToString(CultureInfo.InvariantCulture) ?? "unknown"), $"FakturaXL odrzucił operację (kod {code?.ToString(CultureInfo.InvariantCulture) ?? "brak"}).")
    };

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

// Ochrona tokenu jak klucza DataPort: Data Protection z DPAPI, osobny pierścień kluczy poza repozytorium.
public interface IFakturaXlTokenProtector
{
    string Protect(Guid company, string token);
    string Unprotect(Guid company, string encrypted);
}

public sealed class FakturaXlTokenProtector(IConfiguration config, IHostEnvironment host) : IFakturaXlTokenProtector
{
    private readonly Lazy<IDataProtectionProvider> provider = new(() => Create(config, host));
    private IDataProtector For(Guid company) => provider.Value.CreateProtector("VATowiec.FakturaXL", company.ToString("D"));
    public string Protect(Guid company, string token) => For(company).Protect(token);
    public string Unprotect(Guid company, string encrypted) => For(company).Unprotect(encrypted);

    private static IDataProtectionProvider Create(IConfiguration config, IHostEnvironment host)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Ochrona tokenu FakturaXL wymaga Windows DPAPI.");
        var path = Path.GetFullPath(config["FakturaXl:KeyRingDirectory"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VATowiec", "ServerKeys", "FakturaXL"));
        var root = new DirectoryInfo(host.ContentRootPath);
        while (root.Parent != null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        if (path.Equals(root.FullName, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new SecurityException("Pierścień kluczy FakturaXL musi znajdować się poza repozytorium.");
        return DataProtectionProvider.Create(new DirectoryInfo(path), builder =>
        {
            builder.SetApplicationName("VATowiec.FakturaXL");
            if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi(protectToLocalMachine: false);
            else throw new InvalidOperationException("Wymagana ochrona Windows DPAPI.");
        });
    }
}

public static class FakturaXlRegistration
{
    public static IServiceCollection AddFakturaXl(this IServiceCollection services)
    {
        services.AddSingleton<FakturaXlGate>();
        services.AddSingleton<IFakturaXlTokenProtector, FakturaXlTokenProtector>();
        services.AddScoped<IFakturaXlClient, FakturaXlClient>();
        services.AddHttpClient(FakturaXlClient.HttpClientName, http =>
        {
            http.Timeout = TimeSpan.FromSeconds(120);
            http.MaxResponseContentBufferSize = 50_000_000;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }
}
