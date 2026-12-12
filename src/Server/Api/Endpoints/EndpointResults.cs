using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Endpoints;

/// <summary>Wspólne odpowiedzi i dane żądania dla endpointów API (ADR-046).</summary>
internal static class EndpointResults
{
    /// <summary>Błąd biznesowy w stałym kształcie <c>{ code, message }</c>, bez szczegółów wyjątku.</summary>
    public static IResult Error(int status, string code, string message) =>
        Results.Json(new { code, message }, statusCode: status);

    /// <summary>Identyfikator zalogowanego użytkownika; endpoint wymaga uwierzytelnienia.</summary>
    public static Guid UserId(this HttpContext http) =>
        Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>
    /// Sprawdza token CSRF żądania; <c>false</c> tylko przy odrzuceniu tokenu. Kod i treść odpowiedzi
    /// zostają przy endpoincie (różne ekrany mają różne komunikaty, klient je pokazuje).
    /// </summary>
    public static async Task<bool> IsValidRequest(this IAntiforgery csrf, HttpContext http)
    {
        try { await csrf.ValidateRequestAsync(http); return true; }
        catch (AntiforgeryValidationException) { return false; }
    }

    /// <summary>Odpowiedź 400 <c>csrf_invalid</c> z komunikatem używanym przez operacje instalacji i firm.</summary>
    public static IResult CsrfInvalid() => Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");

    /// <summary>Zlecający operację usługi Operations (użytkownik i nazwa logowania).</summary>
    public static OperationRequester Requester(this HttpContext http) => new(http.UserId(), http.User.Identity?.Name ?? "");

    /// <summary>
    /// Identyfikator instalacji — przestrzeń identyfikatorów aktorów w audycie baz firm (AGENTS.md §3 pkt 9); brak wiersza
    /// daje <see cref="Guid.Empty"/>, a endpoint odmawia zapisu z audytem. Jedno zapytanie zamiast kopii w endpointach.
    /// </summary>
    public static Task<Guid> InstallationIssuer(this SystemDbContext system, CancellationToken ct) =>
        system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);

    /// <summary>Wykonawca zapisu do audytu (użytkownik, instalacja, nazwa, korelacja); <c>null</c> bez instalacji albo nazwy.</summary>
    public static async Task<AuditActor?> AuditActor(this HttpContext http, SystemDbContext system)
    {
        var issuer = await system.InstallationIssuer(http.RequestAborted);
        var name = http.User.Identity?.Name;
        return issuer == Guid.Empty || string.IsNullOrWhiteSpace(name) ? null : new AuditActor(http.UserId(), issuer, name, http.TraceIdentifier);
    }

    /// <summary>Odpowiedź 503, gdy zapis wymaga audytu, a brak identyfikacji wykonawcy lub instalacji.</summary>
    public static IResult NoAuditActor() => Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");

    /// <summary>Wersja wiersza (rowversion) przesłana jako Base64; niepoprawny zapis daje pustą tablicę (endpoint sprawdza długość).</summary>
    public static byte[] RowVersion(string? base64)
    {
        try { return Convert.FromBase64String(base64 ?? ""); }
        catch (FormatException) { return []; }
    }
}

/// <summary>Wykonawca zapisu w audycie bazy firmy: trwały identyfikator, instalacja, nazwa historyczna i korelacja żądania.</summary>
internal sealed record AuditActor(Guid Id, Guid Issuer, string Name, string CorrelationId);
