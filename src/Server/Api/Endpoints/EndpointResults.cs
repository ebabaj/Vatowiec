using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Vatowiec.Core.Infrastructure.Operations;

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

    /// <summary>Wersja wiersza (rowversion) przesłana jako Base64; niepoprawny zapis daje pustą tablicę (endpoint sprawdza długość).</summary>
    public static byte[] RowVersion(string? base64)
    {
        try { return Convert.FromBase64String(base64 ?? ""); }
        catch (FormatException) { return []; }
    }
}
