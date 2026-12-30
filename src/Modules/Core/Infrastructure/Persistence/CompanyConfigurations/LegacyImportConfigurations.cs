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
            t.HasCheckConstraint("CK_ImportBatches_StartYear", "[StartYear] IS NULL OR [StartYear] BETWEEN 1990 AND 2100");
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

internal sealed class LegacyMappingConfiguration : IEntityTypeConfiguration<LegacyMapping>
{
    public void Configure(EntityTypeBuilder<LegacyMapping> b)
    {
        b.ToTable("Mappings", "legacy", t =>
        {
            t.HasCheckConstraint("CK_Mappings_Kind", "[Kind] IN ('DocumentKind', 'AccountingCategory', 'Vat', 'Country', 'OwnField')");
            // Każdy rodzaj ma tylko własne pola; pusta kategoria księgi i pusty rejestr VAT to świadome decyzje „poza księgą” i „poza ewidencją”.
            t.HasCheckConstraint("CK_Mappings_Target",
                "([Kind] = 'DocumentKind' AND [DocumentKindId] IS NOT NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL)" +
                " OR ([Kind] = 'AccountingCategory' AND [DocumentKindId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL)" +
                " OR ([Kind] = 'Vat' AND [VatCategoryId] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [CountryCode] IS NULL)" +
                " OR ([Kind] = 'Country' AND [CountryCode] IS NOT NULL AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL)" +
                " OR ([Kind] = 'OwnField' AND [DocumentKindId] IS NULL AND [AccountingCategoryId] IS NULL AND [VatCategoryId] IS NULL AND [VatRateId] IS NULL AND [VatRegisterId] IS NULL AND [CountryCode] IS NULL)");
            t.HasCheckConstraint("CK_Mappings_OwnField", "[OwnFieldName] IS NULL OR [Kind] = 'OwnField'");
            t.HasCheckConstraint("CK_Mappings_ReceiptInvoice", "[IsReceiptInvoice] = 0 OR [Kind] = 'DocumentKind'");
            t.HasCheckConstraint("CK_Mappings_CountryCode", "[CountryCode] IS NULL OR [CountryCode] LIKE '[A-Z][A-Z]'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SourceKey).HasMaxLength(100).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.CountryCode).HasColumnType("char(2)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.OwnFieldName).HasMaxLength(64);
        DocumentModel.Tracked(b);
        b.HasIndex(x => new { x.Kind, x.SourceKey }).IsUnique();
        b.HasOne<DocumentKind>().WithMany().HasForeignKey(x => x.DocumentKindId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.AccountingCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegister>().WithMany().HasForeignKey(x => x.VatRegisterId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class LegacyContractorDecisionConfiguration : IEntityTypeConfiguration<LegacyContractorDecision>
{
    public void Configure(EntityTypeBuilder<LegacyContractorDecision> b)
    {
        b.ToTable("ContractorDecisions", "legacy", t =>
            t.HasCheckConstraint("CK_ContractorDecisions_Action",
                "([Action] IN ('Create', 'Skip') AND [ContractorId] IS NULL AND [SameAsKey] IS NULL) OR ([Action] = 'Link' AND [ContractorId] IS NOT NULL AND [SameAsKey] IS NULL)" +
                " OR ([Action] = 'SameAs' AND [ContractorId] IS NULL AND [SameAsKey] IS NOT NULL AND [SameAsKey] <> [SourceKey])"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.SourceKey).HasMaxLength(64).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Action).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SameAsKey).HasMaxLength(64).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Code).HasMaxLength(64);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.SourceKey).IsUnique();
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class LegacyDocumentDecisionConfiguration : IEntityTypeConfiguration<LegacyDocumentDecision>
{
    public void Configure(EntityTypeBuilder<LegacyDocumentDecision> b)
    {
        b.ToTable("DocumentDecisions", "legacy", t =>
            t.HasCheckConstraint("CK_DocumentDecisions_Action", "([Action] IN ('Create', 'Replace', 'Keep', 'Skip') AND [DocumentId] IS NULL) OR ([Action] = 'Link' AND [DocumentId] IS NOT NULL)"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.SourceKey).HasMaxLength(64).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Action).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.SourceKey).IsUnique();
    }
}

internal sealed class LegacyVatSettlementConfiguration : IEntityTypeConfiguration<LegacyVatSettlement>
{
    public void Configure(EntityTypeBuilder<LegacyVatSettlement> b)
    {
        b.ToTable("VatSettlements", "legacy", t =>
            t.HasCheckConstraint("CK_VatSettlements_Period", "[Period] BETWEEN 199001 AND 210012 AND [Period] % 100 BETWEEN 1 AND 12 AND ([IsQuarterly] = 0 OR [Period] % 100 IN (3, 6, 9, 12))"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.OutputTax).HasPrecision(18, 2);
        b.Property(x => x.InputTax).HasPrecision(18, 2);
        b.Property(x => x.CarryForward).HasPrecision(18, 2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => new { x.Period, x.IsQuarterly }).IsUnique();
        b.HasOne<LegacyImportBatch>().WithMany().HasForeignKey(x => x.ImportBatchId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class LegacyRecordLinkConfiguration : IEntityTypeConfiguration<LegacyRecordLink>
{
    public void Configure(EntityTypeBuilder<LegacyRecordLink> b)
    {
        b.ToTable("RecordLinks", "legacy", t => t.HasCheckConstraint("CK_RecordLinks_SourceKey", DocumentModel.NotBlank("SourceKey")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.SourceTable).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SourceKey).HasMaxLength(64).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.SourceHash).HasColumnType("binary(32)");
        b.Property(x => x.TargetType).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => new { x.SourceTable, x.SourceKey }).IsUnique();
        b.HasIndex(x => new { x.TargetType, x.TargetId });
        b.HasOne<LegacyImportBatch>().WithMany().HasForeignKey(x => x.ImportBatchId).OnDelete(DeleteBehavior.NoAction);
    }
}
