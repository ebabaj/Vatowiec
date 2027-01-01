using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Endpoints;

public static class CompanyEndpoints
{
    public static void MapCompanies(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/companies").RequireAuthorization();
        group.MapGet("", async (HttpContext context, SystemDbContext system) =>
        {
            var userId = context.UserId();
            var rows = await (from access in system.CompanyAccesses.AsNoTracking()
                              join company in system.Companies.AsNoTracking() on access.CompanyId equals company.Id
                              // Bez prawa odczytu firmy (ViewProfile) serwer i tak jej nie otworzy — nie ma jej też na liście.
                              where access.UserId == userId && company.IsActive && (access.Permissions & CompanyPermission.ViewProfile) != 0
                              orderby company.Name
                              select new { company.Id, company.Name, access.Permissions }).ToListAsync(context.RequestAborted);
            return Results.Ok(rows.Select(x => new { companyId = x.Id, name = x.Name, permissions = Permissions(x.Permissions) }));
        });

        group.MapGet("/{companyId:guid}/profile", async (Guid companyId, HttpContext request,
            CompanyDatabaseResolver resolver, IWebHostEnvironment environment) =>
        {
            await using var database = await resolver.Resolve(request.UserId(), companyId,
                CompanyPermission.ViewProfile, environment.IsDevelopment(), request.RequestAborted);
            var profile = await database.Context.CompanyProfiles.AsNoTracking().SingleAsync(request.RequestAborted);
            return Results.Ok(new { profile.CompanyId, profile.Name, profile.Nip, profile.Regon });
        }).AddEndpointFilter(ValidateCompanySource);

        group.MapContractors();
        group.MapContractorDetails();
        group.MapContractorDictionaries();
        group.MapTaxSettings();
        group.MapDocumentSettings();
        group.MapSocialContributions();
        group.MapKpir();
        group.MapIncomeTax();
        group.MapRevenueRecords();
        group.MapLumpSum();
        group.MapAssets();
        group.MapContractorNames();
        group.MapContractorNumberRepair();
        group.MapContractorChanges();
        group.MapContractorFinance();
        group.MapVerifications();
        group.MapDataPort();
        group.MapCompanySms();
        group.MapCurrencies();
        group.MapCompanyBackups();
        group.MapDocuments();
        group.MapDocumentDictionaries();
        group.MapVatRegister();
        group.MapVatEntries();
        group.MapDeclarations();
        group.MapJpkVat();
        group.MapJpkLedgers();
        group.MapEuSummary();
        group.MapTaxReturns();
        group.MapTaxCalendar();
        group.MapLedgerVat();
        group.MapVatYear();
        group.MapOwnFields();
        group.MapLegacyImport();
        group.MapFakturaXl();
        group.MapKsef();
    }


    private static string[] Permissions(CompanyPermission permissions) => Enum.GetValues<CompanyPermission>()
        .Where(x => x != CompanyPermission.None && (permissions & x) == x).Select(x => x.ToString()).ToArray();

    internal static ValueTask<object?> ValidateCompanySource(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.Request.Query.ContainsKey("companyId") ||
            context.HttpContext.Request.Headers.ContainsKey("X-Company-Id") || context.GetArgument<Guid>(0) == Guid.Empty)
            return ValueTask.FromResult<object?>(Results.BadRequest(new { code = "company_context_invalid" }));
        return next(context);
    }
}
