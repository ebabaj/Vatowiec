using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-055: skrzynka faktur z KSeF. FK bez kaskad, jak w ADR-049.
internal sealed class KsefConfigurationMapping : IEntityTypeConfiguration<KsefConfiguration>
{
    public void Configure(EntityTypeBuilder<KsefConfiguration> b)
    {
        b.ToTable("KsefConfiguration", "security", t =>
        {
            t.HasCheckConstraint("CK_KsefConfiguration_Singleton", "[Id] = 1");
            t.HasCheckConstraint("CK_KsefConfiguration_Environment", "[Environment] IN ('Production','Demo','Test')");
            t.HasCheckConstraint("CK_KsefConfiguration_Interval", $"[IntervalMinutes] BETWEEN {KsefConfiguration.MinInterval} AND {KsefConfiguration.MaxInterval}");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Environment).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.ProtectedToken).HasColumnType("varbinary(max)");
        b.Property(x => x.ProtectedCertificate).HasColumnType("varbinary(max)");
        b.Property(x => x.CertificateName).HasMaxLength(256);
        b.Ignore(x => x.CanLogIn);
        b.Property(x => x.RowVersion).IsRowVersion();
    }
}

internal sealed class KsefDownloadConfiguration : IEntityTypeConfiguration<KsefDownload>
{
    public void Configure(EntityTypeBuilder<KsefDownload> b)
    {
        b.ToTable("Downloads", "ksef", t =>
        {
            t.HasCheckConstraint("CK_KsefDownloads_Trigger", "[Trigger] IN ('Schedule','Manual')");
            t.HasCheckConstraint("CK_KsefDownloads_Status", "[Status] IN ('Requested','Running','Done','Failed')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Trigger).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Status).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.ErrorCode).HasColumnType("varchar(50)");
        b.Property(x => x.ErrorText).HasMaxLength(500);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.HasIndex(x => new { x.Status, x.RequestedAtUtc });
    }
}

internal sealed class KsefInvoiceConfiguration : IEntityTypeConfiguration<KsefInvoice>
{
    public void Configure(EntityTypeBuilder<KsefInvoice> b)
    {
        b.ToTable("Invoices", "ksef", t => t.HasCheckConstraint("CK_KsefInvoices_Role", "[Role] IN ('Seller','Buyer')"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.KsefNumber).HasColumnType("varchar(36)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Role).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Content).HasColumnType("varbinary(max)");
        b.Property(x => x.InvoiceHash).HasColumnType("char(44)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.InvoiceNumber).HasMaxLength(256);
        b.Property(x => x.InvoiceType).HasColumnType("varchar(10)");
        b.Property(x => x.FormCode).HasColumnType("varchar(20)");
        b.Property(x => x.SellerNip).HasColumnType("varchar(10)");
        b.Property(x => x.SellerName).HasMaxLength(512);
        b.Property(x => x.BuyerIdType).HasColumnType("varchar(10)");
        b.Property(x => x.BuyerId).HasMaxLength(50);
        b.Property(x => x.BuyerName).HasMaxLength(512);
        b.Property(x => x.NetAmount).HasPrecision(18, 2);
        b.Property(x => x.VatAmount).HasPrecision(18, 2);
        b.Property(x => x.GrossAmount).HasPrecision(18, 2);
        b.Property(x => x.Currency).HasColumnType("char(3)");
        b.HasOne<KsefDownload>().WithMany().HasForeignKey(x => x.DownloadId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.KsefNumber, x.Role }).IsUnique();
        b.HasIndex(x => x.DocumentId).IsUnique().HasFilter("[DocumentId] IS NOT NULL");
        b.HasIndex(x => new { x.Role, x.IssueDate });
        b.HasIndex(x => new { x.Role, x.AcquisitionAtUtc });
    }
}

internal sealed class KsefSubmissionConfiguration : IEntityTypeConfiguration<KsefSubmission>
{
    public void Configure(EntityTypeBuilder<KsefSubmission> b)
    {
        b.ToTable("Submissions", "ksef", t =>
        {
            t.HasCheckConstraint("CK_KsefSubmissions_Environment", "[Environment] IN ('Production','Demo','Test')");
            t.HasCheckConstraint("CK_KsefSubmissions_Status", "[Status] IN ('Ready','Sending','Sent','Accepted','Rejected','Failed','Cancelled')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Environment).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Status).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.InvoiceNumber).HasMaxLength(256);
        b.Property(x => x.Content).HasColumnType("varbinary(max)");
        b.Property(x => x.ContentHash).HasColumnType("char(44)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SessionReference).HasColumnType("varchar(50)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.InvoiceReference).HasColumnType("varchar(50)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.StatusText).HasMaxLength(1000);
        b.Property(x => x.KsefNumber).HasColumnType("varchar(36)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.UpoSha256).HasColumnType("binary(32)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        // Jeden dokument nie może mieć dwóch trwających wysyłek.
        b.HasIndex(x => x.DocumentId).IsUnique().HasDatabaseName("UX_KsefSubmissions_Active").HasFilter("[DocumentId] IS NOT NULL AND [Status] IN ('Ready','Sending','Sent')");
        b.HasIndex(x => new { x.DocumentId, x.Id });
        b.HasIndex(x => new { x.Status, x.NextAttemptAtUtc });
    }
}
