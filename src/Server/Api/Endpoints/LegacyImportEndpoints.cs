using Vatowiec.Api.Hosting;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-080: IMPORTY → „Import ze starego VATowca”. Endpointy odpowiadają tylko za HTTP; reguły — LegacyImportService i Core.Application/Legacy.
// Decyzja właściciela 2026-12-19: wystarczają prawa edycji dokumentów i kontrahentów, bez osobnego prawa do importu.
public static class LegacyImportEndpoints
{
    private const CompanyPermission Required = CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments | CompanyPermission.ViewContractors | CompanyPermission.EditContractors;

    public static void MapLegacyImport(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/legacy-import").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/", (Guid companyId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, async (x, ct) => await x.Batches(ct)));
        root.MapGet("/{batchId:int}/scan", (Guid companyId, int batchId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, async (x, ct) => await x.Scan(batchId, ct)));
        root.MapPost("/scan", async (Guid companyId, LegacyPackageRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            await s.Csrf.IsValidRequest(http) ? await Read(companyId, http, s, async (x, ct) => await x.Scan(value, ct)) : Error(400, "csrf_invalid", "Nie potwierdzono żądania."));
        root.MapPost("/", Accept);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, IncomeTaxRequestServices s) =>
        s.Resolver.Resolve(http.UserId(), companyId, Required, s.Env.IsDevelopment(), http.RequestAborted);

    private static LegacyImportService Service(AuthorizedCompanyDatabase access, IncomeTaxRequestServices s) =>
        new(access.Context, new CompanyFileStorage(access.Context, s.System, access.Context.CurrentCompanyId!.Value, s.Clock), s.Clock);

    private static async Task<IResult> Read<T>(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<LegacyImportService, CancellationToken, Task<T>> read)
    {
        await using var access = await Resolve(companyId, http, s);
        return await JpkVatEndpoints.Run(async () => Results.Ok(await read(Service(access, s), http.RequestAborted)));
    }

    private static async Task<IResult> Accept(Guid companyId, LegacyPackageRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await Resolve(companyId, http, s);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await JpkVatEndpoints.Run(async () =>
        {
            var (batch, created) = await Service(access, s).Accept(value, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted);
            return created ? Results.Created($"/api/v1/companies/{companyId:D}/legacy-import/{batch.Id}", batch) : Results.Ok(batch);
        });
    }
}
