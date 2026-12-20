using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Endpoints;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.Api.Hosting;

/// <summary>
/// ADR-090 §10: ostatnie nieoczekiwane błędy serwera, tylko w pamięci. Każdy wpis widzi wyłącznie użytkownik, którego
/// żądanie się nie powiodło. Wpis nie zawiera treści wyjątku, SQL, parametrów ani ścieżek serwera.
/// </summary>
internal sealed class ServerErrorLog(TimeProvider clock)
{
    internal const int Capacity = 200;
    private readonly Lock gate = new();
    private readonly LinkedList<(Guid UserId, ServerErrorResponse Error)> entries = [];

    public void Add(Guid userId, string correlationId, string? operation, Exception error)
    {
        var sql = Chain(error).OfType<SqlException>().FirstOrDefault()?.Number;
        var entry = new ServerErrorResponse(correlationId, clock.GetUtcNow(), operation, SafeStackTrace.Types(error), sql, SafeStackTrace.Frames(error));
        lock (gate)
        {
            entries.AddFirst((userId, entry));
            if (entries.Count > Capacity) entries.RemoveLast();
        }
    }

    public ServerErrorResponse? Find(Guid userId, string correlationId)
    {
        lock (gate) return entries.FirstOrDefault(x => x.UserId == userId && x.Error.CorrelationId == correlationId).Error;
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (Exception? at = error; at is not null; at = at.InnerException) yield return at;
    }
}

internal static partial class ApiDiagnostics
{
    private static readonly string ServerVersion = ProductVersionInfo.Of(typeof(ApiDiagnostics).Assembly).ToHeader();

    /// <summary>
    /// Nagłówki opisu żądania. Musi być pierwszy w potoku: obsługa wyjątków czyści nagłówki i trasę, dlatego operacja jest
    /// odczytana przed wykonaniem żądania, a nagłówki dopisane tuż przed wysłaniem odpowiedzi.
    /// </summary>
    public static WebApplication UseApiDiagnosticHeaders(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api/v1")) return next(context);
            var operation = Operation(context.Request.Method, context.GetEndpoint());
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers[ApiDiagnosticHeaders.CorrelationId] = context.TraceIdentifier;
                if (operation != null) headers[ApiDiagnosticHeaders.Operation] = operation;
                // Wersja serwera nie jest informacją publiczną — tylko dla zalogowanego, jak /about.
                if (context.User.Identity?.IsAuthenticated == true) headers[ApiDiagnosticHeaders.ServerVersion] = ServerVersion;
                return Task.CompletedTask;
            });
            return next(context);
        });
        return app;
    }

    /// <summary>Zapamiętuje błąd przed zamianą na odpowiedź (filtr wyjątku nigdy go nie przechwytuje).</summary>
    public static WebApplication UseServerErrorLog(this WebApplication app)
    {
        var log = app.Services.GetRequiredService<ServerErrorLog>();
        app.Use(async (context, next) =>
        {
            var operation = Operation(context.Request.Method, context.GetEndpoint());
            try { await next(context); }
            catch (Exception error) when (Remember(log, context, operation, error)) { }
        });
        return app;
    }

    private static bool Remember(ServerErrorLog log, HttpContext context, string? operation, Exception error)
    {
        if (context.User.Identity?.IsAuthenticated == true && IsServerFailure(context, error))
            log.Add(context.UserId(), context.TraceIdentifier, operation, error);
        return false;
    }

    // Błędne żądanie, brak praw, konflikt i przerwane żądanie to nie błędy programu (ApiPipeline odpowiada na nie 4xx).
    private static bool IsServerFailure(HttpContext context, Exception error) => error switch
    {
        OperationCanceledException when context.RequestAborted.IsCancellationRequested => false,
        BadHttpRequestException => false,
        CompanyResolutionException { Forbidden: true } => false,
        UserAdministrationException { Status: < 500 } => false,
        DbUpdateConcurrencyException => false,
        _ => true
    };

    // Wzorzec trasy z kodu, np. „POST /api/v1/companies/{companyId}/kpir” — nigdy adres z wartościami.
    internal static string? Operation(string method, Endpoint? endpoint) =>
        (endpoint as RouteEndpoint)?.RoutePattern.RawText is { Length: > 0 } route
            ? $"{method} /{RouteConstraint().Replace(route.Trim('/'), "{$1}")}" : null;

    [GeneratedRegex(@"\{\*{0,2}([A-Za-z]+)[^}]*\}")]
    private static partial Regex RouteConstraint();

    public static void MapServerErrors(this WebApplication app) =>
        app.MapGet("/api/v1/diagnostics/errors/{correlationId}", (string correlationId, HttpContext http, ServerErrorLog log) =>
            log.Find(http.UserId(), correlationId) is { } error ? Results.Ok(error)
                : EndpointResults.Error(404, "server_error_not_found", "Serwer nie pamięta już opisu tego błędu."))
            .RequireAuthorization();
}
