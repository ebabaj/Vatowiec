using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-049: tabele dokumentów. Wszystkie FK bez kaskad (NoAction); wartości ze wzoru FA(3)
// bez CHECK, CHECK tylko dla wartości wewnętrznych Vatowca. Kody w kolacji BIN2.
internal static class DocumentModel
{
    public const string Bin2 = "Latin1_General_100_BIN2";

    public static void Tracked<T>(EntityTypeBuilder<T> b) where T : class, ITrackedEntity
    {
        b.Property(x => x.CreatedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.UpdatedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.RowVersion).IsRowVersion();
    }

    public static string NotBlank(string column) => $"LEN(LTRIM(RTRIM([{column}]))) > 0";
}

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> b)
    {
        b.ToTable("Documents", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.KsefNumber).HasColumnType("varchar(36)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.IssueDate).HasColumnType("date");
        b.Property(x => x.IssuePlace).HasMaxLength(256);
        b.Property(x => x.Number).HasMaxLength(256);
        b.Property(x => x.SaleDate).HasColumnType("date");
        b.Property(x => x.PeriodFrom).HasColumnType("date");
        b.Property(x => x.PeriodTo).HasColumnType("date");
        b.Property(x => x.TotalAmount).HasPrecision(18, 2);
        b.Property(x => x.KsefAssignedAt).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.ReceivedDate).HasColumnType("date");
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.NumberNormalized).HasMaxLength(256)
            .HasComputedColumnSql("CAST(UPPER(REPLACE([Number], N' ', N'')) AS nvarchar(256))", stored: true);
        b.Property(x => x.Description).HasMaxLength(256);
        b.Property(x => x.InternalNumber).HasMaxLength(100);
        b.Property(x => x.Attention).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<DocumentKind>().WithMany().HasForeignKey(x => x.DocumentKindId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyCode).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.AuthorContractorId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.KsefNumber).IsUnique().HasFilter("[KsefNumber] IS NOT NULL");
        b.HasIndex(x => new { x.DocumentKindId, x.IssueDate, x.Id }).IsDescending(false, true, false);
        b.HasIndex(x => new { x.AuthorContractorId, x.NumberNormalized });
        b.HasIndex(x => x.InternalNumber);
    }
}

internal sealed class DocumentKindConfiguration : IEntityTypeConfiguration<DocumentKind>
{
    public void Configure(EntityTypeBuilder<DocumentKind> b)
    {
        b.ToTable("DocumentKinds", "doc", t =>
        {
            t.HasCheckConstraint("CK_DocumentKinds_Symbol", DocumentModel.NotBlank("Symbol"));
            t.HasCheckConstraint("CK_DocumentKinds_Direction", "[Direction] IN ('Sale','Purchase','Internal')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Symbol).HasMaxLength(16).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Direction).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.InvoiceKind).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Symbol).IsUnique();
        b.HasOne<DocumentKind>().WithMany().HasForeignKey(x => x.CorrectionKindId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<NumberingSeries>().WithMany().HasForeignKey(x => x.NumberingSeriesId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<NumberingSeries>().WithMany().HasForeignKey(x => x.DocumentNumberSeriesId).OnDelete(DeleteBehavior.NoAction);
        // ADR-069 §5, §9 pkt 4 i 12. Zgodność rodzaju rejestru (Sale/Purchase) pilnuje API słowników.
        b.HasOne<VatRegister>().WithMany().HasForeignKey(x => x.DefaultSaleVatRegisterId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegister>().WithMany().HasForeignKey(x => x.DefaultPurchaseVatRegisterId).OnDelete(DeleteBehavior.NoAction);
        b.Property(x => x.JpkProofCode).HasColumnType("varchar(8)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.JpkNoKsefMarker).HasColumnType("varchar(8)").UseCollation(DocumentModel.Bin2);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("CK_DocumentKinds_JpkProofCode", "[JpkProofCode] IS NULL OR [JpkProofCode] IN ('RO','WEW','VAT_RR')");
            t.HasCheckConstraint("CK_DocumentKinds_JpkNoKsefMarker", "[JpkNoKsefMarker] IS NULL OR [JpkNoKsefMarker] IN ('BFK','DI')");
        });
        b.HasData(DocumentSeed.Kinds());
    }
}

internal sealed class NumberingSeriesConfiguration : IEntityTypeConfiguration<NumberingSeries>
{
    public void Configure(EntityTypeBuilder<NumberingSeries> b)
    {
        b.ToTable("NumberingSeries", "doc", t =>
        {
            t.HasCheckConstraint("CK_NumberingSeries_Code", DocumentModel.NotBlank("Code"));
            t.HasCheckConstraint("CK_NumberingSeries_ResetPeriod", "[ResetPeriod] IS NULL OR [ResetPeriod] IN ('None','Year','Month')");
            t.HasCheckConstraint("CK_NumberingSeries_DateSource", "[DateSource] IS NULL OR [DateSource] IN ('IssueDate','ReceivedDate','SaleDate')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasMaxLength(16).UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Pattern).HasMaxLength(100);
        b.Property(x => x.ResetPeriod).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.DateSource).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.CheckContinuity).HasDefaultValue(false);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class NumberingCounterConfiguration : IEntityTypeConfiguration<NumberingCounter>
{
    public void Configure(EntityTypeBuilder<NumberingCounter> b)
    {
        b.ToTable("NumberingCounters", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<NumberingSeries>().WithMany().HasForeignKey(x => x.NumberingSeriesId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.NumberingSeriesId, x.PeriodKey }).IsUnique();
    }
}

internal sealed class DocumentLineConfiguration : IEntityTypeConfiguration<DocumentLine>
{
    public void Configure(EntityTypeBuilder<DocumentLine> b)
    {
        b.ToTable("DocumentLines", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        // Klucz (DocumentId, Id) dla złożonych FK z opisów i kursów (ADR-049 pkt 4).
        b.HasAlternateKey(x => new { x.DocumentId, x.Id });
        b.Property(x => x.Name).HasMaxLength(512);
        b.Property(x => x.Unit).HasMaxLength(256);
        b.Property(x => x.Quantity).HasPrecision(22, 6);
        b.Property(x => x.UnitPriceNet).HasPrecision(22, 8);
        b.Property(x => x.UnitPriceGross).HasPrecision(22, 8);
        b.Property(x => x.NetAmount).HasPrecision(18, 2);
        b.Property(x => x.VatAmount).HasPrecision(18, 2);
        b.Property(x => x.GrossAmount).HasPrecision(18, 2);
        b.Property(x => x.LineUid).HasMaxLength(50);
        b.Property(x => x.LineSaleDate).HasColumnType("date");
        b.Property(x => x.ProductIndex).HasMaxLength(50);
        b.Property(x => x.Gtin).HasMaxLength(20);
        b.Property(x => x.Pkwiu).HasMaxLength(50);
        b.Property(x => x.Cn).HasMaxLength(50);
        b.Property(x => x.Pkob).HasMaxLength(50);
        b.Property(x => x.Discount).HasPrecision(22, 8);
        b.Property(x => x.OssVatRate).HasPrecision(9, 6);
        b.Property(x => x.Annex15).HasDefaultValue(false);
        b.Property(x => x.ExciseAmount).HasPrecision(18, 2);
        b.Property(x => x.IsBeforeCorrection).HasDefaultValue(false);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.AccountingCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<GtuCode>().WithMany().HasForeignKey(x => x.GtuCodeId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<ProcedureCode>().WithMany().HasForeignKey(x => x.ProcedureCodeId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentVatSummaryConfiguration : IEntityTypeConfiguration<DocumentVatSummary>
{
    public void Configure(EntityTypeBuilder<DocumentVatSummary> b)
    {
        b.ToTable("DocumentVatSummaries", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.NetAmount).HasPrecision(18, 2);
        b.Property(x => x.VatAmount).HasPrecision(18, 2);
        b.Property(x => x.VatAmountPLN).HasPrecision(18, 2);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentPartyConfiguration : IEntityTypeConfiguration<DocumentParty>
{
    public void Configure(EntityTypeBuilder<DocumentParty> b)
    {
        b.ToTable("DocumentParties", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Share).HasPrecision(9, 6);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<DocumentPartyRole>().WithMany().HasForeignKey(x => x.PartyRoleId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentPartyNumberConfiguration : IEntityTypeConfiguration<DocumentPartyNumber>
{
    public void Configure(EntityTypeBuilder<DocumentPartyNumber> b)
    {
        b.ToTable("DocumentPartyNumbers", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.TaxId).HasMaxLength(100);
        b.Property(x => x.VatEuId).HasMaxLength(100);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.DocumentId, x.ContractorId }).IsUnique();
    }
}

internal sealed class DocumentPartyRoleConfiguration : IEntityTypeConfiguration<DocumentPartyRole>
{
    public void Configure(EntityTypeBuilder<DocumentPartyRole> b)
    {
        b.ToTable("DocumentPartyRoles", "doc", t => t.HasCheckConstraint("CK_DocumentPartyRoles_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.FaElement).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.PartyRoles());
    }
}

internal sealed class DocumentRelationConfiguration : IEntityTypeConfiguration<DocumentRelation>
{
    public void Configure(EntityTypeBuilder<DocumentRelation> b)
    {
        b.ToTable("DocumentRelations", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.RelatedNumber).HasMaxLength(256);
        b.Property(x => x.RelatedIssueDate).HasColumnType("date");
        b.Property(x => x.RelatedKsefNumber).HasColumnType("varchar(36)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.CorrectionReason).HasMaxLength(256);
        b.Property(x => x.CorrectedPeriod).HasMaxLength(256);
        b.Property(x => x.CorrectedNumberFixed).HasMaxLength(256);
        b.Property(x => x.TotalAmountBeforeCorrection).HasPrecision(18, 2);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.RelatedDocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<DocumentRelationKind>().WithMany().HasForeignKey(x => x.RelationKindId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentRelationKindConfiguration : IEntityTypeConfiguration<DocumentRelationKind>
{
    public void Configure(EntityTypeBuilder<DocumentRelationKind> b)
    {
        b.ToTable("DocumentRelationKinds", "doc", t => t.HasCheckConstraint("CK_DocumentRelationKinds_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.RelationKinds());
    }
}

internal sealed class DocumentDescriptionConfiguration : IEntityTypeConfiguration<DocumentDescription>
{
    public void Configure(EntityTypeBuilder<DocumentDescription> b)
    {
        b.ToTable("DocumentDescriptions", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Key).HasMaxLength(256);
        b.Property(x => x.Value).HasMaxLength(3500);
        b.Property(x => x.ReferenceDate).HasColumnType("date");
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<DocumentLine>().WithMany().HasForeignKey(x => new { x.DocumentId, x.DocumentLineId })
            .HasPrincipalKey(x => new { x.DocumentId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<DocumentDescriptionKind>().WithMany().HasForeignKey(x => x.DescriptionKindId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentDescriptionKindConfiguration : IEntityTypeConfiguration<DocumentDescriptionKind>
{
    public void Configure(EntityTypeBuilder<DocumentDescriptionKind> b)
    {
        b.ToTable("DocumentDescriptionKinds", "ref", t => t.HasCheckConstraint("CK_DocumentDescriptionKinds_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.FaField).HasColumnType("varchar(64)").UseCollation(DocumentModel.Bin2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.DescriptionKinds());
    }
}

internal sealed class DocumentBankAccountConfiguration : IEntityTypeConfiguration<DocumentBankAccount>
{
    public void Configure(EntityTypeBuilder<DocumentBankAccount> b)
    {
        b.ToTable("DocumentBankAccounts", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.IsFactorAccount).HasDefaultValue(false);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<ContractorBankAccount>().WithMany().HasForeignKey(x => x.ContractorBankAccountId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentPaymentConfiguration : IEntityTypeConfiguration<DocumentPayment>
{
    public void Configure(EntityTypeBuilder<DocumentPayment> b)
    {
        b.ToTable("DocumentPayments", "doc", t =>
            t.HasCheckConstraint("CK_DocumentPayments_Kind", "[PaymentKind] IN ('DUE','METHOD','PAID','ADVANCE')"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.HasAlternateKey(x => new { x.DocumentId, x.Id });
        b.Property(x => x.PaymentKind).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Date).HasColumnType("date");
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.PaymentMethodCode).HasColumnType("varchar(32)");
        b.Property(x => x.TermUnit).HasMaxLength(50);
        b.Property(x => x.TermEvent).HasMaxLength(256);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<PaymentMethod>().WithMany().HasForeignKey(x => x.PaymentMethodCode).HasPrincipalKey(x => x.Code).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentSettlementConfiguration : IEntityTypeConfiguration<DocumentSettlement>
{
    public void Configure(EntityTypeBuilder<DocumentSettlement> b)
    {
        b.ToTable("DocumentSettlements", "doc", t =>
            t.HasCheckConstraint("CK_DocumentSettlements_Kind", "[SettlementKind] IN ('CHARGE','DEDUCTION','CHARGE_SUM','DEDUCTION_SUM','TO_PAY','TO_SETTLE')"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.SettlementKind).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Reason).HasMaxLength(256);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentExchangeRateConfiguration : IEntityTypeConfiguration<DocumentExchangeRate>
{
    public void Configure(EntityTypeBuilder<DocumentExchangeRate> b)
    {
        b.ToTable("DocumentExchangeRates", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        // Kursy NBP rupii czy donga mają do 8 miejsc po przecinku.
        b.Property(x => x.Rate).HasPrecision(24, 8);
        b.Property(x => x.RateDate).HasColumnType("date");
        b.Property(x => x.RateTable).HasMaxLength(32);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<ExchangeRateKind>().WithMany().HasForeignKey(x => x.ExchangeRateKindId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<DocumentLine>().WithMany().HasForeignKey(x => new { x.DocumentId, x.DocumentLineId })
            .HasPrincipalKey(x => new { x.DocumentId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<DocumentPayment>().WithMany().HasForeignKey(x => new { x.DocumentId, x.DocumentPaymentId })
            .HasPrincipalKey(x => new { x.DocumentId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class ExchangeRateKindConfiguration : IEntityTypeConfiguration<ExchangeRateKind>
{
    public void Configure(EntityTypeBuilder<ExchangeRateKind> b)
    {
        b.ToTable("ExchangeRateKinds", "ref", t => t.HasCheckConstraint("CK_ExchangeRateKinds_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.ExchangeRateKinds());
    }
}

internal sealed class VatRateConfiguration : IEntityTypeConfiguration<VatRate>
{
    public void Configure(EntityTypeBuilder<VatRate> b)
    {
        b.ToTable("VatRates", "ref", t => t.HasCheckConstraint("CK_VatRates_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Rate).HasPrecision(5, 2);
        b.Property(x => x.Name).HasMaxLength(100);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.VatRates());
    }
}

internal sealed class VatCategoryConfiguration : IEntityTypeConfiguration<VatCategory>
{
    public void Configure(EntityTypeBuilder<VatCategory> b)
    {
        b.ToTable("VatCategories", "ref", t => t.HasCheckConstraint("CK_VatCategories_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.RequiresVatEu).HasDefaultValue(false);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.VatCategories());
    }
}

internal sealed class VatFaMappingConfiguration : IEntityTypeConfiguration<VatFaMapping>
{
    public void Configure(EntityTypeBuilder<VatFaMapping> b)
    {
        b.ToTable("VatFaMappings", "ref");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.SchemaVersion).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.NetField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.VatField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.VatPlnField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.LineRateCode).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.AnnotationField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        // ADR-069 §7.5: pola JPK_V7(3) — „w tym”, strona nabywcy i sprzedaż poza JPK_V7 (OSS, ryczałt taksówkowy).
        b.Property(x => x.NetSubsetField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.BuyerNetField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.BuyerVatField).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.OutsideJpk).HasDefaultValue(false);
        DocumentModel.Tracked(b);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.VatCategoryId, x.VatRateId, x.SchemaVersion }).IsUnique();
        b.HasData(DocumentSeed.VatFaMappings());
    }
}

internal sealed class GtuCodeConfiguration : IEntityTypeConfiguration<GtuCode>
{
    public void Configure(EntityTypeBuilder<GtuCode> b)
    {
        b.ToTable("GtuCodes", "ref", t => t.HasCheckConstraint("CK_GtuCodes_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(256);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.GtuCodes());
    }
}

internal sealed class ProcedureCodeConfiguration : IEntityTypeConfiguration<ProcedureCode>
{
    public void Configure(EntityTypeBuilder<ProcedureCode> b)
    {
        b.ToTable("ProcedureCodes", "ref", t => t.HasCheckConstraint("CK_ProcedureCodes_Code", DocumentModel.NotBlank("Code")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(256);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.ProcedureCodes());
    }
}

internal sealed class AccountingCategoryConfiguration : IEntityTypeConfiguration<AccountingCategory>
{
    public void Configure(EntityTypeBuilder<AccountingCategory> b)
    {
        b.ToTable("AccountingCategories", "ref", t =>
        {
            t.HasCheckConstraint("CK_AccountingCategories_Code", DocumentModel.NotBlank("Code"));
            // ADR-082 §2: pole księgi z listy wzoru; B+R tylko przy polu kosztu; stawka ryczałtu dodatnia (katalog pilnuje API).
            t.HasCheckConstraint("CK_AccountingCategories_KpirField",
                "[KpirField] IS NULL OR [KpirField] IN (" + string.Join(", ", IncomeTaxRules.KpirFields.Select(x => $"'{x}'")) + ")");
            t.HasCheckConstraint("CK_AccountingCategories_ResearchCost",
                "[ResearchCost] = 0 OR [KpirField] IN (" + string.Join(", ", IncomeTaxRules.CostFields.Select(x => $"'{x}'")) + ")");
            t.HasCheckConstraint("CK_AccountingCategories_LumpSumRate", "[LumpSumRate] IS NULL OR ([LumpSumRate] > 0 AND [LumpSumRate] <= 100)");
            // ADR-082 §9: część wydatku będąca kosztem — tylko przy polu kosztu.
            t.HasCheckConstraint("CK_AccountingCategories_CostPercent", "[CostPercent] IS NULL OR ([CostPercent] > 0 AND [CostPercent] <= 100 AND [KpirField] IN (" +
                string.Join(", ", IncomeTaxRules.CostFields.Select(x => $"'{x}'")) + "))");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasMaxLength(16);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Account).HasMaxLength(16);
        b.Property(x => x.KpirField).HasMaxLength(32).IsUnicode(false);
        b.Property(x => x.ResearchCost).HasDefaultValue(false);
        b.Property(x => x.LumpSumRate).HasPrecision(5, 2);
        b.Property(x => x.CostPercent).HasPrecision(7, 4);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.ToTable("Products", "core", t =>
        {
            t.HasCheckConstraint("CK_Products_Name", DocumentModel.NotBlank("Name"));
            t.HasCheckConstraint("CK_Products_ProductType", "[ProductType] IS NULL OR [ProductType] IN ('Goods','Service')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasMaxLength(64);
        b.Property(x => x.Name).HasMaxLength(512);
        b.Property(x => x.ProductType).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Unit).HasMaxLength(256);
        b.Property(x => x.Gtin).HasMaxLength(20);
        b.Property(x => x.Pkwiu).HasMaxLength(50);
        b.Property(x => x.Cn).HasMaxLength(50);
        b.Property(x => x.Pkob).HasMaxLength(50);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code);
        b.HasOne<ProductGroup>().WithMany().HasForeignKey(x => x.ProductGroupId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.SaleAccountingCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.PurchaseAccountingCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<GtuCode>().WithMany().HasForeignKey(x => x.GtuCodeId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class ProductGroupConfiguration : IEntityTypeConfiguration<ProductGroup>
{
    public void Configure(EntityTypeBuilder<ProductGroup> b)
    {
        b.ToTable("ProductGroups", "core", t =>
        {
            t.HasCheckConstraint("CK_ProductGroups_Code", DocumentModel.NotBlank("Code"));
            t.HasCheckConstraint("CK_ProductGroups_Parent", "[ParentId] IS NULL OR [ParentId] <> [Id]");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasMaxLength(16);
        b.Property(x => x.Name).HasMaxLength(100);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasOne<ProductGroup>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.SaleAccountingCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AccountingCategory>().WithMany().HasForeignKey(x => x.PurchaseAccountingCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<GtuCode>().WithMany().HasForeignKey(x => x.GtuCodeId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class DocumentChangeConfiguration : IEntityTypeConfiguration<DocumentChange>
{
    public void Configure(EntityTypeBuilder<DocumentChange> b)
    {
        b.ToTable("DocumentChanges", "audit", t =>
        {
            t.HasCheckConstraint("CK_DocumentChanges_Json", "([AfterJson] IS NULL OR ISJSON([AfterJson]) = 1) AND ([BeforeJson] IS NULL OR ISJSON([BeforeJson]) = 1)");
            t.HasCheckConstraint("CK_DocumentChanges_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_DocumentChanges_Operation", "[Operation] IN ('Create','Update','Delete')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.RecordType).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.OccurredAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.CorrelationId).HasMaxLength(128);
        b.Property(x => x.Operation).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.HasIndex(x => new { x.RecordType, x.RecordId, x.OccurredAtUtc });
    }
}
