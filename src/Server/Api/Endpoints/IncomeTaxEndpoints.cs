using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// Wspólne zależności żądań zaliczek (wiązane z usług przez [AsParameters]).
public sealed record IncomeTaxRequestServices(CompanyDatabaseResolver Resolver, IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System, TimeProvider Clock);

// ADR-084 §6: zaliczki na podatek dochodowy. Endpointy odpowiadają za HTTP (prawa, CSRF, kody błędów); obliczenie i zapis —
// IncomeTaxService. Odczyt ViewDocuments, zapis EditDocuments; straty z lat ubiegłych — prawo „Parametry podatkowe firmy”
// albo administrator instalacji.
public static class IncomeTaxEndpoints
{
    public static void MapIncomeTax(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/income-tax").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/{year:int}", Year); // ?contactId=&yearEndInventory=
        root.MapGet("/{year:int}/all", Everyone); // ?withInventory=&withoutInventory= (podatnicy, dla których wybrano wariant ze spisem albo bez)
        root.MapGet("/{year:int}/company", Company); // ?withInventory=&withoutInventory= — jak „wszyscy”
        root.MapGet("/{year:int}/print", Print); // ?contactId=&yearEndInventory=
        root.MapGet("/{year:int}/unpaid", Unpaid); // ?contactId=
        root.MapGet("/calculations", History); // ?contactId=&period=
        root.MapPost("/calculations", (Guid companyId, IncomeTaxSaveRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, false, async (x, actor, ct) => await x.Save(value, actor, ct)));
        Items<TaxAdjustmentDraft>(root, IncomeTaxItems.Adjustments, false, async (x, id, value, actor, ct) => await x.SaveAdjustment(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteAdjustment(id, v, actor, ct));
        Items<IncomeTaxPaymentDraft>(root, IncomeTaxItems.Payments, false, async (x, id, value, actor, ct) => await x.SavePayment(id, value, actor, ct), (x, id, v, actor, ct) => x.DeletePayment(id, v, actor, ct));
        Items<TaxSimplifiedBaseDraft>(root, IncomeTaxItems.SimplifiedBases, false, async (x, id, value, actor, ct) => await x.SaveSimplifiedBase(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteSimplifiedBase(id, v, actor, ct));
        Items<TaxOwnValueDraft>(root, IncomeTaxItems.Own, false, async (x, id, value, actor, ct) => await x.SaveOwn(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteOwn(id, v, actor, ct));
        Items<TaxLossDraft>(root, IncomeTaxItems.Losses, true, async (x, id, value, actor, ct) => await x.SaveLoss(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteLoss(id, v, actor, ct));
    }

    private static void Items<T>(RouteGroupBuilder root, string path, bool taxSettings,
        Func<IncomeTaxService, int?, IncomeTaxWriteRequest<T>?, VatEntryActor, CancellationToken, Task<object>> save,
        Func<IncomeTaxService, int, string?, VatEntryActor, CancellationToken, Task> delete) where T : class
    {
        root.MapPost("/" + path, (Guid companyId, IncomeTaxWriteRequest<T>? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, taxSettings, (x, actor, ct) => save(x, null, value, actor, ct)));
        root.MapPut("/" + path + "/{id:int}", (Guid companyId, int id, IncomeTaxWriteRequest<T>? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, taxSettings, (x, actor, ct) => save(x, id, value, actor, ct)));
        root.MapDelete("/" + path + "/{id:int}", (Guid companyId, int id, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, taxSettings, async (x, actor, ct) =>
            {
                await delete(x, id, rowVersion, actor, ct);
                return new IncomeTaxDeleted(id);
            }));
    }

    private static async Task<IncomeTaxService> Service(CompanyDbContext db, HttpContext http, IncomeTaxRequestServices s) =>
        new(db, s.Clock, await TaxRuleStore.Book(s.System, http.RequestAborted));

    private static async Task<IResult> Year(Guid companyId, int year, int? contactId, bool? yearEndInventory, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await Run(async () =>
        {
            var result = await (await Service(access.Context, http, s)).Year(year, contactId, yearEndInventory, http.RequestAborted);
            return result with { CanEditLosses = await TaxSettingsEndpoints.CanEdit(access, s.System, http) };
        });
    }

    private static Dictionary<int, bool> InventoryChoice(int[]? withInventory, int[]? withoutInventory)
    {
        var inventory = new Dictionary<int, bool>();
        foreach (var id in withoutInventory ?? []) inventory[id] = false;
        foreach (var id in withInventory ?? []) inventory[id] = true;
        return inventory;
    }

    // §11.9: cała firma — księga, suma rozliczeń wspólników i limit ksiąg rachunkowych; tylko odczyt.
    private static async Task<IResult> Company(Guid companyId, int year, int[]? withInventory, int[]? withoutInventory, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await Run(async () => await new CompanyTaxService(access.Context, s.Clock, await TaxRuleStore.Book(s.System, http.RequestAborted), new ExchangeRateReader(s.System))
            .IncomeTax(year, InventoryChoice(withInventory, withoutInventory), http.RequestAborted));
    }

    // §11.8: wszyscy podatnicy naraz — do jednej tabeli.
    private static async Task<IResult> Everyone(Guid companyId, int year, int[]? withInventory, int[]? withoutInventory, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await Run(async () =>
        {
            var result = await (await Service(access.Context, http, s)).Everyone(year, InventoryChoice(withInventory, withoutInventory), http.RequestAborted);
            var losses = await TaxSettingsEndpoints.CanEdit(access, s.System, http);
            return result.Select(x => x with { CanEditLosses = losses }).ToArray();
        });
    }

    // ADR-084 §7: rozliczenie roku podatnika według szablonu instalacji (ADR-083); nic nie zapisuje.
    private static async Task<IResult> Print(Guid companyId, int year, int? contactId, bool? yearEndInventory, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await Respond(async () =>
        {
            var ct = http.RequestAborted;
            var data = await (await Service(access.Context, http, s)).Year(year, contactId, yearEndInventory, ct);
            if (data.Problem is { } problem) return Error(409, "income_tax_blocked", problem);
            var (company, owner, office) = await Taxpayer(access.Context, s.System, data.Owners, data.ContactId, year, ct);
            var model = IncomeTaxPrintModel.Build(new(company, owner.Name, owner.TaxOfficeCode, office, data, s.Clock.GetUtcNow()));
            return Results.Content(await PrintTemplateStore.Render(s.System, PrintKindCodes.IncomeTax, model, ct), "text/html; charset=utf-8");
        });
    }

    // Nagłówek wydruku rozliczenia roku: firma na 31 grudnia, właściciel i nazwa jego urzędu skarbowego.
    internal static async Task<(PrintCompany Company, IncomeTaxOwner Owner, string? Office)> Taxpayer(CompanyDbContext db, SystemDbContext system, IncomeTaxOwner[] owners, int? contactId, int year, CancellationToken ct)
    {
        var owner = owners.Single(x => x.ContactId == contactId);
        var office = owner.TaxOfficeCode is { } code ? await system.TaxOffices.AsNoTracking().Where(x => x.Code == code).Select(x => x.Name).SingleOrDefaultAsync(ct) : null;
        return (await KpirPrintService.Company(db, new DateOnly(year, 12, 31), ct), owner, office);
    }

    private static async Task<IResult> Unpaid(Guid companyId, int year, int contactId, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await Run(async () => await (await Service(access.Context, http, s)).Unpaid(year, contactId, http.RequestAborted));
    }

    private static async Task<IResult> History(Guid companyId, int contactId, int period, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await Run(async () => await (await Service(access.Context, http, s)).History(contactId, period, http.RequestAborted));
    }

    private static async Task<IResult> Write(Guid companyId, HttpContext http, IncomeTaxRequestServices s, bool taxSettings,
        Func<IncomeTaxService, VatEntryActor, CancellationToken, Task<object>> action)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, !taxSettings);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (taxSettings && !await TaxSettingsEndpoints.CanEdit(access, s.System, http))
            return Error(403, "tax_settings_permission_denied", "Straty z lat ubiegłych zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        var service = await Service(access.Context, http, s);
        return await Run(() => action(service, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }

    internal static Task<IResult> Run(Func<Task<object>> action) => Respond(async () => Results.Ok(await action()));

    // Kody błędów wspólne dla podatku dochodowego: zaliczki, ewidencja przychodów i ryczałt (ADR-084, ADR-085).
    internal static async Task<IResult> Respond(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (PrintTemplateException error) { return Error(422, "print_template_failed", error.Message + " Szablon poprawia administrator instalacji: Ustawienia instalacji → Wydruki."); }
        catch (VatEntryException error)
        {
            return error.Errors is { } errors
                ? Results.Json(new { code = error.Code, message = error.Message, errors }, statusCode: error.Status)
                : Error(error.Status, error.Code, error.Message);
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "income_tax_item_conflict", "Ktoś zmienił te dane w tym samym czasie. Odśwież ekran i ponów zmianę."); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Error(409, "income_tax_duplicate", "Taki wpis już jest (np. strata albo wybór na ten rok, podstawa od tego miesiąca). Odśwież ekran i zmień istniejący.");
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 547 })
        {
            return Error(409, "income_tax_rejected", "Baza odrzuciła zapis (np. dokument usunięty w tym czasie). Odśwież dane i ponów.");
        }
        catch (SqlException error) when (SqlErrors.IsCompanyLockUnavailable(error)) { return Error(409, "kpir_busy", "Księgę albo rozliczenie zmienia w tej chwili ktoś inny. Spróbuj za chwilę."); }
    }
}
