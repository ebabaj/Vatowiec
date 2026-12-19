using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-086 §5: Ustawienia instalacji → Reguły podatkowe. Tylko administrator instalacji (sprawdzany w bazie przy każdym żądaniu), zapis
// z CSRF, wersją wiersza i niezmiennym audytem (TaxRuleStore). Użytkownik firmy dostaje reguły okresów razem z rozliczeniem roku.
public static class TaxRuleEndpoints
{
    public static void MapTaxRules(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/installation/tax-rules").RequireAuthorization(InstallationAdministration.Policy);
        group.MapGet("", (SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new TaxRuleStore(system, clock).List(ct)));
        group.MapGet("/{id:int}", (int id, SystemDbContext system, TimeProvider clock, CancellationToken ct) => Run(async () => await new TaxRuleStore(system, clock).Details(id, ct)));
        group.MapGet("/built-in", (string? form, string? version) => Run(() => Task.FromResult<object>(TaxRuleStore.BuiltInDetails(form, version))));
        group.MapPost("", (TaxRuleCopyRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Copy(value, actor, ct)));
        group.MapPut("/{id:int}", (int id, TaxRuleWriteRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Save(id, value, actor, ct)));
        group.MapPost("/{id:int}/approve", (int id, TaxRuleVersionRequest? value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) => await x.Approve(id, value, actor, ct)));
        group.MapDelete("/{id:int}", (int id, string? rowVersion, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock) =>
            Write(http, system, csrf, clock, async (x, actor, ct) =>
            {
                await x.Delete(id, rowVersion, actor, ct);
                return new IncomeTaxDeleted(id);
            }));
        group.MapPost("/{id:int}/trial", Trial);
    }

    private static async Task<IResult> Run(Func<Task<object>> action)
    {
        try { return Results.Ok(await action()); }
        catch (VatEntryException error)
        {
            return error.Errors is { } errors
                ? Results.Json(new { code = error.Code, message = error.Message, errors }, statusCode: error.Status)
                : Error(error.Status, error.Code, error.Message);
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "tax_rules_stale", "Ktoś zmienił ten zestaw reguł. Odśwież go i ponów zmianę."); }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "tax_rules_busy", "Reguły podatkowe zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }

    private static async Task<IResult> Write(HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock,
        Func<TaxRuleStore, VatEntryActor, CancellationToken, Task<object>> action)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        return await Run(() => action(new(system, clock), new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }

    // Próbne przeliczenie roku firmy, do której administrator ma dostęp z prawem podglądu dokumentów. Nic nie zapisuje.
    private static async Task<IResult> Trial(int id, TaxRuleTrialRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value is null || value.Year is < 2000 or > 9998) return Error(400, "validation_failed", "Wybierz firmę i rok.");
        await using var access = await DocumentEndpoints.Resolve(value.CompanyId, http, s.Resolver, s.Env, false);
        return await Run(async () =>
        {
            var (set, now, with) = await new TaxRuleStore(s.System, s.Clock).Trial(id, http.RequestAborted);
            return await new TaxRuleTrialService(access.Context, s.Clock).Run(set, now, with, value.Year, http.RequestAborted);
        });
    }
}
