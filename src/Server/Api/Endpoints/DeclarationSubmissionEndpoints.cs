using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-076: wysyłka deklaracji przez bramkę JPK MF (RAPORTY → Deklaracje → „Wyślij do MF”). Odczyt — ViewDocuments; zlecenie,
// podpisany plik, anulowanie i ręczne zakończenie — prawo firmy SubmitDeclarations i CSRF. Środowisko bramki — Ustawienia instalacji → Integracje
// zewnętrzne (security.RegistryConfigurations, „JPK”), czytane przy każdym zleceniu. API nie łączy się z MF.
public static class DeclarationSubmissionEndpoints
{
    public static void Map(RouteGroupBuilder root)
    {
        root.MapGet("/declarations/{id:int}/submission-options", Options);
        root.MapGet("/declarations/{id:int}/submissions", List);
        root.MapPost("/declarations/{id:int}/submissions", Create);
        root.MapGet("/declaration-submissions/{submissionId:int}/init-upload", InitUpload);
        root.MapPost("/declaration-submissions/{submissionId:int}/signed", Sign);
        root.MapPost("/declaration-submissions/{submissionId:int}/cancel", Cancel);
        root.MapPost("/declaration-submissions/{submissionId:int}/abandon", Abandon);
    }

    private const CompanyPermission View = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments;

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, bool submit) =>
        resolver.Resolve(http.UserId(), companyId, View | (submit ? CompanyPermission.SubmitDeclarations : CompanyPermission.None), env.IsDevelopment(), http.RequestAborted);

    private static DeclarationSubmissionService Service(AuthorizedCompanyDatabase access, SystemDbContext system, TimeProvider clock) =>
        new(access.Context, new CompanyFileStorage(access.Context, system, access.Context.CurrentCompanyId!.Value, clock), clock);

    private static Task<string?> Environment(SystemDbContext system, CancellationToken ct) =>
        system.RegistryConfigurations.AsNoTracking().Where(x => x.Source == "JPK").Select(x => x.Environment).SingleOrDefaultAsync(ct);

    private static async Task<IResult> Options(Guid companyId, int id, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var environment = await Environment(system, http.RequestAborted);
        if (environment is null) return Error(503, "jpk_gateway_not_configured", "Brak ustawień bramki JPK. Sprawdź migracje bazy systemowej.");
        var canSubmit = (access.Permissions & CompanyPermission.SubmitDeclarations) != 0;
        // Kwota przychodu (ADR-076 §4.1) — tylko z prawem wysyłki albo parametrów podatkowych, albo dla administratora instalacji.
        var canSeeAmount = canSubmit || (access.Permissions & CompanyPermission.ManageCompanyTaxSettings) != 0
            || await InstallationAdministration.IsAdministrator(system, http.UserId(), http.RequestAborted);
        return await DeclarationEndpoints.Run(async () =>
            Results.Ok(await Service(access, system, clock).Options(id, environment, canSubmit, canSeeAmount, http.RequestAborted)));
    }

    private static async Task<IResult> List(Guid companyId, int id, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await DeclarationEndpoints.Run(async () => Results.Ok(await Service(access, system, clock).List(id, http.RequestAborted)));
    }

    private static async Task<IResult> Create(Guid companyId, int id, DeclarationSubmissionRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await DeclarationEndpoints.Actor(http, system) is not { } actor) return DeclarationEndpoints.NoActor();
        var environment = await Environment(system, http.RequestAborted);
        if (environment is null) return Error(503, "jpk_gateway_not_configured", "Brak ustawień bramki JPK. Sprawdź migracje bazy systemowej.");
        return await DeclarationEndpoints.Run(async () =>
        {
            var (result, replay) = await Service(access, system, clock).Create(id, value, environment, actor, http.RequestAborted);
            return replay ? Results.Ok(result) : Results.Created($"/api/v1/companies/{companyId:D}/declaration-submissions/{result.Id}", result);
        });
    }

    private static async Task<IResult> InitUpload(Guid companyId, int submissionId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        return await DeclarationEndpoints.Run(async () => Results.Ok(await Service(access, system, clock).InitUploadFile(submissionId, http.RequestAborted)));
    }

    private static async Task<IResult> Sign(Guid companyId, int submissionId, DeclarationSignedRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await DeclarationEndpoints.Actor(http, system) is not { } actor) return DeclarationEndpoints.NoActor();
        return await DeclarationEndpoints.Run(async () => Results.Ok(await Service(access, system, clock).Sign(submissionId, value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Cancel(Guid companyId, int submissionId, DeclarationSubmissionCancelRequest? value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await DeclarationEndpoints.Actor(http, system) is not { } actor) return DeclarationEndpoints.NoActor();
        return await DeclarationEndpoints.Run(async () => Results.Ok(await Service(access, system, clock).Cancel(submissionId, value, actor, http.RequestAborted)));
    }

    // Stabilizacja 2: przerwana wysyłka z wynikiem nieustalonym — ręczne zakończenie jako niewysłanej (prawo SubmitDeclarations).
    private static async Task<IResult> Abandon(Guid companyId, int submissionId, DeclarationSubmissionAbandonRequest? value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (await DeclarationEndpoints.Actor(http, system) is not { } actor) return DeclarationEndpoints.NoActor();
        return await DeclarationEndpoints.Run(async () => Results.Ok(await Service(access, system, clock).Abandon(submissionId, value, actor, http.RequestAborted)));
    }
}
