using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-080: import historii ze starego VATowca (schemat legacy).
internal sealed class LegacyImportBatchConfiguration : IEntityTypeConfiguration<LegacyImportBatch>
{
    public void Configure(EntityTypeBuilder<LegacyImportBatch> b)
    {
        b.ToTable("ImportBatches", "legacy", t =>
        {
            t.HasCheckConstraint("CK_ImportBatches_SourceName", DocumentModel.NotBlank("SourceName"));
            t.HasCheckConstraint("CK_ImportBatches_State", "[State] IN ('Open', 'Completed')");
            t.HasCheckConstraint("CK_ImportBatches_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.SourceName).HasMaxLength(200);
        b.Property(x => x.ContentSha256).HasColumnType("binary(32)");
        b.Property(x => x.FileSha256).HasColumnType("binary(32)");
        b.Property(x => x.State).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.ActorName).HasMaxLength(256);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.ContentSha256).IsUnique();
    }
}
