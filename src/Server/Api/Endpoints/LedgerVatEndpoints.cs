using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Endpoints;

// ADR-102: zgodność przychodu z ewidencją VAT — sam odczyt, ViewDocuments.
public static class LedgerVatEndpoints
{
    public static void MapLedgerVat(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/ledger-vat").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/{period:int}", (Guid companyId, int period, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env) =>
            Read(companyId, http, resolver, env, async x => Results.Ok(await x.Read(period, http.RequestAborted))));
        root.MapGet("/{period:int}/months", (Guid companyId, int period, int? to, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env) =>
            Read(companyId, http, resolver, env, async x => Results.Ok(await x.Months(period, to ?? period, http.RequestAborted)))); // ?to=RRRRMM — liczby przy zakładkach miesięcy
    }

    private static async Task<IResult> Read(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, Func<LedgerVatService, Task<IResult>> read)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        return await IncomeTaxEndpoints.Respond(() => read(new(access.Context)));
    }
}
