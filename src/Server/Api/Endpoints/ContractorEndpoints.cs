using Vatowiec.Core.Infrastructure.Contractors;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

public static class ContractorEndpoints
{
    public static void MapContractors(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/contractors")
            .AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", (Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment environment,
            string? q, string? country, bool? active, int? parentId, int? excludeId, int offset = 0, int limit = 50) =>
            List(companyId, http, resolver, environment, q, country, active, parentId, excludeId, offset, limit));
        group.MapPost("/search", Search);
        group.MapPost("/count", Count);
        group.MapPost("/column-values", ColumnValues);
        group.MapGet("/{contractorId:int}", Get);
        group.MapPost("", Create);
        group.MapPut("/{contractorId:int}", Update);
        group.MapPatch("/{contractorId:int}/fields", WriteField);
        group.MapPost("/identifiers/validate", ValidateIdentifiers);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, bool edit = false) =>
        resolver.Resolve(context.UserId(), companyId,
            edit ? CompanyPermission.ViewContractors | CompanyPermission.EditContractors : CompanyPermission.ViewContractors,
            environment.IsDevelopment(), context.RequestAborted);

    private static async Task<IResult> List(Guid companyId, HttpContext context, CompanyDatabaseResolver resolver,
        IWebHostEnvironment environment, string? q, string? country, bool? active, int? parentId, int? excludeId, int offset = 0, int limit = 50,
        bool searchPesel = false, string[]? visibleColumns = null, TableSort[]? sort = null, TableFilter[]? filters = null, bool includeOutside = false, OwnField[]? own = null)
    {
        await using var db = await Resolve(companyId, context, resolver, environment);
        if (offset < 0 || offset > 1000000 || limit is < 1 or > 201 || q?.Length > 128 ||
            (!string.IsNullOrWhiteSpace(country) && (country.Trim().Length != 2 || country.Trim().Any(c => !char.IsAsciiLetter(c)))))
            return Error(400, "invalid_filter", "Nieprawidłowe filtry lub strona wyników.");
        if (visibleColumns != null)
        {
            var (table, invalid, columns) = TableRows(db, q, active, parentId, excludeId, visibleColumns, sort, filters, includeOutside, own);
            if (invalid != null) return invalid;
            var ordered = sort is { Length: > 0 }
                ? TableSorting.Apply(table, sort, ContractorTableQuery.Keys(db.Context, columns), ContractorTableQuery.UniqueKey)
                : table.OrderBy(x => x.Contractor.Code == null).ThenBy(x => x.Contractor.Code).ThenBy(x => x.Contractor.Id);
            var result = await ordered.Skip(offset).Take(limit).ToArrayAsync(context.RequestAborted);
            var shown = await Enrich(db, context, result.Select(x => Response(x.Contractor, companyId, CanPesel(db)) with
            {
                ParentName = x.ParentName,
                LegalFormName = x.LegalForm,
                CreatedAtUtc = x.Contractor.CreatedAtUtc,
                UpdatedAtUtc = x.Contractor.UpdatedAtUtc,
                RegisteredAddress = x.Address == null ? null : Registered(x.Address)
            }));
            if (!visibleColumns.Any(OwnColumns.Is)) return Results.Ok(shown);
            var values = (await OwnFieldService.Read(db.Context, OwnFieldPlaces.Contractor, [.. shown.Select(x => x.Id)], context.RequestAborted)).ToLookup(x => x.RecordId, x => x.Value);
            return Results.Ok(shown.Select(x => x with { OwnValues = [.. values[x.Id]] }));
        }
        var rows = db.Context.Contractors.AsNoTracking();
        if (parentId.HasValue) rows = rows.Where(x => x.ParentId == parentId);
        if (excludeId.HasValue) rows = rows.Where(x => x.Id != excludeId);
        var search = q?.Trim();
        var identifierSearch = StandardIdentifiers.Normalize(search) ?? search;
        if (!string.IsNullOrEmpty(search)) rows = rows.Where(x => (x.Code != null && x.Code.Contains(search)) || x.Name.Contains(search) ||
            (x.TaxId != null && x.TaxId.Contains(search)) || (x.VatEuId != null && x.VatEuId.Contains(search)) ||
            (x.Regon != null && x.Regon.Contains(identifierSearch!)) || (x.Krs != null && x.Krs.Contains(identifierSearch!)) || (x.Bdo != null && x.Bdo.Contains(identifierSearch!)) ||
            (searchPesel && (db.Permissions & CompanyPermission.ManageContractorPesel) != 0 && x.Pesel != null && x.Pesel.Contains(identifierSearch!)));
        if (!string.IsNullOrWhiteSpace(country))
        {
            var code = country.Trim().ToUpperInvariant();
            rows = rows.Where(x => x.CountryCode == code);
        }
        if (active.HasValue) rows = rows.Where(x => x.IsActive == active.Value);
        var page = await rows.OrderBy(x => x.Code).ThenBy(x => x.Id).Skip(offset).Take(limit).ToListAsync(context.RequestAborted);
        return Results.Ok(page.Select(x => Response(x, companyId, CanPesel(db))));
    }

    // Wspólne wiersze tabeli kartoteki: kolumny, wyszukiwanie, status, sortowanie i autofiltr (ADR-057)
    // sprawdzone względem kolumn dostępnych dla praw użytkownika w tej firmie.
    private static (IQueryable<ContractorTableRow> Rows, IResult? Error, TableColumn[] Available) TableRows(AuthorizedCompanyDatabase db, string? q,
        bool? active, int? parentId, int? excludeId, string[] visibleColumns, TableSort[]? sort, TableFilter[]? filters, bool includeOutside, OwnField[]? own)
    {
        var columns = OwnColumns.With(TableCatalog.Contractors, own).Available(Enum.GetValues<CompanyPermission>()
            .Where(p => p != CompanyPermission.None && (db.Permissions & p) == p).Select(p => p.ToString()));
        var available = columns.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var rows = ContractorTableQuery.Rows(db.Context);
        if (visibleColumns.Length == 0 || visibleColumns.Length > available.Count ||
            visibleColumns.Distinct(StringComparer.Ordinal).Count() != visibleColumns.Length || visibleColumns.Any(c => !available.Contains(c)))
            return (rows, Error(400, "table_columns_invalid", "Nieprawidłowy zestaw dostępnych kolumn."), columns);
        // ADR-057: sortować i filtrować można po każdej dostępnej kolumnie (PESEL tylko z prawem).
        if (!TableSorts.Valid(sort, available))
            return (rows, Error(400, "table_sort_invalid", "Nieprawidłowe sortowanie tabeli."), columns);
        if (!TableFilters.Valid(filters, columns))
            return (rows, Error(400, "table_filter_invalid", "Nieprawidłowy filtr kolumny."), columns);
        rows = ContractorTableQuery.Search(rows, visibleColumns, q, db.Context);
        // ADR-058: kartoteka to kontrahenci z kodem; pozostali (np. z importu) — tylko na żądanie.
        if (!includeOutside) rows = rows.Where(x => x.Contractor.Code != null);
        if (active.HasValue) rows = rows.Where(x => x.Contractor.IsActive == active.Value);
        if (parentId.HasValue) rows = rows.Where(x => x.Contractor.ParentId == parentId);
        if (excludeId.HasValue) rows = rows.Where(x => x.Contractor.Id != excludeId);
        return (TableFiltering.Apply(rows, filters, ContractorTableQuery.Keys(db.Context, columns)), null, columns);
    }

    // ADR-089: pola własne kontrahenta — czytane z bazy systemowej tylko, gdy żądanie dotyczy ich kolumn.
    private static async Task<OwnField[]> Own(SystemDbContext system, string[]? visible, TableSort[]? sort, TableFilter[]? filters, string? column, CancellationToken ct) =>
        (visible ?? []).Concat((sort ?? []).Select(x => x?.Column)).Concat((filters ?? []).Select(x => x?.Column)).Append(column).Any(OwnColumns.Is)
            ? await JpkDefinitionStore.ActiveFields(system, ct) : [];

    // Lista wartości kolumny do autofiltru: z liczbą wierszy przy pozostałych filtrach (jak w arkuszu).
    private static async Task<IResult> ColumnValues(Guid companyId, ContractorColumnValuesRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        await using var db = await Resolve(companyId, http, resolver, environment);
        var table = value.Table;
        if (table?.VisibleColumns == null || value.Search?.Length > 128 || table.Query?.Length > 128)
            return Error(400, "table_filter_invalid", "Nieprawidłowy filtr kolumny.");
        var (rows, invalid, columns) = TableRows(db, table.Query, table.Active, table.ParentId, table.ExcludeId, table.VisibleColumns, null,
            table.Filters?.Where(f => f?.Column != value.Column).ToArray(), table.IncludeOutside,
            await Own(system, table.VisibleColumns, null, table.Filters, value.Column, http.RequestAborted));
        if (invalid != null) return invalid;
        var column = columns.FirstOrDefault(c => c.Id == value.Column);
        if (column == null || !TableFilters.HasValueList(column)) return Error(400, "table_filter_invalid", "Nieprawidłowy filtr kolumny.");
        return Results.Ok(await TableFiltering.Values(rows, column.Id, ContractorTableQuery.Keys(db.Context, columns)(column.Id), value.Search, http.RequestAborted));
    }

    private static async Task<IResult> Search(Guid companyId, ContractorSearchRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        return await List(companyId, http, resolver, environment, value.Query, value.Country, value.Active,
            value.ParentId, value.ExcludeId, value.Offset, value.Limit, searchPesel: true, visibleColumns: value.VisibleColumns, sort: value.Sort, filters: value.Filters, includeOutside: value.IncludeOutside,
            own: await Own(system, value.VisibleColumns, value.Sort, value.Filters, null, http.RequestAborted));
    }
    // ADR-079 §10: liczba wierszy kartoteki na pasku stanu — pasujących do wyszukiwania, statusu i autofiltru oraz wszystkich
    // w kartotece (z kontrahentami spoza kartoteki, gdy lista je pokazuje).
    private static async Task<IResult> Count(Guid companyId, ContractorSearchRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system)
    {
        await using var db = await Resolve(companyId, http, resolver, environment);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (value.VisibleColumns is not { } columns || value.Query?.Length > 128) return Error(400, "invalid_filter", "Nieprawidłowe filtry lub strona wyników.");
        var own = await Own(system, columns, value.Sort, value.Filters, null, http.RequestAborted);
        var (matching, invalid, _) = TableRows(db, value.Query, value.Active, value.ParentId, value.ExcludeId, columns, value.Sort, value.Filters, value.IncludeOutside, own);
        if (invalid != null) return invalid;
        var (all, _, _) = TableRows(db, null, null, value.ParentId, value.ExcludeId, columns, null, null, value.IncludeOutside, own);
        return Results.Ok(new TableCountResponse(await matching.CountAsync(http.RequestAborted), await all.CountAsync(http.RequestAborted)));
    }
    private static bool CanPesel(AuthorizedCompanyDatabase db) => (db.Permissions & CompanyPermission.ManageContractorPesel) != 0;
    private static IResult PeselDenied() => Error(403, "pesel_permission_denied", "Brak uprawnienia do odczytu i edycji PESEL w tej firmie.");

    private static async Task<IResult> Get(Guid companyId, int contractorId, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment)
    {
        await using var db = await Resolve(companyId, context, resolver, environment);
        var row = await db.Context.Contractors.AsNoTracking().SingleOrDefaultAsync(x => x.Id == contractorId, context.RequestAborted);
        return row is null ? Error(404, "contractor_not_found", "Nie znaleziono kontrahenta w tej firmie.")
            : Results.Ok((await Enrich(db, context, [Response(row, companyId, CanPesel(db))]))[0]);
    }

    private static Task<IResult> Create(Guid companyId, ContractorWriteRequest value, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IdentifierChecks identifiers) =>
        Write(companyId, null, value, context, resolver, environment, csrf, system, clock, identifiers);

    private static Task<IResult> Update(Guid companyId, int contractorId, ContractorWriteRequest value, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IdentifierChecks identifiers) =>
        Write(companyId, contractorId, value, context, resolver, environment, csrf, system, clock, identifiers);

    private static async Task<IResult> ValidateIdentifiers(Guid companyId, ContractorWriteRequest value, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, IdentifierChecks identifiers)
    {
        await using var db = await Resolve(companyId, context, resolver, environment, edit: true);
        if (!CanPesel(db) && value.Pesel is not null) return PeselDenied();
        if (!await csrf.IsValidRequest(context)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        var errors = ContractorValidation.Validate(value);
        if (errors.Count > 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        return Results.Ok(await identifiers.Check(db.Context, companyId, context.UserId(), value, context.RequestAborted));
    }

    private static async Task<IResult> Write(Guid companyId, int? contractorId, ContractorWriteRequest value, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IdentifierChecks identifiers)
    {
        await using var db = await Resolve(companyId, context, resolver, environment, edit: true);
        if (!CanPesel(db) && value.Pesel is not null) return PeselDenied();
        if (!await csrf.IsValidRequest(context)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania. Spróbuj ponownie.");
        var errors = ContractorValidation.Validate(value);
        byte[] version = [];
        if (contractorId.HasValue)
        {
            // Id 0 to Twoja firma (ADR-049/050) — można ją edytować, ale nie wyłączyć.
            if (contractorId < 0 || contractorId != value.Id) errors["Id"] = ["Identyfikator formularza nie pasuje do adresu."];
            if (contractorId == Contractor.OwnCompanyId && !value.IsActive) errors["IsActive"] = ["Twojej firmy (kontrahent 0) nie można wyłączyć."];
            if (value.OperationId.HasValue) errors["OperationId"] = ["Klucz tworzenia nie dotyczy edycji."];
            version = EndpointResults.RowVersion(value.RowVersion);
            if (version.Length != 8) errors["RowVersion"] = ["Brak prawidłowej wersji. Otwórz kontrahenta ponownie."];
        }
        else
        {
            if (value.Id != 0) errors["Id"] = ["Id nowej pozycji nadaje serwer."];
            if (value.OperationId is null || value.OperationId == Guid.Empty) errors["OperationId"] = ["Brak klucza operacji tworzenia."];
            if (value.RowVersion is not null) errors["RowVersion"] = ["Nowa pozycja nie może zawierać wersji istniejącego rekordu."];
        }
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var issuer = await system.InstallationIssuer(context.RequestAborted);
        var actor = context.UserId();
        var actorName = context.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");

        var initial = await identifiers.Check(db.Context, companyId, actor, value, context.RequestAborted);
        var normalized = new Contractor(value.Code, value.Name, value.CountryCode,
            initial.Checks[0].Normalized, initial.Checks[1].Normalized, initial.Checks[2].Normalized, value.ParentId);
        normalized.Update(value.Code, value.Name, value.CountryCode, value.IsActive);
        normalized.SetStandardIdentifiers(initial.Checks.Single(x => x.Field == "Regon").Normalized,
            initial.Checks.Single(x => x.Field == "Krs").Normalized, initial.Checks.Single(x => x.Field == "Bdo").Normalized,
            initial.Checks.Single(x => x.Field == "Pesel").Normalized);
        normalized.SetTaxProfile(value.IsRelatedParty, value.LegalFormId);
        normalized.SetVatByReceipt(value.VatByReceipt);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(RequestSnapshot(normalized))));
        await using var transaction = await db.Context.Database.BeginTransactionAsync(context.RequestAborted);
        try
        {
            // Jedna blokada na bazę serializuje zmiany hierarchii i tworzenie M0.
            await CompanyWriteLock.Acquire(db.Context, "ContractorHierarchy", context.RequestAborted);
            if (!contractorId.HasValue)
            {
                var previous = await db.Context.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.ActorId == actor && x.ActorIssuerId == issuer && x.OperationKind == "Contractor" && x.OperationId == value.OperationId, context.RequestAborted);
                if (previous is not null)
                    return previous.RequestHash == hash ? Results.Ok(Replay(previous.ResponseJson, CanPesel(db)))
                        : Error(409, "operation_payload_mismatch", "Ta operacja tworzenia została już wykonana z innymi danymi. Odśwież kartotekę.");
            }
            Contractor row;
            string? before = null;
            int? previousLegalForm = null;
            if (contractorId.HasValue)
            {
                var existing = await db.Context.Contractors.SingleOrDefaultAsync(x => x.Id == contractorId, context.RequestAborted);
                if (existing is null) return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta w tej firmie.");
                row = existing;
                if (!row.RowVersion.SequenceEqual(version)) return Conflict(row, companyId, CanPesel(db));
                // ADR-062: numery tożsamości kontrahenta z dokumentami nie zmieniają się — to byłby nowy podmiot.
                var identity = ContractorIdentityLock.Changed(row, normalized.TaxId, normalized.VatEuId, normalized.KsefIdWew);
                if (identity.Length != 0 && await ContractorIdentityLock.HasDocuments(db.Context, row.Id, context.RequestAborted))
                    return IdentityLocked(identity);
                before = Snapshot(row);
                previousLegalForm = row.LegalFormId;
                row.Update(value.Code, value.Name, value.CountryCode, value.IsActive);
                row.SetParent(value.ParentId);
                row.SetIdentifiers(normalized.TaxId, normalized.VatEuId, normalized.KsefIdWew);
                row.SetStandardIdentifiers(normalized.Regon, normalized.Krs, normalized.Bdo, CanPesel(db) ? normalized.Pesel : row.Pesel);
                row.SetTaxProfile(value.IsRelatedParty, value.LegalFormId);
                row.SetVatByReceipt(value.VatByReceipt);
            }
            else
            {
                row = normalized;
                db.Context.Contractors.Add(row);
            }
            // Pod tą samą blokadą co zapisy hierarchii i identyfikatorów: aktualne duplikaty/reguły.
            var preview = await identifiers.Check(db.Context, companyId, actor, value, context.RequestAborted);
            if (preview.Checks.Select(x => x.Normalized).SequenceEqual(initial.Checks.Select(x => x.Normalized)) == false)
                return Error(409, "identifier_rules_changed", "Reguły zmieniły się podczas zapisu. Sprawdź identyfikatory ponownie.");
            if (preview.NeedsWarning)
            {
                if (!value.AcceptWarning || value.WarningHash != preview.WarningHash)
                    return Results.Json(new { code = "identifiers_warning", message = preview.ToString(), warningHash = preview.WarningHash, preview }, statusCode: 422);
                if ((db.Permissions & CompanyPermission.AcceptWarnings) == 0)
                    return Error(403, "warning_permission_denied", "Brak uprawnienia do świadomego zapisu mimo ostrzeżenia.");
            }
            if (row.ParentId.HasValue && !await db.Context.Contractors.AnyAsync(x => x.Id == row.ParentId, context.RequestAborted))
                return Error(400, "invalid_parent", "Rekord nadrzędny nie istnieje w tej firmie.");
            if (row.LegalFormId is { } legalForm && !await db.Context.LegalForms.AnyAsync(x => x.Id == legalForm && (x.IsActive || x.Id == previousLegalForm), context.RequestAborted))
                return Error(400, "invalid_legal_form", "Wybierz formę działalności ze słownika firmy.");
            var after = Snapshot(row);
            if (before == after) return Results.Ok(Response(row, companyId, CanPesel(db)));
            await db.Context.SaveChangesAsync(context.RequestAborted); // Uzyskanie int IDENTITY i rowversion.
            db.Context.ContractorChanges.Add(new ContractorChange(row.Id, actor, issuer, actorName,
                clock.GetUtcNow(), context.TraceIdentifier, before, after,
                warningJson: preview.NeedsWarning ? JsonSerializer.Serialize(new { accepted = true, preview.WarningHash, preview.Checks, preview.Duplicates }) : null, snapshotVersion: ContractorSnapshots.Version));
            if (!contractorId.HasValue)
                db.Context.IdempotentOperations.Add(new IdempotentOperation(value.OperationId!.Value, actor, issuer,
                    hash, row.Id, JsonSerializer.Serialize(Response(row, companyId, CanPesel(db)), new JsonSerializerOptions(JsonSerializerDefaults.Web))));
            await db.Context.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return contractorId.HasValue ? Results.Ok((await Enrich(db, context, [Response(row, companyId, CanPesel(db))]))[0])
                : Results.Created($"/api/v1/companies/{companyId}/contractors/{row.Id}", Response(row, companyId, CanPesel(db)));
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(context.RequestAborted);
            db.Context.ChangeTracker.Clear();
            var current = await db.Context.Contractors.AsNoTracking().SingleOrDefaultAsync(x => x.Id == value.Id, context.RequestAborted);
            return current is null ? Error(404, "contractor_not_found", "Kontrahent nie jest już dostępny.") : Conflict(current, companyId, CanPesel(db));
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 51001 })
        {
            return Error(400, "hierarchy_cycle", "Powiązanie utworzyłoby cykl w hierarchii kontrahentów.");
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Error(409, "contractor_code_exists", "Ten kod kontrahenta jest już zajęty w tej firmie. Wybierz inny kod i spróbuj ponownie.");
        }
        catch (Exception error) when (error is DbUpdateException or SqlException)
        {
            return Error(503, "contractor_save_failed", "Nie zapisano kontrahenta ani audytu. Sprawdź połączenie i ponów zapis.");
        }
    }

    // ADR-057 krok 4: zapis jednej komórki tabeli (logika w ContractorFieldWriter).
    private static async Task<IResult> WriteField(Guid companyId, int contractorId, ContractorFieldWriteRequest value, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system, ContractorFieldWriter writer)
    {
        await using var db = await Resolve(companyId, context, resolver, environment, edit: true);
        if (!await csrf.IsValidRequest(context)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania. Spróbuj ponownie.");
        var issuer = await system.InstallationIssuer(context.RequestAborted);
        var actorName = context.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var canPesel = CanPesel(db);
        var outcome = await writer.Write(db.Context, companyId, contractorId, value, canPesel,
            (db.Permissions & CompanyPermission.AcceptWarnings) != 0,
            new ContractorFieldActor(context.UserId(), issuer, actorName, context.TraceIdentifier), context.RequestAborted);
        return outcome switch
        {
            ContractorFieldOutcome.Saved saved => Results.Ok(new ContractorFieldWriteResponse(
                (await Enrich(db, context, [Response(saved.Row, companyId, canPesel)]))[0], saved.Warning)),
            ContractorFieldOutcome.Invalid invalid => Results.Json(new { code = "validation_failed", errors = invalid.Errors }, statusCode: 400),
            ContractorFieldOutcome.NotFound => Error(404, "contractor_not_found", "Nie znaleziono kontrahenta w tej firmie."),
            ContractorFieldOutcome.PeselDenied => PeselDenied(),
            ContractorFieldOutcome.Conflict conflict => Results.Json(new
            {
                code = "contractor_field_conflict",
                message = "Inna osoba zmieniła to pole. Porównaj wartości i wybierz, którą zachować.",
                fieldConflict = new ContractorFieldConflictResponse(value.Field, conflict.Server, conflict.ChangedBy, conflict.ChangedAtUtc,
                    (await Enrich(db, context, [Response(conflict.Current, companyId, canPesel)]))[0])
            }, statusCode: 409),
            ContractorFieldOutcome.WarningDenied denied => Error(422, "field_warning_denied", denied.Message),
            ContractorFieldOutcome.IdentityLocked locked => IdentityLocked(locked.Fields),
            ContractorFieldOutcome.CodeExists => Error(409, "contractor_code_exists", "Ten kod kontrahenta jest już zajęty w tej firmie."),
            _ => Error(503, "contractor_save_failed", "Nie zapisano kontrahenta ani audytu. Sprawdź połączenie i ponów zapis.")
        };
    }

    // ADR-062: czy kontrahent występuje na dokumentach (blokada numerów tożsamości) i stałe ostrzeżenia
    // zapisanych numerów (znak ⚠ w tabeli także po ponownym wczytaniu). Jedno zapytanie na porcję listy.
    private static async Task<ContractorResponse[]> Enrich(AuthorizedCompanyDatabase db, HttpContext context, IEnumerable<ContractorResponse> rows)
    {
        var list = rows.ToArray();
        if (list.Length == 0) return list;
        var ct = context.RequestAborted;
        var ids = list.Select(x => x.Id).ToArray();
        var parties = await db.Context.DocumentParties.AsNoTracking().Where(x => ids.Contains(x.ContractorId))
            .Select(x => x.ContractorId).Distinct().ToListAsync(ct);
        var authors = await db.Context.Documents.AsNoTracking().Where(x => x.AuthorContractorId != null && ids.Contains(x.AuthorContractorId.Value))
            .Select(x => x.AuthorContractorId!.Value).Distinct().ToListAsync(ct);
        var withDocuments = parties.Concat(authors).ToHashSet();
        // ADR-067: nazwa formy działalności ze słownika firmy.
        var formIds = list.Where(x => x.LegalFormId != null).Select(x => x.LegalFormId!.Value).Distinct().ToArray();
        var forms = formIds.Length == 0 ? [] : await db.Context.LegalForms.AsNoTracking().Where(x => formIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var warnings = await context.RequestServices.GetRequiredService<IdentifierChecks>().Warnings(list, ct);
        // Adres rejestrowy jak w tabeli (rodzaj 1: preferowany, aktywny, najniższy Id) — po zapisie komórki adresu
        // i dla pojedynczego kontrahenta odpowiedź niesie ten sam adres co wiersz listy.
        var missing = list.Where(x => x.RegisteredAddress == null).Select(x => x.Id).ToArray();
        var addresses = missing.Length == 0 ? [] : (await db.Context.ContractorAddresses.AsNoTracking()
                .Where(a => missing.Contains(a.ContractorId) && a.AddressTypeId == 1).ToListAsync(ct))
            .GroupBy(a => a.ContractorId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.IsActive).ThenBy(a => a.Id).First());
        return list.Select((x, i) => x with
        {
            HasDocuments = withDocuments.Contains(x.Id),
            LegalFormName = x.LegalFormId is { } form && forms.TryGetValue(form, out var formName) ? formName : x.LegalFormName,
            IdentifierWarnings = warnings[i],
            RegisteredAddress = x.RegisteredAddress ?? (addresses.TryGetValue(x.Id, out var a) ? Registered(a) : null)
        }).ToArray();
    }

    private static RegisteredAddressResponse Registered(ContractorAddress a) =>
        new(a.Name, a.Street, a.BuildingNo, a.ApartmentNo, a.PostalCode, a.City, a.Region, a.CountryCode, a.IsActive, a.IsDefault);

    private static IResult IdentityLocked(string[] fields)
    {
        var message = ContractorIdentity.LockedMessage(fields);
        return Results.Json(new { code = ContractorIdentity.LockedCode, message, errors = fields.ToDictionary(x => x, _ => new[] { message }) }, statusCode: 409);
    }

    private static IResult Conflict(Contractor row, Guid companyId, bool canPesel) => Results.Json(new
    {
        code = "contractor_conflict",
        message = "Inna osoba zmieniła kontrahenta. Porównaj wersje przed ponownym zapisem.",
        current = Response(row, companyId, canPesel)
    }, statusCode: 409);

    private static string RequestSnapshot(Contractor row) => row.Regon != null || row.Krs != null || row.Bdo != null || row.Pesel != null || row.IsRelatedParty || row.LegalFormId != null || row.VatByReceipt
        ? Snapshot(row)
        // Preserve durable request hashes created before the additive schema change.
        : JsonSerializer.Serialize(new { row.Code, row.Name, row.TaxId, row.VatEuId, row.KsefIdWew, row.ParentId, row.CountryCode, row.IsActive });
    private static string Snapshot(Contractor row) => ContractorSnapshots.Json(row);
    internal static ContractorResponse Replay(string json, bool canPesel)
    {
        var response = JsonSerializer.Deserialize<ContractorResponse>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return canPesel ? response : response with { Pesel = null };
    }
    private static ContractorResponse Response(Contractor row, Guid companyId, bool canPesel) => new(row.Id, companyId, row.Code, row.Name,
        row.CountryCode, row.TaxId, row.IsActive, Convert.ToBase64String(row.RowVersion), row.ParentId, row.VatEuId, row.KsefIdWew,
        row.Regon, row.Krs, row.Bdo, canPesel ? row.Pesel : null)
    { IsRelatedParty = row.IsRelatedParty, VatByReceipt = row.VatByReceipt, LegalFormId = row.LegalFormId };
}
