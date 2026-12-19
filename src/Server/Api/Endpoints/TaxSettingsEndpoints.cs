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
        group.MapPut("/proportions/{year:int}", SaveProportion);
        group.MapPut("/years/{year:int}/{month:int}", SaveTaxYear);
        group.MapDelete("/years/{year:int}/{month:int}", DeleteTaxYear);
        group.MapPost("/closed-periods", ClosePeriods);
        group.MapDelete("/closed-periods/{area}/{period:int}", OpenPeriod);
    }

    // ADR-081 §2.1: forma opodatkowania od miesiąca roku — jak współczynnik z art. 90: prawo parametrów podatkowych
    // albo administrator instalacji, CSRF, wersja wiersza, audyt w audit.CompanyProfileChanges.
    private static async Task<IResult> SaveTaxYear(Guid companyId, int year, int month, TaxYearSettingRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), ct);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (!await CanEdit(access, system, http))
            return Error(403, "tax_settings_permission_denied", "Formę opodatkowania zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        var errors = TaxYearSettingRules.Validate(year, month, value);
        // Stawka podstawowa musi być w regułach miesiąca, od którego obowiązuje wpis (ADR-086); miesiąc bez reguł nie blokuje wpisu.
        if (errors.Count == 0 && value.LumpSumRate is { } rate && await TaxRuleStore.Book(system, ct) is var book && book.For(IncomeTaxForms.LumpSum, year * 100 + month) is not null
            && RevenueRecordRules.Problem(book, year * 100 + month, [new(rate, 1)]) is { } unknown) errors["LumpSumRate"] = [unknown];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
            var row = await db.TaxYearSettings.SingleOrDefaultAsync(x => x.Year == year && x.FromMonth == month, ct);
            if (row is null ? value.RowVersion is not null : Convert.ToBase64String(row.RowVersion) != value.RowVersion)
                return Error(409, "tax_year_stale", row is null ? "Tego wpisu już nie ma. Odśwież parametry." : "Ktoś zmienił formę opodatkowania. Odśwież parametry i ponów zmianę.");
            var before = row is null ? "{}" : TaxYearSnapshot(row);
            if (row is null) { row = new TaxYearSetting { Year = (short)year, FromMonth = (byte)month }; db.TaxYearSettings.Add(row); }
            row.IncomeTaxForm = value.IncomeTaxForm!;
            row.AdvancePayments = value.AdvancePayments;
            row.VatStatus = value.VatStatus;
            row.LumpSumRate = value.LumpSumRate;
            row.Notes = string.IsNullOrWhiteSpace(value.Notes) ? null : value.Notes.Trim();
            var after = TaxYearSnapshot(row);
            if (before != after)
            {
                db.CompanyProfileChanges.Add(new CompanyProfileChange(http.UserId(), actor.Issuer, actor.Name, clock.GetUtcNow(), http.TraceIdentifier, before, after));
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            return Results.Ok(await Response(db, await db.CompanyProfiles.AsNoTracking().SingleAsync(ct), system, true, ct));
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "tax_year_stale", "Ktoś zmienił formę opodatkowania. Odśwież parametry i ponów zmianę."); }
        catch (DbUpdateException) { return Error(409, "tax_year_stale", "Nie zapisano formy opodatkowania (wpis mógł zostać dodany w tym czasie). Odśwież parametry."); }
    }

    private static async Task<IResult> DeleteTaxYear(Guid companyId, int year, int month, string? rowVersion, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), ct);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (!await CanEdit(access, system, http))
            return Error(403, "tax_settings_permission_denied", "Formę opodatkowania zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
        var row = await db.TaxYearSettings.SingleOrDefaultAsync(x => x.Year == year && x.FromMonth == month, ct);
        if (row is null || Convert.ToBase64String(row.RowVersion) != rowVersion)
            return Error(409, "tax_year_stale", "Ktoś zmienił albo usunął ten wpis. Odśwież parametry.");
        db.CompanyProfileChanges.Add(new CompanyProfileChange(http.UserId(), actor.Issuer, actor.Name, clock.GetUtcNow(), http.TraceIdentifier, TaxYearSnapshot(row), "{}"));
        db.TaxYearSettings.Remove(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(await Response(db, await db.CompanyProfiles.AsNoTracking().SingleAsync(ct), system, true, ct));
    }

    private static string TaxYearSnapshot(TaxYearSetting row) => JsonSerializer.Serialize(new
    {
        TaxYearSetting = new { row.Year, row.FromMonth, row.IncomeTaxForm, row.AdvancePayments, row.VatStatus, row.LumpSumRate, row.Notes }
    });

    // ADR-081 §2.2: zamknięcie miesięcy (wiele naraz, już zamknięte pomija) i otwarcie jednego — decyzja użytkownika z audytem.
    private static async Task<IResult> ClosePeriods(Guid companyId, ClosedPeriodsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), ct);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (!await CanEdit(access, system, http))
            return Error(403, "tax_settings_permission_denied", "Okresy zamyka osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        var errors = new Dictionary<string, string[]>();
        if (value?.Area is null || !ClosedPeriodAreas.All.Contains(value.Area)) errors["Area"] = ["Obszar VAT albo PIT."];
        if (value?.Periods is not { Length: > 0 and <= 120 } periods || periods.Any(x => !ClosedPeriodAreas.IsPeriod(x))) errors["Periods"] = ["Od 1 do 120 miesięcy RRRRMM."];
        if (value?.Notes?.Length > 500) errors["Notes"] = ["Najwyżej 500 znaków."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
        var wanted = value!.Periods.Distinct().ToArray();
        var existing = await db.ClosedPeriods.Where(x => x.Area == value.Area && wanted.Contains(x.Period)).Select(x => x.Period).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var added = wanted.Except(existing).Order().Select(period => new ClosedPeriod
        {
            Area = value.Area,
            Period = period,
            Notes = string.IsNullOrWhiteSpace(value.Notes) ? null : value.Notes.Trim(),
            ActorId = http.UserId(),
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            ClosedAtUtc = now
        }).ToList();
        db.ClosedPeriods.AddRange(added);
        await db.SaveChangesAsync(ct);
        foreach (var row in added)
            db.DocumentChanges.Add(new DocumentChange("ClosedPeriod", row.Id, http.UserId(), actor.Issuer, actor.Name, now, http.TraceIdentifier, null, ClosedSnapshot(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(await Response(db, await db.CompanyProfiles.AsNoTracking().SingleAsync(ct), system, true, ct));
    }

    private static async Task<IResult> OpenPeriod(Guid companyId, string area, int period, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), ct);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (!await CanEdit(access, system, http))
            return Error(403, "tax_settings_permission_denied", "Okresy otwiera osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
        var row = await db.ClosedPeriods.SingleOrDefaultAsync(x => x.Area == area && x.Period == period, ct);
        if (row is null) return Error(404, "closed_period_not_found", "Ten okres nie jest zamknięty. Odśwież parametry.");
        db.DocumentChanges.Add(new DocumentChange("ClosedPeriod", row.Id, http.UserId(), actor.Issuer, actor.Name, clock.GetUtcNow(), http.TraceIdentifier, ClosedSnapshot(row), null));
        db.ClosedPeriods.Remove(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(await Response(db, await db.CompanyProfiles.AsNoTracking().SingleAsync(ct), system, true, ct));
    }

    private static string ClosedSnapshot(ClosedPeriod row) => JsonSerializer.Serialize(new { row.Area, row.Period, row.Notes, row.ActorName, row.ClosedAtUtc });

    private static async Task<IResult> Read(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, SystemDbContext system)
    {
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), http.RequestAborted);
        var profile = await access.Context.CompanyProfiles.AsNoTracking().SingleAsync(http.RequestAborted);
        return Results.Ok(await Response(access.Context, profile, system, await CanEdit(access, system, http), http.RequestAborted));
    }

    private static async Task<IResult> Save(Guid companyId, CompanyTaxSettingsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), http.RequestAborted);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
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
        var issuer = await system.InstallationIssuer(http.RequestAborted);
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
            if (value.JpkMergeEntryParts is { } merge) profile.SetJpkMergeEntryParts(merge);
            var after = Snapshot(profile);
            if (before != after)
            {
                db.CompanyProfileChanges.Add(new CompanyProfileChange(http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier, before, after));
                await db.SaveChangesAsync(http.RequestAborted);
                await transaction.CommitAsync(http.RequestAborted);
            }
            return Results.Ok(await Response(db, profile, system, true, http.RequestAborted));
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "tax_settings_stale", "Ktoś zmienił parametry podatkowe firmy. Odśwież je i ponów zmianę."); }
        catch (DbUpdateException) { return Error(503, "tax_settings_save_failed", "Nie zapisano parametrów ani audytu. Ponów operację."); }
    }

    // ADR-069 §6.2: współczynnik z art. 90 na rok (wstępny i ostateczny) — ręczny wpis, wersja wiersza i audyt
    // w audit.CompanyProfileChanges. Zakres 0–100 to tylko ochrona techniczna: program nie zaokrągla ani nie
    // stosuje progów z art. 90 ust. 4 i 10 — robi to wpisujący.
    private static async Task<IResult> SaveProportion(Guid companyId, int year, VatDeductionProportionRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), ct);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (!await CanEdit(access, system, http))
            return Error(403, "tax_settings_permission_denied", "Współczynnik zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        var errors = new Dictionary<string, string[]>();
        if (year is < 2000 or > 9999) errors["Year"] = ["Rok 2000–9999."];
        foreach (var (key, percent) in new[] { ("PreliminaryPercent", value?.PreliminaryPercent), ("FinalPercent", value?.FinalPercent) })
            if (percent is { } p && (p < 0 || p > 100 || decimal.Round(p, 2) != p)) errors[key] = ["Współczynnik 0–100 z dokładnością do 0,01."];
        if (value?.Notes?.Length > 2000) errors["Notes"] = ["Najwyżej 2000 znaków."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var issuer = await system.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
            var row = await db.VatDeductionProportions.SingleOrDefaultAsync(x => x.Year == year, ct);
            if (row is null ? value!.RowVersion is not null : Convert.ToBase64String(row.RowVersion) != value!.RowVersion)
                return Error(409, "proportion_stale", row is null ? "Tego roku już nie ma. Odśwież parametry." : "Ktoś zmienił współczynnik tego roku. Odśwież parametry i ponów zmianę.");
            var before = row is null ? "{}" : ProportionSnapshot(row);
            if (row is null) { row = new VatDeductionProportion { Year = (short)year }; db.VatDeductionProportions.Add(row); }
            row.PreliminaryPercent = value.PreliminaryPercent;
            row.FinalPercent = value.FinalPercent;
            row.Notes = string.IsNullOrWhiteSpace(value.Notes) ? null : value.Notes.Trim();
            var after = ProportionSnapshot(row);
            if (before != after)
            {
                db.CompanyProfileChanges.Add(new CompanyProfileChange(http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier, before, after));
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            var profile = await db.CompanyProfiles.AsNoTracking().SingleAsync(ct);
            return Results.Ok(await Response(db, profile, system, true, ct));
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "proportion_stale", "Ktoś zmienił współczynnik tego roku. Odśwież parametry i ponów zmianę."); }
        catch (DbUpdateException) { return Error(409, "proportion_stale", "Nie zapisano współczynnika (rok mógł zostać dodany w tym czasie). Odśwież parametry."); }
    }

    private static string ProportionSnapshot(VatDeductionProportion row) => JsonSerializer.Serialize(new
    {
        VatDeductionProportion = new { row.Year, row.PreliminaryPercent, row.FinalPercent, row.Notes }
    });


    // ADR-079 §13 (decyzja właściciela 2026-12-13): ustawienia dokumentów firmy (Ustawienia firmy → Dokumenty). Odczyt —
    // każdy z dostępem do firmy (formularz dokumentu ich używa); zmiana — jak parametry firmy: prawo ManageCompanyTaxSettings
    // albo administrator instalacji, CSRF, wersja profilu i niezmienny audit.CompanyProfileChanges.
    public static void MapDocumentSettings(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/document-settings").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("", ReadDocumentSettings);
        group.MapPut("", SaveDocumentSettings);
    }

    private static async Task<IResult> ReadDocumentSettings(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, SystemDbContext system)
    {
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), http.RequestAborted);
        var profile = await access.Context.CompanyProfiles.AsNoTracking().SingleAsync(http.RequestAborted);
        return Results.Ok(DocumentSettings(profile, await CanEdit(access, system, http)));
    }

    private static async Task<IResult> SaveDocumentSettings(Guid companyId, CompanyDocumentSettingsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        var ct = http.RequestAborted;
        await using var access = await resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, env.IsDevelopment(), ct);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (!await CanEdit(access, system, http))
            return Error(403, "document_settings_permission_denied", "Ustawienia dokumentów firmy zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");
        var errors = new Dictionary<string, string[]>();
        if (value is null) return Error(400, "validation_failed", "Brak ustawień.");
        if (value.QuantityDecimals is < 0 or > DocumentHeaderFields.MaxQuantityDecimals)
            errors["QuantityDecimals"] = [$"Ilość: od 0 do {DocumentHeaderFields.MaxQuantityDecimals} miejsc po przecinku (wzór FA(3))."];
        if (value.PriceDecimals is < 0 or > DocumentHeaderFields.MaxPriceDecimals)
            errors["PriceDecimals"] = [$"Cena: od 0 do {DocumentHeaderFields.MaxPriceDecimals} miejsc po przecinku (wzór FA(3))."];
        var hidden = value.HiddenFields ?? [];
        if (hidden.Any(x => !DocumentHeaderFields.IsKnown(x))) errors["HiddenFields"] = ["Nieznane pole nagłówka dokumentu."];
        if (errors.Count != 0) return Results.Json(new { code = "validation_failed", errors }, statusCode: 400);
        var issuer = await system.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
            var profile = await db.CompanyProfiles.SingleAsync(ct);
            if (Convert.ToBase64String(profile.RowVersion) != value.RowVersion)
                return Error(409, "document_settings_stale", "Ktoś zmienił parametry firmy. Odśwież ustawienia i ponów zmianę.");
            var before = DocumentSnapshot(profile);
            profile.SetDocumentSettings(value.QuantityDecimals, value.PriceDecimals, hidden);
            var after = DocumentSnapshot(profile);
            if (before != after)
            {
                db.CompanyProfileChanges.Add(new CompanyProfileChange(http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier, before, after));
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            return Results.Ok(DocumentSettings(profile, true));
        }
        catch (DbUpdateConcurrencyException) { return Error(409, "document_settings_stale", "Ktoś zmienił parametry firmy. Odśwież ustawienia i ponów zmianę."); }
        catch (DbUpdateException) { return Error(503, "document_settings_save_failed", "Nie zapisano ustawień ani audytu. Ponów operację."); }
    }

    private static string DocumentSnapshot(CompanyProfile profile) => JsonSerializer.Serialize(new
    {
        DocumentSettings = new { profile.DocumentQuantityDecimals, profile.DocumentPriceDecimals, profile.DocumentHiddenFields }
    });

    private static CompanyDocumentSettingsResponse DocumentSettings(CompanyProfile profile, bool canEdit) =>
        new(profile.DocumentQuantityDecimals, profile.DocumentPriceDecimals,
            (profile.DocumentHiddenFields ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(DocumentHeaderFields.IsKnown).ToArray(),
            Convert.ToBase64String(profile.RowVersion), canEdit);

    internal static async Task<bool> CanEdit(AuthorizedCompanyDatabase access, SystemDbContext system, HttpContext http) =>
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
        JpkVatForm = profile.JpkVatForm?.ToString(),
        profile.JpkMergeEntryParts
    });

    private static async Task<CompanyTaxSettingsResponse> Response(CompanyDbContext db, CompanyProfile profile, SystemDbContext system, bool canEdit, CancellationToken ct)
    {
        var codes = new[] { profile.VatTaxOfficeCode, profile.IncomeTaxOfficeCode }.OfType<string>().ToArray();
        var names = await system.TaxOffices.AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, x => x.Name, ct);
        string? Name(string? code) => code is not null && names.TryGetValue(code, out var name) ? name : null;
        var proportions = await db.VatDeductionProportions.AsNoTracking().OrderByDescending(x => x.Year).ToListAsync(ct);
        var years = await db.TaxYearSettings.AsNoTracking().OrderByDescending(x => x.Year).ThenByDescending(x => x.FromMonth).ToListAsync(ct);
        var closed = await db.ClosedPeriods.AsNoTracking().OrderByDescending(x => x.Period).ThenBy(x => x.Area).ToListAsync(ct);
        return new(profile.CompanyId, profile.VatTaxOfficeCode, Name(profile.VatTaxOfficeCode), profile.IncomeTaxOfficeCode,
            Name(profile.IncomeTaxOfficeCode), profile.JpkVatForm?.ToString(), Convert.ToBase64String(profile.RowVersion), canEdit)
        {
            JpkMergeEntryParts = profile.JpkMergeEntryParts,
            Proportions = [.. proportions.Select(x => new VatDeductionProportionResponse(x.Year, x.PreliminaryPercent, x.FinalPercent, x.Notes,
                Convert.ToBase64String(x.RowVersion)))],
            TaxYears = [.. years.Select(x => new TaxYearSettingResponse(x.Year, x.FromMonth, x.IncomeTaxForm, x.AdvancePayments, x.VatStatus, x.Notes,
                Convert.ToBase64String(x.RowVersion), x.LumpSumRate))],
            ClosedPeriods = [.. closed.Select(x => new ClosedPeriodResponse(x.Area, x.Period, x.Notes, x.ActorName, x.ClosedAtUtc))],
            LumpSumRates = [.. (await TaxRuleStore.Book(system, ct)).LumpSumRates().Where(x => x.Evidence).Select(x => x.Rate)]
        };
    }
}
