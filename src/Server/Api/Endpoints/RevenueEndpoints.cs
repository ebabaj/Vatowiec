using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-085: ewidencja przychodów i ryczałt. Endpointy odpowiadają za HTTP (prawa, CSRF, kody błędów); wyliczenia i zapis —
// RevenueEntryService i LumpSumService. Odczyt ViewDocuments, zapis EditDocuments.
public static class RevenueEndpoints
{
    public static void MapRevenueRecords(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/documents/{documentId:int}/revenue-entries", (Guid companyId, int documentId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, ct) => Box(new RevenueEntryService(db, s.Clock).Read(documentId, ct))));
        root.MapPost("/documents/{documentId:int}/revenue-entries/proposal", async (Guid companyId, int documentId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            await s.Csrf.IsValidRequest(http)
                ? await Read(companyId, http, s, (db, ct) => Box(new RevenueEntryService(db, s.Clock).Propose(documentId, ct)))
                : Error(400, "csrf_invalid", "Nie potwierdzono żądania."));
        root.MapPost("/documents/{documentId:int}/revenue-entries", (Guid companyId, int documentId, RevenueSaveRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) => (await new RevenueEntryService(db, s.Clock).Save(documentId, value, actor, ct)).Result));
        root.MapGet("/revenue-entries/{period:int}", (Guid companyId, int period, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, ct) => Box(new RevenueEntryService(db, s.Clock).Month(period, to, ct)))); // ?to=RRRRMM — zakres miesięcy
        root.MapGet("/revenue-entries/{period:int}/pending", (Guid companyId, int period, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, ct) => Box(new RevenueEntryService(db, s.Clock).Pending(period, to, ct))));
        root.MapGet("/revenue-entries/print", (Guid companyId, int from, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Print(companyId, http, s, PrintKindCodes.RevenueRecords, (db, ct) => new RevenuePrintService(db, s.Clock).Records(from, to ?? from, ct)));
        root.MapPost("/revenue-entries", (Guid companyId, RevenueCreateRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) => (await new RevenueEntryService(db, s.Clock).Create(value, actor, ct)).Result));
        root.MapPost("/revenue-entries/batch", (Guid companyId, RevenueBatchRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) =>
            {
                db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
                return await new RevenueEntryService(db, s.Clock).Batch(value, actor, ct);
            }));
        root.MapPut("/revenue-entries/entries/{entryId:int}", (Guid companyId, int entryId, RevenueUpdateRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) => await new RevenueEntryService(db, s.Clock).Update(entryId, value, actor, ct)));
        root.MapDelete("/revenue-entries/entries/{entryId:int}", (Guid companyId, int entryId, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) =>
            {
                await new RevenueEntryService(db, s.Clock).Withdraw(entryId, rowVersion, actor, ct);
                return new IncomeTaxDeleted(entryId);
            }));
    }

    public static void MapLumpSum(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/lump-sum").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/{year:int}", (Guid companyId, int year, int? contactId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, ct) => Box(new LumpSumService(db, s.Clock).Year(year, contactId, ct))));
        root.MapGet("/{year:int}/print", (Guid companyId, int year, int? contactId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Print(companyId, http, s, PrintKindCodes.LumpSum, async (db, ct) =>
            {
                var data = await new LumpSumService(db, s.Clock).Year(year, contactId, ct);
                if (data.Problem is { } problem) throw new VatEntryException(409, "lump_sum_blocked", problem);
                var (company, owner, office) = await IncomeTaxEndpoints.Taxpayer(db, s.System, data.Owners, data.ContactId, year, ct);
                return LumpSumPrintModel.Build(new(company, owner.Name, owner.TaxOfficeCode, office, data, s.Clock.GetUtcNow()));
            }));
        root.MapGet("/calculations", (Guid companyId, int contactId, int period, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, ct) => Box(new LumpSumService(db, s.Clock).History(contactId, period, ct))));
        root.MapPost("/calculations", (Guid companyId, LumpSumSaveRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) => await new LumpSumService(db, s.Clock).Save(value, actor, ct)));
        Items<LumpSumYearDraft>(root, LumpSumItems.Years, async (x, id, value, actor, ct) => await x.SaveYear(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteYear(id, v, actor, ct));
        Items<PrivateRentDraft>(root, LumpSumItems.Rents, async (x, id, value, actor, ct) => await x.SaveRent(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteRent(id, v, actor, ct));
        Items<LumpSumAdjustmentDraft>(root, LumpSumItems.Adjustments, async (x, id, value, actor, ct) => await x.SaveAdjustment(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteAdjustment(id, v, actor, ct));
        Items<IncomeTaxPaymentDraft>(root, LumpSumItems.Payments, async (x, id, value, actor, ct) => await x.SavePayment(id, value, actor, ct), (x, id, v, actor, ct) => x.DeletePayment(id, v, actor, ct));
    }

    private static void Items<T>(RouteGroupBuilder root, string path, Func<LumpSumService, int?, IncomeTaxWriteRequest<T>?, VatEntryActor, CancellationToken, Task<object>> save,
        Func<LumpSumService, int, string?, VatEntryActor, CancellationToken, Task> delete) where T : class
    {
        root.MapPost("/" + path, (Guid companyId, IncomeTaxWriteRequest<T>? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, (db, actor, ct) => save(new(db, s.Clock), null, value, actor, ct)));
        root.MapPut("/" + path + "/{id:int}", (Guid companyId, int id, IncomeTaxWriteRequest<T>? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, (db, actor, ct) => save(new(db, s.Clock), id, value, actor, ct)));
        root.MapDelete("/" + path + "/{id:int}", (Guid companyId, int id, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, actor, ct) =>
            {
                await delete(new(db, s.Clock), id, rowVersion, actor, ct);
                return new IncomeTaxDeleted(id);
            }));
    }

    private static async Task<object> Box<T>(Task<T> task) where T : notnull => await task;

    // Wydruk według szablonu instalacji (ADR-083); nic nie zapisuje.
    private static async Task<IResult> Print(Guid companyId, HttpContext http, IncomeTaxRequestServices s, string kind, Func<CompanyDbContext, CancellationToken, Task<PrintModel>> build)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        return await IncomeTaxEndpoints.Respond(async () => Results.Content(
            await PrintTemplateStore.Render(s.System, kind, await build(access.Context, http.RequestAborted), http.RequestAborted), "text/html; charset=utf-8"));
    }

    private static async Task<IResult> Read(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<CompanyDbContext, CancellationToken, Task<object>> action)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await IncomeTaxEndpoints.Run(() => action(access.Context, http.RequestAborted));
    }

    private static async Task<IResult> Write(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<CompanyDbContext, VatEntryActor, CancellationToken, Task<object>> action)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await IncomeTaxEndpoints.Run(() => action(access.Context, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }
}
