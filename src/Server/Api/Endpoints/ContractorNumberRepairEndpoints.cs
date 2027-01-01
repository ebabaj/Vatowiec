using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-112: naprawa NIP albo numeru VAT UE kontrahenta z dokumentami — podgląd skutków i zapis (ContractorNumberRepairService).
public static class ContractorNumberRepairEndpoints
{
    public static void MapContractorNumberRepair(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/contractors/{contractorId:int}/number-repair").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", (Guid companyId, int contractorId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IdentifierChecks identifiers, TimeProvider clock) =>
            Run(companyId, http, resolver, env, async (db, _, ct) => await new ContractorNumberRepairService(db, identifiers, clock).Start(companyId, contractorId, http.UserId(), ct)));
        group.MapPost("/preview", (Guid companyId, int contractorId, ContractorNumberRepairRequest value, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IdentifierChecks identifiers, TimeProvider clock) =>
            Run(companyId, http, resolver, env, async (db, permissions, ct) => await new ContractorNumberRepairService(db, identifiers, clock).Preview(companyId, contractorId, value, permissions, http.UserId(), ct)));
        group.MapPost("", async (Guid companyId, int contractorId, ContractorNumberRepairRequest value, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf,
            SystemDbContext system, IdentifierChecks identifiers, TimeProvider clock) =>
        {
            if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
            if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
            return await Run(companyId, http, resolver, env, async (db, permissions, ct) =>
                await new ContractorNumberRepairService(db, identifiers, clock).Apply(companyId, contractorId, value, permissions, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), ct));
        });
    }

    private static async Task<IResult> Run(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, Func<CompanyDbContext, CompanyPermission, CancellationToken, Task<object>> action)
    {
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewContractors | CompanyPermission.EditContractors, env.IsDevelopment(), http.RequestAborted);
        try { return Results.Ok(await action(access.Context, access.Permissions, http.RequestAborted)); }
        catch (VatEntryException error) { return Error(error.Status, error.Code, error.Message); }
        catch (DbUpdateConcurrencyException) { return Error(409, "number_repair_stale", "Ktoś zmienił kontrahenta albo jego dokumenty w tym samym czasie. Obejrzyj skutki ponownie."); }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "company_busy", "Dokumenty albo ewidencje zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }
}
