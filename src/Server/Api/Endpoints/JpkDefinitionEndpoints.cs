using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-089 §3: Ustawienia instalacji → Pliki JPK. Tylko administrator instalacji (sprawdzany w bazie przy każdym żądaniu), zapis z CSRF, wersją wiersza
// i niezmienną historią (JpkDefinitionStore). Próbny plik — na firmie, do której administrator ma dostęp.
public static class JpkDefinitionEndpoints
{
    public static void MapJpkDefinitions(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/installation/jpk-definitions").RequireAuthorization(InstallationAdministration.Policy);
        group.MapGet("", (SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new JpkDefinitionStore(system, clock).List(ct)));
        group.MapGet("/{id:int}", (int id, SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new JpkDefinitionStore(system, clock).Details(id, ct)));
        group.MapGet("/built-in", (string? code, SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new JpkDefinitionStore(system, clock).BuiltInDetails(code, ct)));
        group.MapGet("/{id:int}/export", (int id, SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new JpkDefinitionStore(system, clock).Export(id, ct)));
        group.MapPost("", (JpkDefinitionCreateRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Create(value, actor, ct)));
        group.MapPost("/import", (JpkDefinitionImportRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Import(value, actor, ct)));
        group.MapPut("/{id:int}", (int id, JpkDefinitionWriteRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Save(id, value, actor, ct)));
        group.MapPost("/{id:int}/approve", (int id, JpkDefinitionVersionRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Approve(id, value, actor, ct)));
        group.MapDelete("/{id:int}", (int id, string? rowVersion, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) =>
            {
                await x.Delete(id, rowVersion, actor, ct);
                return new IncomeTaxDeleted(id);
            }));
        group.MapPost("/{id:int}/trial", Trial);
        // ADR-089 §12: Ustawienia instalacji → Pola własne — osobna sekcja, ten sam zapis i ta sama historia.
        var fields = app.MapGroup("/api/v1/installation/own-fields").RequireAuthorization(InstallationAdministration.Policy);
        fields.MapGet("", (SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new JpkDefinitionStore(system, clock).Fields(ct)));
        fields.MapPost("", (OwnFieldWriteRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.CreateField(value, actor, ct)));
        fields.MapPut("/{id:int}", (int id, OwnFieldWriteRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.SaveField(id, value, actor, ct)));
    }

    private static Task<IResult> Run(Func<Task<object>> action) => JpkVatEndpoints.Run(async () =>
    {
        try { return Results.Ok(await action()); }
        catch (DbUpdateConcurrencyException) { return Error(409, "jpk_definition_stale", "Ktoś zmienił tę definicję. Odśwież ją i ponów zmianę."); }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "jpk_definitions_busy", "Definicje plików zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    });

    private static async Task<IResult> Write(HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock, Func<JpkDefinitionStore, VatEntryActor, CancellationToken, Task<object>> action)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        return await Run(() => action(new(system, clock), new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }

    private static async Task<IResult> Trial(int id, JpkDefinitionTrialRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value is null || value.CompanyId == Guid.Empty) return Error(400, "validation_failed", "Wybierz firmę i okres.");
        await using var access = await DocumentEndpoints.Resolve(value.CompanyId, http, s.Resolver, s.Env, false);
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await Run(async () => await new JpkDefinitionStore(s.System, s.Clock).Trial(id, value, access.Context, new CompanyFileStorage(access.Context, s.System, value.CompanyId, s.Clock), http.RequestAborted));
    }
}
