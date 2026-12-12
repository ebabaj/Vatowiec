using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Hosting;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-051: import rejestru VAT z JPK_V7M/V7K i odczyt wierszy rejestru dokumentu.
public static class VatRegisterEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "VatImport";
    private const CompanyPermission ImportRights = CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments |
        CompanyPermission.ViewContractors | CompanyPermission.EditContractors;

    public static void MapVatRegister(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/vat-register/imports", List);
        root.MapPost("/vat-register/imports/preview", Preview);
        root.MapPost("/vat-register/imports", Import);
        root.MapPost("/vat-register/imports/{importId:int}/gus", ResumeGus);
        root.MapGet("/vat-register/imports/{importId:int}/problems", Problems);
        root.MapPost("/vat-register/imports/{importId:int}/contractors/{contractorId:int}/gus-choice", ChooseGus);
        root.MapGet("/documents/{documentId:int}/vat-register", Entries);
    }

    private static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, CompanyPermission rights) => resolver.Resolve(http.UserId(), companyId, rights, env.IsDevelopment(), http.RequestAborted);

    // Lista w polu „problems”: pole „errors” klient czyta jako słownik błędów walidacji.
    private static IResult Rejected(IEnumerable<string> errors) =>
        Results.Json(new { code = "vat_import_invalid", message = string.Join(" ", errors.Take(5)), problems = errors.ToArray() }, statusCode: 400);

    private static bool IsInvoiceFile(VatImportRequest? value)
    {
        try { return JpkFile.Kind(Convert.FromBase64String(value?.ContentBase64 ?? "")) == "FA"; }
        catch (FormatException) { return false; }
    }

    private static IQueryable<VatRegisterImport> Recent(CompanyDbContext db) => db.VatRegisterImports.OrderByDescending(x => x.Id).Take(100);

    private static async Task<IResult> List(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, VatRegisterGusQueue queue)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        return Results.Json(await VatRegisterEndpoints.ImportItems(access.Context, companyId, queue, Recent(access.Context), http.RequestAborted), Json);
    }

    private static async Task<IResult> Preview(Guid companyId, VatImportRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, VatRegisterGusQueue queue)
    {
        await using var access = await Resolve(companyId, http, resolver, env, ImportRights);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var db = access.Context; var ct = http.RequestAborted;
        if (IsInvoiceFile(value))
        {
            // ADR-052: JPK_FA — faktury sprzedaży.
            var (invoices, invoiceBytes) = JpkFaImporter.Read(value);
            if (invoices.File is null) return Rejected(invoices.Errors);
            var (invoicePlan, invoiceErrors) = await new JpkFaImporter(db).Analyze(invoices.File, invoiceBytes!, ct);
            return invoicePlan is null ? Rejected(invoiceErrors) : Results.Json(JpkFaImporter.Preview(invoicePlan, invoices.Warnings), Json);
        }
        var (parsed, bytes) = VatRegisterImporter.Read(value);
        if (parsed.File is null) return Rejected(parsed.Errors);
        var (plan, errors) = await new VatRegisterImporter(db).Analyze(parsed.File, bytes!, ct);
        if (plan is null) return Rejected(errors);
        var previous = await VatRegisterEndpoints.ImportItems(db, companyId, queue, db.VatRegisterImports.Where(x => plan.PreviousImports.Contains(x.Id)), ct);
        return Results.Json(VatRegisterImporter.Preview(plan, previous, parsed.Warnings), Json);
    }

    private static async Task<IResult> Import(Guid companyId, VatImportRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock, VatRegisterGusQueue queue)
    {
        var rights = ImportRights | (value?.EnrichFromGus == true ? CompanyPermission.VerifyRegistries : CompanyPermission.None);
        await using var access = await Resolve(companyId, http, resolver, env, rights);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value?.OperationId is not { } operation || operation == Guid.Empty)
            return Results.Json(new { code = "validation_failed", errors = new Dictionary<string, string[]> { ["OperationId"] = ["Brak klucza operacji importu."] } }, statusCode: 400);
        var invoiceFile = IsInvoiceFile(value);
        var (parsed, bytes) = invoiceFile ? (null, null) : VatRegisterImporter.Read(value);
        var (invoices, invoiceBytes) = invoiceFile ? JpkFaImporter.Read(value) : (null, null);
        if (parsed is { File: null }) return Rejected(parsed.Errors);
        if (invoices is { File: null }) return Rejected(invoices.Errors);
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Import jest zablokowany.");
        var actor = http.UserId();
        var hash = IdentifierChecks.Hash(JsonSerializer.Serialize(new { value.FileName, value.ContentBase64, value.EnrichFromGus, value.PlanToken, value.Decisions }, Json));
        var previous = await db.ContractorCreateOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor && x.ActorIssuerId == issuer && x.OperationKind == OperationKind && x.OperationId == operation, ct);
        if (previous is not null)
            return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                : Error(409, "operation_payload_mismatch", "Ta operacja importu została już wykonana z innym plikiem.");
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        VatRegisterImport import;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            try
            {
                // Ta sama blokada co tworzenie kontrahentów (kody) i dokumentów.
                await CompanyWriteLock.Acquire(db, "ContractorHierarchy", ct);
                await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
                await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
                if (invoices?.File is { } invoiceData)
                {
                    var (invoicePlan, invoiceErrors) = await new JpkFaImporter(db).Analyze(invoiceData, invoiceBytes!, ct);
                    if (invoicePlan is null) return Rejected(invoiceErrors);
                    // ADR-055: znacznik importu w historii zmian (odróżnia import od ręcznej poprawki).
                    import = await new JpkFaImporter(db).Execute(invoicePlan, value.FileName ?? "", value.EnrichFromGus, actor, issuer, actorName,
                        $"jpk-{http.TraceIdentifier}", clock.GetUtcNow(), ct);
                }
                else
                {
                    var (plan, errors) = await new VatRegisterImporter(db).Analyze(parsed!.File!, bytes!, ct);
                    if (plan is null) return Rejected(errors);
                    var conflicts = plan.Conflicts.ToList();
                    if (value.PlanToken is null ? conflicts.Count > 0 : value.PlanToken != plan.Token)
                        return Error(409, "vat_import_stale",
                            "Od podglądu zmieniła się ewidencja VAT tego okresu (wiersze, powiązania albo wpisy ręczne). Przygotuj podgląd ponownie.");
                    var decisions = (value.Decisions ?? []).GroupBy(x => x.Key, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Last().Replace, StringComparer.Ordinal);
                    if (conflicts.Count(x => !decisions.ContainsKey(x.Key)) is var undecided and > 0)
                        return Error(400, "vat_import_decisions_required",
                            $"Rozstrzygnij konflikty z wierszami z Vatowca ({undecided}): zostaw wiersz z Vatowca albo zastąp wierszem z pliku.");
                    import = await new VatRegisterImporter(db).Execute(plan, value.FileName ?? "", value.EnrichFromGus, actor, issuer, actorName,
                        $"jpk-{http.TraceIdentifier}", clock.GetUtcNow(), ct, decisions);
                }
                var item = (await VatRegisterEndpoints.ImportItems(db, companyId, queue, db.VatRegisterImports.Where(x => x.Id == import.Id), ct)).Single();
                db.ContractorCreateOperations.Add(new ContractorCreateOperation(operation, actor, issuer, hash, null, JsonSerializer.Serialize(item, Json), OperationKind));
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception error) when (error is DbUpdateException or SqlException)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                var sql = error as SqlException ?? error.InnerException as SqlException;
                return sql?.Number is 2601 or 2627
                    ? Error(409, "vat_import_conflict", "Import przerwany: inny zapis utworzył w tym czasie te same dane. Spróbuj ponownie.")
                    : Error(503, "vat_import_failed", "Nie zaimportowano pliku. Baza nie została zmieniona. Spróbuj ponownie.");
            }
        }
        if (value.EnrichFromGus) queue.Enqueue(new VatRegisterGusJob(companyId, import.Id, actor, issuer, actorName));
        var result = (await VatRegisterEndpoints.ImportItems(db, companyId, queue, db.VatRegisterImports.Where(x => x.Id == import.Id), ct)).Single();
        return Results.Json(result, Json, statusCode: 201);
    }

    private static async Task<IResult> ResumeGus(Guid companyId, int importId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, VatRegisterGusQueue queue)
    {
        await using var access = await Resolve(companyId, http, resolver, env, ImportRights | CompanyPermission.VerifyRegistries);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var db = access.Context; var ct = http.RequestAborted;
        if (!await db.VatRegisterImports.AnyAsync(x => x.Id == importId, ct)) return Error(404, "vat_import_not_found", "Nie znaleziono importu.");
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji.");
        // Wznowienie ponawia też nieudane zapytania (np. chwilowa niedostępność GUS).
        await db.VatRegisterImportContractors.Where(x => x.ImportId == importId && x.GusStatus == VatRegisterGusStatus.Failed)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.GusStatus, VatRegisterGusStatus.Pending), ct);
        if (!queue.IsRunning(companyId, importId))
            queue.Enqueue(new VatRegisterGusJob(companyId, importId, http.UserId(), issuer, actorName));
        return Results.Json((await VatRegisterEndpoints.ImportItems(db, companyId, queue, db.VatRegisterImports.Where(x => x.Id == importId), ct)).Single(), Json);
    }

    // ADR-051: kontrahenci z importu nieuzupełnieni z GUS — z przyczyną słowami i, przy kilku
    // podmiotach, listą do wyboru (z ostatniego zapisanego sprawdzenia GUS).
    private static async Task<IResult> Problems(Guid companyId, int importId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments | CompanyPermission.ViewContractors);
        var db = access.Context; var ct = http.RequestAborted;
        if (!await db.VatRegisterImports.AnyAsync(x => x.Id == importId, ct)) return Error(404, "vat_import_not_found", "Nie znaleziono importu.");
        var rows = await (from i in db.VatRegisterImportContractors
                          join c in db.Contractors on i.ContractorId equals c.Id
                          where i.ImportId == importId && (i.GusStatus == VatRegisterGusStatus.Failed || i.GusStatus == VatRegisterGusStatus.NotFound || i.GusStatus == VatRegisterGusStatus.Choice)
                          orderby c.Name
                          select new { c.Id, c.Code, c.Name, c.TaxId, i.GusStatus }).AsNoTracking().ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var checks = (await db.ExternalVerifications.AsNoTracking().Where(x => ids.Contains(x.ContractorId) && x.Source == "GUS")
                .Select(x => new { x.ContractorId, x.StartedAtUtc, x.Message, x.DataJson }).ToListAsync(ct))
            .GroupBy(x => x.ContractorId).ToDictionary(x => x.Key, x => x.OrderByDescending(y => y.StartedAtUtc).First());
        return Results.Json(rows.Select(x =>
        {
            checks.TryGetValue(x.Id, out var check);
            var candidates = x.GusStatus == VatRegisterGusStatus.Choice && check is not null
                ? JsonSerializer.Deserialize<RegistryData>(check.DataJson, Json)?.Candidates ?? [] : [];
            var message = x.GusStatus switch
            {
                VatRegisterGusStatus.Choice => $"GUS zwrócił kilka podmiotów ({candidates.Length}) i nazwa z kartoteki nie wskazała jednego. Wybierz właściwy podmiot.",
                VatRegisterGusStatus.NotFound => "GUS nie zna tego NIP — sprawdź numer w kartotece.",
                _ => "Nie udało się pobrać danych z GUS: " + (check?.Message ?? "brak odpowiedzi.") + " Możesz wznowić uzupełnianie."
            };
            return new VatImportProblem(x.Id, x.Code, x.Name, x.TaxId, x.GusStatus, message, candidates);
        }).ToArray(), Json);
    }

    private static async Task<IResult> ChooseGus(Guid companyId, int importId, int contractorId, VatImportChoiceRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, ImportRights | CompanyPermission.VerifyRegistries);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entry = await db.VatRegisterImportContractors.SingleOrDefaultAsync(x => x.ImportId == importId && x.ContractorId == contractorId, ct);
        if (entry is null) return Error(404, "vat_import_not_found", "Nie znaleziono kontrahenta w tym imporcie.");
        if (entry.GusStatus != VatRegisterGusStatus.Choice) return Error(409, "vat_import_choice_stale", "Ten kontrahent nie czeka już na wybór podmiotu. Odśwież listę.");
        // Wybór tylko spośród podmiotów z zapisanego sprawdzenia — bez ponownego zapytania i bez danych od klienta.
        var json = await db.ExternalVerifications.AsNoTracking().Where(x => x.ContractorId == contractorId && x.Source == "GUS")
            .OrderByDescending(x => x.StartedAtUtc).Select(x => x.DataJson).FirstOrDefaultAsync(ct);
        var candidate = (json is null ? null : JsonSerializer.Deserialize<RegistryData>(json, Json))?.Candidates?
            .FirstOrDefault(x => x.Regon is not null && x.Regon == value?.Regon?.Trim());
        if (candidate is null) return Error(400, "vat_import_choice_invalid", "Wybrany podmiot nie należy do listy zwróconej przez GUS.");
        var row = await db.Contractors.SingleAsync(x => x.Id == contractorId, ct);
        var now = clock.GetUtcNow();
        await VatRegisterGusApply.Apply(db, row, candidate.Data(), http.UserId(), issuer, actorName, $"vat-import-{importId}-gus-choice", now, ct);
        entry.GusStatus = VatRegisterGusStatus.Done; entry.CheckedAtUtc = now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error(409, "vat_import_choice_stale", "Ktoś inny zmienił tego kontrahenta. Odśwież listę."); }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    // ADR-069: wiersze dokumentu z rejestrem, datami, sposobem wyliczenia i przypisanymi pozycjami.
    private static async Task<IResult> Entries(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, CompanyPermission.ViewDocuments);
        try { return Results.Json((await new VatEntryService(access.Context, clock).Read(documentId, http.RequestAborted)).Entries, Json); }
        // Stabilizacja 2 (przegląd §6.1 A3): komunikat zgodny z kodem błędu, nie stałe „nie znaleziono dokumentu”.
        catch (VatEntryException error) { return Error(error.Status, error.Code, error.Message); }
    }

    // Lista importów z postępem uzupełniania z GUS — stan kolejki jest w pamięci procesu API (VatRegisterGusQueue),
    // dlatego zostaje przy endpointach, a nie w imporcie (stabilizacja 3, §5.1).
    internal static async Task<VatImportItem[]> ImportItems(CompanyDbContext db, Guid companyId, VatRegisterGusQueue queue, IQueryable<VatRegisterImport> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var states = await db.VatRegisterImportContractors.AsNoTracking().Where(x => ids.Contains(x.ImportId))
            .GroupBy(x => new { x.ImportId, x.GusStatus }).Select(x => new { x.Key.ImportId, x.Key.GusStatus, Count = x.Count() }).ToListAsync(ct);
        int Count(int id, string status) => states.Where(x => x.ImportId == id && x.GusStatus == status).Sum(x => x.Count);
        return [.. rows.Select(x => new VatImportItem(x.Id, x.Period, x.FormCode, x.Purpose, x.FileName, x.SystemName, x.CreatedAtUtc, x.ActorName,
            x.SaleRows, x.PurchaseRows, x.DocumentsCreated, x.ContractorsCreated, x.EnrichFromGus, x.ReplacedByImportId,
            new VatImportGusProgress(Count(x.Id, VatRegisterGusStatus.Pending), Count(x.Id, VatRegisterGusStatus.Done), Count(x.Id, VatRegisterGusStatus.NotFound),
                Count(x.Id, VatRegisterGusStatus.Failed), Count(x.Id, VatRegisterGusStatus.Skipped), queue.IsRunning(companyId, x.Id), queue.StopReason(companyId, x.Id),
                Count(x.Id, VatRegisterGusStatus.Choice)), x.DocumentsCompleted, x.DateFrom, x.DateTo))];
    }
}
