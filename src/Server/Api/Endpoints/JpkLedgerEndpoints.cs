using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-088: RAPORTY → „Pliki JPK: księga, ryczałt, środki trwałe”. Endpointy odpowiadają tylko za HTTP; dane i plik — JpkLedgerFileService.
// Podgląd ViewDocuments, wytworzenie pliku i uzupełnienie kontrahentów EditDocuments; wszystko z CSRF (POST).
public static class JpkLedgerEndpoints
{
    public static void MapJpkLedgers(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/jpk-ledgers").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapPost("/preview", Preview);
        root.MapPost("/", Generate);
        root.MapPost("/counterparties", Fill);
    }

    private static async Task<JpkLedgerFileService> Service(AuthorizedCompanyDatabase access, IncomeTaxRequestServices s, CancellationToken ct)
    {
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        var files = new CompanyFileStorage(access.Context, s.System, access.Context.CurrentCompanyId!.Value, s.Clock);
        return new(access.Context, files, await TaxRuleStore.Book(s.System, ct), s.Clock);
    }

    private static async Task<IResult> Preview(Guid companyId, JpkLedgerRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await JpkVatEndpoints.Run(async () => Results.Ok(await (await Service(access, s, http.RequestAborted)).Preview(value, http.RequestAborted)));
    }

    private static async Task<IResult> Generate(Guid companyId, JpkLedgerRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(async () =>
        {
            var service = await Service(access, s, http.RequestAborted);
            var (result, replay) = await service.Generate(value, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted);
            return replay ? Results.Ok(result) : Results.Created($"/api/v1/companies/{companyId:D}/declarations/{result.Declaration.Id}", result);
        });
    }

    private static async Task<IResult> Fill(Guid companyId, JpkCounterpartyFillRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        return await IncomeTaxEndpoints.Run(async () =>
            await new JpkCounterpartyFill(access.Context, s.Clock).Fill(value, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }
}
