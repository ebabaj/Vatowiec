using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-087 §3.1: kartoteka środków — schemat asset.
internal sealed class AssetConfiguration : IEntityTypeConfiguration<Asset>
{
    public void Configure(EntityTypeBuilder<Asset> b)
    {
        b.ToTable("Assets", "asset", t =>
        {
            t.HasCheckConstraint("CK_Assets_InventoryNumber", DocumentModel.NotBlank("InventoryNumber"));
            t.HasCheckConstraint("CK_Assets_Name", DocumentModel.NotBlank("Name"));
            t.HasCheckConstraint("CK_Assets_Status", TaxPeriodModel.In("Status", AssetStatuses.All));
            t.HasCheckConstraint("CK_Assets_IntangibleKind", TaxPeriodModel.In("IntangibleKind", IntangibleKinds.All, true));
            t.HasCheckConstraint("CK_Assets_AcquisitionKind", TaxPeriodModel.In("AcquisitionKind", AssetAcquisitions.All, true));
            t.HasCheckConstraint("CK_Assets_CarKind", TaxPeriodModel.In("CarKind", AssetCarKinds.All, true));
            t.HasCheckConstraint("CK_Assets_OwnershipShare", "[OwnershipShare] > 0 AND [OwnershipShare] <= 100");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.InventoryNumber).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(256);
        b.Property(x => x.Status).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.ClassSymbol).HasMaxLength(3).IsUnicode(false);
        b.Property(x => x.IntangibleKind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.AcquisitionKind).HasMaxLength(1).IsUnicode(false);
        b.Property(x => x.DocumentNumber).HasMaxLength(256);
        b.Property(x => x.KsefNumber).HasMaxLength(64);
        b.Property(x => x.AcceptanceNumber).HasMaxLength(256);
        b.Property(x => x.Place).HasMaxLength(200);
        b.Property(x => x.Person).HasMaxLength(200);
        b.Property(x => x.OwnershipShare).HasPrecision(7, 4);
        b.Property(x => x.CarKind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.CarLimit).HasPrecision(18, 2);
        b.Property(x => x.Subsidy).HasPrecision(18, 2);
        b.Property(x => x.DeductedVat).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.OwnsMany(x => x.ValueItems, a =>
        {
            a.ToTable("AssetValueItems", "asset");
            a.WithOwner().HasForeignKey("AssetId");
            a.HasKey("AssetId", nameof(AssetValuePart.Ordinal));
            a.Property(x => x.Ordinal).ValueGeneratedNever();
            a.Property(x => x.Name).HasMaxLength(256);
            a.Property(x => x.Amount).HasPrecision(18, 2);
            a.Property(x => x.DocumentNumber).HasMaxLength(256);
            a.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        });
        b.OwnsMany(x => x.Methods, a =>
        {
            a.ToTable("AssetMethods", "asset", t =>
            {
                t.HasCheckConstraint("CK_AssetMethods_Period", "[FromPeriod] / 100 BETWEEN 1900 AND 9999 AND [FromPeriod] % 100 BETWEEN 1 AND 12");
                t.HasCheckConstraint("CK_AssetMethods_Method", TaxPeriodModel.In("Method", DepreciationMethods.All));
                t.HasCheckConstraint("CK_AssetMethods_Frequency", TaxPeriodModel.In("Frequency", DepreciationFrequencies.All));
                t.HasCheckConstraint("CK_AssetMethods_OneOffLimit", TaxPeriodModel.In("OneOffLimit", OneOffLimits.All, true));
                t.HasCheckConstraint("CK_AssetMethods_BusinessShare", "[BusinessShare] > 0 AND [BusinessShare] <= 100");
            });
            a.WithOwner().HasForeignKey("AssetId");
            a.HasKey("AssetId", nameof(AssetMethod.FromPeriod));
            a.Property(x => x.FromPeriod).ValueGeneratedNever();
            a.Property(x => x.Method).HasMaxLength(16).IsUnicode(false);
            a.Property(x => x.Rate).HasPrecision(7, 4);
            a.Property(x => x.Factor).HasPrecision(7, 4);
            a.Property(x => x.Frequency).HasMaxLength(16).IsUnicode(false);
            a.Property(x => x.OneOffLimit).HasMaxLength(16).IsUnicode(false);
            a.Property(x => x.OneOffAmount).HasPrecision(18, 2);
            a.Property(x => x.RestMethod).HasMaxLength(16).IsUnicode(false);
            a.Property(x => x.BusinessShare).HasPrecision(7, 4);
            a.Property(x => x.Notes).HasMaxLength(500);
        });
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.InventoryNumber).IsUnique();
        b.HasIndex(x => x.DocumentId);
    }
}

internal sealed class AssetEventConfiguration : IEntityTypeConfiguration<AssetEvent>
{
    public void Configure(EntityTypeBuilder<AssetEvent> b)
    {
        b.ToTable("AssetEvents", "asset", t =>
        {
            t.HasTrigger("TR_AssetEvents_Immutable");
            t.HasCheckConstraint("CK_AssetEvents_Kind", TaxPeriodModel.In("Kind", AssetEventKinds.All));
            t.HasCheckConstraint("CK_AssetEvents_Period",
                "[FromPeriod] / 100 BETWEEN 1900 AND 9999 AND [FromPeriod] % 100 BETWEEN 1 AND 12 AND ([ToPeriod] IS NULL OR [ToPeriod] >= [FromPeriod])");
            t.HasCheckConstraint("CK_AssetEvents_Reversal", "([Kind] = 'Reversal' AND [ReversesEventId] IS NOT NULL) OR ([Kind] <> 'Reversal' AND [ReversesEventId] IS NULL)");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.DocumentNumber).HasMaxLength(256);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.CreatedAtUtc).HasColumnType("datetimeoffset(7)");
        b.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AssetEvent>().WithMany().HasForeignKey(x => x.ReversesEventId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.AssetId);
        b.HasIndex(x => x.ReversesEventId).IsUnique().HasFilter("[ReversesEventId] IS NOT NULL");
    }
}

internal sealed class AssetStatementConfiguration : IEntityTypeConfiguration<AssetStatement>
{
    public void Configure(EntityTypeBuilder<AssetStatement> b)
    {
        b.ToTable("AssetStatements", "asset", t =>
        {
            t.HasCheckConstraint("CK_AssetStatements_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_AssetStatements_Kind", TaxPeriodModel.In("Kind", AssetStatementKinds.All));
            t.HasCheckConstraint("CK_AssetStatements_Document", "[InLedger] = 1 OR [DocumentId] IS NULL");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Number).HasMaxLength(64);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Cost).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.CreatedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.Number).IsUnique();
        b.HasIndex(x => x.Period);
        b.HasIndex(x => x.DocumentId).IsUnique().HasFilter("[DocumentId] IS NOT NULL");
    }
}

internal sealed class AssetWriteOffConfiguration : IEntityTypeConfiguration<AssetWriteOff>
{
    public void Configure(EntityTypeBuilder<AssetWriteOff> b)
    {
        b.ToTable("AssetWriteOffs", "asset", t =>
        {
            t.HasTrigger("TR_AssetWriteOffs_Immutable");
            t.HasCheckConstraint("CK_AssetWriteOffs_Period", "[Period] / 100 BETWEEN 1900 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12");
            t.HasCheckConstraint("CK_AssetWriteOffs_Kind", TaxPeriodModel.In("Kind", AssetWriteOffKinds.All));
            t.HasCheckConstraint("CK_AssetWriteOffs_Statement", "([Kind] = 'Opening' AND [StatementId] IS NULL) OR ([Kind] <> 'Opening' AND [StatementId] IS NOT NULL)");
            t.HasCheckConstraint("CK_AssetWriteOffs_Document", "[DocumentId] IS NULL OR [Kind] = 'Opening'");
            t.HasCheckConstraint("CK_AssetWriteOffs_Json", "[InputJson] IS NULL OR ISJSON([InputJson]) = 1");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Cost).HasPrecision(18, 2);
        b.Property(x => x.InputJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.CreatedAtUtc).HasColumnType("datetimeoffset(7)");
        b.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AssetStatement>().WithMany().HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.DocumentId);
        // Dwie osoby nie zatwierdzą tego samego odpisu drugi raz — pilnuje tego też baza.
        b.HasIndex(x => new { x.AssetId, x.Period, x.Kind }).IsUnique().HasFilter("[Kind] <> 'Correction'");
        b.HasIndex(x => x.StatementId);
    }
}
