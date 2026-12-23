using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-092 §11.9: historia zmian kontrahenta na karcie — wyłącznie odczyt niezmiennego audit.ContractorChanges, opisany przez
// ContractorChangeText. PESEL tylko z prawem ManageContractorPesel; potwierdzone ostrzeżenia (WarningJson) nie są pokazywane,
// bo mogą zawierać dane chronione.
public static class ContractorChangeEndpoints
{
    public static void MapContractorChanges(this RouteGroupBuilder companies) =>
        companies.MapGet("/{companyId:guid}/contractors/{contractorId:int}/changes", List).AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);

    private static async Task<IResult> List(Guid companyId, int contractorId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, int offset = 0, int limit = 200)
    {
        if (offset < 0 || offset > 1_000_000 || limit is < 1 or > 200) return Error(400, "invalid_filter", "Nieprawidłowa strona historii zmian.");
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewContractors, env.IsDevelopment(), ct);
        var db = access.Context;
        if (!await db.Contractors.AnyAsync(x => x.Id == contractorId, ct)) return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
        var events = await db.ContractorChanges.AsNoTracking().Where(x => x.ContractorId == contractorId)
            .OrderByDescending(x => x.OccurredAtUtc).ThenBy(x => x.Id).Skip(offset).Take(limit + 1)
            .Select(x => new ContractorChangeEvent(x.Id, x.OccurredAtUtc, x.ActorName, x.RecordType, x.BeforeJson, x.AfterJson)).ToListAsync(ct);
        var page = events.Take(limit).ToArray();
        var parents = ContractorChangeText.ParentIds(page);
        var names = new ContractorChangeNames(
            await db.AddressTypes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct),
            await db.ContactPositions.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct),
            await db.LegalForms.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct),
            await db.PaymentMethods.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Name, ct),
            await db.Contractors.AsNoTracking().Where(x => parents.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct));
        var withPesel = access.Permissions.HasFlag(CompanyPermission.ManageContractorPesel);
        return Results.Ok(new ContractorChangesResponse(contractorId, [.. page.SelectMany(x => ContractorChangeText.Rows(x, names, withPesel))], events.Count > limit));
    }
}
