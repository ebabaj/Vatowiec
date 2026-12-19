using Vatowiec.Api.Hosting;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-089 §5: wartości pól własnych przy wpisach księgi i ewidencji przychodów, środkach trwałych (prawa dokumentów) i kontrahentach (prawa kartoteki).
public static class OwnFieldEndpoints
{
    public static void MapOwnFields(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/own-fields").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/{place}", List);
        root.MapPut("/{place}/{recordId:int}", Save);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, string place, HttpContext http, IncomeTaxRequestServices s, bool write) => place == OwnFieldPlaces.Contractor
        ? s.Resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewContractors | (write ? CompanyPermission.EditContractors : CompanyPermission.None), s.Env.IsDevelopment(), http.RequestAborted)
        : DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, write);

    // RecordId — wartości jednego rekordu, bez niego — wszystkich rekordów miejsca (do kolumn tabeli).
    private static async Task<IResult> List(Guid companyId, string place, int? recordId, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await Resolve(companyId, place, http, s, false);
        return await IncomeTaxEndpoints.Run(async () =>
            await new OwnFieldService(access.Context, await JpkDefinitionStore.ActiveFields(s.System, http.RequestAborted), s.Clock).List(place, recordId is { } id ? [id] : null, http.RequestAborted));
    }

    private static async Task<IResult> Save(Guid companyId, string place, int recordId, OwnValuesRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await Resolve(companyId, place, http, s, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await IncomeTaxEndpoints.Run(async () => await new OwnFieldService(access.Context, await JpkDefinitionStore.ActiveFields(s.System, http.RequestAborted), s.Clock)
            .Save(place, recordId, value, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }
}
