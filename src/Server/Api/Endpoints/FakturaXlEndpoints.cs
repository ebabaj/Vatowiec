using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-053: integracja z FakturaXL — token firmy, pobranie miesiąca (w tle), podgląd, zapis
// oraz faktury z KSeF czekające w FakturaXL na dodanie do kosztów.
public static class FakturaXlEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const CompanyPermission Rights = FakturaXlFetchWorker.Required;

    public static void MapFakturaXl(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/integrations/fakturaxl", Status);
        root.MapPut("/integrations/fakturaxl", (Guid companyId, SaveFakturaXlTokenRequest value, HttpContext http, CompanyDatabaseResolver resolver,
            IWebHostEnvironment env, IAntiforgery csrf, IFakturaXlTokenProtector protector) =>
            WriteToken(companyId, value.Token, value.RowVersion, false, true, http, resolver, env, csrf, protector));
        root.MapDelete("/integrations/fakturaxl", (Guid companyId, [Microsoft.AspNetCore.Mvc.FromBody] DeleteFakturaXlTokenRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, IFakturaXlTokenProtector protector) =>
            WriteToken(companyId, null, value.RowVersion, true, value.Confirm, http, resolver, env, csrf, protector));
        root.MapGet("/fakturaxl/fetches", Fetches);
        root.MapPost("/fakturaxl/fetches", StartFetch);
        root.MapGet("/fakturaxl/fetches/{fetchId:guid}/preview", Preview);
        root.MapPost("/fakturaxl/fetches/{fetchId:guid}/save", Save);
        root.MapGet("/fakturaxl/ksef", Ksef);
        root.MapPost("/fakturaxl/ksef/{ksefId:long}/costs", AddToCosts);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        CompanyPermission rights) => resolver.Resolve(http.UserId(), companyId, rights, env.IsDevelopment(), http.RequestAborted);

    private static IResult Failed(FakturaXlException error) =>
        Error(error.Retryable ? 503 : 400, "fakturaxl_" + error.Code, error.Message);

    // ---- Token API (jak klucz DataPort) ----

    private static async Task<IResult> Status(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewProfile);
        var row = await access.Context.FakturaXlConfigurations.AsNoTracking().SingleOrDefaultAsync(http.RequestAborted);
        return Results.Ok(new FakturaXlConfigurationResponse(companyId, row?.ProtectedApiToken != null, row == null ? null : Convert.ToBase64String(row.RowVersion)));
    }

    private static async Task<IResult> WriteToken(Guid companyId, string? token, string? expectedVersion, bool delete, bool confirmed, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, IFakturaXlTokenProtector protector)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewProfile | CompanyPermission.ManageCompanyIntegrations);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie udało się potwierdzić żądania.");
        if (delete && !confirmed) return Error(400, "confirmation_required", "Potwierdź usunięcie tokenu.");
        token = token?.Trim();
        if (!delete && (string.IsNullOrEmpty(token) || token.Length > 4096 || token.Any(c => c < 33 || c > 126)))
            return Error(400, "fakturaxl_token_invalid", "Wpisz token API FakturaXL bez spacji i znaków sterujących (maksymalnie 4096 znaków).");
        var db = access.Context;
        await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
        await SqlAppLock.AcquireOperation(db.Database, "FakturaXlConfiguration", "Configuration lock unavailable", 10000, http.RequestAborted);
        var row = await db.FakturaXlConfigurations.SingleOrDefaultAsync(http.RequestAborted);
        if (expectedVersion != (row == null ? null : Convert.ToBase64String(row.RowVersion)))
            return Error(409, "configuration_stale", "Konfiguracja zmieniła się. Odśwież stan przed ponownym zapisem.");
        string? encrypted = null;
        if (!delete)
        {
            try { encrypted = protector.Protect(companyId, token!); }
            catch (Exception e) when (SecretErrors.IsProtectionUnavailable(e))
            { return Error(503, "key_protection_unavailable", "Nie można trwale zabezpieczyć tokenu. Sprawdź konfigurację kryptograficzną serwera."); }
        }
        if (row == null) { row = new FakturaXlConfiguration(); db.FakturaXlConfigurations.Add(row); }
        row.SetToken(encrypted);
        if (db.Entry(row).State != EntityState.Added) db.Entry(row).Property(x => x.ProtectedApiToken).IsModified = true;
        await db.SaveChangesAsync(http.RequestAborted);
        await transaction.CommitAsync(http.RequestAborted);
        return Results.Ok(new FakturaXlConfigurationResponse(companyId, row.ProtectedApiToken != null, Convert.ToBase64String(row.RowVersion)));
    }

    // ---- Pobranie miesiąca ----

    private static FakturaXlFetchItem Item(FakturaXlFetch x) =>
        new(x.Id, x.Period, x.IncludeReceipts, x.Status, x.Total, x.Done, x.Error, x.CreatedAtUtc, x.ActorName, x.ImportId);

    // Pobranie „w toku”, którego nie ma w kolejce tego procesu, przerwało ponowne uruchomienie serwera — nikt go już nie dokończy.
    private const string AbandonedText = "serwer VATowca został w tym czasie uruchomiony ponownie. Pobierz ten miesiąc jeszcze raz.";

    private static async Task<IResult> Fetches(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, FakturaXlFetchQueue queue)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        // Kolejka przed odczytem i po nim: pobranie kończące się właśnie teraz nie jest przerwane.
        var before = queue.Running;
        var rows = await access.Context.FakturaXlFetches.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc).Take(20).ToListAsync(http.RequestAborted);
        return Results.Json(rows.Select(x => x.Status == FakturaXlFetchStatus.Running && !before.Contains(x.Id) && !queue.IsRunning(x.Id)
            ? Item(x) with { Status = FakturaXlFetchStatus.Failed, Error = AbandonedText } : Item(x)).ToArray(), Json);
    }

    private static async Task<IResult> StartFetch(Guid companyId, FakturaXlFetchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, FakturaXlFetchQueue queue)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Rights);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value is null || value.Period / 100 is < 2000 or > 9999 || value.Period % 100 is < 1 or > 12)
            return Error(400, "fakturaxl_period_invalid", "Podaj miesiąc w postaci RRRRMM.");
        var db = access.Context; var ct = http.RequestAborted;
        if (!await db.FakturaXlConfigurations.AnyAsync(x => x.ProtectedApiToken != null, ct))
            return Error(400, "fakturaxl_token_missing", "Firma nie ma tokenu API FakturaXL. Wpisz go w Ustawieniach firmy → FakturaXL.");
        if (await db.FakturaXlFetches.AnyAsync(x => x.Status == FakturaXlFetchStatus.Running, ct) &&
            (await db.FakturaXlFetches.Where(x => x.Status == FakturaXlFetchStatus.Running).Select(x => x.Id).ToListAsync(ct)).Any(queue.IsRunning))
            return Error(409, "fakturaxl_busy", "Trwa już pobieranie z FakturaXL dla tej firmy. Poczekaj na jego koniec.");
        var issuer = await system.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji.");
        var fetch = new FakturaXlFetch
        {
            Id = Guid.NewGuid(),
            Period = value.Period,
            IncludeReceipts = value.IncludeReceipts,
            ActorId = http.UserId(),
            ActorIssuerId = issuer,
            ActorName = actorName
        };
        db.FakturaXlFetches.Add(fetch);
        await db.SaveChangesAsync(ct);
        var item = Item(fetch);
        queue.Enqueue(new FakturaXlFetchJob(companyId, fetch.Id, http.UserId()));
        return Results.Json(item, Json, statusCode: 201);
    }

    private static async Task<List<FakturaXlImporter.Staged>> Staged(CompanyDbContext db, Guid fetchId, CancellationToken ct) =>
        (await db.FakturaXlFetchDocuments.AsNoTracking().Where(x => x.FetchId == fetchId).OrderBy(x => x.Id).ToListAsync(ct))
            .Select(x => new FakturaXlImporter.Staged(x.ExternalId, x.IsCost, x.ContentXml, x.ContentHash)).ToList();

    private static async Task<IResult> Preview(Guid companyId, Guid fetchId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        IBankAccountValidator accounts)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Rights);
        var db = access.Context; var ct = http.RequestAborted;
        var fetch = await db.FakturaXlFetches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == fetchId, ct);
        if (fetch is null) return Error(404, "fakturaxl_fetch_missing", "Nie znaleziono pobrania.");
        if (fetch.Status != FakturaXlFetchStatus.Ready) return Error(409, "fakturaxl_fetch_not_ready", "Pobieranie jeszcze trwa albo zakończyło się błędem.");
        var importer = new FakturaXlImporter(db, accounts);
        var (plan, error) = await importer.Analyze(await Staged(db, fetchId, ct), ct);
        if (plan is null) return Error(400, "fakturaxl_invalid", error!);
        return Results.Json(FakturaXlImporter.Preview(fetchId, fetch.Period, plan, await importer.CompanyNip(ct)), Json);
    }

    private static async Task<IResult> Save(Guid companyId, Guid fetchId, FakturaXlSaveRequest? value, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        IAntiforgery csrf, SystemDbContext system, TimeProvider clock, VatRegisterGusQueue gus, IBankAccountValidator accounts)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Rights);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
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
            var fetch = await db.FakturaXlFetches.SingleOrDefaultAsync(x => x.Id == fetchId, ct);
            if (fetch is null) return Error(404, "fakturaxl_fetch_missing", "Nie znaleziono pobrania.");
            if (fetch.Status != FakturaXlFetchStatus.Ready) return Error(409, "fakturaxl_fetch_not_ready", "To pobranie nie czeka na zapis (trwa, ma błąd albo jest już zapisane).");
            var staged = await Staged(db, fetchId, ct);
            var (plan, error) = await new FakturaXlImporter(db, accounts).Analyze(staged, ct, value?.Agreements);
            if (plan is null) return Error(400, "fakturaxl_invalid", error!);
            var import = NewImport(fetch.Period, plan, http.UserId(), issuer, actorName);
            db.VatRegisterImports.Add(import);
            await db.SaveChangesAsync(ct);
            var (created, completed, updated) = await new FakturaXlImporter(db, accounts).Execute(plan, new ExchangeRateReader(system), import.Id, http.UserId(), issuer, actorName,
                $"fakturaxl-{fetchId:N}", clock.GetUtcNow(), ct);
            import.DocumentsCreated = created; import.DocumentsCompleted = completed + updated;
            import.ContractorsCreated = plan.Contractors.Count(x => x.ExistingId is null);
            fetch.Status = FakturaXlFetchStatus.Saved; fetch.ImportId = import.Id;
            await db.SaveChangesAsync(ct);
            await db.FakturaXlFetchDocuments.Where(x => x.FetchId == fetchId).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
            var item = (await VatRegisterImportList.Items(db, companyId, gus, db.VatRegisterImports.Where(x => x.Id == import.Id), ct)).Single();
            return Results.Json(item, Json);
        }
        catch (Exception error) when (error is DbUpdateException or SqlException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Error(503, "fakturaxl_save_failed", "Nie zapisano dokumentów z FakturaXL. Baza nie została zmieniona. Spróbuj ponownie.");
        }
    }

    private static VatRegisterImport NewImport(int period, FakturaXlImporter.Plan plan, Guid actor, Guid issuer, string actorName) => new()
    {
        Period = period,
        FormCode = FakturaXlImporter.FormCode,
        FileName = "FakturaXL API",
        FileHash = FakturaXlImporter.Hash(string.Join("|", plan.Items.Select(x => x.Staged.Hash))),
        ActorId = actor,
        ActorIssuerId = issuer,
        ActorName = actorName,
        SaleRows = plan.Items.Count(x => !x.Doc.IsCost),
        PurchaseRows = plan.Items.Count(x => x.Doc.IsCost)
    };

    // ---- Faktury z KSeF czekające w FakturaXL na dodanie do kosztów (decyzje 6 i 7) ----

    private static async Task<IResult> Ksef(Guid companyId, int period, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        IFakturaXlClient client, IServiceProvider services)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Rights);
        if (period / 100 is < 2000 or > 9999 || period % 100 is < 1 or > 12) return Error(400, "fakturaxl_period_invalid", "Podaj miesiąc w postaci RRRRMM.");
        try
        {
            var token = await FakturaXlFetchWorker.Token(services, access.Context, companyId, http.RequestAborted);
            var from = new DateOnly(period / 100, period % 100, 1);
            var result = new List<FakturaXlKsefInvoice>();
            for (var page = 1; ; page++)
            {
                var (items, pages) = await client.ListKsef(token, from, from.AddMonths(1).AddDays(-1), page, http.RequestAborted);
                result.AddRange(items.Select(x => new FakturaXlKsefInvoice(x.Id, x.KsefNumber, x.Number, x.Kind, x.SellerName, x.SellerTaxId, x.IssueDate,
                    x.Net, x.Vat, x.Gross, x.Currency)));
                if (page >= pages || items.Count == 0) break;
            }
            return Results.Json(result.ToArray(), Json);
        }
        catch (FakturaXlException error) { return Failed(error); }
    }

    private static async Task<IResult> AddToCosts(Guid companyId, long ksefId, FakturaXlAddToCostsRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock,
        IFakturaXlClient client, IServiceProvider services, IBankAccountValidator accounts)
    {
        await using var access = await Resolve(companyId, http, resolver, env, Rights);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value?.KpirKind is not (0 or 1)) return Error(400, "fakturaxl_kpir_invalid", "Wybierz rodzaj kosztu: towary handlowe albo pozostałe wydatki.");
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await system.InstallationIssuer(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji.");
        long documentId; string xml;
        try
        {
            var token = await FakturaXlFetchWorker.Token(services, db, companyId, ct);
            // Najpierw w FakturaXL (jak ręcznie), potem pobranie powstałej faktury kosztowej.
            documentId = await client.AddKsefToCosts(token, ksefId, value.KpirKind, ct);
            xml = await client.ReadDocument(token, documentId, ct);
        }
        catch (FakturaXlException error) { return Failed(error); }
        var staged = new FakturaXlImporter.Staged(documentId, true, xml, FakturaXlImporter.Hash(xml));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "ContractorHierarchy", ct);
            await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
            await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
            var (plan, error) = await new FakturaXlImporter(db, accounts).Analyze([staged], ct);
            var savedExternally = $"FakturaXL dodała koszt nr {documentId}. Nie ponawiaj dodawania. Import do VATowca wstrzymany. ";
            if (plan is null) return Error(400, "fakturaxl_invalid", savedExternally + error);
            var doc = plan.Items.Single().Doc;
            if ((doc.ReceivedDate ?? doc.IssueDate) is not { } date)
                return Error(400, "fakturaxl_invalid", savedExternally + "Brak daty wpływu i wystawienia.");
            var period = date.Year * 100 + date.Month;
            var import = NewImport(period, plan, http.UserId(), issuer, actorName);
            db.VatRegisterImports.Add(import);
            await db.SaveChangesAsync(ct);
            var (created, completed, updated) = await new FakturaXlImporter(db, accounts).Execute(plan, new ExchangeRateReader(system), import.Id, http.UserId(), issuer, actorName,
                $"fakturaxl-ksef-{ksefId}", clock.GetUtcNow(), ct);
            import.DocumentsCreated = created; import.DocumentsCompleted = completed + updated;
            import.ContractorsCreated = plan.Contractors.Count(x => x.ExistingId is null);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            var item = plan.Items.Single();
            if (item.DocumentId is not { } id)
                return Error(409, "fakturaxl_not_saved", item.Problem ?? "Faktura została dodana do kosztów w FakturaXL, ale nie zapisano jej w Vatowcu. Pobierz miesiąc ponownie.");
            return Results.Json(new FakturaXlAddToCostsResponse(documentId, id, doc.Number), Json);
        }
        catch (Exception error) when (error is DbUpdateException or SqlException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Error(503, "fakturaxl_save_failed", "Faktura została dodana do kosztów w FakturaXL, ale nie zapisano jej w Vatowcu. Pobierz miesiąc ponownie.");
        }
    }
}
