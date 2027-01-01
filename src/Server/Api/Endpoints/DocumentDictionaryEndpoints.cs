using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-049 zasada 2: słowniki dokumentów i kartotekę towarów edytuje użytkownik. Jedno ogólne
// API według definicji kolumn z DocumentDictionaries. Usunąć można tylko wpis nieużywany
// (ADR-092 §11.25); używany wyłącza się kolumną IsActive. Audyt w audit.DocumentChanges.
public static class DocumentDictionaryEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static IReadOnlyDictionary<string, Type> Types => DocumentDictionaryTableQuery.Types;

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
        // ADR-092 §11.24: brakujące numery serii z włączoną kontrolą ciągłości.
        root.MapGet("/numbering-series/{id:int}/gaps", async (Guid companyId, int id, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock) =>
        {
            await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
            return Results.Ok(await DocumentWriter.SeriesGaps(access.Context, clock, id, http.RequestAborted));
        });
        // ADR-057 krok 6: tabela słownika — sortowanie, autofiltr i porcje po stronie serwera (CSRF jak inne wyszukiwania).
        root.MapPost("/document-dictionaries/{name}/search", (Guid companyId, string name, DocumentDictionarySearchRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system) =>
            Dispatch(name, new SearchCall(companyId, value, null, null, http, resolver, env, csrf, system)));
        root.MapPost("/document-dictionaries/{name}/column-values", (Guid companyId, string name, DocumentDictionaryColumnValuesRequest value,
            HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system) =>
            Dispatch(name, new SearchCall(companyId, value?.Table ?? new(), value?.Column ?? "", value?.Search, http, resolver, env, csrf, system)));
        // ADR-079 §10: liczba wpisów słownika na pasku stanu — pasujące do kryteriów i wszystkie.
        root.MapPost("/document-dictionaries/{name}/count", (Guid companyId, string name, DocumentDictionarySearchRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system) =>
            Dispatch(name, new CountCall(companyId, value, http, resolver, env, csrf, system)));
        root.MapPost("/document-dictionaries/{name}", (Guid companyId, string name, DocumentDictionaryWriteRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Dispatch(name, new WriteCall(companyId, null, value, http, resolver, env, csrf, system, clock)));
        root.MapPut("/document-dictionaries/{name}/{id:int}", (Guid companyId, string name, int id, DocumentDictionaryWriteRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Dispatch(name, new WriteCall(companyId, id, value, http, resolver, env, csrf, system, clock)));
        root.MapDelete("/document-dictionaries/{name}/{id:int}", (Guid companyId, string name, int id, string? rowVersion, string? agreement, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Dispatch(name, new DeleteCall(companyId, id, rowVersion, agreement, http, resolver, env, csrf, system, clock)));
    }

    private sealed record ListCall(Guid CompanyId, HttpContext Http, CompanyDatabaseResolver Resolver, IWebHostEnvironment Env, string? Text, int Offset, int Limit);
    private sealed record SearchCall(Guid CompanyId, DocumentDictionarySearchRequest Value, string? Column, string? Search, HttpContext Http,
        CompanyDatabaseResolver Resolver, IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System);
    private sealed record CountCall(Guid CompanyId, DocumentDictionarySearchRequest Value, HttpContext Http, CompanyDatabaseResolver Resolver,
        IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System);
    private sealed record WriteCall(Guid CompanyId, int? Id, DocumentDictionaryWriteRequest Value, HttpContext Http, CompanyDatabaseResolver Resolver,
        IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System, TimeProvider Clock);
    private sealed record DeleteCall(Guid CompanyId, int Id, string? RowVersion, string? Agreement, HttpContext Http, CompanyDatabaseResolver Resolver,
        IWebHostEnvironment Env, IAntiforgery Csrf, SystemDbContext System, TimeProvider Clock);

    private static Task<IResult> Dispatch(string name, object call)
    {
        if (DocumentDictionaries.Find(name) is not { } definition || !Types.TryGetValue(name, out var type))
            return Task.FromResult(Error(404, "dictionary_not_found", "Nie ma takiego słownika dokumentów."));
        var method = typeof(DocumentDictionaryEndpoints).GetMethod(call switch { ListCall => nameof(List), SearchCall => nameof(Search), CountCall => nameof(Count), DeleteCall => nameof(Delete), _ => nameof(Write) }, BindingFlags.NonPublic | BindingFlags.Static)!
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

    // Column == null — wiersze tabeli (porcja); inaczej lista wartości kolumny bez jej własnego filtra.
    private static async Task<IResult> Search<T>(DocumentDictionaryDefinition definition, SearchCall call) where T : class
    {
        await using var access = await DocumentEndpoints.Resolve(call.CompanyId, call.Http, call.Resolver, call.Env, false);
        if (!await call.Csrf.IsValidRequest(call.Http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var ct = call.Http.RequestAborted;
        var own = await OwnFields(definition, call.System, call.Value, call.Column, ct);
        var table = OwnColumns.With(TableCatalog.Find(TableCatalog.DictionaryId(definition.Name))!, own);
        if (call.Column is { } columnId)
        {
            var column = table.Columns.FirstOrDefault(c => c.Id == columnId);
            if (column == null || !TableFilters.HasValueList(column) || call.Search?.Length > 200 ||
                DocumentDictionaryTableQuery.Search<T>(access.Context, definition, call.Value with { Offset = 0, Limit = 1 }, columnId, own) is not { } values)
                return Error(400, "dictionary_invalid", "Nieprawidłowa kolumna albo kryteria listy wartości.");
            return Results.Ok(await TableFiltering.Values(values.Rows, columnId, values.Key(columnId), call.Search, ct));
        }
        if (DocumentDictionaryTableQuery.Search<T>(access.Context, definition, call.Value, null, own) is not { } found)
            return Error(400, "dictionary_invalid", "Nieprawidłowe kryteria, sortowanie, filtr lub porcja słownika.");
        var rows = await TableSorting.Apply(found.Rows, call.Value.Sort ?? [], found.Key, DocumentDictionaryTableQuery.UniqueKey<T>())
            .Skip(call.Value.Offset).Take(call.Value.Limit).ToArrayAsync(ct);
        return Results.Ok(await WithOwn(access.Context, definition, [.. rows.Select(x => Row(definition, x))], ct));
    }

    // ADR-089 §12: pola własne mają tylko kartoteka towarów i grupy — pozostałe słowniki to konfiguracja, nie dane firmy.
    private static async Task<OwnField[]> OwnFields(DocumentDictionaryDefinition definition, SystemDbContext system, DocumentDictionarySearchRequest value, string? column, CancellationToken ct) =>
        OwnColumns.PlaceOf(TableCatalog.DictionaryId(definition.Name)) is null ? []
            : await JpkDefinitionStore.FieldsFor(system, !string.IsNullOrWhiteSpace(value.Text), null, value.Sort, value.Filters, column, ct);

    private static async Task<DocumentDictionaryRow[]> WithOwn(CompanyDbContext db, DocumentDictionaryDefinition definition, DocumentDictionaryRow[] rows, CancellationToken ct)
    {
        if (OwnColumns.PlaceOf(TableCatalog.DictionaryId(definition.Name)) is not { } place || rows.Length == 0) return rows;
        var values = (await OwnFieldService.Read(db, place, [.. rows.Select(x => x.Id)], ct)).ToLookup(x => x.RecordId, x => x.Value);
        return [.. rows.Select(x => x with { OwnValues = [.. values[x.Id]] })];
    }

    private static async Task<IResult> Count<T>(DocumentDictionaryDefinition definition, CountCall call) where T : class
    {
        await using var access = await DocumentEndpoints.Resolve(call.CompanyId, call.Http, call.Resolver, call.Env, false);
        if (!await call.Csrf.IsValidRequest(call.Http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var ct = call.Http.RequestAborted;
        var own = await OwnFields(definition, call.System, call.Value, null, ct);
        if (DocumentDictionaryTableQuery.Search<T>(access.Context, definition, call.Value with { Offset = 0, Limit = 1 }, null, own) is not { } found ||
            DocumentDictionaryTableQuery.Search<T>(access.Context, definition, new DocumentDictionarySearchRequest(Limit: 1), null) is not { } all)
            return Error(400, "dictionary_invalid", "Nieprawidłowe kryteria, sortowanie, filtr lub porcja słownika.");
        return Results.Ok(new TableCountResponse(await found.Rows.CountAsync(ct), await all.Rows.CountAsync(ct)));
    }

    private static DocumentDictionaryRow Row(DocumentDictionaryDefinition definition, object entity)
    {
        var type = entity.GetType();
        return new DocumentDictionaryRow((int)type.GetProperty("Id")!.GetValue(entity)!, DocumentDictionaryValues.Of(definition, entity),
            Convert.ToBase64String((byte[])type.GetProperty("RowVersion")!.GetValue(entity)!));
    }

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
    private static bool IsRequiredText(string column) => column is "Code" or "Symbol" or "Direction" or "Kind";

    // ADR-069 §4–§5: reguły wymagające odczytu bazy — rodzaju rejestru z wierszami ewidencji nie zmieniamy
    // (wiersze przeszłyby do drugiej listy JPK), a rodzaj dokumentu wskazuje rejestr zgodnego rodzaju.
    private static async Task<IResult?> DatabaseCheck(CompanyDbContext db, string name, int? id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        string? V(string column) => values.TryGetValue(column, out var raw) && !string.IsNullOrWhiteSpace(raw) ? raw.Trim() : null;
        if (name == "VatRegisters" && id is { } registerId &&
            await db.VatRegisters.AsNoTracking().Where(x => x.Id == registerId).Select(x => x.Kind).SingleOrDefaultAsync(ct) is { } kind &&
            kind != V("Kind") && await db.VatRegisterEntries.AnyAsync(x => x.VatRegisterId == registerId, ct))
            return Error(409, "vat_register_kind_locked", "Rejestr ma wiersze ewidencji — jego rodzaju (sprzedaż/zakup) nie można zmienić. Załóż nowy rejestr.");
        if (name == "NumberingSeries" && DocumentNumbering.PatternProblem(V("Pattern")) is { } problem)
            return Results.Json(new { code = "validation_failed", errors = new Dictionary<string, string[]> { ["Pattern"] = [problem] } }, statusCode: 400);
        if (name == "DocumentKinds")
        {
            var errors = new Dictionary<string, string[]>();
            foreach (var (column, expected, label) in new[] { ("DefaultSaleVatRegisterId", VatRegisterKind.Sale, "sprzedaży"), ("DefaultPurchaseVatRegisterId", VatRegisterKind.Purchase, "zakupu") })
                if (V(column) is { } raw && int.TryParse(raw, CultureInfo.InvariantCulture, out var registerRef) &&
                    await db.VatRegisters.AsNoTracking().Where(x => x.Id == registerRef).Select(x => x.Kind).SingleOrDefaultAsync(ct) is { } actual && actual != expected)
                    errors[column] = [$"Wybierz rejestr {label}."];
            if (errors.Count > 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        }
        return null;
    }

    // ADR-092 §11.25: usunięcie wpisu, którego nic nie wskazuje — po jednym pytaniu, ze śladem w historii zmian.
    private static async Task<IResult> Delete<T>(DocumentDictionaryDefinition definition, DeleteCall call) where T : class
    {
        var http = call.Http;
        await using var access = await DocumentEndpoints.Resolve(call.CompanyId, http, call.Resolver, call.Env, true);
        if (!await call.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var version = EndpointResults.RowVersion(call.RowVersion);
        if (version.Length != 8) return Error(400, "dictionary_invalid", "Usunięcie wymaga bieżącej wersji wpisu. Odśwież słownik.");
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await call.System.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "DocumentDictionaries", ct);
            if (await db.Set<T>().SingleOrDefaultAsync(x => EF.Property<int>(x, "Id") == call.Id, ct) is not { } entity)
                return Error(404, "dictionary_item_not_found", "Nie znaleziono wpisu słownika.");
            var current = Row(definition, entity);
            if (!Convert.FromBase64String(current.RowVersion).SequenceEqual(version))
                return Results.Json(new { code = "dictionary_conflict", message = "Inna osoba zmieniła wpis. Sprawdź go przed usunięciem.", current }, statusCode: 409);
            var label = Label(definition, current);
            if (await DictionaryUsage.IsProgramEntry(db, definition.Name, call.Id, current.Values.GetValueOrDefault("Symbol"), ct))
                return Error(409, "dictionary_item_system", $"Wpisu {label} nie można usunąć — program korzysta z niego przy dokumentach, ewidencji VAT i plikach JPK.");
            if (await DictionaryUsage.Of(db, typeof(T), call.Id, ct) is { Length: > 0 } places)
                return Error(409, "dictionary_item_used", $"Wpisu {label} nie można usunąć, bo jest używany — {string.Join("; ", places)}.");
            var token = IdentifierChecks.Hash($"delete|{definition.Name}|{call.Id}|{current.RowVersion}");
            if (call.Agreement != token)
                return DocumentEndpoints.Question(new DocumentConfirmation(token, [new DocumentQuestion("dictionary_delete",
                    $"Usunąć wpis {label} ze słownika „{definition.Label}”? Ślad zostanie w historii zmian.")]));
            // Towar przeniesiony ze starego programu: bez powiązania można go kiedyś przenieść ponownie.
            if (typeof(T) == typeof(Product))
                await db.LegacyRecordLinks.Where(x => x.TargetType == "Product" && x.TargetId == call.Id).ExecuteDeleteAsync(ct);
            db.Remove(entity);
            db.DocumentChanges.Add(new DocumentChange(definition.Name, call.Id, http.UserId(), issuer, actorName, call.Clock.GetUtcNow(), http.TraceIdentifier,
                JsonSerializer.Serialize(current.Values, Json), null));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(current);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Error(409, "dictionary_conflict", "Inna osoba zmieniła wpis. Odśwież słownik.");
        }
        // Ktoś użył wpisu między sprawdzeniem a usunięciem — zatrzymuje to klucz obcy.
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 547 })
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Error(409, "dictionary_item_used", "Wpisu nie można usunąć, bo właśnie został użyty. Odśwież słownik.");
        }
    }

    private static string Label(DocumentDictionaryDefinition definition, DocumentDictionaryRow row) =>
        DocumentDictionaries.ReferenceLabel(DocumentDictionaries.CodeColumn(definition) is { } code ? row.Values.GetValueOrDefault(code) : null, row.Values.GetValueOrDefault("Name"))
            is { Length: > 0 } label ? $"„{label}”" : $"nr {row.Id}";

    private static async Task<IResult> Write<T>(DocumentDictionaryDefinition definition, WriteCall call) where T : class, new()
    {
        var http = call.Http;
        await using var access = await DocumentEndpoints.Resolve(call.CompanyId, http, call.Resolver, call.Env, true);
        if (!await call.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var value = call.Value;
        var errors = DocumentDictionaries.Validate(definition, value?.Values);
        var create = call.Id is null;
        var version = EndpointResults.RowVersion(value?.RowVersion);
        if (create ? value?.RowVersion is not null || value?.OperationId is null || value.OperationId == Guid.Empty : version.Length != 8 || value!.OperationId.HasValue)
            errors["RowVersion"] = ["Tworzenie wymaga klucza operacji, edycja bieżącej wersji. Odśwież słownik."];
        if (errors.Count > 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await call.System.InstallationIssuer(ct);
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
                var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.ActorId == actor && x.ActorIssuerId == issuer && x.OperationKind == kind && x.OperationId == value.OperationId, ct);
                if (previous is not null)
                    return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                        : Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
            }
            if (await DatabaseCheck(db, definition.Name, call.Id, value.Values, ct) is { } rejected) return rejected;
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
            if (create) db.IdempotentOperations.Add(new IdempotentOperation(value.OperationId!.Value, actor, issuer, hash, null,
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
                2601 or 2627 => Error(409, "dictionary_key_exists", "Taki symbol albo takie przypisanie już jest w słowniku (także wśród nieaktywnych). Wpisz inny."),
                547 => Error(400, "dictionary_reference_invalid", "Wartość wskazuje nieistniejący wpis albo narusza ograniczenie słownika."),
                _ => Error(503, "dictionary_save_failed", "Nie zapisano wpisu ani historii zmian. Spróbuj ponownie.")
            };
        }
    }
}
