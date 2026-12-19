using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-081 §2.3: zapłacone składki ZUS właściciela. Odczyt ViewDocuments, zapis EditDocuments, CSRF, wersja wiersza,
// audyt audit.DocumentChanges (RecordType SocialContribution), idempotentne dodanie (OperationKind SocialContribution).
// Zapis, którego miesiąc zapłaty (przed albo po zmianie) jest w zamkniętym okresie PIT, jest odrzucany (ADR-081 §2.2).
public static class SocialContributionEndpoints
{
    private const string OperationKind = "SocialContribution";
    private const string LockResource = "SocialContributions";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapSocialContributions(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/social-contributions").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", List);
        group.MapPost("", Create);
        group.MapPut("/{id:int}", Update);
        group.MapDelete("/{id:int}", Delete);
    }

    private static SocialContributionResponse Item(SocialContribution x) =>
        new(x.Id, x.Period, x.PaidOn, x.Kind, x.Amount, x.PersonName, x.Notes, Convert.ToBase64String(x.RowVersion), x.ContactId, x.Treatment);

    private static string Snapshot(SocialContribution x) => JsonSerializer.Serialize(new { x.Period, x.PaidOn, x.Kind, x.Amount, x.PersonName, x.ContactId, x.Treatment, x.Notes }, Json);

    private static int Month(DateOnly date) => date.Year * 100 + date.Month;

    private static async Task<IResult> List(Guid companyId, int? year, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        var rows = access.Context.SocialContributions.AsNoTracking();
        if (year is { } y) rows = rows.Where(x => x.Period / 100 == y || x.PaidOn.Year == y);
        return Results.Ok((await rows.OrderByDescending(x => x.Period).ThenBy(x => x.Kind).ThenBy(x => x.Id).ToListAsync(http.RequestAborted)).Select(Item).ToArray());
    }

    private static async Task<IResult> Create(Guid companyId, SocialContributionRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        var ct = http.RequestAborted;
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var errors = value?.Validate() ?? new() { ["Period"] = ["Brak danych składki."] };
        if (value?.OperationId is null || value.OperationId == Guid.Empty || value.RowVersion is not null) errors["OperationId"] = ["Dodanie wymaga klucza operacji."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        var hash = IdentifierChecks.Hash(JsonSerializer.Serialize(value! with { OperationId = null }, Json));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == OperationKind && x.OperationId == value!.OperationId, ct);
        if (previous is not null)
            return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                : Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [Month(value!.PaidOn!.Value)], ct) is { } closed) return Error(409, ClosedPeriodGuard.Code, closed);
        if (await OwnerProblem(db, value.ContactId, ct) is { } owner) return owner;
        var row = new SocialContribution();
        Apply(row, value);
        db.SocialContributions.Add(row);
        await db.SaveChangesAsync(ct);
        var response = Item(row);
        db.DocumentChanges.Add(new DocumentChange(OperationKind, row.Id, actor.Id, actor.Issuer, actor.Name, DateTimeOffset.UtcNow, actor.CorrelationId, null, Snapshot(row)));
        db.IdempotentOperations.Add(new IdempotentOperation(value.OperationId!.Value, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(response, Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Json(response, Json, statusCode: 201);
    }

    private static async Task<IResult> Update(Guid companyId, int id, SocialContributionRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        var ct = http.RequestAborted;
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var errors = value?.Validate() ?? new() { ["Period"] = ["Brak danych składki."] };
        if (value?.RowVersion is null || value.OperationId is not null) errors["RowVersion"] = ["Zmiana wymaga bieżącej wersji wpisu. Odśwież listę."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var row = await db.SocialContributions.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return Error(404, "social_contribution_not_found", "Nie znaleziono wpisu składki.");
        if (Convert.ToBase64String(row.RowVersion) != value!.RowVersion)
            return Error(409, "social_contribution_conflict", "Ktoś zmienił ten wpis składki. Odśwież listę i ponów zmianę.");
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [Month(row.PaidOn), Month(value.PaidOn!.Value)], ct) is { } closed) return Error(409, ClosedPeriodGuard.Code, closed);
        if (value.ContactId != row.ContactId && await OwnerProblem(db, value.ContactId, ct) is { } owner) return owner;
        var before = Snapshot(row);
        Apply(row, value);
        var after = Snapshot(row);
        if (before == after) return Results.Ok(Item(row));
        db.DocumentChanges.Add(new DocumentChange(OperationKind, row.Id, actor.Id, actor.Issuer, actor.Name, DateTimeOffset.UtcNow, actor.CorrelationId, before, after));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error(409, "social_contribution_conflict", "Ktoś zmienił ten wpis składki. Odśwież listę i ponów zmianę."); }
        await transaction.CommitAsync(ct);
        return Results.Ok(Item(row));
    }

    private static async Task<IResult> Delete(Guid companyId, int id, string? rowVersion, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        var ct = http.RequestAborted;
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var row = await db.SocialContributions.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null || Convert.ToBase64String(row.RowVersion) != rowVersion)
            return Error(409, "social_contribution_conflict", "Ktoś zmienił albo usunął ten wpis składki. Odśwież listę.");
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [Month(row.PaidOn)], ct) is { } closed) return Error(409, ClosedPeriodGuard.Code, closed);
        db.DocumentChanges.Add(new DocumentChange(OperationKind, row.Id, actor.Id, actor.Issuer, actor.Name, DateTimeOffset.UtcNow, actor.CorrelationId, Snapshot(row), null));
        db.SocialContributions.Remove(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    // ADR-084 §5.6: składka może wskazywać właściciela — kontakt „Właściciel” własnej firmy.
    private static async Task<IResult?> OwnerProblem(CompanyDbContext db, int? contactId, CancellationToken ct) =>
        contactId is not { } id || await db.ContractorContacts.AnyAsync(x => x.Id == id && x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId, ct) ? null
            : Results.Json(new { code = "validation_failed", errors = new Dictionary<string, string[]> { ["ContactId"] = ["Wybierz kontakt „Właściciel” z karty własnej firmy."] } }, statusCode: 400);

    private static void Apply(SocialContribution row, SocialContributionRequest value)
    {
        row.ContactId = value.ContactId;
        row.Treatment = value.Treatment!;
        row.Period = value.Period;
        row.PaidOn = value.PaidOn!.Value;
        row.Kind = value.Kind!;
        row.Amount = value.Amount!.Value;
        row.PersonName = string.IsNullOrWhiteSpace(value.PersonName) ? null : value.PersonName.Trim();
        row.Notes = string.IsNullOrWhiteSpace(value.Notes) ? null : value.Notes.Trim();
    }
}
