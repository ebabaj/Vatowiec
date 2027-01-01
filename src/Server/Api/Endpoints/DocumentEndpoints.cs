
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
using static Vatowiec.Core.Infrastructure.Documents.DocumentStore;

namespace Vatowiec.Api.Endpoints;

// ADR-049: API dokumentów. Dokument zapisujemy w całości w jednej transakcji: nagłówek
// z kontrolą wersji, tabele zależne zastępowane w całości, numer ewidencyjny z serii,
// audyt w audit.DocumentChanges i idempotentne tworzenie (OperationKind = "Document").
public static class DocumentEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapDocuments(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/document-lookups", Lookups);
        root.MapPost("/documents/search", Search);
        root.MapPost("/documents/column-values", ColumnValues);
        root.MapPost("/documents/count", Count);
        root.MapPost("/documents/months", Months);
        root.MapGet("/documents/{documentId:int}", Get);
        root.MapGet("/documents/{documentId:int}/row", Row);
        root.MapPost("/documents/party-views", PartyViewsFor);
        root.MapPost("/documents/catalog", Catalog);
        root.MapGet("/documents/products/{productId:int}", Product);
        root.MapPost("/documents", (Guid companyId, DocumentWriteRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, null, value, http, s));
        root.MapPut("/documents/{documentId:int}", (Guid companyId, int documentId, DocumentWriteRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Write(companyId, documentId, value, http, s));
        root.MapPatch("/documents/{documentId:int}/fields", (Guid companyId, int documentId, DocumentFieldsRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Save(companyId, http, s, async (writer, actor, ct) => Results.Json(await writer.Patch(documentId, value, actor, ct), Json)));
        root.MapPost("/documents/fields/batch", (Guid companyId, DocumentBatchRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Save(companyId, http, s, (writer, actor, ct) => Batch(writer, value, actor, ct)));
        // ADR-092 §11.24: ask — pytanie zawsze; renumber — numery (po przecinku), których luki mają zamknąć następne dokumenty.
        root.MapDelete("/documents/{documentId:int}", (Guid companyId, int documentId, string? rowVersion, bool? ask, string? agreement, string? renumber, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Save(companyId, http, s, async (writer, actor, ct) =>
            {
                await writer.Delete(documentId, rowVersion, ask == true, agreement, renumber?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), actor, ct);
                return Results.NoContent();
            }));
        root.MapPost("/documents/removal", (Guid companyId, DocumentRemovalRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s) =>
            Save(companyId, http, s, (writer, actor, ct) => Remove(writer, value, actor, ct)));
        DocumentPdfEndpoints.Map(root);
    }

    internal static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, bool edit) =>
        resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewDocuments | (edit ? CompanyPermission.EditDocuments : CompanyPermission.None),
            env.IsDevelopment(), http.RequestAborted);

    private const string InAssets = "To zestawienie odpisów amortyzacyjnych — zmienia się je i wycofuje na ekranie „Środki trwałe”.";
    private static IResult Missing() => Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
    private static IResult Invalid(Dictionary<string, string[]> errors) => Results.Json(new { code = "validation_failed", errors }, statusCode: 400);

    private static async Task<IResult> Lookups(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var db = access.Context; var ct = http.RequestAborted;
        return Results.Ok(new DocumentLookups(
            await db.DocumentKinds.AsNoTracking().OrderBy(x => x.Symbol).Select(x => new DocumentKindItem(x.Id, x.Symbol, x.Name, x.Direction,
                x.InvoiceKind, x.CorrectionKindId, x.NumberingSeriesId, x.IsActive)).ToArrayAsync(ct),
            await db.DocumentPartyRoles.AsNoTracking().OrderBy(x => x.Id).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.DocumentRelationKinds.AsNoTracking().OrderBy(x => x.Id).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.DocumentDescriptionKinds.AsNoTracking().OrderBy(x => x.Id).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.ExchangeRateKinds.AsNoTracking().OrderBy(x => x.Id).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.VatRates.AsNoTracking().OrderBy(x => x.Id).Select(x => new DocumentVatRateItem(x.Id, x.Code, x.Rate, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.VatCategories.AsNoTracking().OrderBy(x => x.Id).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.GtuCodes.AsNoTracking().OrderBy(x => x.Code).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.ProcedureCodes.AsNoTracking().OrderBy(x => x.Code).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.AccountingCategories.AsNoTracking().OrderBy(x => x.Code).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.NumberingSeries.AsNoTracking().OrderBy(x => x.Code).Select(x => new DocumentLookupItem(x.Id, x.Code, x.Name, x.IsActive)).ToArrayAsync(ct),
            await db.PaymentMethods.AsNoTracking().OrderBy(x => x.Name).Select(x => new DocumentPaymentMethodItem(x.Code, x.Name, x.FaPaymentForm, x.IsActive)).ToArrayAsync(ct),
            await db.Currencies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Code).Select(x => x.Code).ToArrayAsync(ct))
        { KsefSending = await db.KsefConfigurations.AsNoTracking().AnyAsync(x => x.SendingEnabled, ct) });
    }

    // ADR-057 krok 5: lista dokumentów na wspólnej tabeli — miesiąc wg wybranej daty (bez daty — na górze),
    // sortowanie i autofiltr po stronie serwera, porcje do doczytywania. Bez okresu — dawna kolejność.
    private static async Task<IResult> Search(Guid companyId, DocumentSearchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var own = await OwnFields(system, value, null, http.RequestAborted);
        if (await DocumentTableQuery.Search(access.Context, value, null, own, http.RequestAborted) is not { } table)
            return Error(400, "document_search_invalid", "Nieprawidłowe kryteria, okres, sortowanie, filtr lub porcja listy dokumentów.");
        var ordered = value.Period is null && (value.Sort ?? []).Length == 0
            ? table.Rows.OrderByDescending(x => x.Document.IssueDate).ThenByDescending(x => x.Document.Id)
            : TableSorting.Apply(table.Rows, value.Sort ?? [], DocumentTableQuery.Keys(access.Context, own), DocumentTableQuery.UniqueKey,
                table.Leading);
        return Results.Ok(await DocumentTableQuery.Items(access.Context, ordered.Skip(value.Offset).Take(value.Limit), http.RequestAborted));
    }

    private static Task<OwnField[]> OwnFields(SystemDbContext system, DocumentSearchRequest? value, string? column, CancellationToken ct) =>
        JpkDefinitionStore.FieldsFor(system, !string.IsNullOrWhiteSpace(value?.Text), null, value?.Sort, value?.Filters, column, ct);

    // ADR-092 §3.4: liczby przy zakładkach miesięcy — wszystkie dokumenty i „do uzupełnienia”.
    private static async Task<IResult> Months(Guid companyId, DocumentMonthsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return await DocumentTableQuery.Months(access.Context, value, http.RequestAborted) is { } months ? Results.Ok(months)
            : Error(400, "document_search_invalid", "Nieprawidłowy rodzaj daty albo miesiące.");
    }

    // ADR-092 §4.7 B: pozycje powiązane z kartoteką i propozycje powiązań dla zaznaczonych dokumentów — sam odczyt.
    private static async Task<IResult> Catalog(Guid companyId, DocumentCatalogRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        return value?.DocumentIds is { Length: > 0 and <= DocumentCatalogRequest.MaxDocuments } ids ? Results.Ok(await ProductCatalog.Report(access.Context, ids, http.RequestAborted))
            : Error(400, "document_catalog_invalid", $"Podaj od 1 do {DocumentCatalogRequest.MaxDocuments} dokumentów.");
    }

    private static async Task<IResult> Product(Guid companyId, int productId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return (await ProductCatalog.Load(access.Context, [productId], http.RequestAborted)).TryGetValue(productId, out var product) ? Results.Ok(product)
            : Error(404, "product_not_found", "Nie ma takiego towaru w kartotece.");
    }

    // ADR-092 §3.2: wiersz listy po zmianie ewidencji VAT albo księgi w szczegółach dokumentu.
    private static async Task<IResult> Row(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        return await DocumentTableQuery.Item(access.Context, documentId, http.RequestAborted) is { } row ? Results.Ok(row) : Missing();
    }

    // ADR-079 §9: liczba dokumentów na pasek stanu — pasujących do wszystkich kryteriów listy i wszystkich w tym okresie albo wszystkich tego kontrahenta
    // (bez wyszukiwania, kierunku, rodzaju i autofiltru).
    private static async Task<IResult> Count(Guid companyId, DocumentSearchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var criteria = value with { Offset = 0, Limit = 1 };
        if (await DocumentTableQuery.Search(access.Context, criteria, null, await OwnFields(system, criteria, null, http.RequestAborted), http.RequestAborted) is not { } matching ||
            DocumentTableQuery.Search(access.Context, new DocumentSearchRequest(Limit: 1, Period: value.Period, ContractorId: value.ContractorId), null) is not { } all)
            return Error(400, "document_search_invalid", "Nieprawidłowe kryteria, okres, sortowanie, filtr lub porcja listy dokumentów.");
        return Results.Ok(new TableCountResponse(await matching.Rows.CountAsync(http.RequestAborted), await all.Rows.CountAsync(http.RequestAborted)));
    }

    private static async Task<IResult> ColumnValues(Guid companyId, DocumentColumnValuesRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        var own = await OwnFields(system, value.Table, value.Column, http.RequestAborted);
        var column = DocumentTableQuery.Columns(own).FirstOrDefault(c => c.Id == value.Column);
        if (column == null || !TableFilters.HasValueList(column) || value.Search?.Length > 200 ||
            await DocumentTableQuery.Search(access.Context, value.Table with { Offset = 0, Limit = 1 }, value.Column, own, http.RequestAborted) is not { } table)
            return Error(400, "document_search_invalid", "Nieprawidłowa kolumna albo kryteria listy wartości.");
        return Results.Ok(await TableFiltering.Values(table.Rows, value.Column, DocumentTableQuery.Keys(access.Context, own)(value.Column), value.Search, http.RequestAborted));
    }

    private static async Task<IResult> Get(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var response = await Load(access.Context, companyId, documentId, http.RequestAborted);
        return response is null ? Missing() : Results.Ok(response);
    }

    // ADR-061: okienka stron w formularzu — dane dla bieżącego (jeszcze niezapisanego) wyboru kontrahentów.
    private static async Task<IResult> PartyViewsFor(Guid companyId, DocumentPartyViewsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        if (!await csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (value.ContractorIds is null || value.ContractorIds.Length > 20) return Invalid(new() { ["contractorIds"] = ["Podaj od 0 do 20 kontrahentów."] });
        return Results.Ok(await PartyViews(access.Context, value.ContractorIds, value.IssueDate, http.RequestAborted, value.DocumentId));
    }

    private static IResult Conflict(DocumentResponse? current) => Results.Json(new
    {
        code = "document_conflict",
        message = "Inna osoba zmieniła albo usunęła dokument. Porównaj wersje przed ponownym zapisem.",
        documentCurrent = current
    }, statusCode: 409);

    private static Task<IResult> Write(Guid companyId, int? documentId, DocumentWriteRequest value, HttpContext http, IncomeTaxRequestServices s) =>
        Save(companyId, http, s, async (writer, actor, ct) =>
        {
            var (document, created) = await writer.Save(documentId, value, actor, ct);
            return Results.Json(document, Json, statusCode: created ? 201 : 200);
        });

    // Zapis dokumentu przez DocumentWriter: prawa, CSRF, wykonawca i odpowiedzi HTTP na błędy.
    private static Task<IResult> Save(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<DocumentWriter, VatEntryActor, CancellationToken, Task<IResult>> action) =>
        Save(companyId, http, s, (_, writer, actor, ct) => action(writer, actor, ct));

    // ADR-092 §4.3–4.4: zapis czeka na zgodę użytkownika — 409 z pytaniami i znacznikiem do ponowienia (Agreement).
    internal static IResult Question(DocumentConfirmation confirmation) => Results.Json(new
    {
        code = DocumentConfirmation.Code,
        message = string.Join(Environment.NewLine, confirmation.Questions.Select(x => x.Message)),
        confirmation
    }, Json, statusCode: 409);

    internal static async Task<IResult> Save(Guid companyId, HttpContext http, IncomeTaxRequestServices s, Func<CompanyDbContext, DocumentWriter, VatEntryActor, CancellationToken, Task<IResult>> action)
    {
        await using var access = await Resolve(companyId, http, s.Resolver, s.Env, true);
        if (!await s.Csrf.IsValidRequest(http)) return Error(400, "csrf_invalid", "Nie potwierdzono żądania.");
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        var db = access.Context; var ct = http.RequestAborted;
        try
        {
            return await action(db, new DocumentWriter(db, companyId, s.Clock, await TaxRuleStore.Book(s.System, ct), new ExchangeRateReader(s.System), JpkVatEndpoints.Files(access, s.System, s.Clock)), new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), ct);
        }
        catch (DocumentConflictException conflict) { return Conflict(conflict.Current); }
        catch (DocumentConfirmationException question) { return Question(question.Confirmation); }
        catch (VatEntryException error)
        {
            return error.Errors is { } errors ? Results.Json(new { code = error.Code, message = error.Message, errors }, statusCode: error.Status) : Error(error.Status, error.Code, error.Message);
        }
        catch (Exception error) when (Failure(error) is { } failure) { return Error(failure.Status, failure.Code, failure.Message); }
    }

    // ADR-092 §4.7: każdy dokument w osobnej transakcji; odmowa albo pytanie jednego nie zatrzymuje pozostałych.
    private static async Task<IResult> Batch(DocumentWriter writer, DocumentBatchRequest? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value?.Items is not { Length: > 0 and <= DocumentBatchRequest.MaxItems } items || items.Any(x => x?.Request is null) || items.DistinctBy(x => x.DocumentId).Count() != items.Length)
            return Error(400, "document_batch_invalid", $"Podaj od 1 do {DocumentBatchRequest.MaxItems} różnych dokumentów.");
        var results = new List<DocumentBatchResult>(items.Length);
        foreach (var item in items)
        {
            writer.Forget();
            try { results.Add(new(item.DocumentId, await writer.Patch(item.DocumentId, item.Request, actor, ct, value.Preview))); }
            catch (DocumentConfirmationException question) { results.Add(new(item.DocumentId, Questions: question.Confirmation)); }
            catch (VatEntryException error) { results.Add(new(item.DocumentId, Code: error.Code, Message: error.Message)); }
            catch (Exception error) when (Failure(error) is { } failure) { results.Add(new(item.DocumentId, Code: failure.Code, Message: failure.Message)); }
        }
        return Results.Json(results, Json);
    }

    // ADR-092 §11.29: usuwanie zaznaczonych dokumentów, każdy w osobnej transakcji.
    private static async Task<IResult> Remove(DocumentWriter writer, DocumentRemovalRequest? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value?.Items is not { Length: > 0 and <= DocumentBatchRequest.MaxItems } items || items.Any(x => x is null) || items.DistinctBy(x => x.DocumentId).Count() != items.Length)
            return Error(400, "document_batch_invalid", $"Podaj od 1 do {DocumentBatchRequest.MaxItems} różnych dokumentów.");
        var together = value.Preview ? (value.Together ?? []).Concat(items.Select(x => x.DocumentId)).ToHashSet() : null;
        var results = new List<DocumentRemovalResult>(items.Length);
        foreach (var item in items)
        {
            writer.Forget();
            try
            {
                await writer.Delete(item.DocumentId, item.RowVersion, true, value.Preview ? null : item.Agreement, null, actor, ct, many: true, together);
                results.Add(new(item.DocumentId, true));
            }
            catch (DocumentConfirmationException question) { results.Add(new(item.DocumentId, Questions: question.Confirmation)); }
            catch (DocumentConflictException) { results.Add(new(item.DocumentId, Code: "document_conflict", Message: "Dokument zmienił się od odczytu listy. Odśwież listę.")); }
            catch (VatEntryException error) { results.Add(new(item.DocumentId, Code: error.Code, Message: error.Message)); }
            catch (Exception error) when (Failure(error) is { } failure) { results.Add(new(item.DocumentId, Code: failure.Code, Message: failure.Message)); }
        }
        return Results.Json(results, Json);
    }

    // Jeden dokument z wielu: odmowa albo pytanie zostaje przy nim, a pozostałe idą dalej.
    internal static async Task<(string? Problem, DocumentConfirmation? Question)> Attempt(DocumentWriter writer, Func<Task> action)
    {
        writer.Forget();
        try { await action(); return default; }
        catch (DocumentConfirmationException question) { return (null, question.Confirmation); }
        catch (VatEntryException error) { return (error.Message, null); }
        catch (Exception error) when (Failure(error) is { } failure) { return (failure.Message, null); }
    }

    // Błędy zapisu, które mają opis dla użytkownika; pozostałych nie zamieniamy na odmowę.
    private static (int Status, string Code, string Message)? Failure(Exception error) => error switch
    {
        DbUpdateConcurrencyException => (409, "document_conflict", "Zapis przerwany przez równoczesną zmianę. Odśwież dokument."),
        DbUpdateException { InnerException: SqlException sql } => Database(sql),
        SqlException sql => Database(sql),
        _ => null
    };

    private static (int, string, string) Database(SqlException sql) => sql.Number switch
    {
        2601 or 2627 => (409, "document_key_exists", "Dokument o tym numerze KSeF już istnieje w tej firmie."),
        547 => (400, "document_reference_invalid", "Dokument wskazuje nieistniejący rodzaj, słownik, kontrahenta, towar, rachunek albo dokument powiązany."),
        _ => (503, "document_save_failed", "Nie zapisano dokumentu ani historii zmian. Spróbuj ponownie.")
    };
}
