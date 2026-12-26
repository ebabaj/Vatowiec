using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-100: kalendarz terminów podatkowych. Odczyt ViewDocuments, oznaczenie „zrobione” EditDocuments z CSRF.
public static class TaxCalendarEndpoints
{
    public static void MapTaxCalendar(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/tax-calendar").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/", Read); // ?from=&to=
        root.MapPost("/marks", Mark);
    }

    private static async Task<TaxCalendarService> Service(CompanyDbContext db, IncomeTaxRequestServices s, CancellationToken ct) =>
        new(db, new CompanyFileStorage(db, s.System, db.CurrentCompanyId!.Value, s.Clock), s.Clock, await TaxRuleStore.Book(s.System, ct), await JpkDefinitionStore.Book(s.System, ct));

    private static async Task<IResult> Read(Guid companyId, DateOnly from, DateOnly to, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await IncomeTaxEndpoints.Respond(async () => Results.Ok(await (await Service(access.Context, s, http.RequestAborted)).Read(from, to, http.RequestAborted)));
    }

    private static async Task<IResult> Mark(Guid companyId, TaxDeadlineMarkRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await IncomeTaxEndpoints.Respond(async () =>
        {
            await (await Service(access.Context, s, http.RequestAborted)).Mark(value, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted);
            return Results.NoContent();
        });
    }
}
