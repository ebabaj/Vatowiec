namespace Vatowiec.Core.Domain;

// ADR-085 §3.1: wpis ewidencji przychodów (ryczałt) z kopią kolumn opisowych z chwili wpisu; dokument jest opcjonalny.
public sealed class RevenueEntry : ITrackedEntity
{
    public int Id { get; private set; }
    public int? DocumentId { get; set; }
    public int Period { get; set; }
    public DateOnly EntryDate { get; set; }
    public DateOnly RevenueDate { get; set; }
    public string EntryKind { get; set; } = "Regular";
    public string? KsefNumber { get; set; }
    public string? ProofNumber { get; set; }
    public string? CounterpartyCountryCode { get; set; }
    public string? CounterpartyTaxId { get; set; }
    public string? Notes { get; set; }
    public int? LegacyNumber { get; set; } // Lp. ze starego VATowca, jak w KpirEntry
    public List<RevenueEntryAmount> Amounts { get; private set; } = [];
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Kwota wpisu według stawki ryczałtu (kolumny 7–15 wzoru).
public sealed class RevenueEntryAmount
{
    public decimal Rate { get; set; }
    public decimal Amount { get; set; }
}

// ADR-085 §4.1: wybór właściciela na rok — sposób wpłat i najem całego małżeństwa.
public sealed class LumpSumYear : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public short Year { get; set; }
    public string? Mode { get; set; }
    public bool JointRent { get; set; }
    // ADR-086 §7: sposób liczenia (SharedContracts.LumpSumMethods); puste — od początku roku.
    public string? Method { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-086 §6: wielkość z reguł podatkowych, której program sam nie zna — wpisana dla podatnika i roku (miesiąc pusty: na cały rok).
public sealed class TaxOwnValue : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public short Year { get; set; }
    public byte? Month { get; set; }
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Przychód właściciela z najmu prywatnego, z dnia otrzymania.
public sealed class PrivateRentRevenue : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public bool RelatedParty { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Kwota wpisana ręcznie do ryczałtu (kody — SharedContracts.LumpSumAdjustmentKinds); zawsze dodatnia.
public sealed class LumpSumAdjustment : ITrackedEntity
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public int Period { get; set; }
    public string Kind { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal? Rate { get; set; }
    public int? DocumentId { get; set; }
    public string? Description { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Wpłata ryczałtu za okres.
public sealed class LumpSumPayment : ITrackedEntity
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

// Zapisane rozliczenie ryczałtu okresu — niezmienne (wyzwalacz); ponowny zapis to kolejna wersja. RowsJson — obliczenie według
// stawek, InputJson — komplet danych wejściowych (LumpSumInput), z których reguły RulesVersion dają te same kwoty.
public sealed class LumpSumCalculation
{
    public int Id { get; private set; }
    public int ContactId { get; set; }
    public int Period { get; set; }
    public int Version { get; set; }
    public string Mode { get; set; } = "";
    public string? Method { get; set; }
    public string RulesVersion { get; set; } = "";
    public decimal BusinessRevenue { get; set; }
    public decimal RentRevenue { get; set; }
    public decimal LossDeduction { get; set; }
    public decimal SocialDeduction { get; set; }
    public decimal OtherDeduction { get; set; }
    public decimal HealthDeduction { get; set; }
    public decimal UnpaidIncrease { get; set; }
    public decimal UnpaidDecrease { get; set; }
    public decimal TaxBase { get; set; }
    public decimal Tax { get; set; }
    public decimal DueEarlier { get; set; }
    public decimal Due { get; set; }
    public decimal PaidEarlier { get; set; }
    public decimal ToPay { get; set; }
    public string RowsJson { get; set; } = "";
    public string InputJson { get; set; } = "";
    // Kopia reguł i kroki obliczenia (ADR-086 §4); puste w rozliczeniach zapisanych wcześniej.
    public string? RulesJson { get; set; }
    public string? StepsJson { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset SavedAtUtc { get; set; }
}
