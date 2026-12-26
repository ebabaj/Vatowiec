namespace Vatowiec.Core.Domain;

// ADR-081 §2.1: forma opodatkowania podatkiem dochodowym od miesiąca roku (kody — SharedContracts.IncomeTaxForms).
public sealed class TaxYearSetting : ITrackedEntity
{
    public int Id { get; private set; }
    public short Year { get; set; }
    public byte FromMonth { get; set; } = 1;
    public string IncomeTaxForm { get; set; } = "";
    public string? AdvancePayments { get; set; }
    public string? VatStatus { get; set; }
    // ADR-085: stawka podstawowa ryczałtu dla pozycji bez stawki; tylko przy formie LumpSum.
    public decimal? LumpSumRate { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public int Period => Year * 100 + FromMonth;
}

// ADR-081 §2.2: zamknięty miesiąc obszaru VAT albo PIT. Otwarcie = usunięcie wiersza (z audytem).
public sealed class ClosedPeriod
{
    public int Id { get; private set; }
    public string Area { get; set; } = "";
    public int Period { get; set; }
    public string? Notes { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset ClosedAtUtc { get; set; }
}

// ADR-100: termin, który użytkownik oznaczył jako zrobiony. Cofnięcie = usunięcie wiersza (z audytem). ContactId bez FK: usunięcie
// kontaktu właściciela nie może zależeć od starego oznaczenia.
public sealed class DeadlineMark
{
    public int Id { get; private set; }
    public string Kind { get; set; } = "";
    public int Period { get; set; }
    public int? ContactId { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset MarkedAtUtc { get; set; }
}

// ADR-103: pozycja zeznania rocznego wpisana przez użytkownika; pozostałe program wylicza z ksiąg za każdym razem. ContactId bez FK jak wyżej.
public sealed class TaxReturnEntry : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public short Year { get; set; }
    public string Form { get; set; } = "";
    public string Field { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-081 §2.3: zapłacona składka ZUS właściciela (społeczna albo zdrowotna).
public sealed class SocialContribution : ITrackedEntity
{
    public int Id { get; private set; }
    public int Period { get; set; }
    public DateOnly PaidOn { get; set; }
    public string Kind { get; set; } = "";
    public decimal Amount { get; set; }
    public string? PersonName { get; set; }
    public int? ContactId { get; set; }
    public string Treatment { get; set; } = "Deduct";
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-082 §3: wpis podatkowej księgi przychodów i rozchodów — projekcja dokumentu z kopią kolumn opisowych z chwili wpisu.
public sealed class KpirEntry : ITrackedEntity
{
    public int Id { get; private set; }
    public int DocumentId { get; set; }
    public int Period { get; set; }
    public DateOnly EventDate { get; set; }
    public string EntryKind { get; set; } = "Regular";
    public string? KsefNumber { get; set; }
    public string? ProofNumber { get; set; }
    public string? CounterpartyCountryCode { get; set; }
    public string? CounterpartyTaxId { get; set; }
    public string? CounterpartyName { get; set; }
    public string? CounterpartyAddress { get; set; }
    public string? Description { get; set; }
    public decimal? SalesRevenue { get; set; }
    public decimal? OtherRevenue { get; set; }
    public decimal? PurchaseGoods { get; set; }
    public decimal? IncidentalCosts { get; set; }
    public decimal? Salaries { get; set; }
    public decimal? OtherExpenses { get; set; }
    public decimal? FreeAmount { get; set; }
    public string? FreeText { get; set; }
    public decimal? ResearchAmount { get; set; }
    public string? ResearchDescription { get; set; }
    public string? Notes { get; set; }
    // ADR-080 §9 pkt 5: Lp. ze starego VATowca, liczona w nim od nowa w każdym miesiącu; 0 — przeniesiony wpis bez Lp., null — wpis Vatowca.
    public int? LegacyNumber { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-082 §8: spis z natury (remanent) — nagłówek z wersją wiersza; pozycje zastępowane w całości przy zapisie spisu.
public sealed class KpirInventory : ITrackedEntity
{
    public int Id { get; private set; }
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = "YearEnd";
    public string? OwnerName { get; set; }
    public string? Participants { get; set; }
    public decimal? Reduction22p { get; set; }
    public decimal? ReductionUnpaid { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class KpirInventoryItem
{
    public int Id { get; private set; }
    public int InventoryId { get; set; }
    public int Ordinal { get; set; }
    public string Kind { get; set; } = "TradeGoods";
    public string Name { get; set; } = "";
    public string? Unit { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? OriginalUnitPrice { get; set; }
    public bool IsForeign { get; set; }
    public string? ForeignOwner { get; set; }
    public string? Notes { get; set; }
}
