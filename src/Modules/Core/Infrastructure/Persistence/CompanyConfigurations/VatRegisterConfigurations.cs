using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-051: rejestr VAT i historia importów JPK. FK bez kaskad, jak w ADR-049.
internal static class VatRegisterModel
{
    public const string PeriodCheck = "[Period] BETWEEN 200001 AND 999912 AND [Period] % 100 BETWEEN 1 AND 12";
}

internal sealed class VatRegisterImportConfiguration : IEntityTypeConfiguration<VatRegisterImport>
{
    public void Configure(EntityTypeBuilder<VatRegisterImport> b)
    {
        b.ToTable("VatRegisterImports", "doc", t =>
        {
            t.HasCheckConstraint("CK_VatRegisterImports_Period", VatRegisterModel.PeriodCheck);
            t.HasCheckConstraint("CK_VatRegisterImports_FormCode", DocumentModel.NotBlank("FormCode"));
            t.HasCheckConstraint("CK_VatRegisterImports_FileHash", "LEN([FileHash]) = 64");
            t.HasCheckConstraint("CK_VatRegisterImports_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_VatRegisterImports_Replaced", "[ReplacedByImportId] IS NULL OR [ReplacedByImportId] <> [Id]");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.FormCode).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.FormVariant).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.FileName).HasMaxLength(260);
        b.Property(x => x.FileHash).HasColumnType("char(64)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SystemName).HasMaxLength(256);
        b.Property(x => x.FileCreatedAt).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.DateFrom).HasColumnType("date");
        b.Property(x => x.DateTo).HasColumnType("date");
        DocumentModel.Tracked(b);
        b.HasOne<VatRegisterImport>().WithMany().HasForeignKey(x => x.ReplacedByImportId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.Id }).IsDescending(false, true);
    }
}

internal sealed class VatRegisterEntryConfiguration : IEntityTypeConfiguration<VatRegisterEntry>
{
    public void Configure(EntityTypeBuilder<VatRegisterEntry> b)
    {
        b.ToTable("VatRegisterEntries", "doc", t =>
        {
            t.HasCheckConstraint("CK_VatRegisterEntries_Register", "[Register] IN ('Sale','Purchase')");
            t.HasCheckConstraint("CK_VatRegisterEntries_Period", VatRegisterModel.PeriodCheck);
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Register).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.PaymentDueDate).HasColumnType("date");
        b.Property(x => x.PaidDate).HasColumnType("date");
        DocumentModel.Tracked(b);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegisterImport>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.Register, x.LineNumber });
        b.HasIndex(x => x.DocumentId);
        b.HasIndex(x => x.ImportId);
    }
}

internal sealed class VatRegisterAmountConfiguration : IEntityTypeConfiguration<VatRegisterAmount>
{
    public void Configure(EntityTypeBuilder<VatRegisterAmount> b)
    {
        b.ToTable("VatRegisterAmounts", "doc", t => t.HasCheckConstraint("CK_VatRegisterAmounts_Field", DocumentModel.NotBlank("Field")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Field).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.EntryId, x.Field }).IsUnique();
    }
}

internal sealed class VatRegisterMarkerConfiguration : IEntityTypeConfiguration<VatRegisterMarker>
{
    public void Configure(EntityTypeBuilder<VatRegisterMarker> b)
    {
        b.ToTable("VatRegisterMarkers", "doc", t => t.HasCheckConstraint("CK_VatRegisterMarkers_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.EntryId, x.Code }).IsUnique();
    }
}

internal sealed class VatRegisterImportContractorConfiguration : IEntityTypeConfiguration<VatRegisterImportContractor>
{
    public void Configure(EntityTypeBuilder<VatRegisterImportContractor> b)
    {
        b.ToTable("VatRegisterImportContractors", "doc", t =>
            t.HasCheckConstraint("CK_VatRegisterImportContractors_GusStatus", "[GusStatus] IN ('Pending','Done','NotFound','Failed','Skipped','Choice')"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.GusStatus).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.CheckedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<VatRegisterImport>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ImportId, x.ContractorId }).IsUnique();
        b.HasIndex(x => x.GusStatus).HasFilter("[GusStatus] = 'Pending'");
    }
}
