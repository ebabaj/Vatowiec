using Vatowiec.Api.Security;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.SharedContracts;

namespace Vatowiec.Api.Endpoints;

// ADR-044 krok 2: zlecenie kopii, harmonogram i przypomnienia. Kopii nie można pobrać przez API.
public static class CompanyBackupEndpoints
{
    public static void MapCompanyBackups(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/backups").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", (Guid companyId, HttpContext http, CompanyBackupService backups) =>
            Handle(() => backups.Status(http.UserId(), companyId, http.RequestAborted)));
        group.MapPost("", async (Guid companyId, CompanyBackupRequest value, HttpContext http, IAntiforgery csrf, CompanyBackupService backups) =>
        {
            if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
            try
            {
                var (operation, created) = await backups.Request(http.Requester(), companyId, value.OperationKey, http.RequestAborted);
                var response = CompanyBackupService.Response(operation);
                return created ? Results.Json(response, statusCode: 202) : Results.Ok(response);
            }
            catch (CompanyOperationException error) { return Error(error); }
        });
        group.MapPut("/schedule", async (Guid companyId, CompanyBackupScheduleRequest value, HttpContext http, IAntiforgery csrf, CompanyBackupService backups) =>
            await csrf.IsValidRequest(http) ? await Handle(() => backups.SaveSchedule(http.Requester(), companyId, value, http.RequestAborted)) : EndpointResults.CsrfInvalid());
        group.MapPost("/reminder/snooze", async (Guid companyId, HttpContext http, IAntiforgery csrf, CompanyBackupService backups) =>
            await csrf.IsValidRequest(http) ? await Handle(() => backups.Snooze(http.UserId(), companyId, http.RequestAborted)) : EndpointResults.CsrfInvalid());
    }

    public static void MapBackupPolicy(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/installation/backup-policy").RequireAuthorization(InstallationAdministration.Policy);
        group.MapGet("", (CompanyBackupService backups, CancellationToken ct) => Handle(() => backups.ReadPolicy(ct)));
        group.MapPut("", async (BackupPolicyRequest value, HttpContext http, IAntiforgery csrf, CompanyBackupService backups) =>
            await csrf.IsValidRequest(http) ? await Handle(() => backups.SavePolicy(http.Requester(), value, http.RequestAborted)) : EndpointResults.CsrfInvalid());
    }

    private static async Task<IResult> Handle<T>(Func<Task<T>> action)
    {
        try { return Results.Ok(await action()); }
        catch (CompanyOperationException error) { return Error(error); }
    }


    private static IResult Error(CompanyOperationException error) =>
        Results.Json(new { code = error.Code, message = error.Message }, statusCode: error.Status);
}
