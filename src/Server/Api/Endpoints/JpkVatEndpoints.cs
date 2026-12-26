using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-075: RAPORTY → „Plik JPK_VAT”. Endpointy odpowiadają tylko za HTTP; dane i plik — JpkVatFileService (ADR-046).
// Podgląd ViewDocuments, wytworzenie EditDocuments; oba z CSRF (POST).
public static class JpkVatEndpoints
{
    public static void MapJpkVat(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapPost("/jpk-vat/preview", Preview);
        root.MapPost("/jpk-vat", Generate);
    }

    private static async Task<JpkVatFileService> Service(AuthorizedCompanyDatabase access, SystemDbContext system, TimeProvider clock, CancellationToken ct) =>
        new(access.Context, new CompanyFileStorage(access.Context, system, access.Context.CurrentCompanyId!.Value, clock), clock, await JpkDefinitionStore.Book(system, ct));

    // ADR-092 §11.25: wysłane pliki do porównania z ewidencją — czytane dopiero przy zmianie w wysłanym miesiącu.
    internal static Func<CancellationToken, Task<JpkVatFileService>> Files(AuthorizedCompanyDatabase access, SystemDbContext system, TimeProvider clock) => ct => Service(access, system, clock, ct);

    // Wspólne z plikami JPK podatku dochodowego (JpkLedgerEndpoints).
    internal static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (DeclarationException error) { return Error(error.Status, error.Code, error.Message); }
        catch (VatEntryException error) { return Error(error.Status, error.Code, error.Message); }
        catch (FileStorePendingException error)
        {
            return Error(409, "file_store_pending", $"Przygotowuję bazę plików za rok {error.Year}. Spróbuj ponownie za kilka sekund.");
        }
        catch (FileStoreUnavailableException error)
        {
            return error.Deleted ? Error(410, "file_store_deleted", error.Message) : Error(503, "file_store_unavailable", error.Message);
        }
        catch (StoredFileCorruptException error) { return Error(409, "file_store_corrupt", error.Message); }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "declarations_busy", "Tabelę deklaracji zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }

    private static async Task<IResult> Preview(Guid companyId, JpkVatFileRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await (await Service(access, system, clock, http.RequestAborted)).Preview(value, http.RequestAborted)));
    }

    private static async Task<IResult> Generate(Guid companyId, JpkVatFileRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var issuer = await system.InstallationIssuer(http.RequestAborted);
        var name = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(name))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var actor = new DeclarationActor(http.UserId(), issuer, name, http.TraceIdentifier);
        return await Run(async () =>
        {
            var (result, replay) = await (await Service(access, system, clock, http.RequestAborted)).Generate(value, actor, http.RequestAborted);
            return replay ? Results.Ok(result) : Results.Created($"/api/v1/companies/{companyId:D}/declarations/{result.Declaration.Id}", result);
        });
    }
}
