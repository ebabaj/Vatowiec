namespace Vatowiec.Core.Domain;

// ADR-049: tabele dokumentów w bazie firmy. Etap „tylko baza” — encje bez logiki
// biznesowej; walidacja i zapis przez API dojdą w kolejnym kroku. Zgodnie z zasadą 7
// ADR-049 wymagane są tylko klucze, pole mówiące, czym jest wiersz, i kolumny techniczne.

public static class DocumentDirection
{
    public const string Sale = "Sale", Purchase = "Purchase", Internal = "Internal";
}

public static class DocumentPaymentKind
{
    public const string Due = "DUE", Method = "METHOD", Paid = "PAID", Advance = "ADVANCE";
}

public static class DocumentSettlementKind
{
    public const string Charge = "CHARGE", Deduction = "DEDUCTION", ChargeSum = "CHARGE_SUM",
        DeductionSum = "DEDUCTION_SUM", ToPay = "TO_PAY", ToSettle = "TO_SETTLE";
}

public sealed class Document : ITrackedEntity
{
    public int Id { get; private set; }
    public string? KsefNumber { get; set; }
    public int DocumentKindId { get; set; }
    public string? CurrencyCode { get; set; }
    public int? AuthorContractorId { get; set; }
    public DateOnly? IssueDate { get; set; }
    public string? IssuePlace { get; set; }
    public string? Number { get; set; }
    public DateOnly? SaleDate { get; set; }
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodTo { get; set; }
    public decimal? TotalAmount { get; set; }
    public DateTimeOffset? KsefAssignedAt { get; set; }
    public DateOnly? ReceivedDate { get; set; }
    public string? Notes { get; set; }
    // Kolumna wyliczana PERSISTED przez SQL Server: numer wielkimi literami, bez spacji.
    public string? NumberNormalized { get; private set; }
    public string? Description { get; set; }
    public string? InternalNumber { get; set; }
    // ADR-055 §10: co w dokumencie wymaga uwagi użytkownika (np. błędna faktura z KSeF); puste — nic.
    public string? Attention { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class DocumentKind : ITrackedEntity
{
    public int Id { get; private set; }
    public string Symbol { get; set; } = "";
    public string? Name { get; set; }
    public string Direction { get; set; } = DocumentDirection.Sale;
    public string? InvoiceKind { get; set; }
    public int? CorrectionKindId { get; set; }
    // ADR-049 pkt 3.2a: seria numeru ewidencyjnego.
    public int? NumberingSeriesId { get; set; }
    // ADR-092 §11.23: seria numeru dokumentu (np. własnej faktury).
    public int? DocumentNumberSeriesId { get; set; }
    public bool IsActive { get; set; } = true;
    // ADR-069 §5, §9 pkt 12: podpowiedź rejestrów VAT i oznaczenia JPK rodzaju dokumentu.
    public int? DefaultSaleVatRegisterId { get; set; }
    public int? DefaultPurchaseVatRegisterId { get; set; }
    public string? JpkProofCode { get; set; }
    public string? JpkNoKsefMarker { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class NumberingSeries : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public string? Pattern { get; set; }
    public string? ResetPeriod { get; set; }
    public string? DateSource { get; set; }
    // ADR-092 §11.24: program pilnuje, żeby w numeracji nie było luk — włącza użytkownik.
    public bool CheckContinuity { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class NumberingCounter
{
    public int Id { get; private set; }
    public int NumberingSeriesId { get; set; }
    public int PeriodKey { get; set; }
    public int LastNumber { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class DocumentLine
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int? LineNumber { get; set; }
    public int? ProductId { get; set; }
    public string? Name { get; set; }
    public string? Unit { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitPriceNet { get; set; }
    public decimal? UnitPriceGross { get; set; }
    public int? VatCategoryId { get; set; }
    public int? VatRateId { get; set; }
    public int? AccountingCategoryId { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal? GrossAmount { get; set; }
    public string? LineUid { get; set; }
    public DateOnly? LineSaleDate { get; set; }
    public string? ProductIndex { get; set; }
    public string? Gtin { get; set; }
    public string? Pkwiu { get; set; }
    public string? Cn { get; set; }
    public string? Pkob { get; set; }
    public decimal? Discount { get; set; }
    public decimal? OssVatRate { get; set; }
    public bool Annex15 { get; set; }
    public decimal? ExciseAmount { get; set; }
    public int? GtuCodeId { get; set; }
    public int? ProcedureCodeId { get; set; }
    public bool IsBeforeCorrection { get; set; }
}

public sealed class DocumentVatSummary
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int VatCategoryId { get; set; }
    public int? VatRateId { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal? VatAmountPLN { get; set; }
}

public sealed class DocumentParty
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int PartyRoleId { get; set; }
    public int ContractorId { get; set; }
    public decimal? Share { get; set; }
}

// ADR-112: numer, przy którym dokument został po naprawie numeru na karcie kontrahenta. Bez wiersza obowiązuje numer z karty.
public sealed class DocumentPartyNumber
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int ContractorId { get; set; }
    public string? TaxId { get; set; }
    public string? VatEuId { get; set; }
}

public sealed class DocumentPartyRole : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public string? FaElement { get; set; }
    public byte? FaRoleCode { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class DocumentRelation
{
    public int Id { get; private set; }
    // Dokument późniejszy wskazuje wcześniejszy (ADR-049 pkt 3.7).
    public int DocumentId { get; set; }
    public int? RelatedDocumentId { get; set; }
    public int RelationKindId { get; set; }
    public string? RelatedNumber { get; set; }
    public DateOnly? RelatedIssueDate { get; set; }
    public string? RelatedKsefNumber { get; set; }
    public string? CorrectionReason { get; set; }
    public byte? CorrectionEffect { get; set; }
    public string? CorrectedPeriod { get; set; }
    public string? CorrectedNumberFixed { get; set; }
    public decimal? TotalAmountBeforeCorrection { get; set; }
}

public sealed class DocumentRelationKind : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class DocumentDescription
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int? DocumentLineId { get; set; }
    public int DescriptionKindId { get; set; }
    public string? Key { get; set; }
    public string? Value { get; set; }
    public DateOnly? ReferenceDate { get; set; }
}

public sealed class DocumentDescriptionKind : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public string? FaField { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class DocumentBankAccount
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int ContractorBankAccountId { get; set; }
    public bool IsFactorAccount { get; set; }
}

public sealed class DocumentPayment
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public string PaymentKind { get; set; } = DocumentPaymentKind.Due;
    public DateOnly? Date { get; set; }
    public decimal? Amount { get; set; }
    public string? PaymentMethodCode { get; set; }
    public int? TermCount { get; set; }
    public string? TermUnit { get; set; }
    public string? TermEvent { get; set; }
}

public sealed class DocumentSettlement
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public string SettlementKind { get; set; } = DocumentSettlementKind.Charge;
    public decimal? Amount { get; set; }
    public string? Reason { get; set; }
}

public sealed class DocumentExchangeRate
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int ExchangeRateKindId { get; set; }
    public decimal? Rate { get; set; }
    public int? DocumentLineId { get; set; }
    public int? DocumentPaymentId { get; set; }
    public DateOnly? RateDate { get; set; }
    public string? RateTable { get; set; }
    // ADR-095: kurs wpisany przez program — tylko taki program sam zastępuje.
    public bool IsAutomatic { get; set; }
}

public sealed class ExchangeRateKind : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class VatRate : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public decimal? Rate { get; set; }
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class VatCategory : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public bool RequiresVatEu { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class VatFaMapping : ITrackedEntity
{
    public int Id { get; private set; }
    public int VatCategoryId { get; set; }
    public int? VatRateId { get; set; }
    public string? SchemaVersion { get; set; }
    public string? NetField { get; set; }
    public string? VatField { get; set; }
    public string? VatPlnField { get; set; }
    public string? LineRateCode { get; set; }
    public string? AnnotationField { get; set; }
    // ADR-069 §7.5: wiersze wzoru JPK_V7(3) — pole „w tym”, pola strony nabywcy i sprzedaż poza JPK_V7.
    public string? NetSubsetField { get; set; }
    public string? BuyerNetField { get; set; }
    public string? BuyerVatField { get; set; }
    public bool OutsideJpk { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class GtuCode : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class ProcedureCode : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class AccountingCategory : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public string? Account { get; set; }
    // ADR-082 §2: pole księgi (IncomeTaxRules.KpirFields), znacznik kosztu B+R i stawka ryczałtu (IncomeTaxRules.LumpSumRates).
    public string? KpirField { get; set; }
    public bool ResearchCost { get; set; }
    public decimal? LumpSumRate { get; set; }
    // ADR-082 §9: procent wydatku będący kosztem podatkowym (samochód osobowy 75%); puste — cały wydatek.
    public decimal? CostPercent { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public static class ProductKind
{
    public const string Goods = "Goods", Service = "Service";
}

public sealed class Product : ITrackedEntity
{
    public int Id { get; private set; }
    public string? Code { get; set; }
    public string Name { get; set; } = "";
    public int? ProductGroupId { get; set; }
    public string? ProductType { get; set; }
    public string? Unit { get; set; }
    public int? VatRateId { get; set; }
    public int? VatCategoryId { get; set; }
    // ADR-092 §4.7 B: kategoria księgowa zależy od strony — ten sam towar kupiony jest kosztem, a sprzedany przychodem.
    public int? SaleAccountingCategoryId { get; set; }
    public int? PurchaseAccountingCategoryId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Gtin { get; set; }
    public string? Pkwiu { get; set; }
    public string? Cn { get; set; }
    public string? Pkob { get; set; }
    public int? GtuCodeId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class ProductGroup : ITrackedEntity
{
    public int Id { get; private set; }
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public int? ParentId { get; set; }
    public int? VatRateId { get; set; }
    public int? VatCategoryId { get; set; }
    public int? SaleAccountingCategoryId { get; set; }
    public int? PurchaseAccountingCategoryId { get; set; }
    public bool IsActive { get; set; } = true;
    public int? GtuCodeId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Niezmienna historia zmian dokumentów, słowników dokumentów i towarów (ADR-049).
// Bez FK do dokumentu: historia zostaje także po usunięciu dokumentu.
public sealed class DocumentChange
{
    private DocumentChange() { }

    public DocumentChange(string recordType, int recordId, Guid actorId, Guid actorIssuerId, string actorName,
        DateTimeOffset occurredAtUtc, string correlationId, string? beforeJson, string? afterJson)
    {
        if (beforeJson is null && afterJson is null) throw new ArgumentException("Brak stanu przed i po zmianie.");
        Id = Guid.NewGuid();
        RecordType = EntityText.Required(recordType, 32, nameof(recordType));
        RecordId = recordId;
        ActorId = EntityText.Id(actorId, nameof(actorId));
        ActorIssuerId = EntityText.Id(actorIssuerId, nameof(actorIssuerId));
        ActorName = EntityText.Required(actorName, 256, nameof(actorName));
        OccurredAtUtc = occurredAtUtc;
        CorrelationId = EntityText.Required(correlationId, 128, nameof(correlationId));
        BeforeJson = beforeJson;
        AfterJson = afterJson;
        Operation = beforeJson is null ? "Create" : afterJson is null ? "Delete" : "Update";
    }

    public Guid Id { get; private set; }
    public string RecordType { get; private set; } = "";
    public int RecordId { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid ActorIssuerId { get; private set; }
    public string ActorName { get; private set; } = "";
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public string CorrelationId { get; private set; } = "";
    public string Operation { get; private set; } = "";
    public string? BeforeJson { get; private set; }
    public string? AfterJson { get; private set; }
}
