namespace Vatowiec.Core.Domain;

// ADR-080 §3.3: przyjęta paczka z plikami starego VATowca. Sama paczka (ZIP) jest w bazie plików (ADR-073) i z niej czytają wszystkie kroki importu,
// więc rekordów starego programu nie kopiujemy do bazy firmy. ContentSha256 — skrót treści tabel: ta sama treść nie trafia do firmy drugi raz.
public sealed class LegacyImportBatch : ITrackedEntity
{
    public const string Open = "Open", Completed = "Completed";
    public int Id { get; private set; }
    public string SourceName { get; set; } = "";
    public byte[] ContentSha256 { get; set; } = [];
    public byte[] FileSha256 { get; set; } = [];
    public long FileSize { get; set; }
    public short FileStoreYear { get; set; }
    public string State { get; set; } = Open;
    public short? StartYear { get; set; } // od którego roku przenosimy dokumenty; null — cała historia
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}
