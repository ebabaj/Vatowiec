using Vatowiec.Api.Security;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

public static class TableViewEndpoints
{
    public static void MapTableViews(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/companies/{companyId:guid}/table-views").RequireAuthorization()
            .AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("/{tableId}", Read);
        group.MapPut("/{tableId}/mine", (Guid companyId, string tableId, TableViewRequest value, HttpContext http,
            SystemDbContext db, IAntiforgery csrf, TimeProvider clock) => Write(companyId, tableId, value, false, http, db, csrf, clock));
        group.MapPut("/{tableId}/installation", (Guid companyId, string tableId, TableViewRequest value, HttpContext http,
            SystemDbContext db, IAntiforgery csrf, TimeProvider clock) => Write(companyId, tableId, value, true, http, db, csrf, clock));
    }
    private static async Task<string[]?> Permissions(Guid companyId, string tableId, HttpContext http, SystemDbContext db)
    {
        if (TableCatalog.Find(tableId) is not { } table) return null;
        var permission = await (from access in db.CompanyAccesses.AsNoTracking()
                                join company in db.Companies.AsNoTracking() on access.CompanyId equals company.Id
                                where access.UserId == http.UserId() && access.CompanyId == companyId && company.IsActive
                                select (CompanyPermission?)access.Permissions).SingleOrDefaultAsync(http.RequestAborted);
        var codes = UserAdministrationService.Codes(permission ?? CompanyPermission.None);
        // ADR-057 krok 6b: lista użytkowników instalacji — rola administratora sprawdzana świeżo w bazie.
        if (table.ReadPermission == TableCatalog.InstallationAdministrator)
            return await InstallationAdministration.IsAdministrator(db, http.UserId(), http.RequestAborted) ? [.. codes, TableCatalog.InstallationAdministrator] : null;
        return codes.Contains(table.ReadPermission, StringComparer.Ordinal) ? codes : null;
    }
    private static async Task<IResult> Read(Guid companyId, string tableId, HttpContext http, SystemDbContext db)
    {
        var permissions = await Permissions(companyId, tableId, http, db);
        if (permissions == null) return Error(403, "table_access_denied", "Brak dostępu do tabeli w tej firmie.");
        return Results.Ok(await Response(tableId, http.UserId(), permissions, db, http.RequestAborted));
    }
    // ADR-089: definicja tabeli razem z kolumnami pól własnych instalacji.
    private static async Task<TableDefinition> Table(string tableId, SystemDbContext db, CancellationToken ct)
    {
        var table = TableCatalog.Find(tableId)!;
        return OwnColumns.PlaceOf(tableId) is null ? table : OwnColumns.With(table, await JpkDefinitionStore.ActiveFields(db, ct));
    }
    private static string? Version(TableView? row) => row == null ? null : Convert.ToBase64String(row.RowVersion);
    private static async Task<TableViewResponse> Response(string tableId, Guid userId, string[] permissions, SystemDbContext db, CancellationToken ct)
    {
        var installation = await db.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleAsync(ct);
        var rows = await db.TableViews.AsNoTracking().Where(x => x.InstallationId == installation && x.TableId == tableId &&
            (x.OwnerId == userId || x.OwnerId == Guid.Empty)).ToArrayAsync(ct);
        var own = rows.SingleOrDefault(x => x.OwnerId == userId); var global = rows.SingleOrDefault(x => x.OwnerId == Guid.Empty);
        var table = await Table(tableId, db, ct);
        var ownLayout = TableViewLayoutJson.Read(own?.ColumnsJson); var globalLayout = TableViewLayoutJson.Read(global?.ColumnsJson);
        var layout = TableLayouts.Effective(table, permissions, ownLayout, globalLayout);
        return new(tableId, table.Available(permissions), layout.VisibleColumns,
            own?.PageSize ?? 50, ownLayout != null ? "User" : globalLayout != null ? "Installation" : "Factory", Version(own), Version(global), layout.ColumnOrder, layout.ColumnWidths);
    }
    private static async Task<IResult> Write(Guid companyId, string tableId, TableViewRequest value, bool global,
        HttpContext http, SystemDbContext db, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (value.PageSize.HasValue && (!TableCatalog.PageSizes.Contains(value.PageSize.Value) || global) ||
            value.Reset && (value.Columns != null || value.PageSize != null || value.ColumnOrder != null || value.ColumnWidths != null) ||
            !value.Reset && value.Columns == null && value.PageSize == null && value.ColumnOrder == null && value.ColumnWidths == null)
            return Error(400, "table_view_invalid", "Wybierz kolumny lub prawidłowy rozmiar strony.");
        await using var tx = await db.Database.BeginTransactionAsync(http.RequestAborted);
        // Same lock as role/access mutations: check the current role and company permissions inside the transaction.
        await UserAdministrationService.Lock(db, http.RequestAborted);
        var userId = http.UserId();
        var permissions = await Permissions(companyId, tableId, http, db);
        if (permissions == null || global && !await InstallationAdministration.IsAdministrator(db, userId, http.RequestAborted))
            return Error(403, "table_access_denied", "Brak uprawnienia do zmiany tego widoku.");
        var sessionId = Guid.Parse(http.User.FindFirstValue(ApiSecurity.SessionClaim)!);
        if (!await db.UserSessions.AsNoTracking().AnyAsync(x => x.Id == sessionId && x.UserId == userId &&
            x.RevokedAtUtc == null && x.ExpiresAtUtc > clock.GetUtcNow(), http.RequestAborted))
            return Error(401, "session_revoked", "Sesja została unieważniona.");
        var table = await Table(tableId, db, http.RequestAborted);
        var available = table.Available(permissions).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (value.Columns is { } selected && (selected.Length == 0 || selected.Length > available.Count ||
            selected.Distinct(StringComparer.Ordinal).Count() != selected.Length || selected.Any(c => !available.Contains(c))))
            return Error(400, "table_columns_invalid", "Wybierz co najmniej jedną dostępną kolumnę. Odśwież konfigurację.");
        if (value.ColumnOrder is { } order && (order.Length == 0 || order.Length > available.Count ||
            order.Distinct(StringComparer.Ordinal).Count() != order.Length || order.Any(c => !available.Contains(c))) ||
            value.ColumnWidths is { } widths && (widths.Count > available.Count || widths.Any(w => !available.Contains(w.Key) || !TableLayouts.ValidWidth(w.Value))))
            return Error(400, "table_layout_invalid", "Nieprawidłowa kolejność lub szerokość kolumn. Dozwolony zakres: 64–1200 jednostek interfejsu.");
        var installation = await db.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleAsync(http.RequestAborted);
        var owner = global ? Guid.Empty : userId;
        var row = await db.TableViews.SingleOrDefaultAsync(x => x.InstallationId == installation && x.OwnerId == owner && x.TableId == tableId, http.RequestAborted);
        if (Version(row) != value.RowVersion)
            return Error(409, "table_view_stale", "Widok zmienił się na innym stanowisku. Odśwież konfigurację i ponów wybór.");
        var before = row?.ColumnsJson;
        if (value.Reset) { if (row != null) db.TableViews.Remove(row); }
        else
        {
            if (row == null) { row = new() { InstallationId = installation, OwnerId = owner, TableId = tableId }; db.TableViews.Add(row); }
            if (value.Columns != null || value.ColumnOrder != null || value.ColumnWidths != null)
            {
                var current = await Response(tableId, userId, permissions, db, http.RequestAborted);
                // A global edit is based on the global layout, never on the administrator's personal override.
                var basis = global ? TableLayouts.Effective(table, permissions, null, TableViewLayoutJson.Read(before)) : TableLayouts.From(current);
                var mergedWidths = new Dictionary<string, double>(basis.ColumnWidths ?? [], StringComparer.Ordinal);
                foreach (var pair in value.ColumnWidths ?? []) mergedWidths[pair.Key] = pair.Value;
                // Kolejność zapisujemy pełną: kolumna, której w niej nie ma, jest później uznana za nową i widoczna (TableLayouts.Effective).
                var layout = new TableLayout(value.Columns ?? basis.VisibleColumns,
                    [.. (value.ColumnOrder ?? []).Union(basis.ColumnOrder ?? [], StringComparer.Ordinal)], mergedWidths);
                row.ColumnsJson = TableViewLayoutJson.Write(layout);
                if (row.ColumnsJson.Length > TableView.LayoutLength) return Error(400, "table_layout_invalid", "Układ tabeli jest zbyt duży.");
            }
            if (value.PageSize != null) row.PageSize = value.PageSize;
        }
        if (global && (before != (value.Reset ? null : row?.ColumnsJson)))
            db.TableViewChanges.Add(new()
            {
                InstallationId = installation,
                TableId = tableId,
                ActorId = userId,
                ActorName = http.User.Identity!.Name!,
                AtUtc = clock.GetUtcNow(),
                BeforeJson = before,
                AfterJson = value.Reset ? null : row?.ColumnsJson
            });
        try { await db.SaveChangesAsync(http.RequestAborted); await tx.CommitAsync(http.RequestAborted); }
        catch (DbUpdateConcurrencyException) { return Error(409, "table_view_stale", "Widok zmienił się. Odśwież konfigurację."); }
        catch (DbUpdateException) { return Error(503, "table_view_write_failed", "Nie zapisano widoku i audytu. Odśwież konfigurację."); }
        return Results.Ok(await Response(tableId, userId, permissions, db, http.RequestAborted));
    }
}
