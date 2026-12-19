namespace Vatowiec.Core.Domain;

// ADR-084 §5: dane zaliczek na podatek dochodowy. Podatnikiem jest kontakt „Właściciel” własnej firmy (ContactId).

// Strata z lat ubiegłych (art. 9 ust. 3 ustawy o PIT) z odliczeniami w kolejnych latach.
public sealed class TaxLoss : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public short Year { get; set; }
    public decimal Amount { get; set; }
    public decimal DeductedBefore { get; set; }
    public bool OneTimeUsed { get; set; }
    public string? Notes { get; set; }
    public List<TaxLossDeduction> Deductions { get; private set; } = [];
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class TaxLossDeduction
{
    public short Year { get; set; }
    public decimal Amount { get; set; }
    public string Kind { get; set; } = "";
}

// Kwota wpisana ręcznie do zaliczki okresu (kody — SharedContracts.TaxAdjustmentKinds); zawsze dodatnia.
public sealed class TaxAdjustment : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public int Period { get; set; }
    public string Kind { get; set; } = "";
    public decimal Amount { get; set; }
    public int? DocumentId { get; set; }
    public string? Description { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Dochód z zeznania — podstawa zaliczek uproszczonych od miesiąca (art. 44 ust. 6b i 6f).
public sealed class TaxSimplifiedBase : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public int FromPeriod { get; set; }
    public short ReturnYear { get; set; }
    public decimal Income { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Wpłata zaliczki za okres.
public sealed class IncomeTaxPayment : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public int Period { get; set; }
    public DateOnly PaidOn { get; set; }
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Zapisane rozliczenie okresu — niezmienne (wyzwalacz); ponowny zapis tworzy kolejną wersję. InputJson zawiera komplet danych
// wejściowych (IncomeTaxInput), z których wersja reguł RulesVersion daje te same kwoty.
public sealed class IncomeTaxCalculation
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public int Period { get; set; }
    public int Version { get; set; }
    public string Form { get; set; } = "";
    public string Mode { get; set; } = "";
    public string RulesVersion { get; set; } = "";
    public decimal Revenue { get; set; }
    public decimal Costs { get; set; }
    public decimal OtherRevenue { get; set; }
    public decimal OtherCosts { get; set; }
    public decimal InventoryDifference { get; set; }
    public bool YearEndInventory { get; set; }
    public decimal Income { get; set; }
    public decimal LossDeduction { get; set; }
    public decimal SocialDeduction { get; set; }
    public decimal HealthDeduction { get; set; }
    public decimal OtherDeduction { get; set; }
    public decimal UnpaidIncrease { get; set; }
    public decimal UnpaidDecrease { get; set; }
    public decimal TaxBase { get; set; }
    public decimal Tax { get; set; }
    public decimal DueEarlier { get; set; }
    public decimal Due { get; set; }
    public decimal PaidEarlier { get; set; }
    public decimal ToPay { get; set; }
    public decimal? SimplifiedIncome { get; set; }
    public short? SimplifiedReturnYear { get; set; }
    public string InputJson { get; set; } = "";
    // Kopia reguł i kroki obliczenia (ADR-086 §4); puste w rozliczeniach zapisanych wcześniej.
    public string? RulesJson { get; set; }
    public string? StepsJson { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset SavedAtUtc { get; set; }
}
