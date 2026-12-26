using Microsoft.AspNetCore.Antiforgery;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-103: RAPORTY → „Zeznania roczne”. Podgląd ViewDocuments; wpis w pozycji i wytworzenie pliku EditDocuments; numery PESEL — ManageContractorPesel. Wszystko z CSRF (POST).
public static class TaxReturnEndpoints
{
    public static void MapTaxReturns(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/tax-returns").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapPost("/preview", Preview);
        root.MapPost("/", Generate);
        root.MapPost("/fields", Save);
    }

    internal static bool CanPesel(AuthorizedCompanyDatabase access) => access.Permissions.HasFlag(CompanyPermission.ManageContractorPesel);

    private static async Task<TaxReturnService> Service(AuthorizedCompanyDatabase access, SystemDbContext system, TimeProvider clock, CancellationToken ct) =>
        new(access.Context, new CompanyFileStorage(access.Context, system, access.Context.CurrentCompanyId!.Value, clock), clock, await TaxRuleStore.Book(system, ct), CanPesel(access));

    private static async Task<IResult> Preview(Guid companyId, TaxReturnRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await JpkVatEndpoints.Run(async () => Results.Ok(await (await Service(access, system, clock, http.RequestAborted)).Preview(value, http.RequestAborted)));
    }

    private static async Task<IResult> Generate(Guid companyId, TaxReturnRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(async () =>
        {
            var (result, replay) = await (await Service(access, system, clock, http.RequestAborted)).Generate(value, Actor(actor), http.RequestAborted);
            return replay ? Results.Ok(result) : Results.Created($"/api/v1/companies/{companyId:D}/declarations/{result.Declaration.Id}", result);
        });
    }

    private static async Task<IResult> Save(Guid companyId, TaxReturnFieldRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(async () =>
        {
            await (await Service(access, system, clock, http.RequestAborted)).Save(value, Actor(actor), http.RequestAborted);
            return Results.NoContent();
        });
    }

    private static DeclarationActor Actor(AuditActor x) => new(x.Id, x.Issuer, x.Name, x.CorrelationId);
}
