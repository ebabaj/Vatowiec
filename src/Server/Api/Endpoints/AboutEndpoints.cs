using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Api.Endpoints;

// ADR-056: POMOC → O programie. Wersja serwera i ostatnia wykonana migracja bazy systemowej
// (dla zalogowanego) oraz bazy firmy (dla użytkownika z dostępem do profilu firmy).
public static class AboutEndpoints
{
    public static void MapAbout(this WebApplication app)
    {
        app.MapGet("/api/v1/about", async (SystemDbContext system, HttpContext request) =>
        {
            var version = ProductVersionInfo.Of(typeof(AboutEndpoints).Assembly);
            var migrations = await system.Database.GetAppliedMigrationsAsync(request.RequestAborted);
            return Results.Ok(new ServerAboutResponse(version.Version, version.SchemaVersion, version.BuiltAtUtc, migrations.LastOrDefault(),
                version.SourceCommit, version.Build));
        }).RequireAuthorization();

        app.MapGet("/api/v1/companies/{companyId:guid}/about", async (Guid companyId, HttpContext request,
            CompanyDatabaseResolver resolver, IWebHostEnvironment environment) =>
        {
            await using var database = await resolver.Resolve(request.UserId(), companyId,
                CompanyPermission.ViewProfile, environment.IsDevelopment(), request.RequestAborted);
            var migrations = await database.Context.Database.GetAppliedMigrationsAsync(request.RequestAborted);
            return Results.Ok(new CompanyDatabaseVersionResponse(companyId, migrations.LastOrDefault()));
        }).RequireAuthorization().AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
    }
}
