using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-049 zasada 2: słowniki dokumentów i kartotekę towarów edytuje użytkownik. Jedno ogólne
// API według definicji kolumn z DocumentDictionaries. Bez usuwania — wpis wyłącza się
// kolumną IsActive (wpis użyty w dokumentach i tak blokuje FK). Audyt w audit.DocumentChanges.
public static class DocumentDictionaryEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, Type> Types = new(StringComparer.Ordinal)
    {
        ["DocumentKinds"] = typeof(DocumentKind),
        ["NumberingSeries"] = typeof(NumberingSeries),
        ["DocumentPartyRoles"] = typeof(DocumentPartyRole),
        ["DocumentRelationKinds"] = typeof(DocumentRelationKind),
        ["DocumentDescriptionKinds"] = typeof(DocumentDescriptionKind),
        ["ExchangeRateKinds"] = typeof(ExchangeRateKind),
        ["VatRates"] = typeof(VatRate),
        ["VatCategories"] = typeof(VatCategory),
        ["VatFaMappings"] = typeof(VatFaMapping),
        ["GtuCodes"] = typeof(GtuCode),
        ["ProcedureCodes"] = typeof(ProcedureCode),
        ["AccountingCategories"] = typeof(AccountingCategory),
        ["ProductGroups"] = typeof(ProductGroup),
        ["Products"] = typeof(Product),
    };

    public static void MapDocumentDictionaries(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/document-dictionaries", async (Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env) =>
        {
            await using (await DocumentEndpoints.Resolve(companyId, http, resolver, env, false)) { }
            return Results.Ok(DocumentDictionaries.All);
        });
        root.MapGet("/document-dictionaries/{name}", (Guid companyId, string name, HttpContext http, CompanyDatabaseResolver resolver,
            IWebHostEnvironment env, string? text, int offset = 0, int limit = 200) => Dispatch(name, new ListCall(companyId, http, resolver, env, text, offset, limit)));
        root.MapPost("/document-dictionaries/{name}", (Guid companyId, string name, DocumentDictionaryWriteRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Dispatch(name, new WriteCall(companyId, null, value, http, resolver, env, csrf, system, clock)));
        root.MapPut("/document-dictionaries/{name}/{id:int}", (Guid companyId, string name, int id, DocumentDictionaryWriteRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Dispatch(name, new WriteCall(companyId, id, value, http, resolver, env, csrf, system, clock)));
    }

    private sealed record ListCall(Guid CompanyId, HttpContext Http, CompanyDatabaseResolver Resolver, IWebHostEnvironment Env, string? Text, int Offset, int Limit);
    private sealed record WriteCall(Guid CompanyId, int? Id, DocumentDictionaryWriteRequest Value, HttpContext Http, CompanyDatabaseResolver Resolver,
        IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System, TimeProvider Clock);

    private static Task<IResult> Dispatch(string name, object call)
    {
        if (DocumentDictionaries.Find(name) is not { } definition || !Types.TryGetValue(name, out var type))
            return Task.FromResult(Error(404, "dictionary_not_found", "Nie ma takiego słownika dokumentów."));
        var method = typeof(DocumentDictionaryEndpoints).GetMethod(call is ListCall ? nameof(List) : nameof(Write), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type);
        return (Task<IResult>)method.Invoke(null, [definition, call])!;
    }

    private static async Task<IResult> List<T>(DocumentDictionaryDefinition definition, ListCall call) where T : class
    {
        await using var access = await DocumentEndpoints.Resolve(call.CompanyId, call.Http, call.Resolver, call.Env, false);
        if (call.Offset is < 0 or > 1_000_000 || call.Limit is < 1 or > 1000 || call.Text?.Length > 256)
            return Error(400, "dictionary_invalid", "Nieprawidłowa strona lub filtr słownika.");
        IQueryable<T> query = access.Context.Set<T>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(call.Text))
        {
            var text = call.Text.Trim();
            var hasName = typeof(T).GetProperty("Name") is not null;
            var code = typeof(T).GetProperty("Code") is not null ? "Code" : typeof(T).GetProperty("Symbol") is not null ? "Symbol" : null;
            if (hasName && code is not null) query = query.Where(x => EF.Property<string>(x, "Name").Contains(text) || EF.Property<string>(x, code).Contains(text));
            else if (hasName) query = query.Where(x => EF.Property<string>(x, "Name").Contains(text));
        }
        var rows = await query.OrderBy(x => EF.Property<int>(x, "Id")).Skip(call.Offset).Take(call.Limit).ToArrayAsync(call.Http.RequestAborted);
        return Results.Ok(rows.Select(x => Row(definition, x)).ToArray());
    }

    private static DocumentDictionaryRow Row(DocumentDictionaryDefinition definition, object entity)
    {
        var type = entity.GetType();
        var values = definition.Columns.ToDictionary(c => c.Name, c => Format(type.GetProperty(c.Name)!.GetValue(entity)));
        return new DocumentDictionaryRow((int)type.GetProperty("Id")!.GetValue(entity)!, values,
            Convert.ToBase64String((byte[])type.GetProperty("RowVersion")!.GetValue(entity)!));
    }

    private static string? Format(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private static object? Parse(Type target, string? raw, string column)
    {
        var value = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        var type = Nullable.GetUnderlyingType(target) ?? target;
        if (value is null)
            return type == typeof(bool) ? column == "IsActive" : type == typeof(string) && IsRequiredText(column) ? "" : null;
        if (type == typeof(string)) return value;
        if (type == typeof(bool)) return value == "true";
        if (type == typeof(int)) return int.Parse(value, CultureInfo.InvariantCulture);
        if (type == typeof(byte)) return byte.Parse(value, CultureInfo.InvariantCulture);
        if (type == typeof(decimal)) return decimal.Parse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        throw new InvalidOperationException("Nieobsługiwany typ kolumny słownika.");
    }

    // Kolumny tekstowe wymagane w bazie (Code, Symbol, Direction, Products.Name) mają w
    // encji typ string; pozostałe teksty są string?. Pusta wartość wymaganej kolumny i tak
    // nie przejdzie walidacji definicji.
    private static bool IsRequiredText(string column) => column is "Code" or "Symbol" or "Direction";

    private static async Task<IResult> Write<T>(DocumentDictionaryDefinition definition, WriteCall call) where T : class, new()
    {
        var http = call.Http;
        await using var access = await DocumentEndpoints.Resolve(call.CompanyId, http, call.Resolver, call.Env, true);
        try { await call.Csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        var value = call.Value;
        var errors = DocumentDictionaries.Validate(definition, value?.Values);
        var create = call.Id is null;
        byte[] version = [];
        try { version = Convert.FromBase64String(value?.RowVersion ?? ""); } catch (FormatException) { }
        if (create ? value?.RowVersion is not null || value?.OperationId is null || value.OperationId == Guid.Empty : version.Length != 8 || value!.OperationId.HasValue)
            errors["RowVersion"] = ["Tworzenie wymaga klucza operacji, edycja bieżącej wersji. Odśwież słownik."];
        if (errors.Count > 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await call.System.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var actor = http.UserId();
        var kind = ("Dict:" + definition.Name)[..Math.Min(32, 5 + definition.Name.Length)];
        var hash = IdentifierChecks.Hash(JsonSerializer.Serialize(new { definition.Name, call.Id, value!.Values }, Json));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "DocumentDictionaries", ct);
            if (create)
            {
                var previous = await db.ContractorCreateOperations.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.ActorId == actor && x.ActorIssuerId == issuer && x.OperationKind == kind && x.OperationId == value.OperationId, ct);
                if (previous is not null)
                    return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                        : Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
            }
            T entity;
            string? before = null;
            if (create) { entity = new T(); db.Set<T>().Add(entity); }
            else
            {
                var found = await db.Set<T>().SingleOrDefaultAsync(x => EF.Property<int>(x, "Id") == call.Id, ct);
                if (found is null) return Error(404, "dictionary_item_not_found", "Nie znaleziono wpisu słownika.");
                var current = Row(definition, found);
                if (!Convert.FromBase64String(current.RowVersion).SequenceEqual(version))
                    return Results.Json(new { code = "dictionary_conflict", message = "Inna osoba zmieniła wpis. Porównaj wersje przed ponownym zapisem.", current }, statusCode: 409);
                entity = found; before = JsonSerializer.Serialize(current.Values, Json);
            }
            foreach (var column in definition.Columns)
            {
                var property = typeof(T).GetProperty(column.Name)!;
                value.Values.TryGetValue(column.Name, out var raw);
                property.SetValue(entity, Parse(property.PropertyType, raw, column.Name));
            }
            var after = Row(definition, entity).Values;
            var afterJson = JsonSerializer.Serialize(after, Json);
            if (before == afterJson) return Results.Ok(Row(definition, entity));
            await db.SaveChangesAsync(ct);
            var response = Row(definition, entity);
            var id = response.Id;
            db.DocumentChanges.Add(new DocumentChange(definition.Name, id, actor, issuer, actorName, call.Clock.GetUtcNow(), http.TraceIdentifier, before, afterJson));
            if (create) db.ContractorCreateOperations.Add(new ContractorCreateOperation(value.OperationId!.Value, actor, issuer, hash, null,
                JsonSerializer.Serialize(response, Json), kind));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Json(response, Json, statusCode: create ? 201 : 200);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Error(409, "dictionary_conflict", "Inna osoba zmieniła wpis. Odśwież słownik.");
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException sql)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return sql.Number switch
            {
                2601 or 2627 => Error(409, "dictionary_key_exists", "Ten kod lub to przypisanie już istnieje w słowniku."),
                547 => Error(400, "dictionary_reference_invalid", "Wartość wskazuje nieistniejący wpis albo narusza ograniczenie słownika."),
                _ => Error(503, "dictionary_save_failed", "Nie zapisano wpisu ani historii zmian. Spróbuj ponownie.")
            };
        }
    }
}
