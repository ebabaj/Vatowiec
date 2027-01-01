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
            Read(companyId, http, s, (db, rules, ct) => Box(new RevenueEntryService(db, s.Clock, rules).Read(documentId, ct))));
        root.MapPost("/documents/{documentId:int}/revenue-entries/proposal", async (Guid companyId, int documentId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            await s.Csrf.IsValidRequest(http)
                ? await Read(companyId, http, s, (db, rules, ct) => Box(new RevenueEntryService(db, s.Clock, rules).Propose(documentId, ct)))
                : Error(400, "csrf_invalid", "Nie potwierdzono żądania."));
        root.MapPost("/documents/{documentId:int}/revenue-entries", (Guid companyId, int documentId, RevenueSaveRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) => (await new RevenueEntryService(db, s.Clock, rules).Save(documentId, value, actor, ct)).Result));
        root.MapGet("/revenue-entries/{period:int}", (Guid companyId, int period, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new RevenueEntryService(db, s.Clock, rules).Month(period, to, ct)))); // ?to=RRRRMM — zakres miesięcy
        root.MapGet("/revenue-entries/{period:int}/pending", (Guid companyId, int period, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new RevenueEntryService(db, s.Clock, rules).Pending(period, to, ct))));
        root.MapGet("/revenue-entries/{period:int}/pending/months", (Guid companyId, int period, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new RevenueEntryService(db, s.Clock, rules).PendingMonths(period, to, ct)))); // liczby przy zakładkach miesięcy
        root.MapGet("/revenue-entries/print", (Guid companyId, int from, int? to, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Print(companyId, http, s, PrintKindCodes.RevenueRecords, (db, rules, ct) => new RevenuePrintService(db, s.Clock, rules).Records(from, to ?? from, ct)));
        root.MapPost("/revenue-entries", (Guid companyId, RevenueCreateRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) => (await new RevenueEntryService(db, s.Clock, rules).Create(value, actor, ct)).Result));
        root.MapPost("/revenue-entries/batch", (Guid companyId, RevenueBatchRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) =>
            {
                db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
                return await new RevenueEntryService(db, s.Clock, rules).Batch(value, actor, ct);
            }));
        root.MapPut("/revenue-entries/entries/{entryId:int}", (Guid companyId, int entryId, RevenueUpdateRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) => await new RevenueEntryService(db, s.Clock, rules).Update(entryId, value, actor, ct)));
        root.MapDelete("/revenue-entries/entries/{entryId:int}", (Guid companyId, int entryId, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) =>
            {
                await new RevenueEntryService(db, s.Clock, rules).Withdraw(entryId, rowVersion, actor, ct);
                return new IncomeTaxDeleted(entryId);
            }));
    }

    public static void MapLumpSum(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/lump-sum").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/{year:int}", (Guid companyId, int year, int? contactId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new LumpSumService(db, s.Clock, rules).Year(year, contactId, ct))));
        // §5.1: wszyscy właściciele naraz — do jednej tabeli.
        root.MapGet("/{year:int}/all", (Guid companyId, int year, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new LumpSumService(db, s.Clock, rules).Everyone(year, ct))));
        // ADR-085 §5.2: cała firma — ewidencja, suma rozliczeń właścicieli i limity; tylko odczyt.
        root.MapGet("/{year:int}/company", (Guid companyId, int year, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new CompanyTaxService(db, s.Clock, rules, new ExchangeRateReader(s.System)).LumpSum(year, ct))));
        root.MapGet("/{year:int}/print", (Guid companyId, int year, int? contactId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Print(companyId, http, s, PrintKindCodes.LumpSum, async (db, rules, ct) =>
            {
                var data = await new LumpSumService(db, s.Clock, rules).Year(year, contactId, ct);
                if (data.Problem is { } problem) throw new VatEntryException(409, "lump_sum_blocked", problem);
                var (company, owner, office) = await IncomeTaxEndpoints.Taxpayer(db, s.System, data.Owners, data.ContactId, year, ct);
                return LumpSumPrintModel.Build(new(company, owner.Name, owner.TaxOfficeCode, office, data, s.Clock.GetUtcNow()));
            }));
        root.MapGet("/calculations", (Guid companyId, int contactId, int period, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, (db, rules, ct) => Box(new LumpSumService(db, s.Clock, rules).History(contactId, period, ct))));
        root.MapPost("/calculations", (Guid companyId, LumpSumSaveRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) => await new LumpSumService(db, s.Clock, rules).Save(value, actor, ct)));
        Items<LumpSumYearDraft>(root, LumpSumItems.Years, async (x, id, value, actor, ct) => await x.SaveYear(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteYear(id, v, actor, ct));
        Items<PrivateRentDraft>(root, LumpSumItems.Rents, async (x, id, value, actor, ct) => await x.SaveRent(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteRent(id, v, actor, ct));
        Items<LumpSumAdjustmentDraft>(root, LumpSumItems.Adjustments, async (x, id, value, actor, ct) => await x.SaveAdjustment(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteAdjustment(id, v, actor, ct));
        Items<TaxOwnValueDraft>(root, LumpSumItems.Own, async (x, id, value, actor, ct) => await x.SaveOwn(id, value, actor, ct), (x, id, v, actor, ct) => x.DeleteOwn(id, v, actor, ct));
        Items<IncomeTaxPaymentDraft>(root, LumpSumItems.Payments, async (x, id, value, actor, ct) => await x.SavePayment(id, value, actor, ct), (x, id, v, actor, ct) => x.DeletePayment(id, v, actor, ct));
    }

    private static void Items<T>(RouteGroupBuilder root, string path, Func<LumpSumService, int?, IncomeTaxWriteRequest<T>?, VatEntryActor, CancellationToken, Task<object>> save,
        Func<LumpSumService, int, string?, VatEntryActor, CancellationToken, Task> delete) where T : class
    {
        root.MapPost("/" + path, (Guid companyId, IncomeTaxWriteRequest<T>? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, (db, rules, actor, ct) => save(new(db, s.Clock, rules), null, value, actor, ct)));
        root.MapPut("/" + path + "/{id:int}", (Guid companyId, int id, IncomeTaxWriteRequest<T>? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, (db, rules, actor, ct) => save(new(db, s.Clock, rules), id, value, actor, ct)));
        root.MapDelete("/" + path + "/{id:int}", (Guid companyId, int id, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (db, rules, actor, ct) =>
            {
                await delete(new(db, s.Clock, rules), id, rowVersion, actor, ct);
                return new IncomeTaxDeleted(id);
            }));
    }

    private static async Task<object> Box<T>(Task<T> task) where T : notnull => await task;

    // Wydruk według szablonu instalacji (ADR-083); nic nie zapisuje.
    private static async Task<IResult> Print(Guid companyId, HttpContext http, IncomeTaxRequestServices s, string kind, Func<CompanyDbContext, TaxRuleBook, CancellationToken, Task<PrintModel>> build)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        access.Context.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
        var rules = await TaxRuleStore.Book(s.System, http.RequestAborted);
        return await IncomeTaxEndpoints.Respond(async () => Results.Content(
            await PrintTemplateStore.Render(s.System, kind, await build(access.Context, rules, http.RequestAborted), http.RequestAborted), "text/html; charset=utf-8"));
    }

    private static async Task<IResult> Read(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<CompanyDbContext, TaxRuleBook, CancellationToken, Task<object>> action)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        var rules = await TaxRuleStore.Book(s.System, http.RequestAborted);
        return await IncomeTaxEndpoints.Run(() => action(access.Context, rules, http.RequestAborted));
    }

    private static async Task<IResult> Write(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<CompanyDbContext, TaxRuleBook, VatEntryActor, CancellationToken, Task<object>> action)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        var rules = await TaxRuleStore.Book(s.System, http.RequestAborted);
        return await IncomeTaxEndpoints.Run(() => action(access.Context, rules, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }
}
