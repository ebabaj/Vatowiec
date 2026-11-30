using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-053: integracja z FakturaXL. FK bez kaskad, jak w ADR-049.
internal sealed class FakturaXlConfigurationMapping : IEntityTypeConfiguration<FakturaXlConfiguration>
{
    public void Configure(EntityTypeBuilder<FakturaXlConfiguration> b)
    {
        b.ToTable("FakturaXlConfiguration", "security", t => t.HasCheckConstraint("CK_FakturaXl_Singleton", "[SingletonKey] = 1"));
        b.HasKey(x => x.SingletonKey);
        b.Property(x => x.SingletonKey).ValueGeneratedNever();
        b.Property(x => x.ProtectedApiToken).HasColumnType("nvarchar(max)");
        b.Property(x => x.RowVersion).IsRowVersion();
    }
}

internal sealed class FakturaXlFetchConfiguration : IEntityTypeConfiguration<FakturaXlFetch>
{
    public void Configure(EntityTypeBuilder<FakturaXlFetch> b)
    {
        b.ToTable("FakturaXlFetches", "doc", t =>
        {
            t.HasCheckConstraint("CK_FakturaXlFetches_Status", "[Status] IN ('Running','Ready','Failed','Saved')");
            t.HasCheckConstraint("CK_FakturaXlFetches_Period", VatRegisterModel.PeriodCheck);
            t.HasCheckConstraint("CK_FakturaXlFetches_Progress", "[Total] >= 0 AND [Done] >= 0");
            t.HasCheckConstraint("CK_FakturaXlFetches_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Status).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Error).HasMaxLength(1000);
        b.Property(x => x.ActorName).HasMaxLength(256);
        DocumentModel.Tracked(b);
        b.HasOne<VatRegisterImport>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.CreatedAtUtc });
    }
}

internal sealed class FakturaXlFetchDocumentConfiguration : IEntityTypeConfiguration<FakturaXlFetchDocument>
{
    public void Configure(EntityTypeBuilder<FakturaXlFetchDocument> b)
    {
        b.ToTable("FakturaXlFetchDocuments", "doc", t => t.HasCheckConstraint("CK_FakturaXlFetchDocuments_Hash", "LEN([ContentHash]) = 64"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.ContentXml).HasColumnType("nvarchar(max)");
        b.Property(x => x.ContentHash).HasColumnType("char(64)").UseCollation(DocumentModel.Bin2);
        b.HasOne<FakturaXlFetch>().WithMany().HasForeignKey(x => x.FetchId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.FetchId, x.ExternalId }).IsUnique();
    }
}

internal sealed class FakturaXlDocumentLinkConfiguration : IEntityTypeConfiguration<FakturaXlDocumentLink>
{
    public void Configure(EntityTypeBuilder<FakturaXlDocumentLink> b)
    {
        b.ToTable("FakturaXlDocuments", "doc", t => t.HasCheckConstraint("CK_FakturaXlDocuments_Hash", "LEN([ContentHash]) = 64"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.ContentHash).HasColumnType("char(64)").UseCollation(DocumentModel.Bin2);
        DocumentModel.Tracked(b);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegisterImport>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.DocumentId).IsUnique();
        b.HasIndex(x => x.ExternalId).IsUnique();
    }
}
