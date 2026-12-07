using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-067: słownik urzędów skarbowych (System, dane publiczne) i parametry podatkowe firmy (core.CompanyProfile).
// Zapis: prawo ManageCompanyTaxSettings albo rola administratora instalacji — zawsze z dostępem do firmy
// (jak harmonogram kopii, ADR-044), CSRF, wersja i niezmienny audit.CompanyProfileChanges.
public static class TaxSettingsEndpoints
{
    public static void MapTaxOffices(this WebApplication app) =>
        app.MapGet("/api/v1/tax-offices", async (SystemDbContext system, CancellationToken ct) =>
            Results.Ok(await system.TaxOffices.AsNoTracking().OrderBy(x => x.Code)
                .Select(x => new TaxOfficeResponse(x.Code, x.Name, x.IsActive)).ToArrayAsync(ct)))
        .RequireAuthorization();

    public static void MapTaxSettings(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/tax-settings").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", Read);
        group.MapPut("", Save);
    }

    private static async Task<IResult> Read(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, SystemDbContext system)
    {
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), http.RequestAborted);
        var profile = await access.Context.CompanyProfiles.AsNoTracking().SingleAsync(http.RequestAborted);
        return Results.Ok(await Response(profile, system, await CanEdit(access, system, http), http.RequestAborted));
    }

    private static async Task<IResult> Save(Guid companyId, CompanyTaxSettingsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), http.RequestAborted);
        try { await csrf.ValidateRequestAsync(http); }
        catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania."); }
        if (!await CanEdit(access, system, http))
            return Error(403, "tax_settings_permission_denied", "Parametry podatkowe firmy zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        var errors = new Dictionary<string, string[]>();
        var vat = Code(value.VatTaxOfficeCode, "VatTaxOfficeCode", errors);
        var income = Code(value.IncomeTaxOfficeCode, "IncomeTaxOfficeCode", errors);
        JpkVatForm? form = null;
        if (!string.IsNullOrWhiteSpace(value.JpkVatForm))
        {
            if (Enum.TryParse<JpkVatForm>(value.JpkVatForm, out var parsed) && Enum.IsDefined(parsed)) form = parsed;
            else errors["JpkVatForm"] = ["Wybierz JPK_V7M, JPK_V7K albo „nie dotyczy”."];
        }
        var codes = new[] { vat, income }.OfType<string>().Distinct().ToArray();
        var offices = await system.TaxOffices.AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, http.RequestAborted);
        foreach (var (key, code) in new[] { ("VatTaxOfficeCode", vat), ("IncomeTaxOfficeCode", income) })
            if (code is not null && !offices.ContainsKey(code)) errors[key] = [$"Kodu {code} nie ma w słowniku urzędów skarbowych MF."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var inactive = offices.Values.Where(x => !x.IsActive).Select(x => $"{x.Code} — {x.Name}").ToArray();
        if (inactive.Length != 0 && !value.AcceptWarning)
            return Error(422, "tax_office_inactive", $"Urzędu nie ma w aktualnym słowniku MF: {string.Join(", ", inactive)}. Potwierdź, jeśli zapis jest zamierzony.");
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(http.RequestAborted);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            await CompanyWriteLock.Acquire(db, "CompanyProfile", http.RequestAborted);
            var profile = await db.CompanyProfiles.SingleAsync(http.RequestAborted);
            if (Convert.ToBase64String(profile.RowVersion) != value.RowVersion)
                return Error(409, "tax_settings_stale", "Ktoś zmienił parametry podatkowe firmy. Odśwież je i ponów zmianę.");
            var before = Snapshot(profile);
            profile.SetTaxSettings(vat, income, form);
            var after = Snapshot(profile);
            if (before != after)
            {
                db.CompanyProfileChanges.Add(new CompanyProfileChange(http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier, before, after));
                await db.SaveChangesAsync(http.RequestAborted);
                await transaction.CommitAsync(http.RequestAborted);
            }
            return Results.Ok(await Response(profile, system, true, http.RequestAborted));
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "tax_settings_stale", "Ktoś zmienił parametry podatkowe firmy. Odśwież je i ponów zmianę."); }
        catch (DbUpdateException) { return Error(503, "tax_settings_save_failed", "Nie zapisano parametrów ani audytu. Ponów operację."); }
    }

    private static async Task<bool> CanEdit(AuthorizedCompanyDatabase access, SystemDbContext system, HttpContext http) =>
        (access.Permissions & CompanyPermission.ManageCompanyTaxSettings) != 0
        || await InstallationAdministration.IsAdministrator(system, http.UserId(), http.RequestAborted);

    private static string? Code(string? code, string key, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim();
        if (code.Length == 4 && code.All(char.IsAsciiDigit)) return code;
        errors[key] = ["Kod urzędu skarbowego ma 4 cyfry."];
        return null;
    }

    private static string Snapshot(CompanyProfile profile) => JsonSerializer.Serialize(new
    {
        profile.VatTaxOfficeCode,
        profile.IncomeTaxOfficeCode,
        JpkVatForm = profile.JpkVatForm?.ToString()
    });

    private static async Task<CompanyTaxSettingsResponse> Response(CompanyProfile profile, SystemDbContext system, bool canEdit, CancellationToken ct)
    {
        var codes = new[] { profile.VatTaxOfficeCode, profile.IncomeTaxOfficeCode }.OfType<string>().ToArray();
        var names = await system.TaxOffices.AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, x => x.Name, ct);
        string? Name(string? code) => code is not null && names.TryGetValue(code, out var name) ? name : null;
        return new(profile.CompanyId, profile.VatTaxOfficeCode, Name(profile.VatTaxOfficeCode), profile.IncomeTaxOfficeCode,
            Name(profile.IncomeTaxOfficeCode), profile.JpkVatForm?.ToString(), Convert.ToBase64String(profile.RowVersion), canEdit);
    }
}
