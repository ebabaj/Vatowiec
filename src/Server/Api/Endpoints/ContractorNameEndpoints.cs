using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;
using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-050: historia nazwy kontrahenta. Zmiana nazwy to nowy wpis z datą „obowiązuje od”;
// poprawka literówki to edycja wpisu. Wpisów nie usuwamy. Przed zapisem, który zmienia nazwę
// strony na zapisanych dokumentach, użytkownik musi zobaczyć ich listę (ConfirmDocuments).
public static class ContractorNameEndpoints
{
    private const string Kind = "ContractorName";
    private const int ImpactListLimit = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapContractorNames(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/contractors/{contractorId:int}/names")
            .AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", List);
        group.MapPost("/impact", Impact);
        group.MapPost("", (Guid companyId, int contractorId, ContractorNameWriteRequest value, HttpContext http, CompanyDatabaseResolver resolver,
            IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Write(companyId, contractorId, null, value, http, resolver, env, csrf, system, clock));
        group.MapPut("/{nameId:int}", (Guid companyId, int contractorId, int nameId, ContractorNameWriteRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Write(companyId, contractorId, nameId, value, http, resolver, env, csrf, system, clock));
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid id, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, bool edit) => resolver.Resolve(http.UserId(), id,
        CompanyPermission.ViewContractors | (edit ? CompanyPermission.EditContractors : CompanyPermission.None), env.IsDevelopment(), http.RequestAborted);

    private static ContractorNameItem Item(ContractorName x, ContractorName? current) =>
        new(x.Id, x.ContractorId, x.ValidFrom, x.Name, current?.Id == x.Id, Convert.ToBase64String(x.RowVersion));

    private static async Task<IResult> List(Guid companyId, int contractorId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var db = access.Context;
        if (!await db.Contractors.AnyAsync(x => x.Id == contractorId, http.RequestAborted))
            return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
        var names = await db.ContractorNames.AsNoTracking().Where(x => x.ContractorId == contractorId).ToListAsync(http.RequestAborted);
        var today = PolishTime.Today(clock);
        var current = ContractorHistory.NameOn(names, today);
        // Na ilu dokumentach (strona albo autor) obowiązuje każda nazwa — ta sama reguła dnia co w podglądzie skutków zmiany.
        var days = await OfContractor(db, contractorId).GroupBy(x => x.IssueDate).Select(x => new { Day = x.Key, Count = x.Count() }).ToListAsync(http.RequestAborted);
        var documents = days.GroupBy(x => ContractorHistory.NameOn(names, x.Day ?? today)?.Id ?? 0).ToDictionary(x => x.Key, x => x.Sum(d => d.Count));
        return Results.Ok(names.OrderByDescending(x => x.ValidFrom).Select(x => Item(x, current) with { Documents = documents.GetValueOrDefault(x.Id) }).ToArray());
    }

    private static async Task<IResult> Impact(Guid companyId, int contractorId, ContractorNameImpactRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var errors = ContractorNameValidation.Validate(value.ValidFrom, value.Name);
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var db = access.Context;
        if (!await db.Contractors.AnyAsync(x => x.Id == contractorId, http.RequestAborted))
            return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
        var names = await db.ContractorNames.AsNoTracking().Where(x => x.ContractorId == contractorId).ToListAsync(http.RequestAborted);
        if (value.NameId is { } id && names.All(x => x.Id != id)) return Error(404, "name_not_found", "Nie znaleziono wpisu historii nazwy.");
        return Results.Ok(await Documents(db, contractorId, names, value.NameId, value.ValidFrom, value.Name.Trim(), clock, http.RequestAborted));
    }

    private static IQueryable<Document> OfContractor(CompanyDbContext db, int contractorId) => db.Documents.AsNoTracking()
        .Where(d => d.AuthorContractorId == contractorId || db.DocumentParties.Any(p => p.DocumentId == d.Id && p.ContractorId == contractorId));

    // Dokumenty, na których nazwa strony (albo autora) zmieni się po zapisie: porównanie nazwy
    // na dzień wystawienia przed zmianą i po niej. Dokument bez daty wystawienia — na dziś.
    internal static async Task<ContractorNameImpactResponse> Documents(CompanyDbContext db, int contractorId, List<ContractorName> names,
        int? nameId, DateOnly validFrom, string name, TimeProvider clock, CancellationToken ct)
    {
        var today = PolishTime.Today(clock);
        var before = names.Select(x => (x.Id, x.ValidFrom, x.Name)).ToList();
        var after = before.Where(x => x.Id != nameId).Append((Id: nameId ?? 0, ValidFrom: validFrom, Name: name)).ToList();
        string? On(List<(int Id, DateOnly ValidFrom, string Name)> list, DateOnly day) =>
            ContractorHistory.On(list.Select(x => Tuple.Create(x.ValidFrom, x.Name)), x => x.Item1, day)?.Item2;
        var documents = await (from d in OfContractor(db, contractorId)
                               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                               orderby d.IssueDate, d.Id
                               select new { d.Id, k.Symbol, d.Number, d.IssueDate }).ToListAsync(ct);
        var changed = documents
            .Select(x => new ContractorNameImpactDocument(x.Id, x.Symbol, x.Number, x.IssueDate,
                On(before, x.IssueDate ?? today), On(after, x.IssueDate ?? today)!))
            .Where(x => !string.Equals(x.NameBefore, x.NameAfter, StringComparison.Ordinal))
            .ToArray();
        return new ContractorNameImpactResponse(changed.Length, changed.Take(ImpactListLimit).ToArray());
    }

    private static async Task<IResult> Write(Guid companyId, int contractorId, int? nameId, ContractorNameWriteRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var errors = ContractorNameValidation.Validate(value.ValidFrom, value.Name);
        byte[] version = [];
        if (nameId.HasValue)
        {
            version = EndpointResults.RowVersion(value.RowVersion);
            if (version.Length != 8 || value.OperationId.HasValue) errors["RowVersion"] = ["Otwórz wpis ponownie, aby pobrać jego wersję."];
        }
        else if (value.OperationId is null || value.OperationId == Guid.Empty || value.RowVersion is not null)
            errors["OperationId"] = ["Nowy wpis wymaga klucza tworzenia i braku RowVersion."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var issuer = await system.InstallationIssuer(http.RequestAborted);
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(http.User.Identity?.Name))
            return Error(503, "audit_identity_unavailable", "Zapis zablokowany: brak identyfikacji wykonawcy.");
        var db = access.Context;
        var name = value.Name.Trim();
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { contractorId, value.ValidFrom, name }))));
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            // Stabilizacja 2 (przegląd §6.1 A12): zerwane połączenie przerywa odczyty i oczekiwanie na blokadę; zapis i zatwierdzenie
            // transakcji — bez anulowania (jedna transakcja, wynik nie może zostać przerwany w połowie zatwierdzania).
            await CompanyWriteLock.Acquire(db, "ContractorDetails", http.RequestAborted);
            var contractor = await db.Contractors.SingleOrDefaultAsync(x => x.Id == contractorId, http.RequestAborted);
            if (contractor is null) return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta.");
            if (!nameId.HasValue)
            {
                var previous = await db.IdempotentOperations.SingleOrDefaultAsync(x => x.ActorId == http.UserId() && x.ActorIssuerId == issuer &&
                    x.OperationKind == Kind && x.OperationId == value.OperationId, http.RequestAborted);
                if (previous is not null) return previous.RequestHash == fingerprint ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                    : Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi. Odśwież listę.");
            }
            var names = await db.ContractorNames.Where(x => x.ContractorId == contractorId).ToListAsync(http.RequestAborted);
            var entity = nameId is { } id ? names.SingleOrDefault(x => x.Id == id) : null;
            if (nameId.HasValue && entity is null) return Error(404, "name_not_found", "Nie znaleziono wpisu historii nazwy.");
            var today = PolishTime.Today(clock);
            if (entity is not null && !entity.RowVersion.SequenceEqual(version)) return Conflict(entity, names, today);
            if (names.Any(x => x.ValidFrom == value.ValidFrom && x.Id != nameId))
                return Error(409, "name_date_taken", "Kontrahent ma już wpis z tą datą „obowiązuje od”. Popraw tamten wpis albo wybierz inną datę.");
            if (entity is not null && entity.ValidFrom == value.ValidFrom && entity.Name == name)
                return Results.Ok(Item(entity, ContractorHistory.NameOn(names, today)));
            var impact = await Documents(db, contractorId, names.ToList(), nameId, value.ValidFrom, name, clock, http.RequestAborted);
            if (impact.Count > 0 && !value.ConfirmDocuments)
                return Results.Json(new
                {
                    code = "documents_affected",
                    message = $"Zmiana dotyczy danych strony na {impact.Count} zapisanych dokumentach. Sprawdź listę i potwierdź zapis.",
                    impact
                }, statusCode: 409);
            var before = entity is null ? null : Snapshot(entity);
            if (entity is null)
            {
                entity = new ContractorName(contractorId, value.ValidFrom, name);
                db.ContractorNames.Add(entity);
                names.Add(entity);
            }
            else entity.Change(value.ValidFrom, name);
            // Nowa wersja kontrahenta: otwarty formularz danych głównych z poprzednią nazwą
            // dostanie konflikt zamiast nadpisać nazwę obowiązującą dziś.
            db.Entry(contractor).Property(x => x.UpdatedAtUtc).IsModified = true;
            await db.SaveChangesAsync();
            db.ContractorChanges.Add(new ContractorChange(contractorId, http.UserId(), issuer, http.User.Identity!.Name!, clock.GetUtcNow(), http.TraceIdentifier,
                before, Snapshot(entity), Kind, entity.Id,
                impact.Count > 0 ? JsonSerializer.Serialize(new { DocumentsAffected = impact.Count, Confirmed = true }) : null));
            var response = Item(entity, ContractorHistory.NameOn(names, today));
            if (!nameId.HasValue)
                db.IdempotentOperations.Add(new IdempotentOperation(value.OperationId!.Value, http.UserId(), issuer, fingerprint, contractorId,
                    JsonSerializer.Serialize(response, Json), Kind));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return nameId.HasValue ? Results.Ok(response)
                : Results.Created($"/api/v1/companies/{companyId}/contractors/{contractorId}/names/{entity.Id}", response);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            return Error(409, "name_conflict", "Inna osoba zmieniła kontrahenta albo wpis. Odśwież historię nazwy.");
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        { return Error(409, "name_date_taken", "Kontrahent ma już wpis z tą datą „obowiązuje od”. Odśwież historię nazwy."); }
        catch (DbUpdateException) { return Error(503, "name_save_failed", "Nie zapisano wpisu ani historii zmian. Ponów operację."); }
    }

    private static string Snapshot(ContractorName x) => JsonSerializer.Serialize(new { x.Id, x.ContractorId, x.ValidFrom, x.Name });

    private static IResult Conflict(ContractorName entity, List<ContractorName> names, DateOnly today) => Results.Json(new
    {
        code = "name_conflict",
        message = "Inna osoba zmieniła wpis. Porównaj dane przed ponownym zapisem.",
        nameCurrent = Item(entity, ContractorHistory.NameOn(names, today))
    }, statusCode: 409);
}
