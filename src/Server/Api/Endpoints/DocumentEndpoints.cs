
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-049: API dokumentów. Dokument zapisujemy w całości w jednej transakcji: nagłówek
// z kontrolą wersji, tabele zależne zastępowane w całości, numer ewidencyjny z serii,
// audyt w audit.DocumentChanges i idempotentne tworzenie (OperationKind = "Document").
public static class DocumentEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "Document";

    public static void MapDocuments(this RouteGroupBuilder companies)
    {
        var root = companies.MapGroup("/{companyId:guid}").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        root.MapGet("/document-lookups", Lookups);
        root.MapPost("/documents/search", Search);
        root.MapPost("/documents/column-values", ColumnValues);
        root.MapGet("/documents/{documentId:int}", Get);
        root.MapPost("/documents/party-views", PartyViewsFor);
        root.MapPost("/documents", (Guid companyId, DocumentWriteRequest value, HttpContext http, CompanyDatabaseResolver resolver,
            IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Write(companyId, null, value, http, resolver, env, csrf, system, clock));
        root.MapPut("/documents/{documentId:int}", (Guid companyId, int documentId, DocumentWriteRequest value, HttpContext http,
            CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock) =>
            Write(companyId, documentId, value, http, resolver, env, csrf, system, clock));
        root.MapDelete("/documents/{documentId:int}", Delete);
        DocumentPdfEndpoints.Map(root);
    }

    internal static Task<AuthorizedCompanyDatabase> Resolve(Guid companyId, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, bool edit) =>
        resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewDocuments | (edit ? CompanyPermission.EditDocuments : CompanyPermission.None),
            env.IsDevelopment(), http.RequestAborted);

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
            await db.Currencies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Code).Select(x => x.Code).ToArrayAsync(ct)));
    }

    // ADR-057 krok 5: lista dokumentów na wspólnej tabeli — miesiąc wg wybranej daty (bez daty — na górze),
    // sortowanie i autofiltr po stronie serwera, porcje do doczytywania. Bez okresu — dawna kolejność.
    private static async Task<IResult> Search(Guid companyId, DocumentSearchRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (DocumentTableQuery.Search(access.Context, value, null) is not { } table)
            return Error(400, "document_search_invalid", "Nieprawidłowe kryteria, okres, sortowanie, filtr lub porcja listy dokumentów.");
        var ordered = value.Period is null && (value.Sort ?? []).Length == 0
            ? table.Rows.OrderByDescending(x => x.Document.IssueDate).ThenByDescending(x => x.Document.Id)
            : TableSorting.Apply(table.Rows, value.Sort ?? [], DocumentTableQuery.SortKey, DocumentTableQuery.UniqueKey,
                table.Leading);
        var rows = await ordered.Skip(value.Offset).Take(value.Limit).ToArrayAsync(http.RequestAborted);
        return Results.Ok(rows.Select(x => new DocumentListItem(x.Document.Id, x.Document.DocumentKindId, x.Symbol, x.Direction, x.Document.Number,
            x.Document.InternalNumber, x.Document.IssueDate, x.Document.ReceivedDate, x.Document.CurrencyCode, x.Document.TotalAmount,
            x.Document.KsefNumber, x.Document.Description, x.CounterpartyId, x.CounterpartyName, Convert.ToBase64String(x.Document.RowVersion),
            x.Document.SaleDate)).ToArray());
    }

    private static async Task<IResult> ColumnValues(Guid companyId, DocumentColumnValuesRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        var column = TableCatalog.Documents.Columns.FirstOrDefault(c => c.Id == value.Column);
        if (column == null || !TableFilters.HasValueList(column) || value.Search?.Length > 200 ||
            DocumentTableQuery.Search(access.Context, value.Table with { Offset = 0, Limit = 1 }, value.Column) is not { } table)
            return Error(400, "document_search_invalid", "Nieprawidłowa kolumna albo kryteria listy wartości.");
        return Results.Ok(await TableFiltering.Values(table.Rows, value.Column, DocumentTableQuery.SortKey(value.Column), value.Search, http.RequestAborted));
    }


    private static async Task<IResult> Get(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        var response = await Load(access.Context, companyId, documentId, http.RequestAborted);
        return response is null ? Missing() : Results.Ok(response);
    }

    internal static async Task<DocumentResponse?> Load(CompanyDbContext db, Guid companyId, int id, CancellationToken ct)
    {
        var d = await db.Documents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return null;
        var lines = await db.DocumentLines.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.LineNumber).ThenBy(x => x.Id).ToArrayAsync(ct);
        var payments = await db.DocumentPayments.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id).ToArrayAsync(ct);
        var lineIndex = lines.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var paymentIndex = payments.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var data = new DocumentData(
            new DocumentHeaderData(d.DocumentKindId, d.KsefNumber, d.CurrencyCode, d.AuthorContractorId, d.IssueDate, d.IssuePlace, d.Number,
                d.SaleDate, d.PeriodFrom, d.PeriodTo, d.TotalAmount, d.KsefAssignedAt, d.ReceivedDate, d.Notes, d.Description, d.InternalNumber),
            lines.Select(x => new DocumentLineData(x.LineNumber, x.ProductId, x.Name, x.Unit, x.Quantity, x.UnitPriceNet, x.UnitPriceGross,
                x.VatCategoryId, x.VatRateId, x.AccountingCategoryId, x.NetAmount, x.VatAmount, x.GrossAmount, x.LineUid, x.LineSaleDate,
                x.ProductIndex, x.Gtin, x.Pkwiu, x.Cn, x.Pkob, x.Discount, x.OssVatRate, x.Annex15, x.ExciseAmount, x.GtuCodeId,
                x.ProcedureCodeId, x.IsBeforeCorrection)).ToArray(),
            await db.DocumentVatSummaries.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id)
                .Select(x => new DocumentVatSummaryData(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.VatAmountPLN)).ToArrayAsync(ct),
            await db.DocumentParties.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id)
                .Select(x => new DocumentPartyData(x.PartyRoleId, x.ContractorId, x.Share)).ToArrayAsync(ct),
            await db.DocumentRelations.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id)
                .Select(x => new DocumentRelationData(x.RelationKindId, x.RelatedDocumentId, x.RelatedNumber, x.RelatedIssueDate, x.RelatedKsefNumber,
                    x.CorrectionReason, x.CorrectionEffect, x.CorrectedPeriod, x.CorrectedNumberFixed, x.TotalAmountBeforeCorrection)).ToArrayAsync(ct),
            (await db.DocumentDescriptions.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id).ToArrayAsync(ct))
                .Select(x => new DocumentDescriptionData(x.DescriptionKindId, x.DocumentLineId is { } l ? lineIndex[l] : null, x.Key, x.Value, x.ReferenceDate)).ToArray(),
            await db.DocumentBankAccounts.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id)
                .Select(x => new DocumentBankAccountData(x.ContractorBankAccountId, x.IsFactorAccount)).ToArrayAsync(ct),
            payments.Select(x => new DocumentPaymentData(x.PaymentKind, x.Date, x.Amount, x.PaymentMethodCode, x.TermCount, x.TermUnit, x.TermEvent)).ToArray(),
            await db.DocumentSettlements.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id)
                .Select(x => new DocumentSettlementData(x.SettlementKind, x.Amount, x.Reason)).ToArrayAsync(ct),
            (await db.DocumentExchangeRates.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id).ToArrayAsync(ct))
                .Select(x => new DocumentExchangeRateData(x.ExchangeRateKindId, x.Rate, x.DocumentLineId is { } l ? lineIndex[l] : null,
                    x.DocumentPaymentId is { } p ? paymentIndex[p] : null, x.RateDate, x.RateTable)).ToArray());
        return new DocumentResponse(d.Id, companyId, data, d.NumberNormalized, d.CreatedAtUtc, d.UpdatedAtUtc, Convert.ToBase64String(d.RowVersion))
        {
            PartyViews = await PartyViews(db, d.AuthorContractorId, data.Parties ?? [], d.IssueDate, ct),
            BankAccountViews = await BankAccountViews(db, data.BankAccounts ?? [], ct)
        };
    }

    // Stabilizacja 2, A14 (decyzja właściciela 2026-12-12): rachunek dokumentu — aktualny numer z kartoteki (ten sam,
    // który trafia do pliku FA(3) i wizualizacji PDF z tabel), nie kopia z chwili zapisu dokumentu.
    private static async Task<DocumentBankAccountView[]> BankAccountViews(CompanyDbContext db, DocumentBankAccountData[] accounts, CancellationToken ct)
    {
        var ids = accounts.Select(x => x.ContractorBankAccountId).Distinct().ToArray();
        if (ids.Length == 0) return [];
        return await db.ContractorBankAccounts.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Join(db.Contractors.AsNoTracking(), a => a.ContractorId, c => c.Id, (a, c) =>
                new DocumentBankAccountView(a.Id, a.ContractorId, c.Name, a.AccountNumber, a.BankName, a.Name, a.CurrencyCode))
            .ToArrayAsync(ct);
    }

    // ADR-050: nazwa i adresy (rejestrowy, korespondencyjny) stron na dzień wystawienia dokumentu;
    // dokument bez daty wystawienia — na dziś. Dane z historii kartoteki, nie z treści faktury.
    internal static async Task<DocumentPartyView[]> PartyViews(CompanyDbContext db, int? author, DocumentPartyData[] parties, DateOnly? issueDate,
        CancellationToken ct) =>
        await PartyViews(db, parties.Select(x => x.ContractorId).Prepend(author ?? -1), issueDate, ct);

    private static async Task<DocumentPartyView[]> PartyViews(CompanyDbContext db, IEnumerable<int> contractorIds, DateOnly? issueDate, CancellationToken ct)
    {
        var ids = contractorIds.Where(x => x >= 0).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var day = issueDate ?? ContractorHistory.Today(DateTimeOffset.UtcNow);
        var names = await db.ContractorNames.AsNoTracking().Where(x => ids.Contains(x.ContractorId)).ToListAsync(ct);
        var addresses = await db.ContractorAddresses.AsNoTracking().Where(x => ids.Contains(x.ContractorId) && x.AddressTypeId <= 2).ToListAsync(ct);
        var identity = await db.Contractors.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Code, x.CountryCode, x.TaxId, x.VatEuId }).ToDictionaryAsync(x => x.Id, ct);
        return ids.Where(identity.ContainsKey).Select(id => new DocumentPartyView(id,
            ContractorHistory.NameOn(names.Where(x => x.ContractorId == id), day)?.Name,
            AddressText(ContractorHistory.AddressOn(addresses.Where(x => x.ContractorId == id), 1, day)),
            AddressText(ContractorHistory.AddressOn(addresses.Where(x => x.ContractorId == id), 2, day)))
        { Code = identity[id].Code, CountryCode = identity[id].CountryCode, TaxId = identity[id].TaxId, VatEuId = identity[id].VatEuId }).ToArray();
    }

    // ADR-061: okienka stron w formularzu — dane dla bieżącego (jeszcze niezapisanego) wyboru kontrahentów.
    private static async Task<IResult> PartyViewsFor(Guid companyId, DocumentPartyViewsRequest value, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf)
    {
        await using var access = await Resolve(companyId, http, resolver, env, false);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        if (value.ContractorIds is null || value.ContractorIds.Length > 20) return Invalid(new() { ["contractorIds"] = ["Podaj od 0 do 20 kontrahentów."] });
        return Results.Ok(await PartyViews(access.Context, value.ContractorIds, value.IssueDate, http.RequestAborted));
    }

    private static string? AddressText(ContractorAddress? a)
    {
        if (a is null) return null;
        var number = string.Join("/", new[] { a.BuildingNo, a.ApartmentNo }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var street = string.Join(" ", new[] { a.Street, number }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var city = string.Join(" ", new[] { a.PostalCode, a.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var text = string.Join(", ", new[] { street, city, a.CountryCode }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return text.Length == 0 ? null : text;
    }

    private static IResult Conflict(DocumentResponse? current) => Results.Json(new
    {
        code = "document_conflict",
        message = "Inna osoba zmieniła albo usunęła dokument. Porównaj wersje przed ponownym zapisem.",
        documentCurrent = current
    }, statusCode: 409);

    private static async Task<IResult> Write(Guid companyId, int? documentId, DocumentWriteRequest value, HttpContext http,
        CompanyDatabaseResolver resolver, IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        var errors = DocumentValidation.Validate(value?.Data);
        var create = documentId is null;
        byte[] version = [];
        try { version = Convert.FromBase64String(value?.RowVersion ?? ""); } catch (FormatException) { }
        if (create ? value?.RowVersion is not null || value?.OperationId is null || value.OperationId == Guid.Empty : version.Length != 8 || value!.OperationId.HasValue)
            errors["RowVersion"] = ["Tworzenie wymaga klucza operacji, edycja bieżącej wersji. Odśwież dokument."];
        if (errors.Count > 0) return Invalid(errors);
        var data = value!.Data;
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Zapis jest zablokowany.");
        var actor = http.UserId();
        var hash = IdentifierChecks.Hash(JsonSerializer.Serialize(new { documentId, data }, Json));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
            if (create)
            {
                var previous = await db.ContractorCreateOperations.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.ActorId == actor && x.ActorIssuerId == issuer && x.OperationKind == OperationKind && x.OperationId == value.OperationId, ct);
                if (previous is not null)
                    return previous.RequestHash == hash ? Results.Content(previous.ResponseJson, "application/json", statusCode: 200)
                        : Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
            }
            Document document;
            string? before = null;
            if (create) { document = new Document(); db.Documents.Add(document); }
            else
            {
                var found = await db.Documents.SingleOrDefaultAsync(x => x.Id == documentId, ct);
                if (found is null) return Missing();
                if (!found.RowVersion.SequenceEqual(version)) return Conflict(await Load(db, companyId, found.Id, ct));
                document = found;
                before = JsonSerializer.Serialize((await Load(db, companyId, found.Id, ct))!.Data, Json);
                db.Entry(document).Property(x => x.RowVersion).OriginalValue = version;
            }
            var h = data.Header;
            document.DocumentKindId = h.DocumentKindId; document.KsefNumber = Blank(h.KsefNumber); document.CurrencyCode = Blank(h.CurrencyCode);
            document.AuthorContractorId = h.AuthorContractorId; document.IssueDate = h.IssueDate; document.IssuePlace = Blank(h.IssuePlace);
            document.Number = Blank(h.Number); document.SaleDate = h.SaleDate; document.PeriodFrom = h.PeriodFrom; document.PeriodTo = h.PeriodTo;
            document.TotalAmount = h.TotalAmount; document.KsefAssignedAt = h.KsefAssignedAt; document.ReceivedDate = h.ReceivedDate;
            document.Notes = Blank(h.Notes); document.Description = Blank(h.Description); document.InternalNumber = Blank(h.InternalNumber);
            if (document.InternalNumber is null && await NextInternalNumber(db, document, clock, ct) is { } number) document.InternalNumber = number;
            // Każda zmiana tabel zależnych zmienia wersję nagłówka (ADR-049 pkt 4).
            if (!create) db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
            await db.SaveChangesAsync(ct);
            if (!create) await DeleteChildren(db, document.Id, ct);
            await AddChildren(db, document.Id, await RelatedPartyMarker.Apply(db, data, ct), ct);
            var response = (await Load(db, companyId, document.Id, ct))!;
            var after = JsonSerializer.Serialize(response.Data, Json);
            if (before == after)
            {
                // Bez zmian: nie zmieniamy wersji ani historii.
                await transaction.RollbackAsync(ct); db.ChangeTracker.Clear();
                return Results.Json(await Load(db, companyId, document.Id, ct), Json);
            }
            db.DocumentChanges.Add(new DocumentChange("Document", document.Id, actor, issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier, before, after));
            if (create) db.ContractorCreateOperations.Add(new ContractorCreateOperation(value.OperationId!.Value, actor, issuer, hash, null,
                JsonSerializer.Serialize(response, Json), OperationKind));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Json(response, Json, statusCode: create ? 201 : 200);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct); db.ChangeTracker.Clear();
            return documentId is { } id ? Conflict(await Load(db, companyId, id, ct)) : Error(409, "document_conflict", "Zapis przerwany przez równoczesną zmianę.");
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException sql)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Database(sql);
        }
        catch (SqlException sql)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Database(sql);
        }
    }

    private static IResult Database(SqlException sql) => sql.Number switch
    {
        2601 or 2627 => Error(409, "document_key_exists", "Dokument o tym numerze KSeF już istnieje w tej firmie."),
        547 => Error(400, "document_reference_invalid", "Dokument wskazuje nieistniejący rodzaj, słownik, kontrahenta, towar, rachunek albo dokument powiązany."),
        _ => Error(503, "document_save_failed", "Nie zapisano dokumentu ani historii zmian. Spróbuj ponownie.")
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static async Task<string?> NextInternalNumber(CompanyDbContext db, Document document, TimeProvider clock, CancellationToken ct)
    {
        var kind = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == document.DocumentKindId)
            .Select(x => new { x.Symbol, x.NumberingSeriesId }).SingleOrDefaultAsync(ct);
        if (kind?.NumberingSeriesId is not { } seriesId) return null;
        var series = await db.NumberingSeries.AsNoTracking().SingleAsync(x => x.Id == seriesId, ct);
        if (!series.IsActive) return null;
        var date = series.DateSource switch
        {
            "ReceivedDate" => document.ReceivedDate,
            "SaleDate" => document.SaleDate,
            _ => document.IssueDate
        } ?? DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var period = DocumentNumbering.PeriodKey(series.ResetPeriod, date);
        // Licznik serii zwiększany w transakcji zapisu dokumentu; blokada chroni przed
        // nadaniem tego samego numeru na dwóch stanowiskach (DOC-005).
        await CompanyWriteLock.Acquire(db, "DocumentNumbering:" + seriesId, ct);
        var counter = await db.NumberingCounters.SingleOrDefaultAsync(x => x.NumberingSeriesId == seriesId && x.PeriodKey == period, ct);
        if (counter is null) { counter = new NumberingCounter { NumberingSeriesId = seriesId, PeriodKey = period }; db.NumberingCounters.Add(counter); }
        counter.LastNumber++;
        return DocumentNumbering.Format(series.Pattern, counter.LastNumber, date, kind.Symbol);
    }

    // Tabele zależne zastępowane w całości (ADR-049 pkt 4); używane też przez import z FakturaXL (ADR-053).
    internal static async Task DeleteChildren(CompanyDbContext db, int id, CancellationToken ct)
    {
        await db.DocumentDescriptions.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentExchangeRates.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentLines.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentPayments.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentVatSummaries.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentParties.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentRelations.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentBankAccounts.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
        await db.DocumentSettlements.Where(x => x.DocumentId == id).ExecuteDeleteAsync(ct);
    }

    internal static async Task AddChildren(CompanyDbContext db, int id, DocumentData data, CancellationToken ct)
    {
        var lines = (data.Lines ?? []).Select(x => new DocumentLine
        {
            DocumentId = id,
            LineNumber = x.LineNumber,
            ProductId = x.ProductId,
            Name = Blank(x.Name),
            Unit = Blank(x.Unit),
            Quantity = x.Quantity,
            UnitPriceNet = x.UnitPriceNet,
            UnitPriceGross = x.UnitPriceGross,
            VatCategoryId = x.VatCategoryId,
            VatRateId = x.VatRateId,
            AccountingCategoryId = x.AccountingCategoryId,
            NetAmount = x.NetAmount,
            VatAmount = x.VatAmount,
            GrossAmount = x.GrossAmount,
            LineUid = Blank(x.LineUid),
            LineSaleDate = x.LineSaleDate,
            ProductIndex = Blank(x.ProductIndex),
            Gtin = Blank(x.Gtin),
            Pkwiu = Blank(x.Pkwiu),
            Cn = Blank(x.Cn),
            Pkob = Blank(x.Pkob),
            Discount = x.Discount,
            OssVatRate = x.OssVatRate,
            Annex15 = x.Annex15,
            ExciseAmount = x.ExciseAmount,
            GtuCodeId = x.GtuCodeId,
            ProcedureCodeId = x.ProcedureCodeId,
            IsBeforeCorrection = x.IsBeforeCorrection
        }).ToArray();
        var payments = (data.Payments ?? []).Select(x => new DocumentPayment
        {
            DocumentId = id,
            PaymentKind = x.PaymentKind,
            Date = x.Date,
            Amount = x.Amount,
            PaymentMethodCode = Blank(x.PaymentMethodCode),
            TermCount = x.TermCount,
            TermUnit = Blank(x.TermUnit),
            TermEvent = Blank(x.TermEvent)
        }).ToArray();
        db.DocumentLines.AddRange(lines);
        db.DocumentPayments.AddRange(payments);
        db.DocumentVatSummaries.AddRange((data.VatSummaries ?? []).Select(x => new DocumentVatSummary
        { DocumentId = id, VatCategoryId = x.VatCategoryId, VatRateId = x.VatRateId, NetAmount = x.NetAmount, VatAmount = x.VatAmount, VatAmountPLN = x.VatAmountPLN }));
        db.DocumentParties.AddRange((data.Parties ?? []).Select(x => new DocumentParty
        { DocumentId = id, PartyRoleId = x.PartyRoleId, ContractorId = x.ContractorId, Share = x.Share }));
        db.DocumentRelations.AddRange((data.Relations ?? []).Select(x => new DocumentRelation
        {
            DocumentId = id,
            RelationKindId = x.RelationKindId,
            RelatedDocumentId = x.RelatedDocumentId,
            RelatedNumber = Blank(x.RelatedNumber),
            RelatedIssueDate = x.RelatedIssueDate,
            RelatedKsefNumber = Blank(x.RelatedKsefNumber),
            CorrectionReason = Blank(x.CorrectionReason),
            CorrectionEffect = x.CorrectionEffect,
            CorrectedPeriod = Blank(x.CorrectedPeriod),
            CorrectedNumberFixed = Blank(x.CorrectedNumberFixed),
            TotalAmountBeforeCorrection = x.TotalAmountBeforeCorrection
        }));
        db.DocumentBankAccounts.AddRange((data.BankAccounts ?? []).Select(x => new DocumentBankAccount
        { DocumentId = id, ContractorBankAccountId = x.ContractorBankAccountId, IsFactorAccount = x.IsFactorAccount }));
        db.DocumentSettlements.AddRange((data.Settlements ?? []).Select(x => new DocumentSettlement
        { DocumentId = id, SettlementKind = x.SettlementKind, Amount = x.Amount, Reason = Blank(x.Reason) }));
        await db.SaveChangesAsync(ct);
        // Opisy i kursy wskazują pozycje i wiersze płatności tego samego dokumentu (złożone FK).
        db.DocumentDescriptions.AddRange((data.Descriptions ?? []).Select(x => new DocumentDescription
        {
            DocumentId = id,
            DocumentLineId = x.LineIndex is { } l ? lines[l].Id : null,
            DescriptionKindId = x.DescriptionKindId,
            Key = Blank(x.Key),
            Value = x.Value,
            ReferenceDate = x.ReferenceDate
        }));
        db.DocumentExchangeRates.AddRange((data.ExchangeRates ?? []).Select(x => new DocumentExchangeRate
        {
            DocumentId = id,
            ExchangeRateKindId = x.ExchangeRateKindId,
            Rate = x.Rate,
            DocumentLineId = x.LineIndex is { } l ? lines[l].Id : null,
            DocumentPaymentId = x.PaymentIndex is { } p ? payments[p].Id : null,
            RateDate = x.RateDate,
            RateTable = Blank(x.RateTable)
        }));
        await db.SaveChangesAsync(ct);
    }

    private static async Task<IResult> Delete(Guid companyId, int documentId, string? rowVersion, HttpContext http, CompanyDatabaseResolver resolver,
        IWebHostEnvironment env, IAntiforgery csrf, SystemDbContext system, TimeProvider clock)
    {
        await using var access = await Resolve(companyId, http, resolver, env, true);
        try { await csrf.ValidateRequestAsync(http); } catch (AntiforgeryValidationException) { return Error(400, "csrf_invalid", "Nie potwierdzono żądania."); }
        byte[] version = [];
        try { version = Convert.FromBase64String(rowVersion ?? ""); } catch (FormatException) { }
        if (version.Length != 8) return Invalid(new() { ["RowVersion"] = ["Brak bieżącej wersji dokumentu. Odśwież listę."] });
        var db = access.Context; var ct = http.RequestAborted;
        var issuer = await system.InstallationIdentities.AsNoTracking().Select(x => x.Id).SingleOrDefaultAsync(ct);
        var actorName = http.User.Identity?.Name;
        if (issuer == Guid.Empty || string.IsNullOrWhiteSpace(actorName))
            return Error(503, "audit_identity_unavailable", "Brak identyfikacji wykonawcy lub instalacji. Usuwanie jest zablokowane.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var document = await db.Documents.SingleOrDefaultAsync(x => x.Id == documentId, ct);
            if (document is null) return Missing();
            if (!document.RowVersion.SequenceEqual(version)) return Conflict(await Load(db, companyId, documentId, ct));
            if (await db.DocumentRelations.AnyAsync(x => x.RelatedDocumentId == documentId, ct))
                return Error(409, "document_referenced", "Na ten dokument wskazuje inny dokument (np. korekta). Najpierw usuń albo zmień tamto powiązanie.");
            // ADR-069 §9 pkt 8: dokumentu ujętego w ewidencji VAT nie usuwamy razem z ewidencją (dawniej ADR-051 kasował
            // wiersze z dokumentem) — najpierw „Wycofaj z ewidencji”, żeby zmiana ewidencji miała własny ślad w historii.
            if (await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == documentId, ct))
                return Error(409, "document_in_vat_register", "Dokument jest w ewidencji VAT. Najpierw wycofaj go z ewidencji (zakładka „Rejestr VAT”), potem usuń dokument.");
            if (await db.VatRegisterEntryMarginSources.AnyAsync(x => x.DocumentId == documentId, ct))
                return Error(409, "document_in_vat_register", "Dokument jest wskazany jako źródło wartości nabycia marży w ewidencji VAT. Najpierw usuń to wskazanie.");
            var before = JsonSerializer.Serialize((await Load(db, companyId, documentId, ct))!.Data, Json);
            await db.DocumentDescriptions.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentExchangeRates.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentLines.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentPayments.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentVatSummaries.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentParties.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentRelations.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentBankAccounts.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.DocumentSettlements.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            // ADR-069 §9 pkt 16: decyzja „rozpatrzono w całości” dotyczy tylko tego dokumentu.
            await db.VatRegisterCoverage.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            // ADR-053: powiązanie z FakturaXL — kolejne pobranie miesiąca założy dokument od nowa.
            await db.FakturaXlDocumentLinks.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            // ADR-055: faktura zostaje w skrzynce KSeF, traci tylko powiązanie z dokumentem.
            await db.KsefInvoices.Where(x => x.DocumentId == documentId)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.DocumentId, (int?)null), ct);
            db.Entry(document).Property(x => x.RowVersion).OriginalValue = version;
            db.Documents.Remove(document);
            db.DocumentChanges.Add(new DocumentChange("Document", documentId, http.UserId(), issuer, actorName, clock.GetUtcNow(), http.TraceIdentifier, before, null));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct); db.ChangeTracker.Clear();
            return Conflict(await Load(db, companyId, documentId, ct));
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException sql)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Database(sql);
        }
    }
}
