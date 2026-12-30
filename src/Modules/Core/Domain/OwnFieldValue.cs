namespace Vatowiec.Core.Domain;

// ADR-089 §5 i §12: wartość pola własnego przy rekordzie firmy — dokładnie jednym ze wskazanych niżej (kolumnę miejsca podaje OwnFieldRecords).
// Definicje pól są wspólne dla instalacji (baza systemowa, tax.OwnFields), więc pole wskazują miejsce i nazwa.
public sealed class OwnFieldValue : ITrackedEntity
{
    public int Id { get; private set; }
    public string Name { get; set; } = "";
    public int? KpirEntryId { get; set; }
    public int? RevenueEntryId { get; set; }
    public int? AssetId { get; set; }
    public int? ContractorId { get; set; }
    public int? AddressId { get; set; }
    public int? ContactId { get; set; }
    public int? BankAccountId { get; set; }
    public int? ProductId { get; set; }
    public int? ProductGroupId { get; set; }
    public int? DocumentId { get; set; }
    public int? DocumentLineId { get; set; }
    public int? VatEntryId { get; set; }
    public int? InventoryId { get; set; }
    public decimal? Amount { get; set; }
    public string? Text { get; set; }
    public DateOnly? Date { get; set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}

// ADR-089 §4 pkt 4: definicja, według której powstał plik. DefinitionId — własna definicja instalacji (null — wzór programu), bez FK do bazy systemowej.
public sealed class DeclarationDefinition
{
    public int DeclarationId { get; set; }
    public int? DefinitionId { get; set; }
    public string Name { get; set; } = "";
    public bool AuthData { get; set; }
    public string ContentJson { get; set; } = "";
}
