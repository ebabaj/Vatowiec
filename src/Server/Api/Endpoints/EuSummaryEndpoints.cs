using Microsoft.AspNetCore.Antiforgery;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-096: RAPORTY → „VAT-UE”. Podgląd ViewDocuments; decyzje przy dokumentach i wytworzenie pliku EditDocuments; wszystko z CSRF (POST).
public static class EuSummaryEndpoints
{
    public static void MapEuSummary(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/eu-summary").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapPost("/preview", Preview);
        root.MapPost("/", Generate);
        root.MapPost("/decisions", Decide);
    }

    private static EuSummaryService Service(AuthorizedCompanyDatabase access, SystemDbContext system, TaxIdentifierValidator validator, TimeProvider clock) =>
        new(access.Context, system, new CompanyFileStorage(access.Context, system, access.Context.CurrentCompanyId!.Value, clock), validator, clock);

    private static async Task<IResult> Preview(Guid companyId, EuSummaryRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TaxIdentifierValidator validator, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await JpkVatEndpoints.Run(async () => Results.Ok(await Service(access, system, validator, clock).Preview(value, http.RequestAborted)));
    }

    private static async Task<IResult> Generate(Guid companyId, EuSummaryRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TaxIdentifierValidator validator, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(async () =>
        {
            var (result, replay) = await Service(access, system, validator, clock).Generate(value, Actor(actor), http.RequestAborted);
            return replay ? Results.Ok(result) : Results.Created($"/api/v1/companies/{companyId:D}/declarations/{result.Declaration.Id}", result);
        });
    }

    private static async Task<IResult> Decide(Guid companyId, EuSummaryDecisionRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TaxIdentifierValidator validator, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(async () => { await Service(access, system, validator, clock).Decide(value, Actor(actor), http.RequestAborted); return Results.NoContent(); });
    }

    private static DeclarationActor Actor(AuditActor x) => new(x.Id, x.Issuer, x.Name, x.CorrelationId);
}
