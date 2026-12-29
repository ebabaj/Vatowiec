using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;

namespace Vatowiec.Api.Endpoints;

// ADR-108: zestawienie roczne VAT — sam odczyt, ViewDocuments.
public static class VatYearEndpoints
{
    public static void MapVatYear(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/vat-year").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/{year:int}", Read);
    }

    private static async Task<IResult> Read(Guid companyId, int year, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        var (db, ct) = (access.Context, http.RequestAborted);
        return await IncomeTaxEndpoints.Respond(async () => Results.Ok(await new VatYearService(db, new CompanyFileStorage(db, s.System, db.CurrentCompanyId!.Value, s.Clock), s.Clock,
            await JpkDefinitionStore.Book(s.System, ct)).Read(year, ct)));
    }
}
