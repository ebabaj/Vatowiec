using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-055: skrzynka faktur z KSeF. API nie łączy się z KSeF — zapisuje ustawienia i zlecenia, które
// wykonuje usługa Operations; token szyfruje kluczem publicznym usługi i nigdy go nie odczytuje.
public static class KsefEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const CompanyPermission Settings = CompanyPermission.ViewProfile | CompanyPermission.ManageCompanyIntegrations;
    private const CompanyPermission Edit = CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments;
    public const int MaxTokenLength = 300;

    public static void MapKsef(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/integrations/ksef", Status);
        root.MapPut("/integrations/ksef", SaveSettings);
        root.MapDelete("/integrations/ksef/token", DeleteToken);
        root.MapPut("/integrations/ksef/certificate", SaveCertificate);
        root.MapDelete("/integrations/ksef/certificate", DeleteCertificate);
        root.MapGet("/ksef/downloads", Downloads);
        root.MapPost("/ksef/downloads", RequestDownload);
        root.MapGet("/ksef/invoices", Invoices);
        root.MapPost("/ksef/invoices/search", SearchInvoices);
        root.MapPost("/ksef/invoices/count", CountInvoices);
        root.MapPost("/ksef/invoices/months", InvoiceMonths);
        root.MapPost("/ksef/invoices/column-values", InvoiceColumnValues);
        root.MapGet("/ksef/invoices/{invoiceId:int}/xml", Xml);
        root.MapGet("/ksef/invoices/{invoiceId:int}/pdf", Pdf);
        root.MapGet("/ksef/pending", Pending);
        root.MapPost("/ksef/documents/links/preview", PreviewLinks);
        root.MapPost("/ksef/documents/links", Link);
        root.MapPost("/ksef/documents/preview", PreviewDocuments);
        root.MapPost("/ksef/documents", AddDocuments);
        root.MapKsefSubmissions();
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        CompanyPermission rights) => resolver.Resolve(http.UserId(), companyId, rights, env.IsDevelopment(), http.RequestAborted);

    internal static KsefDownloadItem Item(KsefDownload x) => new(x.Id, x.Trigger, x.Status, x.RequestedAtUtc, x.StartedAtUtc, x.FinishedAtUtc,
        x.SalesCount, x.CostsCount, x.ErrorCode, x.ErrorText, x.ActorName);

    private static async Task<KsefSettingsResponse> Response(Guid companyId, CompanyDbContext db, SystemDbContext system, KsefConfiguration? row, CancellationToken ct)
    {
        var last = await db.KsefDownloads.AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var ready = await KsefTokenSeal.CurrentKey(system, ct) is not null;
        row ??= new KsefConfiguration();
        var stored = db.Entry(row).State != EntityState.Detached || row.RowVersion.Length > 0;
        return new KsefSettingsResponse(companyId, row.Environment, row.ProtectedToken != null, row.TokenSavedAtUtc, row.IntervalMinutes, row.IsEnabled,
            row.DownloadFrom, row.SalesCheckpointUtc, row.CostsCheckpointUtc, row.NextRunAtUtc, last is null ? null : Item(last), ready,
            stored && row.RowVersion.Length > 0 ? Convert.ToBase64String(row.RowVersion) : null)
        {
            CertificateConfigured = row.ProtectedCertificate != null,
            CertificateName = row.CertificateName,
            CertificateValidToUtc = row.CertificateValidToUtc,
            CertificateSavedAtUtc = row.CertificateSavedAtUtc,
            TokenValidTo = row.TokenValidTo,
            SendingEnabled = row.SendingEnabled
        };
    }

    private static async Task<IResult> Status(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewProfile);
        var row = await access.Context.KsefConfigurations.AsNoTracking().SingleOrDefaultAsync(http.RequestAborted);
        return Results.Json(await Response(companyId, access.Context, system, row, http.RequestAborted), Json);
    }

    // Harmonogram usługi Operations (indeks w System): włączone — zajrzyj od razu; wyłączone — nie zaglądaj.
    private static async Task Schedule(SystemDbContext system, Guid companyId, DateTimeOffset? next, CancellationToken ct)
    {
        var row = await system.KsefSchedules.SingleOrDefaultAsync(x => x.CompanyId == companyId, ct);
        if (row is null) system.KsefSchedules.Add(row = new KsefSchedule { CompanyId = companyId });
        row.NextRunAtUtc = next;
        await system.SaveChangesAsync(ct);
    }

    private static async Task<IResult> SaveSettings(Guid companyId, SaveKsefSettingsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Settings);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        if (value is null || !KsefEnvironments.All.Contains(value.Environment))
            return Error(400, "ksef_environment_invalid", "Wybierz środowisko KSeF: produkcyjne, przedprodukcyjne albo testowe.");
        if (value.IntervalMinutes is < KsefConfiguration.MinInterval or > KsefConfiguration.MaxInterval)
            return Error(400, "ksef_interval_invalid", $"Pobieraj co {KsefConfiguration.MinInterval}–{KsefConfiguration.MaxInterval} minut (MF zaleca nie częściej niż co 15 minut).");
        if (value.DownloadFrom is { } from && (from.Year < 2022 || from > DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(1)))
            return Error(400, "ksef_from_invalid", "Data „pobieraj od” musi być między 2022 rokiem a dniem dzisiejszym.");
        var token = value.Token?.Trim();
        if (token is not null && (token.Length is 0 or > MaxTokenLength || token.Any(c => c < 33 || c > 126)))
            return Error(400, "ksef_token_invalid", $"Wpisz token KSeF bez spacji i znaków sterujących (maksymalnie {MaxTokenLength} znaków).");
        var db = access.Context; var ct = http.RequestAborted;
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        byte[]? sealedToken = null;
        if (token is not null)
        {
            var key = await KsefTokenSeal.CurrentKey(system, ct);
            if (key is null) return Error(503, "ksef_service_not_ready", "Usługa VATowiec Operations nie przygotowała jeszcze klucza do zabezpieczenia tokenu. Uruchom usługę i spróbuj za chwilę.");
            try { sealedToken = KsefTokenSeal.Seal(key, token); }
            catch (CryptographicException) { return Error(503, "key_protection_unavailable", "Nie można zabezpieczyć tokenu. Sprawdź usługę VATowiec Operations."); }
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "KsefConfiguration", ct);
        var row = await db.KsefConfigurations.SingleOrDefaultAsync(ct);
        if (value.RowVersion != (row == null ? null : Convert.ToBase64String(row.RowVersion)))
            return Error(409, "configuration_stale", "Ustawienia KSeF zmieniły się. Odśwież stan przed ponownym zapisem.");
        if (row == null) { row = new KsefConfiguration(); db.KsefConfigurations.Add(row); }
        var now = clock.GetUtcNow();
        if (row.Environment != value.Environment || row.DownloadFrom != value.DownloadFrom)
        {
            // Inne środowisko albo inny początek: pobieranie od nowa; faktury już będące w skrzynce nie wejdą drugi raz.
            row.SalesCheckpointUtc = null; row.CostsCheckpointUtc = null;
        }
        row.Environment = value.Environment; row.IntervalMinutes = value.IntervalMinutes; row.IsEnabled = value.IsEnabled; row.DownloadFrom = value.DownloadFrom;
        if (value.SendingEnabled is { } sending && sending != row.SendingEnabled)
        {
            db.CompanyProfileChanges.Add(new CompanyProfileChange(actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, Sending(row.SendingEnabled), Sending(sending)));
            row.SendingEnabled = sending;
        }
        if (sealedToken is not null) { row.ProtectedToken = sealedToken; row.TokenSavedAtUtc = now; row.TokenValidTo = KsefTokenValidity.ValidTo(token!, value.Environment); }
        row.NextRunAtUtc = row.IsEnabled && row.CanLogIn ? now : null;
        await db.SaveChangesAsync(ct);
        await Resume(db, ct);
        await transaction.CommitAsync(ct);
        await Schedule(system, companyId, row.NextRunAtUtc, ct);
        return Results.Json(await Response(companyId, db, system, row, ct), Json);
    }

    private static string Sending(bool enabled) => JsonSerializer.Serialize(new { KsefSending = enabled }, Json);

    // Wysyłki odłożone z powodu logowania ruszają od razu po zmianie ustawień, certyfikatu albo tokenu.
    private static Task Resume(CompanyDbContext db, CancellationToken ct) => db.KsefSubmissions.Where(x => x.Status == KsefSubmissionStatus.Ready || x.Status == KsefSubmissionStatus.Sending ||
        x.Status == KsefSubmissionStatus.Sent).ExecuteUpdateAsync(u => u.SetProperty(x => x.NextAttemptAtUtc, (DateTimeOffset?)null), ct);

    // ADR-099 §2: plik sprawdzamy od razu (hasło, klucz, ważność, rodzaj), a zapisujemy tylko zaszyfrowany certyfikat z kluczem.
    private static async Task<IResult> SaveCertificate(Guid companyId, SaveKsefCertificateRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Settings);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        if (value?.Certificate is not { Length: > 0 and <= KsefCertificateFile.MaxFileLength } || value.Key is { Length: 0 or > KsefCertificateFile.MaxFileLength } ||
            value.Password?.Length > KsefCertificateFile.MaxPasswordLength)
            return Error(400, "ksef_certificate_format", "Wskaż plik certyfikatu KSeF (.p12 albo .crt z plikiem .key), nie większy niż 64 KB.");
        var db = access.Context; var ct = http.RequestAborted;
        if (await KsefTokenSeal.CurrentKey(system, ct) is not { } key)
            return Error(503, "ksef_service_not_ready", "Usługa VATowiec Operations nie przygotowała jeszcze klucza do zabezpieczenia certyfikatu. Uruchom usługę i spróbuj za chwilę.");
        var now = clock.GetUtcNow();
        byte[] sealedCertificate; string name; DateTimeOffset validTo;
        try
        {
            using var file = KsefCertificateFile.Read(value.Certificate, value.Key, value.Password, now);
            var plain = file.Pack();
            try { sealedCertificate = KsefTokenSeal.SealLarge(key, plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
            (name, validTo) = (file.Name, file.ValidTo);
        }
        catch (KsefException error) { return Error(400, error.Code, error.Message); }
        catch (CryptographicException) { return Error(400, "ksef_certificate_format", "Nie odczytano certyfikatu. Wskaż plik .p12 albo plik .crt i pasujący do niego plik .key."); }
        return await ChangeLogin(companyId, value.RowVersion, db, system, row =>
        {
            (row.ProtectedCertificate, row.CertificateName, row.CertificateValidToUtc, row.CertificateSavedAtUtc) = (sealedCertificate, name.Length <= 256 ? name : name[..256], validTo, now);
            row.NextRunAtUtc = row.IsEnabled ? now : null;
        }, create: true, ct);
    }

    private static async Task<IResult> DeleteCertificate(Guid companyId, [Microsoft.AspNetCore.Mvc.FromBody] DeleteKsefTokenRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Settings);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        if (value is not { Confirm: true }) return Error(400, "confirmation_required", "Potwierdź usunięcie certyfikatu KSeF.");
        return await ChangeLogin(companyId, value.RowVersion, access.Context, system, row =>
        {
            (row.ProtectedCertificate, row.CertificateName, row.CertificateValidToUtc, row.CertificateSavedAtUtc) = (null, null, null, null);
            if (!row.CanLogIn) row.NextRunAtUtc = null;
        }, create: false, http.RequestAborted);
    }

    private static async Task<IResult> ChangeLogin(Guid companyId, string? version, CompanyDbContext db, SystemDbContext system, Action<KsefConfiguration> change,
        bool create, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "KsefConfiguration", ct);
        var row = await db.KsefConfigurations.SingleOrDefaultAsync(ct);
        if ((row is null && !create) || version != (row is null ? null : Convert.ToBase64String(row.RowVersion)))
            return Error(409, "configuration_stale", "Ustawienia KSeF zmieniły się. Odśwież stan przed ponownym zapisem.");
        if (row is null) db.KsefConfigurations.Add(row = new KsefConfiguration());
        change(row);
        await db.SaveChangesAsync(ct);
        await Resume(db, ct);
        await transaction.CommitAsync(ct);
        await Schedule(system, companyId, row.NextRunAtUtc, ct);
        return Results.Json(await Response(companyId, db, system, row, ct), Json);
    }

    private static async Task<IResult> DeleteToken(Guid companyId, [Microsoft.AspNetCore.Mvc.FromBody] DeleteKsefTokenRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Settings);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        if (value is not { Confirm: true }) return Error(400, "confirmation_required", "Potwierdź usunięcie tokenu KSeF.");
        return await ChangeLogin(companyId, value.RowVersion, access.Context, system, row =>
        {
            row.ProtectedToken = null; row.TokenSavedAtUtc = null; row.TokenValidTo = null;
            if (!row.CanLogIn) row.NextRunAtUtc = null;
        }, create: false, http.RequestAborted);
    }

    private static async Task<IResult> Downloads(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        var rows = await access.Context.KsefDownloads.AsNoTracking().OrderByDescending(x => x.Id).Take(30).ToListAsync(http.RequestAborted);
        return Results.Json(rows.Select(Item).ToArray(), Json);
    }

    private static async Task<IResult> RequestDownload(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Edit);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        var db = access.Context; var ct = http.RequestAborted;
        if (!await db.KsefConfigurations.AnyAsync(x => x.ProtectedToken != null || x.ProtectedCertificate != null, ct))
            return Error(400, "ksef_token_missing", "Firma nie ma certyfikatu ani tokenu KSeF. Dodaj go w Ustawieniach firmy → KSeF.");
        var issuer = await system.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji.");
        var pending = await db.KsefDownloads.AsNoTracking().Where(x => x.Status == KsefDownloadStatus.Requested || x.Status == KsefDownloadStatus.Running)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        if (pending is not null)
        {
            // Czekające pobranie zawsze ma termin — także wtedy, gdy usługa przerwała je, a firma wypadła z harmonogramu.
            await Schedule(system, companyId, now, ct);
            return Results.Json(Item(pending), Json, statusCode: 200);
        }
        var download = new KsefDownload
        {
            Trigger = KsefDownloadTriggers.Manual,
            Status = KsefDownloadStatus.Requested,
            RequestedAtUtc = now,
            ActorId = http.UserId(),
            ActorIssuerId = issuer,
            ActorName = actorName
        };
        db.KsefDownloads.Add(download);
        await db.SaveChangesAsync(ct);
        await Schedule(system, companyId, now, ct);
        return Results.Json(Item(download), Json, statusCode: 201);
    }

    // Miesiąc skrzynki: sprzedaż według daty wystawienia, koszty według daty otrzymania (nadania numeru KSeF), czas polski.
    private static async Task<IResult> Invoices(Guid companyId, int period, string role, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        if (period / 100 is < 2000 or > 9999 || period % 100 is < 1 or > 12) return Error(400, "ksef_period_invalid", "Podaj miesiąc w postaci RRRRMM.");
        if (role is not (KsefRoles.Seller or KsefRoles.Buyer)) return Error(400, "ksef_role_invalid", "Wybierz sprzedaż albo koszty.");
        var first = new DateOnly(period / 100, period % 100, 1);
        var next = first.AddMonths(1);
        var query = access.Context.KsefInvoices.AsNoTracking().Where(x => x.Role == role);
        if (role == KsefRoles.Seller) query = query.Where(x => x.IssueDate >= first && x.IssueDate < next);
        else
        {
            var from = KsefSync.Start(null, first);
            var to = KsefSync.Start(null, next);
            query = query.Where(x => x.AcquisitionAtUtc >= from && x.AcquisitionAtUtc < to);
        }
        query = role == KsefRoles.Seller ? query.OrderBy(x => x.IssueDate).ThenBy(x => x.Id) : query.OrderBy(x => x.AcquisitionAtUtc).ThenBy(x => x.Id);
        var rows = await query
            .Select(x => new KsefInvoiceItem(x.Id, x.KsefNumber, x.Role, x.InvoiceNumber, x.InvoiceType, x.IssueDate, x.AcquisitionAtUtc, x.SellerNip,
                x.SellerName, x.BuyerId, x.BuyerName, x.NetAmount, x.VatAmount, x.GrossAmount, x.Currency, x.DocumentId)
            { HashMatches = x.HashMatches }).ToListAsync(http.RequestAborted);
        return Results.Json(rows.ToArray(), Json);
    }

    // ADR-057 krok 5: skrzynka na wspólnej tabeli — miesiąc wg wybranej daty (bez daty — na górze),
    // sortowanie i autofiltr po stronie serwera, porcje do doczytywania.
    private static async Task<IResult> SearchInvoices(Guid companyId, KsefInvoiceSearchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        if (KsefTableQuery.Search(access.Context, value, null) is not { } table)
            return Error(400, "ksef_search_invalid", "Nieprawidłowy okres, rola, sortowanie, filtr lub porcja listy faktur.");
        var rows = await TableSorting.Apply(table.Rows, value.Sort ?? [], KsefTableQuery.SortKey, KsefTableQuery.UniqueKey, table.Leading)
            .Skip(value.Offset).Take(value.Limit)
            .Select(x => new KsefInvoiceItem(x.Id, x.KsefNumber, x.Role, x.InvoiceNumber, x.InvoiceType, x.IssueDate, x.AcquisitionAtUtc, x.SellerNip,
                x.SellerName, x.BuyerId, x.BuyerName, x.NetAmount, x.VatAmount, x.GrossAmount, x.Currency, x.DocumentId)
            { HashMatches = x.HashMatches }).ToListAsync(http.RequestAborted);
        return Results.Json(rows.ToArray(), Json);
    }

    // ADR-079 §10: liczba faktur na pasku stanu — pasujących do autofiltru i wszystkich tej roli w okresie.
    private static async Task<IResult> CountInvoices(Guid companyId, KsefInvoiceSearchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        if (KsefTableQuery.Search(access.Context, value with { Offset = 0, Limit = 1 }, null) is not { } matching ||
            KsefTableQuery.Search(access.Context, new KsefInvoiceSearchRequest(value.Role, value.Period, Limit: 1), null) is not { } all)
            return Error(400, "ksef_search_invalid", "Nieprawidłowy okres, rola, sortowanie, filtr lub porcja listy faktur.");
        return Results.Json(new TableCountResponse(await matching.Rows.CountAsync(http.RequestAborted), await all.Rows.CountAsync(http.RequestAborted)), Json);
    }
    // ADR-092 §3.4: liczby przy zakładkach miesięcy.
    private static async Task<IResult> InvoiceMonths(Guid companyId, KsefInvoiceSearchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        return await KsefTableQuery.Months(access.Context, value, http.RequestAborted) is { } months ? Results.Json(months, Json)
            : Error(400, "ksef_search_invalid", "Nieprawidłowy okres albo rola listy faktur.");
    }

    private static async Task<IResult> InvoiceColumnValues(Guid companyId, KsefColumnValuesRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        var column = TableCatalog.KsefInvoices.Columns.FirstOrDefault(c => c.Id == value.Column);
        if (column == null || !TableFilters.HasValueList(column) || value.Search?.Length > 200 ||
            KsefTableQuery.Search(access.Context, value.Table with { Offset = 0, Limit = 1 }, value.Column) is not { } table)
            return Error(400, "ksef_search_invalid", "Nieprawidłowa kolumna albo kryteria listy wartości.");
        return Results.Json(await TableFiltering.Values(table.Rows, value.Column, KsefTableQuery.SortKey(value.Column), value.Search, http.RequestAborted), Json);
    }

    private static async Task<IResult> Xml(Guid companyId, int invoiceId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        var row = await access.Context.KsefInvoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => new { x.KsefNumber, x.Content }).SingleOrDefaultAsync(http.RequestAborted);
        if (row?.Content is null) return Error(404, "ksef_invoice_missing", "Nie znaleziono faktury w skrzynce KSeF.");
        return Results.File(row.Content, "application/xml", row.KsefNumber + ".xml");
    }

    // ADR-064: wizualizacja PDF oryginału z KSeF niezmienionym generatorem MF, z kodem QR (KOD I) dla
    // środowiska KSeF ustawionego w firmie. Nic nie zapisujemy — PDF powstaje przy każdym żądaniu.
    private static async Task<IResult> Pdf(Guid companyId, int invoiceId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        IKsefPdfRenderer renderer)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        return await RenderOriginal(access.Context, invoiceId, renderer, http.RequestAborted);
    }

    // ADR-064/065: wizualizacja oryginału z KSeF — ze skrzynki i z dokumentu powiązanego ze skrzynką.
    internal static async Task<IResult> RenderOriginal(CompanyDbContext db, int invoiceId, IKsefPdfRenderer renderer, CancellationToken ct)
    {
        var row = await db.KsefInvoices.AsNoTracking().Where(x => x.Id == invoiceId)
            .Select(x => new { x.KsefNumber, x.Content, x.SellerNip, x.IssueDate, x.AcquisitionAtUtc }).SingleOrDefaultAsync(ct);
        if (row?.Content is null) return Error(404, "ksef_invoice_missing", "Nie znaleziono faktury w skrzynce KSeF.");
        var environment = await db.KsefConfigurations.AsNoTracking().Select(x => x.Environment).SingleOrDefaultAsync(ct) ?? KsefEnvironments.Production;
        if (KsefVerificationLink.ForInvoice(environment, row.Content, row.SellerNip, row.IssueDate) is not { } link)
            return Error(422, "ksef_pdf_link_missing", "Faktura nie ma NIP sprzedawcy albo daty wystawienia potrzebnych do kodu weryfikacyjnego.");
        var acquired = row.AcquisitionAtUtc is { } at
            ? PolishTime.Local(at).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) : null;
        var result = await renderer.Render(new KsefPdfRequest(row.Content, row.KsefNumber, link, acquired), ct);
        if (result.NotInstalled)
            return Error(503, "ksef_pdf_unavailable", "Na serwerze nie zainstalowano generatora wizualizacji PDF (ksef-pdf.exe).");
        if (result.Pdf is null)
            return Error(422, "ksef_pdf_failed", "Nie udało się utworzyć wizualizacji PDF faktury: " + result.Error);
        return Results.File(result.Pdf, "application/pdf", row.KsefNumber + ".pdf");
    }

    // Żółta liczba w menu: faktury bez dokumentu (jak liczby przy miesiącach). Żądanie bierne — program odpytuje je w tle (ApiSecurity.IsPassive).
    public static bool IsPending(PathString path) => path.StartsWithSegments("/api/v1/companies", StringComparison.OrdinalIgnoreCase, out var rest) &&
        rest.Value?.Split('/') is ["", var company, var area, var name] && Guid.TryParse(company, out _) &&
        area.Equals("ksef", StringComparison.OrdinalIgnoreCase) && name.Equals("pending", StringComparison.OrdinalIgnoreCase);

    private static async Task<IResult> Pending(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        var missing = await access.Context.KsefInvoices.CountAsync(x => x.DocumentId == null, http.RequestAborted);
        var known = missing == 0 ? 0 : (await KsefDocumentLinks.Find(access.Context, http.RequestAborted)).Select(x => x.InvoiceId).Distinct().Count();
        return Results.Json(new KsefPending(missing, known), Json);
    }

    // §11: naprawa powiązań dokumentów z fakturami ze skrzynki — podgląd (z pytaniami o skutki), potem zapis zatwierdzonych wierszy.
    private static Task<IResult> PreviewLinks(Guid companyId, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
        DocumentEndpoints.Save(companyId, http, s, async (db, writer, actor, ct) =>
        {
            var found = await KsefDocumentLinks.Find(db, ct);
            var ids = found.Select(x => x.DocumentId).ToList();
            var numbers = await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
            var rows = new List<KsefLinkRow>();
            foreach (var x in found.Where(x => x.Problem is not null || !x.AddsNumber).Concat(found.Where(x => x.Problem is null && x.AddsNumber).Take(KsefLinkRequest.MaxNumbers)))
            {
                var row = new KsefLinkRow(x.InvoiceId, x.DocumentId, x.KsefNumber, numbers.GetValueOrDefault(x.DocumentId) ?? x.Number, x.Role, x.Counterparty, x.AddsNumber, x.Problem)
                { MissingAuthor = x.MissingAuthor, AddsAuthor = x.AuthorId is not null };
                if (x is { Problem: null, AddsNumber: true })
                {
                    var (problem, question) = await DocumentEndpoints.Attempt(writer, () => writer.AssignKsef(x.DocumentId, x.InvoiceId, null, actor, ct, preview: true));
                    row = row with { Problem = problem, Agreement = question?.Token, Questions = [.. question?.Questions.Select(q => q.Message) ?? []] };
                }
                rows.Add(row);
            }
            return Results.Json(new KsefLinkResult(0, [.. rows]), Json);
        });

    private static Task<IResult> Link(Guid companyId, KsefLinkRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
        DocumentEndpoints.Save(companyId, http, s, async (db, writer, actor, ct) =>
        {
            if (value?.Items is not { Length: > 0 and <= KsefLinkRequest.MaxNumbers } items || items.DistinctBy(x => x.DocumentId).Count() != items.Length)
                return Error(400, "ksef_links_invalid", $"Podaj od 1 do {KsefLinkRequest.MaxNumbers} różnych dokumentów.");
            var skipped = new List<KsefLinkRow>();
            foreach (var x in items)
            {
                var (problem, question) = await DocumentEndpoints.Attempt(writer, () => writer.AssignKsef(x.DocumentId, x.InvoiceId, x.Agreement, actor, ct));
                if (problem is null && question is null) continue;
                var number = await db.Documents.AsNoTracking().Where(d => d.Id == x.DocumentId).Select(d => d.Number).FirstOrDefaultAsync(ct);
                skipped.Add(new(x.InvoiceId, x.DocumentId, "", number, "", null, true, problem ?? "Skutki zapisu zmieniły się od podglądu — sprawdź go ponownie."));
            }
            return Results.Json(new KsefLinkResult(items.Length - skipped.Count, [.. skipped]), Json);
        });

    private static int[] Ids(KsefDocumentsRequest? value) => value?.InvoiceIds?.Distinct().Take(500).ToArray() ?? [];

    private static async Task<IResult> PreviewDocuments(Guid companyId, KsefDocumentsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, IBankAccountValidator accounts)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Edit);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        var (plan, error) = await new KsefDocumentImporter(access.Context, accounts).Analyze(Ids(value), http.RequestAborted, value?.Agreements);
        return plan is null ? Error(400, "ksef_documents_invalid", error!) : Results.Json(KsefDocumentImporter.Preview(plan), Json);
    }

    private static async Task<IResult> AddDocuments(Guid companyId, KsefDocumentsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, IBankAccountValidator accounts)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Edit);
        if (!await csrf.IsValidRequest(http)) return EndpointResults.CsrfInvalid();
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await system.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji.");
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorHierarchy", ct);
            await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
            await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
            // §11: dokument z tym samym numerem KSeF jest powiązany zawsze, także gdy jego treści nie wolno zastąpić.
            await KsefDocumentLinks.LinkByNumber(db, ct);
            var importer = new KsefDocumentImporter(db, accounts);
            var (plan, error) = await importer.Analyze(Ids(value), ct, value.Agreements);
            if (plan is null) return Error(400, "ksef_documents_invalid", error!);
            var now = clock.GetUtcNow();
            var firstDate = plan.Items.Select(x => x.Cost ? (x.Row.AcquisitionAtUtc is { } a ? PolishTime.Date(a) : x.Row.IssueDate) : x.Row.IssueDate)
                .OfType<DateOnly>().DefaultIfEmpty(DateOnly.FromDateTime(now.UtcDateTime)).Min();
            var import = new VatRegisterImport
            {
                Period = firstDate.Year * 100 + firstDate.Month,
                FormCode = KsefDocumentImporter.FormCode,
                FileName = "KSeF",
                FileHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|", plan.Items.Select(x => x.Row.KsefNumber))))),
                ActorId = http.UserId(),
                ActorIssuerId = issuer,
                ActorName = actorName,
                SaleRows = plan.Items.Count(x => !x.Cost),
                PurchaseRows = plan.Items.Count(x => x.Cost)
            };
            db.VatRegisterImports.Add(import);
            await db.SaveChangesAsync(ct);
            var (created, replaced) = await importer.Execute(plan, new ExchangeRateReader(system), import.Id, http.UserId(), issuer, actorName, $"ksef-{http.TraceIdentifier}", now, ct);
            import.DocumentsCreated = created; import.DocumentsCompleted = replaced;
            import.ContractorsCreated = plan.Contractors.Count(x => x.ExistingId is null);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Json(new KsefDocumentsResult(created, replaced, [.. plan.Items.Select(KsefDocumentImporter.Row)]), Json);
        }
        catch (Exception error) when (error is DbUpdateException or SqlException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Error(503, "ksef_documents_failed", "Nie zapisano dokumentów z KSeF. Baza nie została zmieniona. Spróbuj ponownie.");
        }
    }
}
