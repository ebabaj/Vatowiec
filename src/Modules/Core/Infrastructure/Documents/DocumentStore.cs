using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-049 / ADR-046 (stabilizacja 3, przegląd §5.1): odczyt całego dokumentu i zastępowanie jego tabel zależnych —
// wspólne dla API dokumentów, importów (KSeF, FakturaXL, JPK) i wizualizacji FA(3). Bez HTTP; transakcję, blokady,
// kontrolę wersji i audyt zapewnia wywołujący.
public static class DocumentStore
{
    public static async Task<DocumentResponse?> Load(CompanyDbContext db, Guid companyId, int id, CancellationToken ct)
    {
        var d = await db.Documents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return null;
        var lines = await db.DocumentLines.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.LineNumber).ThenBy(x => x.Id).ToArrayAsync(ct);
        var payments = await db.DocumentPayments.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id).ToArrayAsync(ct);
        var lineIndex = lines.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var paymentIndex = payments.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var data = new DocumentData(
            new DocumentHeaderData(d.DocumentKindId, d.KsefNumber, d.CurrencyCode, d.AuthorContractorId, d.IssueDate, d.IssuePlace, d.Number,
                d.SaleDate, d.PeriodFrom, d.PeriodTo, d.TotalAmount, d.KsefAssignedAt, d.ReceivedDate, d.Notes, d.Description, d.InternalNumber, d.Attention),
            lines.Select(x => new DocumentLineData(x.LineNumber, x.ProductId, x.Name, x.Unit, x.Quantity, x.UnitPriceNet, x.UnitPriceGross,
                x.VatCategoryId, x.VatRateId, x.AccountingCategoryId, x.NetAmount, x.VatAmount, x.GrossAmount, x.LineUid, x.LineSaleDate,
                x.ProductIndex, x.Gtin, x.Pkwiu, x.Cn, x.Pkob, x.Discount, x.OssVatRate, x.Annex15, x.ExciseAmount, x.GtuCodeId,
                x.ProcedureCodeId, x.IsBeforeCorrection)
            { SourceId = x.Id }).ToArray(),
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
                    x.DocumentPaymentId is { } p ? paymentIndex[p] : null, x.RateDate, x.RateTable)
                { IsAutomatic = x.IsAutomatic }).ToArray());
        int[] lineIds = [.. lines.Select(x => x.Id)];
        var own = await db.OwnFieldValues.AsNoTracking().Where(x => x.DocumentId == id || x.DocumentLineId != null && lineIds.Contains(x.DocumentLineId.Value))
            .Select(x => new { x.DocumentLineId, Value = new OwnValue(x.Name, x.Amount, x.Text, x.Date) }).ToArrayAsync(ct);
        return new DocumentResponse(d.Id, companyId, data, d.NumberNormalized, d.CreatedAtUtc, d.UpdatedAtUtc, Convert.ToBase64String(d.RowVersion))
        {
            PartyViews = await PartyViews(db, d.AuthorContractorId, data.Parties ?? [], d.IssueDate, ct, id),
            BankAccountViews = await BankAccountViews(db, data.BankAccounts ?? [], ct),
            LineIds = lineIds,
            OwnValues = [.. own.Where(x => x.DocumentLineId is null).Select(x => x.Value)],
            LineOwnValues = [.. own.Where(x => x.DocumentLineId is not null).Select(x => new OwnRecordValue(x.DocumentLineId!.Value, x.Value))],
            Advances = data.Relations is { Length: > 0 } ? await AdvanceLinks.Views(db, id, ct) : [],
            Products = await ProductCatalog.Views(db, lines.Select(x => x.ProductId), ct)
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
    public static async Task<DocumentPartyView[]> PartyViews(CompanyDbContext db, int? author, DocumentPartyData[] parties, DateOnly? issueDate,
        CancellationToken ct, int? document = null) =>
        await PartyViews(db, parties.Select(x => x.ContractorId).Prepend(author ?? -1), issueDate, ct, document);

    // document — zapisany dokument, którego dotyczą strony: numer zachowany na nim (ADR-112) ma pierwszeństwo przed numerem z karty.
    public static async Task<DocumentPartyView[]> PartyViews(CompanyDbContext db, IEnumerable<int> contractorIds, DateOnly? issueDate, CancellationToken ct, int? document = null)
    {
        var ids = contractorIds.Where(x => x >= 0).Distinct().ToArray();
        var views = await PartyViews(db, ids.Select(id => (id, issueDate)), ct);
        var found = ids.Select(id => views.GetValueOrDefault((id, issueDate))).OfType<DocumentPartyView>();
        if (document is not { } saved) return [.. found];
        var kept = await KeptPartyNumbers.Read(db, [saved], ct);
        return [.. found.Select(x => kept.Apply(saved, x))];
    }

    // ADR-109: strony wielu dokumentów, każda na swój dzień, trzema zapytaniami łącznie — bez osobnych zapytań dla każdej daty wystawienia.
    public static async Task<Dictionary<(int ContractorId, DateOnly? IssueDate), DocumentPartyView>> PartyViews(CompanyDbContext db,
        IEnumerable<(int ContractorId, DateOnly? IssueDate)> parties, CancellationToken ct)
    {
        var wanted = parties.Where(x => x.ContractorId >= 0).Distinct().ToArray();
        var ids = wanted.Select(x => x.ContractorId).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var today = PolishTime.Date(DateTimeOffset.UtcNow);
        var names = (await db.ContractorNames.AsNoTracking().Where(x => ids.Contains(x.ContractorId)).ToListAsync(ct)).ToLookup(x => x.ContractorId);
        var addresses = (await db.ContractorAddresses.AsNoTracking().Where(x => ids.Contains(x.ContractorId) && x.AddressTypeId <= 2).ToListAsync(ct)).ToLookup(x => x.ContractorId);
        var identity = await db.Contractors.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Code, x.CountryCode, x.TaxId, x.VatEuId }).ToDictionaryAsync(x => x.Id, ct);
        return wanted.Where(x => identity.ContainsKey(x.ContractorId)).ToDictionary(x => x, x =>
        {
            var (id, day) = (x.ContractorId, x.IssueDate ?? today);
            return new DocumentPartyView(id, ContractorHistory.NameOn(names[id], day)?.Name,
                AddressText(ContractorHistory.AddressOn(addresses[id], 1, day)), AddressText(ContractorHistory.AddressOn(addresses[id], 2, day)))
            { Code = identity[id].Code, CountryCode = identity[id].CountryCode, TaxId = identity[id].TaxId, VatEuId = identity[id].VatEuId };
        });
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

    /// <summary>Pusty tekst zapisujemy jako NULL, pozostały — bez skrajnych spacji (jak formularz dokumentu).</summary>
    public static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ADR-089 §12: zastąpienie treści zapisanego dokumentu — pola własne pozycji przechodzą na nowe wiersze. change — wpis historii (rodzaj, Id, przed, po).
    // Zapis istniejącego dokumentu zawsze tędy; samo DeleteChildren tylko przy usuwaniu dokumentu.
    public static async Task<OwnLineValues> Replace(CompanyDbContext db, int id, DocumentData data, Func<string, int, string?, string?, DocumentChange> change, CancellationToken ct)
    {
        var own = await OwnLineValues.Keep(db, [id], ct);
        await DeleteChildren(db, id, ct);
        await AddChildren(db, [(id, data)], ct, own);
        own.Audit(db, change);
        return own;
    }

    // Tabele zależne zastępowane w całości (ADR-049 pkt 4); używane też przez import z FakturaXL (ADR-053).
    public static Task DeleteChildren(CompanyDbContext db, int id, CancellationToken ct) => DeleteChildren(db, [id], ct);

    // Wiele dokumentów (wycofanie importu historii) jednym poleceniem na tabelę.
    public static async Task DeleteChildren(CompanyDbContext db, int[] ids, CancellationToken ct)
    {
        await db.DocumentDescriptions.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentExchangeRates.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentLines.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentPayments.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentVatSummaries.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentParties.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentRelations.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentBankAccounts.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
        await db.DocumentSettlements.Where(x => ids.Contains(x.DocumentId)).ExecuteDeleteAsync(ct);
    }

    public static Task AddChildren(CompanyDbContext db, int id, DocumentData data, CancellationToken ct) => AddChildren(db, [(id, data)], ct);

    // Wiele dokumentów (import historii) dwoma zapisami zamiast dwóch zapisów na każdy dokument.
    public static async Task AddChildren(CompanyDbContext db, IReadOnlyCollection<(int Id, DocumentData Data)> documents, CancellationToken ct, OwnLineValues? own = null)
    {
        var rest = documents.Select(x => Add(db, x.Id, x.Data, own)).ToArray();
        await db.SaveChangesAsync(ct);
        // Opisy i kursy wskazują pozycje i wiersze płatności tego samego dokumentu (złożone FK).
        foreach (var add in rest) add();
        await db.SaveChangesAsync(ct);
        var advances = documents.Where(x => x.Data.Relations?.Any(r => r.RelatedDocumentId is null && (r.RelatedNumber ?? r.RelatedKsefNumber) is not null) == true).Select(x => x.Id).ToArray();
        if (advances.Length > 0) await AdvanceLinks.Own(db, advances, ct);
    }

    private static Action Add(CompanyDbContext db, int id, DocumentData data, OwnLineValues? own)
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
        return () =>
        {
            own?.Attach(db, id, data.Lines ?? [], lines);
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
                RateTable = Blank(x.RateTable),
                IsAutomatic = x.IsAutomatic
            }));
        };
    }
}
