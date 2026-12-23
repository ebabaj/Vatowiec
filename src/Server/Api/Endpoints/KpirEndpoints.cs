using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-082 §3–§5: podatkowa księga przychodów i rozchodów. Endpointy odpowiadają tylko za HTTP (prawa, CSRF, kody błędów);
// wyliczenia i zapis — KpirEntryService (ADR-046). Odczyt ViewDocuments, zapis EditDocuments.
public static class KpirEndpoints
{
    public static void MapKpir(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/documents/{documentId:int}/kpir", State);
        root.MapPost("/documents/{documentId:int}/kpir/proposal", Propose);
        root.MapPost("/documents/{documentId:int}/kpir", Save);
        root.MapPut("/kpir/entries/{entryId:int}", Update);
        root.MapDelete("/kpir/entries/{entryId:int}", Withdraw);
        root.MapGet("/kpir/{period:int}", Month); // ?to=RRRRMM — zakres miesięcy
        root.MapGet("/kpir/{period:int}/pending", Pending);
        root.MapGet("/kpir/{period:int}/pending/months", PendingMonths); // ?to=RRRRMM — liczby przy zakładkach miesięcy
        root.MapPost("/kpir/batch", Batch);
        // ADR-082 §8: spis z natury.
        root.MapGet("/kpir/inventories", Inventories); // ?from=RRRR&to=RRRR
        root.MapGet("/kpir/inventories/{inventoryId:int}", Inventory);
        root.MapPost("/kpir/inventories", CreateInventory);
        root.MapPut("/kpir/inventories/{inventoryId:int}", UpdateInventory);
        root.MapDelete("/kpir/inventories/{inventoryId:int}", DeleteInventory);
        root.MapGet("/kpir/incidental-index", IncidentalIndex); // ?date=RRRR-MM-DD
        // ADR-083: wydruki według szablonów instalacji (HTML).
        root.MapGet("/kpir/print", PrintBook); // ?from=RRRRMM&to=RRRRMM — miesiące jednego roku
        root.MapPost("/kpir/inventories/print", PrintInventory);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, bool edit) =>
        DocumentEndpoints.Resolve(companyId, http, resolver, env, edit);

    private static async Task<VatEntryActor?> Actor(HttpContext http, SystemDbContext system) =>
        await http.AuditActor(system) is { } actor ? new VatEntryActor(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId) : null;

    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (VatEntryException error)
        {
            return error.Errors is { } errors
                ? Results.Json(new { code = error.Code, message = error.Message, errors }, statusCode: error.Status)
                : Error(error.Status, error.Code, error.Message);
        }
        catch (PrintTemplateException error)
        {
            return Error(422, "print_template_failed", error.Message + " Szablon poprawia administrator instalacji: Ustawienia instalacji → Wydruki.");
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "kpir_entry_conflict", "Ktoś zmienił księgę w tym samym czasie. Odśwież ją i ponów zmianę."); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 547 or 2601 or 2627 })
        {
            return Error(409, "kpir_entry_rejected", "Baza odrzuciła zapis księgi (np. dokument usunięty w tym czasie). Odśwież dane i ponów.");
        }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "kpir_busy", "Księgę zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }

    private static async Task<IResult> State(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Read(documentId, http.RequestAborted)));
    }

    private static async Task<IResult> Propose(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Propose(documentId, http.RequestAborted)));
    }

    private static async Task<IResult> Save(Guid companyId, int documentId, KpirSaveRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        return await Run(async () =>
        {
            var (result, replay) = await new KpirEntryService(access.Context, clock).Save(documentId, value, actor, http.RequestAborted);
            return Results.Json(result, statusCode: replay ? 200 : 201);
        });
    }

    private static async Task<IResult> Update(Guid companyId, int entryId, KpirUpdateRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Update(entryId, value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Withdraw(Guid companyId, int entryId, string? rowVersion, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Withdraw(entryId, rowVersion, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Month(Guid companyId, int period, int? to, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Month(period, to, http.RequestAborted)));
    }

    private static async Task<IResult> Pending(Guid companyId, int period, int? to, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Pending(period, to, http.RequestAborted)));
    }

    private static async Task<IResult> PendingMonths(Guid companyId, int period, int? to, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).PendingMonths(period, to, http.RequestAborted)));
    }

    private static async Task<IResult> Batch(Guid companyId, KpirBatchRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        return await Run(async () => Results.Ok(await new KpirEntryService(access.Context, clock).Batch(value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> Inventories(Guid companyId, int from, int? to, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirInventoryService(access.Context, clock).List(from, to ?? from, http.RequestAborted)));
    }

    private static async Task<IResult> Inventory(Guid companyId, int inventoryId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirInventoryService(access.Context, clock).Read(inventoryId, http.RequestAborted)));
    }

    private static async Task<IResult> CreateInventory(Guid companyId, KpirInventoryWriteRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await Run(async () =>
        {
            var (result, replay) = await new KpirInventoryService(access.Context, clock).Create(value, actor, http.RequestAborted);
            return Results.Json(result, statusCode: replay ? 200 : 201);
        });
    }

    private static async Task<IResult> UpdateInventory(Guid companyId, int inventoryId, KpirInventoryWriteRequest? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await Run(async () => Results.Ok(await new KpirInventoryService(access.Context, clock).Update(inventoryId, value, actor, http.RequestAborted)));
    }

    private static async Task<IResult> DeleteInventory(Guid companyId, int inventoryId, string? rowVersion, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await Actor(http, system) is not { } actor) return NoAuditActor();
        return await Run(async () =>
        {
            await new KpirInventoryService(access.Context, clock).Delete(inventoryId, rowVersion, actor, http.RequestAborted);
            return Results.Ok(new KpirInventoryDeleted(inventoryId));
        });
    }

    private static async Task<IResult> IncidentalIndex(Guid companyId, DateOnly date, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await Run(async () => Results.Ok(await new KpirInventoryService(access.Context, clock).IncidentalIndex(date, http.RequestAborted)));
    }

    private static IResult Html(string html) => Results.Content(html, "text/html; charset=utf-8");

    private static async Task<IResult> PrintBook(Guid companyId, int from, int? to, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await Run(async () => Html(await PrintTemplateStore.Render(system, PrintKindCodes.Kpir,
            await new KpirPrintService(access.Context, clock).Book(from, to ?? from, http.RequestAborted), http.RequestAborted)));
    }

    // Arkusz spisu ze stanu formularza (także niezapisanego) — nic nie zapisuje.
    private static async Task<IResult> PrintInventory(Guid companyId, KpirInventoryDraft? value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value is null || (value.Items?.Length ?? 0) > KpirInventoryDraft.MaxItems) return Error(400, "validation_failed", "Brak spisu do wydruku.");
        return await Run(async () =>
        {
            var company = await KpirPrintService.Company(access.Context, value.Date ?? PolishTime.Today(clock), http.RequestAborted);
            return Html(await PrintTemplateStore.Render(system, PrintKindCodes.KpirInventory,
                KpirInventoryPrintModel.Build(value, company, clock.GetUtcNow()), http.RequestAborted));
        });
    }
}
