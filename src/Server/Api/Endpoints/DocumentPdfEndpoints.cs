using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-065: wizualizacja PDF dokumentu generatorem MF (ADR-064). Dokument powiązany ze skrzynką KSeF — oryginał XML
// z KSeF z numerem i kodem QR; pozostałe — plik FA(3) zbudowany wyłącznie z tabel dokumentów (KsefFaWriter), z numerem
// KSeF z nagłówka dokumentu (jeśli jest), zawsze bez kodu QR i ze znakiem wodnym (DocumentPdfWatermarks). Dokument bez danych wymaganych przez FA(3) dostaje listę braków zamiast PDF. Nic nie zapisujemy.
internal static class DocumentPdfEndpoints
{
    public static void Map(RouteGroupBuilder root)
    {
        root.MapGet("/documents/{documentId:int}/pdf-check", Check);
        root.MapGet("/documents/{documentId:int}/pdf", Pdf);
    }

    private static async Task<IResult> Check(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        var ct = http.RequestAborted;
        if (await Original(access.Context, documentId, ct) is { } original)
            return Results.Ok(new DocumentPdfCheck(documentId, true, DocumentPdfSources.Ksef, original.KsefNumber, []));
        if (await DocumentFaSource.Build(access.Context, documentId, clock.GetUtcNow(), ct) is not { } built)
            return Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
        return Results.Ok(new DocumentPdfCheck(documentId, built.Xml is not null, DocumentPdfSources.Document, await HeaderKsefNumber(access.Context, documentId, ct),
            [.. built.Problems]));
    }

    private static async Task<IResult> Pdf(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        TimeProvider clock, IKsefPdfRenderer renderer)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        var ct = http.RequestAborted;
        if (await Original(access.Context, documentId, ct) is { } original)
        {
            http.Response.Headers[DocumentPdfSources.Header] = DocumentPdfSources.Ksef;
            return await KsefEndpoints.RenderOriginal(access.Context, original.Id, renderer, ct);
        }
        if (await DocumentFaSource.Build(access.Context, documentId, clock.GetUtcNow(), ct) is not { } built)
            return Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
        if (built.Xml is null)
            return Results.Json(new
            {
                code = "document_pdf_incomplete",
                message = "Dokument nie ma danych wymaganych przez wzór FA(3): " + string.Join("; ", built.Problems.Take(3)) +
                    (built.Problems.Count > 3 ? $" (i {built.Problems.Count - 3} więcej)." : ""),
                problems = built.Problems
            }, statusCode: 422);
        // Numer KSeF z nagłówka (np. z FakturaXL) — bez kodu QR: link weryfikacyjny zawiera skrót oryginalnego pliku
        // z KSeF, a plik zbudowany z tabel ma inne bajty, więc kod QR prowadziłby donikąd.
        var number = await HeaderKsefNumber(access.Context, documentId, ct);
        var result = await renderer.Render(new KsefPdfRequest(built.Xml, number, null, null, DocumentPdfWatermarks.For(number)), ct);
        if (result.NotInstalled)
            return Error(503, "ksef_pdf_unavailable", "Na serwerze nie zainstalowano generatora wizualizacji PDF (ksef-pdf.exe).");
        if (result.Pdf is null)
            return Error(422, "ksef_pdf_failed", "Nie udało się utworzyć wizualizacji PDF dokumentu: " + result.Error);
        http.Response.Headers[DocumentPdfSources.Header] = DocumentPdfSources.Document;
        return Results.File(result.Pdf, "application/pdf", $"dokument-{documentId}.pdf");
    }

    // Dokument pobrany z KSeF: powiązany ze skrzynką faktur, która ma oryginał XML (najnowsze powiązanie), albo — gdy
    // powiązania nie ma (np. dokument z FakturaXL) — faktura ze skrzynki o tym samym numerze KSeF co w nagłówku.
    private static async Task<OriginalInvoice?> Original(CompanyDbContext db, int documentId, CancellationToken ct)
    {
        var linked = await db.KsefInvoices.AsNoTracking().Where(x => x.DocumentId == documentId && x.Content != null).OrderByDescending(x => x.Id)
            .Select(x => new OriginalInvoice(x.Id, x.KsefNumber)).FirstOrDefaultAsync(ct);
        if (linked is not null || await HeaderKsefNumber(db, documentId, ct) is not { } number) return linked;
        return await db.KsefInvoices.AsNoTracking().Where(x => x.KsefNumber == number && x.Content != null).OrderByDescending(x => x.Id)
            .Select(x => new OriginalInvoice(x.Id, x.KsefNumber)).FirstOrDefaultAsync(ct);
    }

    private static async Task<string?> HeaderKsefNumber(CompanyDbContext db, int documentId, CancellationToken ct) =>
        await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => x.KsefNumber).SingleOrDefaultAsync(ct) is { } n && n.Trim().Length > 0
            ? n.Trim() : null;

    private sealed record OriginalInvoice(int Id, string KsefNumber);
}

// ADR-065: dane FA(3) z tabel dokumentu (mapa ADR-049 pkt 3.11). Strony — z historii kartoteki na dzień wystawienia
// (strony faktury korygowanej — na dzień faktury korygowanej, ADR-050); puste pola powiązań — z dokumentu powiązanego.
internal static class DocumentFaSource
{
    private const int RegisteredAddress = 1, CorrespondenceAddress = 2;

    public static async Task<FaBuildResult?> Build(CompanyDbContext db, int documentId, DateTimeOffset now, CancellationToken ct)
    {
        if (await DocumentEndpoints.Load(db, Guid.Empty, documentId, ct) is not { } response) return null;
        var data = response.Data;
        var h = data.Header;
        var kind = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == h.DocumentKindId).Select(x => new { x.Symbol, x.InvoiceKind }).SingleAsync(ct);
        if (kind.InvoiceKind is null || !KsefFa.Kinds.Contains(kind.InvoiceKind))
            return KsefFaWriter.Build(Empty(kind.Symbol, kind.InvoiceKind), Dictionaries([], [], new Dictionary<int, string>(), new Dictionary<int, string>(),
                new Dictionary<string, FaPaymentMethod>()), now);

        var roles = await db.DocumentPartyRoles.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var relationKinds = await db.DocumentRelationKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var rateKinds = await db.ExchangeRateKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var descriptionKinds = await db.DocumentDescriptionKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var gtu = await db.GtuCodes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var procedures = await db.ProcedureCodes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var categories = await db.VatCategories.AsNoTracking().ToListAsync(ct);
        var rates = await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var mappings = (await db.VatFaMappings.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct))
            .Where(x => x.SchemaVersion is null || x.SchemaVersion.Replace(" ", "", StringComparison.Ordinal) == "FA(3)")
            .Select(x => new FaVatMapping(x.VatCategoryId, x.VatRateId, x.NetField, x.VatField, x.VatPlnField, x.LineRateCode, x.AnnotationField)).ToList();
        var methods = await db.PaymentMethods.AsNoTracking().ToDictionaryAsync(x => x.Code, x => new FaPaymentMethod(x.FaPaymentForm, x.Name), ct);

        var exchange = (data.ExchangeRates ?? []).Select(x => (Code: rateKinds.GetValueOrDefault(x.ExchangeRateKindId), Rate: x)).ToList();
        decimal? RateOf(string code, Func<DocumentExchangeRateData, bool> where) => exchange.Where(x => x.Code == code && where(x.Rate)).Select(x => x.Rate.Rate).FirstOrDefault();
        FaLine Line(DocumentLineData x, int index, decimal? rate) => new(x.LineNumber, x.Name, x.Unit, x.Quantity, x.UnitPriceNet, x.UnitPriceGross,
            x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.GrossAmount, x.LineUid, x.LineSaleDate, x.ProductIndex, x.Gtin, x.Pkwiu, x.Cn,
            x.Pkob, x.Discount, x.OssVatRate, x.Annex15, x.ExciseAmount, x.GtuCodeId is { } g ? gtu.GetValueOrDefault(g) : null,
            x.ProcedureCodeId is { } p ? procedures.GetValueOrDefault(p) : null, x.IsBeforeCorrection, rate);
        var lines = (data.Lines ?? []).Select((x, i) => Line(x, i, RateOf("LINE", r => r.LineIndex == i))).ToList();

        // Powiązania: puste pole — wartość z dokumentu powiązanego w bazie (ADR-049 pkt 3.7).
        var relations = new List<FaRelation>();
        foreach (var r in data.Relations ?? [])
        {
            var related = r.RelatedDocumentId is { } rid ? (await DocumentEndpoints.Load(db, Guid.Empty, rid, ct))?.Data : null;
            relations.Add(new FaRelation(relationKinds.GetValueOrDefault(r.RelationKindId) ?? "", r.RelatedNumber ?? related?.Header.Number,
                r.RelatedIssueDate ?? related?.Header.IssueDate, r.RelatedKsefNumber ?? related?.Header.KsefNumber, r.CorrectionReason, r.CorrectionEffect,
                r.CorrectedPeriod, r.CorrectedNumberFixed, r.TotalAmountBeforeCorrection, related?.Header.TotalAmount,
                related?.Lines?.Select((x, i) => Line(x, i, null)).ToList()));
        }

        // Strony z kartoteki na dzień dokumentu; strony faktury korygowanej — na dzień faktury korygowanej.
        var day = h.IssueDate ?? ContractorHistory.Today(now);
        var correctedDay = relations.FirstOrDefault(x => x.Code == "COR")?.IssueDate ?? day;
        var parties = data.Parties ?? [];
        var ids = parties.Select(x => x.ContractorId).Distinct().ToList();
        var contractors = await db.Contractors.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.CountryCode, x.TaxId, x.VatEuId, x.KsefIdWew, x.EoriNumber, x.Regon, x.Krs, x.Bdo }).ToDictionaryAsync(x => x.Id, ct);
        var names = await db.ContractorNames.AsNoTracking().Where(x => ids.Contains(x.ContractorId)).ToListAsync(ct);
        var addresses = await db.ContractorAddresses.AsNoTracking()
            .Where(x => ids.Contains(x.ContractorId) && (x.AddressTypeId == RegisteredAddress || x.AddressTypeId == CorrespondenceAddress)).ToListAsync(ct);
        FaAddress? Address(int id, int type, DateOnly on) => ContractorHistory.AddressOn(addresses.Where(x => x.ContractorId == id), type, on) is { } a
            ? new FaAddress(a.CountryCode, a.Street, a.BuildingNo, a.ApartmentNo, a.PostalCode, a.City) : null;
        var faParties = new List<FaParty>();
        foreach (var party in parties)
        {
            if (!roles.TryGetValue(party.PartyRoleId, out var role) || !contractors.TryGetValue(party.ContractorId, out var c)) continue;
            var on = role.FaElement is "Podmiot1K" or "Podmiot2K" ? correctedDay : day;
            faParties.Add(new FaParty(role.Name ?? role.Code, role.FaElement, role.FaRoleCode, new FaContractor(c.CountryCode, c.TaxId, c.VatEuId, c.KsefIdWew,
                c.EoriNumber, ContractorHistory.NameOn(names.Where(x => x.ContractorId == c.Id), on)?.Name,
                Address(c.Id, RegisteredAddress, on), Address(c.Id, CorrespondenceAddress, on), c.Regon, c.Krs, c.Bdo), party.Share));
        }

        var accountIds = (data.BankAccounts ?? []).Select(x => x.ContractorBankAccountId).ToList();
        var accounts = await db.ContractorBankAccounts.AsNoTracking().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        List<FaBankAccount> faAccounts = [.. (data.BankAccounts ?? []).Where(x => accounts.ContainsKey(x.ContractorBankAccountId))
            .Select(x => (Account: accounts[x.ContractorBankAccountId], x.IsFactorAccount))
            .Select(x => new FaBankAccount(x.Account.AccountNumber, x.Account.Bic, x.Account.BankName, x.Account.Name, x.IsFactorAccount))];
        // ADR-066 §7 (decyzja właściciela 2026-12-12): przelew bez wybranego rachunku — plik podaje domyślny rachunek sprzedawcy
        // z kartoteki (na dziś, reguła BankAccountDefaults). Dokument się nie zmienia; jeden sprzedawca, inaczej bez rachunku.
        var transfer = (data.Payments ?? []).Any(p => p.PaymentMethodCode is { } code && methods.TryGetValue(code, out var method) &&
            method.Form == BankAccountDefaults.TransferForm);
        var sellerRole = roles.Values.FirstOrDefault(r => r.Code == "Seller")?.Id;
        var sellers = parties.Where(p => p.PartyRoleId == sellerRole).Select(p => p.ContractorId).Distinct().ToArray();
        if ((data.BankAccounts ?? []).Length == 0 && transfer && sellers is [var seller])
        {
            var defaults = await db.ContractorBankAccounts.AsNoTracking().Where(x => x.ContractorId == seller && x.IsActive && x.IsDefault).ToListAsync(ct);
            if (BankAccountDefaults.Choose(defaults, x => x.IsActive && x.IsDefault, x => x.CurrencyCode, h.CurrencyCode) is { } chosen)
                faAccounts.Add(new FaBankAccount(chosen.AccountNumber, chosen.Bic, chosen.BankName, chosen.Name, false));
        }
        var document = new FaDocument(kind.Symbol, kind.InvoiceKind, h.CurrencyCode, h.IssueDate, h.IssuePlace, h.Number, h.SaleDate, h.PeriodFrom, h.PeriodTo,
            h.TotalAmount, lines,
            [.. (data.VatSummaries ?? []).Select(x => new FaVatSummary(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.VatAmountPLN))],
            faParties, relations,
            [.. (data.Descriptions ?? []).Select(x => descriptionKinds.TryGetValue(x.DescriptionKindId, out var k)
                ? new FaDescription(k.FaField, k.Name ?? k.Code, x.LineIndex, x.Key, x.Value, x.ReferenceDate)
                : new FaDescription(null, "opis", x.LineIndex, x.Key, x.Value, x.ReferenceDate))],
            faAccounts,
            [.. (data.Payments ?? []).Select((x, i) => new FaPayment(x.PaymentKind, x.Date, x.Amount, x.PaymentMethodCode, x.TermCount, x.TermUnit, x.TermEvent,
                RateOf("ADVANCE_PAYMENT", r => r.PaymentIndex == i)))],
            [.. (data.Settlements ?? []).Select(x => new FaSettlement(x.SettlementKind, x.Amount, x.Reason))],
            RateOf("ADVANCE", r => r.LineIndex is null && r.PaymentIndex is null), RateOf("BEFORE_CORRECTION", _ => true));
        return KsefFaWriter.Build(document, Dictionaries(mappings, categories, categories.ToDictionary(x => x.Id, x => x.Code), rates, methods), now);
    }

    private static FaDictionaries Dictionaries(IReadOnlyList<FaVatMapping> mappings, IReadOnlyList<VatCategory> categories,
        IReadOnlyDictionary<int, string> categoryNames, IReadOnlyDictionary<int, string> rateNames, IReadOnlyDictionary<string, FaPaymentMethod> methods) =>
        new(mappings, categories.Where(x => x.RequiresVatEu).Select(x => x.Id).ToHashSet(), categoryNames, rateNames, methods);

    private static FaDocument Empty(string symbol, string? invoiceKind) =>
        new(symbol, invoiceKind, null, null, null, null, null, null, null, null, [], [], [], [], [], [], [], []);
}
