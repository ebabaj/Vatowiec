namespace Vatowiec.Core.Domain;

// ADR-087 §3.1: karta środka trwałego, wartości niematerialnej albo wyposażenia. Składniki wartości i zasady odpisów należą do karty —
// zapisuje się je razem z nią, pod jej wersją.
public sealed class Asset : ITrackedEntity
{
    public int Id { get; private set; }
    public string InventoryNumber { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "FixedAsset";
    public string? ClassSymbol { get; set; }
    public string? IntangibleKind { get; set; }
    public DateOnly? AcquiredOn { get; set; }
    public DateOnly? AcceptedOn { get; set; }
    public DateOnly? EnteredOn { get; set; }
    public string? AcquisitionKind { get; set; }
    public int? DocumentId { get; set; }
    public string? DocumentNumber { get; set; }
    public string? KsefNumber { get; set; }
    public string? AcceptanceNumber { get; set; }
    public string? Place { get; set; }
    public string? Person { get; set; }
    public decimal OwnershipShare { get; set; } = 100;
    public string? CarKind { get; set; }
    public decimal? CarLimit { get; set; }
    public decimal Subsidy { get; set; }
    public decimal? DeductedVat { get; set; }
    public bool IsNew { get; set; }
    public bool IsUsed { get; set; }
    public bool Reclassified { get; set; }
    public bool CostInLedgerAccepted { get; set; }
    public string? Notes { get; set; }
    public List<AssetValuePart> ValueItems { get; private set; } = [];
    public List<AssetMethod> Methods { get; private set; } = [];
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

public sealed class AssetValuePart
{
    public int Ordinal { get; set; }
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
    public int? DocumentId { get; set; }
    public string? DocumentNumber { get; set; }
}

// Zasady odpisów od miesiąca FromPeriod (kody — SharedContracts.DepreciationMethods i pokrewne).
public sealed class AssetMethod
{
    public int FromPeriod { get; set; }
    public string Method { get; set; } = "";
    public decimal? Rate { get; set; }
    public decimal Factor { get; set; } = 1;
    public int? Months { get; set; }
    public string Frequency { get; set; } = "Monthly";
    public string? OneOffLimit { get; set; }
    public decimal? OneOffAmount { get; set; }
    public int? OneOffPeriod { get; set; }
    public string? RestMethod { get; set; }
    public decimal BusinessShare { get; set; } = 100;
    public byte? SeasonFrom { get; set; }
    public byte? SeasonTo { get; set; }
    public bool SeasonFullRate { get; set; }
    public string? Notes { get; set; }
}

// Zdarzenie po przyjęciu środka — dopisywane, nigdy zmieniane; cofa je zdarzenie Reversal.
public sealed class AssetEvent
{
    public int Id { get; private set; }
    public int AssetId { get; set; }
    public string Kind { get; set; } = "";
    public DateOnly Date { get; set; }
    public int FromPeriod { get; set; }
    public int? ToPeriod { get; set; }
    public decimal? Amount { get; set; }
    public bool ResidualExcluded { get; set; }
    public int? DocumentId { get; set; }
    public string? DocumentNumber { get; set; }
    public string? Notes { get; set; }
    public int? ReversesEventId { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

// Zatwierdzone „Odpisy miesiąca” albo korekta: w miesiącu z księgą ma dokument i wpis, na ryczałcie — nie.
public sealed class AssetStatement
{
    public int Id { get; private set; }
    public int Period { get; set; }
    public string Kind { get; set; } = "Monthly";
    public string Number { get; set; } = "";
    public bool InLedger { get; set; }
    public decimal Amount { get; set; }
    public decimal Cost { get; set; }
    public int? DocumentId { get; set; }
    public string? Notes { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}

// Zapisany odpis (wyzwalacz nie pozwala go zmienić; wycofanie usuwa całe zestawienie). InputJson — dane i reguły użyte do obliczenia.
public sealed class AssetWriteOff
{
    public int Id { get; private set; }
    public int AssetId { get; set; }
    public int? StatementId { get; set; }
    public int Period { get; set; }
    public string Kind { get; set; } = "Regular";
    public decimal Amount { get; set; }
    public decimal Cost { get; set; }
    // Dokument kosztu odpisu sprzed prowadzenia kartoteki (import ze starego programu); odpis z zestawienia ma dokument zestawienia.
    public int? DocumentId { get; set; }
    public string? InputJson { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
