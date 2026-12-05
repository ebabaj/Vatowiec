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
        group.MapGet("/{contractorId:int}", Get);
        group.MapPost("", Create);
        group.MapPut("/{contractorId:int}", Update);
        group.MapPost("/identifiers/validate", ValidateIdentifiers);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, bool edit = false) =>
        resolver.Resolve(context.UserId(), companyId,
            edit ? CompanyPermission.ViewContractors | CompanyPermission.EditContractors : CompanyPermission.ViewContractors,
            environment.IsDevelopment(), context.RequestAborted);

    private static async Task<IResult> List(Guid companyId, HttpContext context, CompanyDatabaseResolver resolver,
        IWebHostEnvironment environment, string? q, string? country, bool? active, int? parentId, int? excludeId, int offset = 0, int limit = 50,
        bool searchPesel = false, string[]? visibleColumns = null, TableSort[]? sort = null)
    {
        await using var db = await Resolve(companyId, context, resolver, environment);
        if (offset < 0 || offset > 1000000 || limit is < 1 or > 201 || q?.Length > 128 ||
            (!string.IsNullOrWhiteSpace(country) && (country.Trim().Length != 2 || country.Trim().Any(c => !char.IsAsciiLetter(c)))))
            return Error(400, "invalid_filter", "Nieprawidłowe filtry lub strona wyników.");
        if (visibleColumns != null)
        {
            var available = TableCatalog.Contractors.Available(Enum.GetValues<CompanyPermission>()
                .Where(p => p != CompanyPermission.None && (db.Permissions & p) == p).Select(p => p.ToString())).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            if (visibleColumns.Length == 0 || visibleColumns.Length > available.Count ||
                visibleColumns.Distinct(StringComparer.Ordinal).Count() != visibleColumns.Length || visibleColumns.Any(c => !available.Contains(c)))
                return Error(400, "table_columns_invalid", "Nieprawidłowy zestaw dostępnych kolumn.");
            // ADR-057: sortować można po każdej dostępnej kolumnie (PESEL tylko z prawem).
            if (!TableSorts.Valid(sort, available))
                return Error(400, "table_sort_invalid", "Nieprawidłowe sortowanie tabeli.");
            var table = ContractorTableQuery.Search(ContractorTableQuery.Rows(db.Context), visibleColumns, q);
            if (active.HasValue) table = table.Where(x => x.Contractor.IsActive == active.Value);
            if (parentId.HasValue) table = table.Where(x => x.Contractor.ParentId == parentId);
            if (excludeId.HasValue) table = table.Where(x => x.Contractor.Id != excludeId);
            var ordered = sort is { Length: > 0 }
                ? TableSorting.Apply(table, sort, ContractorTableQuery.SortKey, ContractorTableQuery.UniqueKey)
                : table.OrderBy(x => x.Contractor.Code).ThenBy(x => x.Contractor.Id);
            var result = await ordered.Skip(offset).Take(limit).ToArrayAsync(context.RequestAborted);
            return Results.Ok(result.Select(x => Response(x.Contractor, companyId, CanPesel(db)) with
            {
                ParentName = x.ParentName,
                CreatedAtUtc = x.Contractor.CreatedAtUtc,
                UpdatedAtUtc = x.Contractor.UpdatedAtUtc,
                RegisteredAddress = x.Address == null ? null : new(x.Address.Name, x.Address.Street, x.Address.BuildingNo,
                    x.Address.ApartmentNo, x.Address.PostalCode, x.Address.City, x.Address.Region, x.Address.CountryCode, x.Address.IsActive, x.Address.IsDefault)
            }));
        }
        var rows = db.Context.Contractors.AsNoTracking();
        if (parentId.HasValue) rows = rows.Where(x => x.ParentId == parentId);
        if (excludeId.HasValue) rows = rows.Where(x => x.Id != excludeId);
        var search = q?.Trim();
        var identifierSearch = StandardIdentifiers.Normalize(search) ?? search;
        if (!string.IsNullOrEmpty(search)) rows = rows.Where(x => x.Code.Contains(search) || x.Name.Contains(search) ||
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

    private static async Task<IResult> Search(Guid companyId, ContractorSearchRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf)
    {
        try { await csrf.ValidateRequestAsync(http); }
        catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania."); }
        return await List(companyId, http, resolver, environment, value.Query, value.Country, value.Active,
            value.ParentId, value.ExcludeId, value.Offset, value.Limit, searchPesel: true, visibleColumns: value.VisibleColumns, sort: value.Sort);
    }
    private static bool CanPesel(AuthorizedCompanyDatabase db) => (db.Permissions & CompanyPermission.ManageContractorPesel) != 0;
    private static IResult PeselDenied() => Error(403, "pesel_permission_denied", "Brak uprawnienia do odczytu i edycji PESEL w tej firmie.");

    private static async Task<IResult> Get(Guid companyId, int contractorId, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment)
    {
        await using var db = await Resolve(companyId, context, resolver, environment);
        var row = await db.Context.Contractors.AsNoTracking().SingleOrDefaultAsync(x => x.Id == contractorId, context.RequestAborted);
        return row is null ? Error(404, "contractor_not_found", "Nie znaleziono kontrahenta w tej firmie.") : Results.Ok(Response(row, companyId, CanPesel(db)));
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
        try { await csrf.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania."); }
        var errors = ContractorValidation.Validate(value);
        if (errors.Count > 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        return Results.Ok(await identifiers.Check(db.Context, companyId, context.UserId(), value, context.RequestAborted));
    }

    private static async Task<IResult> Write(Guid companyId, int? contractorId, ContractorWriteRequest value, HttpContext context,
        CompanyDatabaseResolver resolver, IWebHostEnvironment environment, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IdentifierChecks identifiers)
    {
        await using var db = await Resolve(companyId, context, resolver, environment, edit: true);
        if (!CanPesel(db) && value.Pesel is not null) return PeselDenied();
        try { await csrf.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania. Spróbuj ponownie."); }
        var errors = ContractorValidation.Validate(value);
        byte[] version = [];
        if (contractorId.HasValue)
        {
            // Id 0 to Twoja firma (ADR-049/050) — można ją edytować, ale nie wyłączyć.
            if (contractorId < 0 || contractorId != value.Id) errors["Id"] = ["Identyfikator formularza nie pasuje do adresu."];
            if (contractorId == Contractor.OwnCompanyId && !value.IsActive) errors["IsActive"] = ["Twojej firmy (kontrahent 0) nie można wyłączyć."];
            if (value.OperationId.HasValue) errors["OperationId"] = ["Klucz tworzenia nie dotyczy edycji."];
            try { version = Convert.FromBase64String(value.RowVersion ?? ""); }
            catch (FormatException) { }
            if (version.Length != 8) errors["RowVersion"] = ["Brak prawidłowej wersji. Otwórz kontrahenta ponownie."];
        }
        else
        {
            if (value.Id != 0) errors["Id"] = ["Id nowej pozycji nadaje serwer."];
            if (value.OperationId is null || value.OperationId == Guid.Empty) errors["OperationId"] = ["Brak klucza operacji tworzenia."];
            if (value.RowVersion is not null) errors["RowVersion"] = ["Nowa pozycja nie może zawierać wersji istniejącego rekordu."];
        }
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(context.RequestAborted);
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
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(RequestSnapshot(normalized))));
        await using var transaction = await db.Context.Database.BeginTransactionAsync(context.RequestAborted);
        try
        {
            // Jedna blokada na bazę serializuje zmiany hierarchii i tworzenie M0.
            await CompanyWriteLock.Acquire(db.Context, "ContractorHierarchy", context.RequestAborted);
            if (!contractorId.HasValue)
            {
                var previous = await db.Context.ContractorCreateOperations.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.ActorId == actor && x.ActorIssuerId == issuer && x.OperationKind == "Contractor" && x.OperationId == value.OperationId, context.RequestAborted);
                if (previous is not null)
                    return previous.RequestHash == hash ? Results.Ok(Replay(previous.ResponseJson, CanPesel(db)))
                        : Error(409, "operation_payload_mismatch", "Ta operacja tworzenia została już wykonana z innymi danymi. Odśwież kartotekę.");
            }
            Contractor row;
            string? before = null;
            if (contractorId.HasValue)
            {
                var existing = await db.Context.Contractors.SingleOrDefaultAsync(x => x.Id == contractorId, context.RequestAborted);
                if (existing is null) return Error(404, "contractor_not_found", "Nie znaleziono kontrahenta w tej firmie.");
                row = existing;
                if (!row.RowVersion.SequenceEqual(version)) return Conflict(row, companyId, CanPesel(db));
                before = Snapshot(row);
                row.Update(value.Code, value.Name, value.CountryCode, value.IsActive);
                row.SetParent(value.ParentId);
                row.SetIdentifiers(normalized.TaxId, normalized.VatEuId, normalized.KsefIdWew);
                row.SetStandardIdentifiers(normalized.Regon, normalized.Krs, normalized.Bdo, CanPesel(db) ? normalized.Pesel : row.Pesel);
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
            var after = Snapshot(row);
            if (before == after) return Results.Ok(Response(row, companyId, CanPesel(db)));
            await db.Context.SaveChangesAsync(context.RequestAborted); // Uzyskanie int IDENTITY i rowversion.
            db.Context.ContractorChanges.Add(new ContractorChange(row.Id, actor, issuer, actorName,
                clock.GetUtcNow(), context.TraceIdentifier, before, after,
                warningJson: preview.NeedsWarning ? JsonSerializer.Serialize(new { accepted = true, preview.WarningHash, preview.Checks, preview.Duplicates }) : null, snapshotVersion: 3));
            if (!contractorId.HasValue)
                db.Context.ContractorCreateOperations.Add(new ContractorCreateOperation(value.OperationId!.Value, actor, issuer,
                    hash, row.Id, JsonSerializer.Serialize(Response(row, companyId, CanPesel(db)), new JsonSerializerOptions(JsonSerializerDefaults.Web))));
            await db.Context.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return contractorId.HasValue ? Results.Ok(Response(row, companyId, CanPesel(db)))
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

    private static IResult Conflict(Contractor row, Guid companyId, bool canPesel) => Results.Json(new
    {
        code = "contractor_conflict",
        message = "Inna osoba zmieniła kontrahenta. Porównaj wersje przed ponownym zapisem.",
        current = Response(row, companyId, canPesel)
    }, statusCode: 409);

    private static string RequestSnapshot(Contractor row) => row.Regon != null || row.Krs != null || row.Bdo != null || row.Pesel != null
        ? Snapshot(row)
        // Preserve durable request hashes created before the additive schema change.
        : JsonSerializer.Serialize(new { row.Code, row.Name, row.TaxId, row.VatEuId, row.KsefIdWew, row.ParentId, row.CountryCode, row.IsActive });
    private static string Snapshot(Contractor row) => JsonSerializer.Serialize(new
    {
        row.Code,
        row.Name,
        row.TaxId,
        row.VatEuId,
        row.KsefIdWew,
        row.Regon,
        row.Krs,
        row.Bdo,
        row.Pesel,
        row.ParentId,
        row.CountryCode,
        row.IsActive
    });
    internal static ContractorResponse Replay(string json, bool canPesel)
    {
        var response = JsonSerializer.Deserialize<ContractorResponse>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return canPesel ? response : response with { Pesel = null };
    }
    private static ContractorResponse Response(Contractor row, Guid companyId, bool canPesel) => new(row.Id, companyId, row.Code, row.Name,
        row.CountryCode, row.TaxId, row.IsActive, Convert.ToBase64String(row.RowVersion), row.ParentId, row.VatEuId, row.KsefIdWew,
        row.Regon, row.Krs, row.Bdo, canPesel ? row.Pesel : null);
}
