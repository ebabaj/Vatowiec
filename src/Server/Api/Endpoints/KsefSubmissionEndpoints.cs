using System.Text.Json;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-099 §4: wysyłka faktur do KSeF. API sprawdza dokumenty i zapisuje zlecenie z gotowym plikiem; z KSeF łączy się wyłącznie usługa Operations.
public static class KsefSubmissionEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapKsefSubmissions(this RouteGroupBuilder root)
    {
        root.MapPost("/ksef/submissions/preview", Preview);
        root.MapPost("/ksef/submissions", Create);
        root.MapGet("/ksef/submissions/state", State); // ?ids=1,2,3 (identyfikatory dokumentów)
        root.MapPost("/ksef/submissions/{submissionId:int}/close", Close);
        root.MapGet("/ksef/submissions/{submissionId:int}/upo", Upo);
    }

    // Stan wysyłki program odpytuje w tle, więc nie przedłuża on sesji (ApiSecurity.IsPassive, ADR-054).
    public static bool IsState(PathString path) => path.StartsWithSegments("/api/v1/companies", StringComparison.OrdinalIgnoreCase, out var rest) &&
        rest.Value?.Split('/') is ["", var company, var area, var name, var state] && Guid.TryParse(company, out _) && area.Equals("ksef", StringComparison.OrdinalIgnoreCase) &&
        name.Equals("submissions", StringComparison.OrdinalIgnoreCase) && state.Equals("state", StringComparison.OrdinalIgnoreCase);

    private static Task<IResult> Preview(Guid companyId, int[]? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
        DocumentEndpoints.Save(companyId, http, s, async (db, _, _, ct) => value is not { Length: > 0 and <= KsefSendRequest.MaxItems } || value.Distinct().Count() != value.Length ? Count()
            : Results.Json(await new KsefSubmissions(db, s.Clock).Preview(value, ct), Json));

    private static Task<IResult> Create(Guid companyId, KsefSendRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
        DocumentEndpoints.Save(companyId, http, s, async (db, _, actor, ct) => value?.Items is not { Length: > 0 and <= KsefSendRequest.MaxItems } items || items.Any(x => x is null) ||
            items.DistinctBy(x => x.DocumentId).Count() != items.Length ? Count() : Results.Json(await new KsefSubmissions(db, s.Clock).Create(value, actor, ct), Json));

    private static IResult Count() => Error(400, "ksef_submissions_invalid", $"Wybierz od 1 do {KsefSendRequest.MaxItems} różnych faktur.");

    private static Task<IResult> Close(Guid companyId, int submissionId, KsefCloseSubmissionRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
        DocumentEndpoints.Save(companyId, http, s, async (db, _, actor, ct) => Results.Json(await new KsefSubmissions(db, s.Clock).Close(submissionId, value?.Reason, actor, ct), Json));

    private static async Task<IResult> State(Guid companyId, string? ids, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        var parts = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var documents = parts.Select(x => int.TryParse(x, out var id) ? id : 0).Where(x => x > 0).Distinct().ToArray();
        if (documents.Length == 0 || documents.Length != parts.Length || documents.Length > KsefSendRequest.MaxItems) return Count();
        return Results.Json(await new KsefSubmissions(access.Context, s.Clock).Latest(documents, http.RequestAborted), Json);
    }

    private static async Task<IResult> Upo(Guid companyId, int submissionId, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        if (await new KsefSubmissions(access.Context, s.Clock).Upo(submissionId, http.RequestAborted) is not { } upo)
            return Error(404, "ksef_upo_missing", "Usługa nie pobrała jeszcze UPO tej faktury.");
        try
        {
            return await new CompanyFileStorage(access.Context, s.System, companyId, s.Clock).Get(upo.Year, upo.Sha256, http.RequestAborted) is { } file
                ? Results.File(file.Content, "application/xml", $"UPO {upo.KsefNumber}.xml") : Error(404, "ksef_upo_missing", "Nie znaleziono UPO w bazie plików firmy.");
        }
        catch (Exception error) when (error is FileStoreUnavailableException or FileStorePendingException or StoredFileCorruptException) { return Error(409, "ksef_upo_unavailable", error.Message); }
    }
}
