using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-067: otwarte słowniki kartoteki — stanowiska kontaktu i formy działalności. Odczyt: ViewContractors,
// zmiany: EditContractors + CSRF + wersja, audyt w audit.ContractorChanges (RecordType = encja słownika).
// Nazwy unikalne bez względu na wielkość liter; pozycje programu (Code) nieusuwalne i zawsze aktywne;
// usunąć można tylko nieużywaną pozycję użytkownika.
public static class ContractorDictionaryEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapContractorDictionaries(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/contractor-dictionaries/{name}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", List);
        group.MapPost("", Create);
        group.MapPut("/{id:int}", Update);
        group.MapDelete("/{id:int}", Delete);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, bool edit) =>
        resolver.Resolve(http.UserId(), companyId,
            CompanyPermission.ViewContractors | (edit ? CompanyPermission.EditContractors : CompanyPermission.None), env.IsDevelopment(), http.RequestAborted);

    private static string RecordType(string name) => name == ContractorDictionaries.ContactPositions ? nameof(ContactPosition) : nameof(LegalForm);

    private static IQueryable<ContractorDictionaryItem> Items(CompanyDbContext db, string name) => name == ContractorDictionaries.ContactPositions
        ? db.ContactPositions : db.LegalForms;

    private static Task<bool> InUse(CompanyDbContext db, string name, int id, CancellationToken ct) => name == ContractorDictionaries.ContactPositions
        ? db.ContractorContacts.AnyAsync(x => x.PositionId == id, ct)
        : db.Contractors.AnyAsync(x => x.LegalFormId == id, ct);

    private static ContractorDictionaryItemResponse Response(ContractorDictionaryItem row, bool inUse) =>
        new(row.Id, row.Code, row.Name, row.IsActive, Convert.ToBase64String(row.RowVersion), inUse);

    private static string Snapshot(ContractorDictionaryItem row, bool deleted = false) =>
        JsonSerializer.Serialize(new { row.Id, row.Code, row.Name, row.IsActive, Deleted = deleted });

    // Nazwa porównywana bez wielkości liter i spacji na brzegach (jak indeks w bazie o kolacji CI).
    private static async Task<bool> NameTaken(CompanyDbContext db, string name, string text, int exceptId, CancellationToken ct)
    {
        var key = text.Trim().ToUpperInvariant();
        var names = await Items(db, name).AsNoTracking().Where(x => x.Id != exceptId).Select(x => x.Name).ToListAsync(ct);
        return names.Any(x => x.Trim().ToUpperInvariant() == key);
    }

    private static async Task<IResult> List(Guid companyId, string name, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        if (!ContractorDictionaries.All.Contains(name)) return Error(404, "dictionary_not_found", "Nie ma takiego słownika kartoteki.");
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var db = access.Context;
        var rows = await Items(db, name).AsNoTracking().OrderBy(x => x.Code == null).ThenBy(x => x.Name).ToListAsync(http.RequestAborted);
        var used = name == ContractorDictionaries.ContactPositions
            ? await db.ContractorContacts.AsNoTracking().Where(x => x.PositionId != null).Select(x => x.PositionId!.Value).Distinct().ToListAsync(http.RequestAborted)
            : await db.Contractors.AsNoTracking().Where(x => x.LegalFormId != null).Select(x => x.LegalFormId!.Value).Distinct().ToListAsync(http.RequestAborted);
        return Results.Ok(rows.Select(x => Response(x, used.Contains(x.Id))).ToArray());
    }

    private static async Task<IResult> Create(Guid companyId, string name, ContractorDictionaryCreateRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        if (!ContractorDictionaries.All.Contains(name)) return Error(404, "dictionary_not_found", "Nie ma takiego słownika kartoteki.");
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await Csrf(csrf, http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value.OperationId == Guid.Empty) return Error(400, "validation_failed", "Brak klucza operacji. Odśwież widok.");
        if (ContractorDictionaries.ValidateName(value.Name) is { } invalid) return Error(400, "validation_failed", invalid);
        var (issuer, actorName) = await Actor(system, http);
        if (issuer == Guid.Empty) return Error(503, "audit_identity_unavailable", "Brak identyfikacji instalacji lub wykonawcy. Zapis jest zablokowany.");
        var db = access.Context;
        var kind = RecordType(name);
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorDictionaries", http.RequestAborted);
            var hash = Hash(name + "|" + value.Name.Trim());
            var previous = await db.ContractorCreateOperations.AsNoTracking().SingleOrDefaultAsync(x => x.ActorId == http.UserId() && x.ActorIssuerId == issuer
                && x.OperationKind == kind && x.OperationId == value.OperationId, http.RequestAborted);
            if (previous is not null)
                return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                    : Error(409, "operation_payload_mismatch", "Ta operacja ma inny zapisany wynik. Odśwież słownik.");
            if (await NameTaken(db, name, value.Name, 0, http.RequestAborted)) return Exists();
            ContractorDictionaryItem row = name == ContractorDictionaries.ContactPositions ? new ContactPosition(value.Name) : new LegalForm(value.Name);
            db.Add(row);
            await db.SaveChangesAsync(http.RequestAborted);
            var result = Response(row, false);
            db.ContractorChanges.Add(new ContractorChange(null, http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier,
                null, Snapshot(row), kind, row.Id));
            db.ContractorCreateOperations.Add(new ContractorCreateOperation(value.OperationId, http.UserId(), issuer, hash, null, JsonSerializer.Serialize(result, Json), kind));
            await db.SaveChangesAsync(http.RequestAborted);
            await transaction.CommitAsync(http.RequestAborted);
            return Results.Created($"/api/v1/companies/{companyId}/contractor-dictionaries/{name}/{row.Id}", result);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { return Exists(); }
        catch (DbUpdateException) { return Error(503, "dictionary_save_failed", "Nie zapisano słownika ani audytu. Ponów operację."); }
    }

    private static async Task<IResult> Update(Guid companyId, string name, int id, ContractorDictionaryUpdateRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        if (!ContractorDictionaries.All.Contains(name)) return Error(404, "dictionary_not_found", "Nie ma takiego słownika kartoteki.");
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await Csrf(csrf, http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (ContractorDictionaries.ValidateName(value.Name) is { } invalid) return Error(400, "validation_failed", invalid);
        var (issuer, actorName) = await Actor(system, http);
        if (issuer == Guid.Empty) return Error(503, "audit_identity_unavailable", "Brak identyfikacji instalacji lub wykonawcy. Zapis jest zablokowany.");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorDictionaries", http.RequestAborted);
            var row = await Items(db, name).SingleOrDefaultAsync(x => x.Id == id, http.RequestAborted);
            if (row is null) return Error(404, "dictionary_item_not_found", "Nie ma już tej pozycji w słowniku.");
            if (Convert.ToBase64String(row.RowVersion) != value.RowVersion) return Stale();
            if (row.IsSystem && !value.IsActive) return Error(400, "dictionary_item_system", "Pozycji programu nie można wyłączyć.");
            if (await NameTaken(db, name, value.Name, id, http.RequestAborted)) return Exists();
            var before = Snapshot(row);
            row.Update(value.Name, value.IsActive);
            if (Snapshot(row) == before) return Results.Ok(Response(row, await InUse(db, name, id, http.RequestAborted)));
            db.ContractorChanges.Add(new ContractorChange(null, http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier,
                before, Snapshot(row), RecordType(name), row.Id));
            await db.SaveChangesAsync(http.RequestAborted);
            await transaction.CommitAsync(http.RequestAborted);
            return Results.Ok(Response(row, await InUse(db, name, id, http.RequestAborted)));
        }
        catch (DbUpdateConcurrencyException) { return Stale(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { return Exists(); }
        catch (DbUpdateException) { return Error(503, "dictionary_save_failed", "Nie zapisano słownika ani audytu. Ponów operację."); }
    }

    private static async Task<IResult> Delete(Guid companyId, string name, int id, [Microsoft.AspNetCore.Mvc.FromBody] ContractorDictionaryDeleteRequest value,
        HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        if (!ContractorDictionaries.All.Contains(name)) return Error(404, "dictionary_not_found", "Nie ma takiego słownika kartoteki.");
        await using var access = await Resolve(companyId, http, resolver, env, true);
        if (!await Csrf(csrf, http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var (issuer, actorName) = await Actor(system, http);
        if (issuer == Guid.Empty) return Error(503, "audit_identity_unavailable", "Brak identyfikacji instalacji lub wykonawcy. Zapis jest zablokowany.");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorDictionaries", http.RequestAborted);
            var row = await Items(db, name).SingleOrDefaultAsync(x => x.Id == id, http.RequestAborted);
            if (row is null) return Error(404, "dictionary_item_not_found", "Nie ma już tej pozycji w słowniku.");
            if (Convert.ToBase64String(row.RowVersion) != value.RowVersion) return Stale();
            if (row.IsSystem) return Error(400, "dictionary_item_system", "Pozycji programu nie można usunąć.");
            if (await InUse(db, name, id, http.RequestAborted))
                return Error(409, "dictionary_item_in_use", "Pozycja jest używana — można ją tylko wyłączyć.");
            db.ContractorChanges.Add(new ContractorChange(null, http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier,
                Snapshot(row), Snapshot(row, deleted: true), RecordType(name), row.Id));
            db.Remove(row);
            await db.SaveChangesAsync(http.RequestAborted);
            await transaction.CommitAsync(http.RequestAborted);
            return Results.NoContent();
        }
        catch (DbUpdateConcurrencyException) { return Stale(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 547 })
        { return Error(409, "dictionary_item_in_use", "Pozycja jest używana — można ją tylko wyłączyć."); }
        catch (DbUpdateException) { return Error(503, "dictionary_save_failed", "Nie usunięto pozycji ani nie zapisano audytu. Ponów operację."); }
    }

    private static async Task<(Guid Issuer, string ActorName)> Actor(SystemDbContext system, HttpContext http)
    {
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(http.RequestAborted);
        var actorName = http.User.Identity?.Name;
        return string.IsNullOrWhiteSpace(actorName) ? (Guid.Empty, "") : (issuer, actorName);
    }

    private static IResult Exists() => Error(409, "dictionary_item_exists", "Taka pozycja już jest w słowniku.");
    private static IResult Stale() => Error(409, "dictionary_item_stale", "Ktoś zmienił słownik. Odśwież go i ponów zmianę.");
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static async Task<bool> Csrf(IAntiforgery csrf, HttpContext http)
    { try { await csrf.ValidateRequestAsync(http); return true; } catch (AntiforgeryValidationException) { return false; } }
}
