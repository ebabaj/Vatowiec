using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-072/073: tabela wytworzonych deklaracji (RAPORTY → Deklaracje). Endpointy odpowiadają tylko za HTTP;
// zapis i odczyt — DeclarationService i CompanyFileStorage (ADR-046). Odczyt ViewDocuments, zmiany EditDocuments i CSRF.
public static class DeclarationEndpoints
{
    public static void MapDeclarations(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/declarations", List);
        root.MapPost("/declarations", Add);
        root.MapPatch("/declarations/{id:int}/fields", UpdateField);
        root.MapPost("/declarations/{id:int}/upo", AttachUpo);
        root.MapDelete("/declarations/{id:int}", Delete);
        root.MapGet("/declarations/{id:int}/files/{kind}", File);
        DeclarationSubmissionEndpoints.Map(root);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, bool edit) =>
        DocumentEndpoints.Resolve(companyId, http, resolver, env, edit);

    private static DeclarationService Service(AuthorizedCompanyDatabase access, SystemDbContext system, TimeProvider clock) =>
        new(access.Context, new CompanyFileStorage(access.Context, system, access.Context.CurrentCompanyId!.Value, clock), clock);

    internal static async Task<DeclarationActor?> Actor(HttpContext http, SystemDbContext system)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(http.RequestAborted);
        var name = http.User.Identity?.Name;
        return issuer == Guid.Empty || string.IsNullOrWhiteSpace(name) ? null : new DeclarationActor(http.UserId(), issuer, name, http.TraceIdentifier);
    }

    internal static IResult NoActor() => Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");

    internal static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (DeclarationException error) { return Error(error.Status, error.Code, error.Message); }
        catch (FileStorePendingException error)
        {
            return Error(409, "file_store_pending", $"Przygotowuję bazę plików za rok {error.Year}. Spróbuj ponownie za kilka sekund.");
        }
        catch (FileStoreUnavailableException error)
        {
            return error.Deleted ? Error(410, "file_store_deleted", error.Message) : Error(503, "file_store_unavailable", error.Message);
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "declaration_changed", "Deklaracja zmieniła się w tym czasie. Odśwież listę."); }
        catch (SqlException error) when (error.Number == 51002) { return Error(409, "declarations_busy", "Tabelę deklaracji zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }

    private static async Task<IResult> List(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await Service(access, system, clock).List(http.RequestAborted)));
    }

    private static async Task<IResult> Add(Guid companyId, DeclarationAddRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () =>
        {
            var (result, replay) = await Service(access, system, clock).Add(value, actor, http.RequestAborted);
            return replay ? Results.Ok(result) : Results.Created($"/api/v1/companies/{companyId:D}/declarations/{result.Id}", result);
        });
    }

    private static async Task<IResult> UpdateField(Guid companyId, int id, DeclarationFieldRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () => Results.Ok(await Service(access, system, clock).UpdateField(id, value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> AttachUpo(Guid companyId, int id, DeclarationUpoRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () => Results.Ok(await Service(access, system, clock).AttachUpo(id, value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Delete(Guid companyId, int id, string? rowVersion, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await Actor(http, system) is not { } actor) return NoActor();
        return await Run(async () =>
        {
            await Service(access, system, clock).Delete(id, rowVersion, actor, http.RequestAborted);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> File(Guid companyId, int id, string kind, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await Service(access, system, clock).File(id, kind, http.RequestAborted)));
    }
}
