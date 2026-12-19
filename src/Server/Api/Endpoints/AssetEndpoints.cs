using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-087: środki trwałe, wartości niematerialne i wyposażenie. Odczyt ViewDocuments, zapis EditDocuments; obliczenia i zapis — AssetService.
public static class AssetEndpoints
{
    public static void MapAssets(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}/assets").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/", (Guid companyId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) => Read(companyId, http, s, async (x, ct) => await x.List(ct)));
        root.MapGet("/new", (Guid companyId, int? documentId, int? lineId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, async (x, ct) => await x.New(documentId, lineId, ct)));
        root.MapGet("/{id:int}", (Guid companyId, int id, HttpContext http, [AsParameters] IncomeTaxRequestServices s) => Read(companyId, http, s, async (x, ct) => await x.Read(id, ct)));
        root.MapGet("/print/{print}", Print);
        root.MapPost("/preview", (Guid companyId, AssetPreviewRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Read(companyId, http, s, async (x, ct) => await x.Preview(value, ct), true));
        root.MapPost("/", (Guid companyId, AssetWriteRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Save(null, value, actor, ct)));
        root.MapPut("/{id:int}", (Guid companyId, int id, AssetWriteRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Save(id, value, actor, ct)));
        root.MapPatch("/{id:int}/fields", (Guid companyId, int id, AssetFieldRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.SaveField(id, value, actor, ct)));
        root.MapDelete("/{id:int}", (Guid companyId, int id, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Delete(id, rowVersion, actor, ct)));
        root.MapPost("/{id:int}/events", (Guid companyId, int id, AssetEventRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.AddEvent(id, value, actor, ct)));
        root.MapPost("/{id:int}/events/{eventId:int}/reverse", (Guid companyId, int id, int eventId, AssetReversalRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Reverse(id, eventId, value, actor, ct)));
        root.MapGet("/proposal", (Guid companyId, int period, HttpContext http, [AsParameters] IncomeTaxRequestServices s) => Read(companyId, http, s, async (x, ct) => await x.Propose(period, ct)));
        root.MapGet("/statements", (Guid companyId, int? year, HttpContext http, [AsParameters] IncomeTaxRequestServices s) => Read(companyId, http, s, async (x, ct) => await x.Statements(year, ct)));
        root.MapPost("/statements", (Guid companyId, AssetStatementRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Approve(value, actor, ct)));
        root.MapPost("/statements/corrections", (Guid companyId, AssetCorrectionRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Correct(value, actor, ct)));
        root.MapDelete("/statements/{id:int}", (Guid companyId, int id, string? rowVersion, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, http, s, async (x, actor, ct) => await x.Withdraw(id, rowVersion, actor, ct)));
    }

    private static async Task<AssetService> Service(CompanyDbContext db, HttpContext http, IncomeTaxRequestServices s) => new(db, s.Clock, await TaxRuleStore.Book(s.System, http.RequestAborted));

    // ADR-087 §8: wydruki według szablonów instalacji (ADR-083); nic nie zapisuje.
    private static async Task<IResult> Print(Guid companyId, string print, int? year, int? id, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        return await IncomeTaxEndpoints.Respond(async () =>
        {
            var (kind, model) = await new AssetPrintService(access.Context, await Service(access.Context, http, s), s.Clock).Build(print, year, id, http.RequestAborted);
            return Results.Content(await PrintTemplateStore.Render(s.System, kind, model, http.RequestAborted), "text/html; charset=utf-8");
        });
    }

    private static async Task<IResult> Read(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<AssetService, CancellationToken, Task<object>> action, bool post = false)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        if (post && !await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var service = await Service(access.Context, http, s);
        return await IncomeTaxEndpoints.Run(() => action(service, http.RequestAborted));
    }

    private static async Task<IResult> Write(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<AssetService, VatEntryActor, CancellationToken, Task<object>> action)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        var service = await Service(access.Context, http, s);
        return await IncomeTaxEndpoints.Run(() => action(service, new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), http.RequestAborted));
    }
}
