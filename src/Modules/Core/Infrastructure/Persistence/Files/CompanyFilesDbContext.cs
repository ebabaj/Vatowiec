using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Vatowiec.Core.Infrastructure.Persistence.Files;

// ADR-073: roczna baza plików firmy (Vatowiec_<Firma>_Pliki_<RRRR>). Osobny kontekst i osobne migracje;
// bazę zakłada i migruje wyłącznie usługa Operations, API tylko zapisuje i czyta pliki.
public sealed class CompanyFilesDbContext(DbContextOptions<CompanyFilesDbContext> options) : DbContext(options)
{
    public DbSet<FileStoreIdentity> Identity => Set<FileStoreIdentity>();
    public DbSet<StoredFile> Files => Set<StoredFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FileStoreIdentity>(b =>
        {
            b.ToTable("Store", "files", t =>
            {
                t.HasCheckConstraint("CK_Store_Single", "[Id] = 1");
                t.HasCheckConstraint("CK_Store_Year", "[Year] BETWEEN 2000 AND 9999");
            });
            b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.CreatedAtUtc).HasColumnType("datetimeoffset(7)");
        });
        modelBuilder.Entity<StoredFile>(b =>
        {
            b.ToTable("Files", "files", t => t.HasCheckConstraint("CK_Files_Size", "[Size] = DATALENGTH([Content])"));
            b.HasKey(x => x.Sha256);
            b.Property(x => x.Sha256).HasColumnType("binary(32)");
            b.Property(x => x.Content).HasColumnType("varbinary(max)");
            b.Property(x => x.ContentType).HasColumnType("varchar(100)");
            b.Property(x => x.FileName).HasMaxLength(260);
            b.Property(x => x.ActorName).HasMaxLength(256);
            b.Property(x => x.CreatedAtUtc).HasColumnType("datetimeoffset(7)");
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Guard();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Guard();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Pliki są niezmienne (w bazie pilnuje tego także wyzwalacz); tożsamości bazy nie zmienia się.
    private void Guard()
    {
        ChangeTracker.DetectChanges();
        if (ChangeTracker.Entries<StoredFile>().Any(x => x.State == EntityState.Modified))
            throw new InvalidOperationException("Plik w magazynie jest niezmienny.");
        if (ChangeTracker.Entries<FileStoreIdentity>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Nie zmienia się tożsamości bazy plików.");
    }
}

// Jeden wiersz: do której firmy i którego roku należy baza (sprawdzane przy każdym otwarciu przez API).
public sealed class FileStoreIdentity
{
    public byte Id { get; set; } = 1;
    public Guid CompanyId { get; set; }
    public short Year { get; set; }
    public Guid OperationId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

// Plik identyfikowany skrótem SHA-256 treści: ten sam plik zapisany drugi raz nie zajmuje miejsca.
public sealed class StoredFile
{
    public byte[] Sha256 { get; set; } = [];
    public byte[] Content { get; set; } = [];
    public long Size { get; set; }
    public string? ContentType { get; set; }
    public string? FileName { get; set; }
    public Guid ActorId { get; set; }
    public Guid ActorIssuerId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class CompanyFilesDbContextFactory : IDesignTimeDbContextFactory<CompanyFilesDbContext>
{
    public CompanyFilesDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CompanyFilesDbContext>().UseSqlServer().Options);
}
