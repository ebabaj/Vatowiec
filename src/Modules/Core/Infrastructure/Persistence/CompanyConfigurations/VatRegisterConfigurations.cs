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

// ADR-069 §4: słownik rejestrów VAT. Rejestry startowe — Id 1–4 (VatRegister.SaleId…).
internal sealed class VatRegisterConfiguration : IEntityTypeConfiguration<VatRegister>
{
    public void Configure(EntityTypeBuilder<VatRegister> b)
    {
        b.ToTable("VatRegisters", "ref", t =>
        {
            t.HasCheckConstraint("CK_VatRegisters_Code", DocumentModel.NotBlank("Code"));
            t.HasCheckConstraint("CK_VatRegisters_Kind", "[Kind] IN ('Sale','Purchase')");
            t.HasCheckConstraint("CK_VatRegisters_DeductionPercent", "[DeductionPercent] IS NULL OR [DeductionPercent] BETWEEN 0 AND 100");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("nvarchar(32)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(256);
        b.Property(x => x.Kind).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.DeductionPercent).HasPrecision(5, 2);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(DocumentSeed.VatRegisters());
    }
}

// ADR-069 §6.2: jeden wiersz na rok; CHECK zakresu to tylko ochrona techniczna.
internal sealed class VatDeductionProportionConfiguration : IEntityTypeConfiguration<VatDeductionProportion>
{
    public void Configure(EntityTypeBuilder<VatDeductionProportion> b)
    {
        b.ToTable("VatDeductionProportions", "core", t =>
        {
            t.HasCheckConstraint("CK_VatDeductionProportions_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_VatDeductionProportions_Percent",
                "([PreliminaryPercent] IS NULL OR [PreliminaryPercent] BETWEEN 0 AND 100) AND ([FinalPercent] IS NULL OR [FinalPercent] BETWEEN 0 AND 100)");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.PreliminaryPercent).HasPrecision(5, 2);
        b.Property(x => x.FinalPercent).HasPrecision(5, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Year).IsUnique();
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
            t.HasCheckConstraint("CK_VatRegisterEntries_EventKind", "[EventKind] IN ('Regular','Correction','BadDebt','BadDebtPaid','DebtorCorr','DebtorPaid','Imported')");
            t.HasCheckConstraint("CK_VatRegisterEntries_Exclusion",
                "([ExportToJpk] = 1 AND [ExclusionReason] IS NULL) OR ([ExportToJpk] = 0 AND [ExclusionReason] IN ('NoDeduction','OutsideJpk','Manual','Archive'))");
            t.HasCheckConstraint("CK_VatRegisterEntries_Percent",
                "([DeductionPercent] IS NULL OR [DeductionPercent] BETWEEN 0 AND 100) AND ([ProportionPercent] IS NULL OR [ProportionPercent] BETWEEN 0 AND 100)");
            t.HasCheckConstraint("CK_VatRegisterEntries_Related", "[RelatedEntryId] IS NULL OR [RelatedEntryId] <> [Id]");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Register).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.PaymentDueDate).HasColumnType("date");
        b.Property(x => x.PaidDate).HasColumnType("date");
        b.Property(x => x.SaleDate).HasColumnType("date");
        b.Property(x => x.IssueDate).HasColumnType("date");
        b.Property(x => x.ReceivedDate).HasColumnType("date");
        b.Property(x => x.EventKind).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.ExclusionReason).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.DeductionPercent).HasPrecision(5, 2);
        b.Property(x => x.ProportionPercent).HasPrecision(5, 2);
        b.Property(x => x.ExchangeRate).HasPrecision(20, 8);
        b.Property(x => x.KsefMarker).HasColumnType("varchar(64)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.ManualChangedAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.MarginPurchaseValue).HasPrecision(18, 2);
        b.Property(x => x.MarginNote).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegisterImport>().WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegister>().WithMany().HasForeignKey(x => x.VatRegisterId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.RelatedEntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.Register, x.LineNumber });
        b.HasIndex(x => new { x.Period, x.VatRegisterId });
        b.HasIndex(x => x.DocumentId);
        b.HasIndex(x => x.ImportId);
        b.HasIndex(x => x.RelatedEntryId).HasFilter("[RelatedEntryId] IS NOT NULL");
    }
}

internal sealed class VatRegisterEntryLineConfiguration : IEntityTypeConfiguration<VatRegisterEntryLine>
{
    public void Configure(EntityTypeBuilder<VatRegisterEntryLine> b)
    {
        b.ToTable("VatRegisterEntryLines", "doc", t =>
        {
            t.HasCheckConstraint("CK_VatRegisterEntryLines_Ordinal", "[Ordinal] >= 1");
            t.HasCheckConstraint("CK_VatRegisterEntryLines_RateSource", "[ExchangeRateSource] IS NULL OR [ExchangeRateSource] IN ('Line','Document','Manual')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.LineUid).HasMaxLength(50);
        b.Property(x => x.Name).HasMaxLength(256);
        b.Property(x => x.NetAmount).HasPrecision(18, 2);
        b.Property(x => x.VatAmount).HasPrecision(18, 2);
        b.Property(x => x.ExchangeRate).HasPrecision(20, 8);
        b.Property(x => x.ExchangeRateSource).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.NetAmountPln).HasPrecision(18, 2);
        b.Property(x => x.VatAmountPln).HasPrecision(18, 2);
        // Bez FK do doc.DocumentLines (ADR-069 §9 pkt 8); FK do słowników jak w pozycjach dokumentu.
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.EntryId, x.Ordinal });
    }
}

internal sealed class VatRegisterEntryBaseConfiguration : IEntityTypeConfiguration<VatRegisterEntryBase>
{
    public void Configure(EntityTypeBuilder<VatRegisterEntryBase> b)
    {
        b.ToTable("VatRegisterEntryBases", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.NetAmount).HasPrecision(18, 2);
        b.Property(x => x.VatAmount).HasPrecision(18, 2);
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatCategory>().WithMany().HasForeignKey(x => x.VatCategoryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<VatRate>().WithMany().HasForeignKey(x => x.VatRateId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.EntryId, x.VatCategoryId, x.VatRateId }).IsUnique();
        // ADR-109: indeks wyżej pomija podstawy bez stawki, więc odczyt podstaw wiersza przeglądał całą tabelę.
        b.HasIndex(x => x.EntryId).IncludeProperties(x => new { x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount });
    }
}

internal sealed class VatRegisterEntryMarginSourceConfiguration : IEntityTypeConfiguration<VatRegisterEntryMarginSource>
{
    public void Configure(EntityTypeBuilder<VatRegisterEntryMarginSource> b)
    {
        b.ToTable("VatRegisterEntryMarginSources", "doc");
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.EntryId, x.DocumentId }).IsUnique();
        b.HasIndex(x => x.DocumentId);
    }
}

internal sealed class VatRegisterCoverageConfiguration : IEntityTypeConfiguration<VatRegisterCoverage>
{
    public void Configure(EntityTypeBuilder<VatRegisterCoverage> b)
    {
        b.ToTable("VatRegisterCoverage", "doc", t => t.HasCheckConstraint("CK_VatRegisterCoverage_Register", "[Register] IN ('Sale','Purchase')"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Register).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Note).HasMaxLength(500);
        DocumentModel.Tracked(b);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.DocumentId, x.Register }).IsUnique();
    }
}

internal sealed class VatRegisterAmountConfiguration : IEntityTypeConfiguration<VatRegisterAmount>
{
    public void Configure(EntityTypeBuilder<VatRegisterAmount> b)
    {
        b.ToTable("VatRegisterAmounts", "doc", t => t.HasCheckConstraint("CK_VatRegisterAmounts_Field", DocumentModel.NotBlank("Field")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        // ADR-069 §9 pkt 15: varchar(32) — SprzedazVAT_Marza ma 17 znaków.
        b.Property(x => x.Field).HasColumnType("varchar(32)").UseCollation(DocumentModel.Bin2);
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
