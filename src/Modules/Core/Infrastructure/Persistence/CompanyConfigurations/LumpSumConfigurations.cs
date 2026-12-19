using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-085 §3.1: ewidencja przychodów — doc.RevenueEntries z kwotami według stawek.
internal sealed class RevenueEntryConfiguration : IEntityTypeConfiguration<RevenueEntry>
{
    public void Configure(EntityTypeBuilder<RevenueEntry> b)
    {
        b.ToTable("RevenueEntries", "doc", t =>
        {
            t.HasCheckConstraint("CK_RevenueEntries_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_RevenueEntries_LegacyNumber", "[LegacyNumber] >= 0");
            t.HasCheckConstraint("CK_RevenueEntries_EntryKind", TaxPeriodModel.In("EntryKind", KpirEntryKinds.All));
            t.HasCheckConstraint("CK_RevenueEntries_CounterpartyCountryCode", "[CounterpartyCountryCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z]'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.EntryKind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.KsefNumber).HasMaxLength(64);
        b.Property(x => x.ProofNumber).HasMaxLength(256);
        b.Property(x => x.CounterpartyCountryCode).HasColumnType("char(2)");
        b.Property(x => x.CounterpartyTaxId).HasMaxLength(100);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.OwnsMany(x => x.Amounts, a =>
        {
            a.ToTable("RevenueEntryAmounts", "doc", t => t.HasCheckConstraint("CK_RevenueEntryAmounts_Rate", "[Rate] > 0 AND [Rate] < 100"));
            a.WithOwner().HasForeignKey("EntryId");
            a.HasKey("EntryId", nameof(RevenueEntryAmount.Rate));
            a.Property(x => x.Rate).HasPrecision(5, 2).ValueGeneratedNever();
            a.Property(x => x.Amount).HasPrecision(18, 2);
        });
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.RevenueDate });
        b.HasIndex(x => x.DocumentId);
    }
}

// ADR-085 §4.1: wybór właściciela na rok, najem prywatny, kwoty ręczne, wpłaty i zapisane rozliczenia ryczałtu.
internal sealed class LumpSumYearConfiguration : IEntityTypeConfiguration<LumpSumYear>
{
    public void Configure(EntityTypeBuilder<LumpSumYear> b)
    {
        b.ToTable("LumpSumYears", "core", t =>
        {
            t.HasCheckConstraint("CK_LumpSumYears_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_LumpSumYears_Mode", TaxPeriodModel.In("Mode", [AdvancePaymentModes.Monthly, AdvancePaymentModes.Quarterly], true));
            t.HasCheckConstraint("CK_LumpSumYears_Method", TaxPeriodModel.In("Method", LumpSumMethods.All, true));
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Mode).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Method).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Year }).IsUnique();
    }
}

// ADR-086 §6: własne dane reguł podatkowych.
internal sealed class TaxOwnValueConfiguration : IEntityTypeConfiguration<TaxOwnValue>
{
    public void Configure(EntityTypeBuilder<TaxOwnValue> b)
    {
        b.ToTable("TaxOwnValues", "core", t =>
        {
            t.HasCheckConstraint("CK_TaxOwnValues_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_TaxOwnValues_Month", "[Month] IS NULL OR [Month] BETWEEN 1 AND 12");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Name).HasMaxLength(64);
        b.Property(x => x.Amount).HasPrecision(18, 4);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        // Bez filtra: w indeksie SQL Server puste miesiące są równe, więc wielkość roczna też może być tylko jedna.
        b.HasIndex(x => new { x.ContactId, x.Year, x.Name, x.Month }).IsUnique().HasFilter(null);
    }
}

internal sealed class PrivateRentRevenueConfiguration : IEntityTypeConfiguration<PrivateRentRevenue>
{
    public void Configure(EntityTypeBuilder<PrivateRentRevenue> b)
    {
        b.ToTable("PrivateRentRevenues", "core", t => t.HasCheckConstraint("CK_PrivateRentRevenues_Amount", "[Amount] > 0"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.ReceivedOn });
    }
}

internal sealed class LumpSumAdjustmentConfiguration : IEntityTypeConfiguration<LumpSumAdjustment>
{
    public void Configure(EntityTypeBuilder<LumpSumAdjustment> b)
    {
        b.ToTable("LumpSumAdjustments", "core", t =>
        {
            t.HasCheckConstraint("CK_LumpSumAdjustments_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_LumpSumAdjustments_Kind", TaxPeriodModel.In("Kind", LumpSumAdjustmentKinds.All));
            t.HasCheckConstraint("CK_LumpSumAdjustments_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_LumpSumAdjustments_Rate", "[Rate] IS NULL OR ([Rate] > 0 AND [Rate] < 100)");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(32).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Rate).HasPrecision(5, 2);
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Period });
        b.HasIndex(x => x.DocumentId);
    }
}

internal sealed class LumpSumPaymentConfiguration : IEntityTypeConfiguration<LumpSumPayment>
{
    public void Configure(EntityTypeBuilder<LumpSumPayment> b)
    {
        b.ToTable("LumpSumPayments", "tax", t =>
        {
            t.HasCheckConstraint("CK_LumpSumPayments_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_LumpSumPayments_Amount", "[Amount] > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Period });
    }
}

internal sealed class LumpSumCalculationConfiguration : IEntityTypeConfiguration<LumpSumCalculation>
{
    public void Configure(EntityTypeBuilder<LumpSumCalculation> b)
    {
        b.ToTable("LumpSumCalculations", "tax", t =>
        {
            t.HasTrigger("TR_LumpSumCalculations_Immutable");
            t.HasCheckConstraint("CK_LumpSumCalculations_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_LumpSumCalculations_Version", "[Version] > 0");
            t.HasCheckConstraint("CK_LumpSumCalculations_Mode", TaxPeriodModel.In("Mode", [AdvancePaymentModes.Monthly, AdvancePaymentModes.Quarterly]));
            t.HasCheckConstraint("CK_LumpSumCalculations_Json", "ISJSON([RowsJson]) = 1 AND ISJSON([InputJson]) = 1");
            t.HasCheckConstraint("CK_LumpSumCalculations_Method", TaxPeriodModel.In("Method", LumpSumMethods.All, true));
            t.HasCheckConstraint("CK_LumpSumCalculations_Rules", "([RulesJson] IS NULL OR ISJSON([RulesJson]) = 1) AND ([StepsJson] IS NULL OR ISJSON([StepsJson]) = 1)");
            t.HasCheckConstraint("CK_LumpSumCalculations_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Mode).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.RulesVersion).HasMaxLength(32).IsUnicode(false);
        foreach (var property in typeof(LumpSumCalculation).GetProperties().Where(x => x.PropertyType == typeof(decimal)))
            b.Property(property.PropertyType, property.Name).HasPrecision(18, 2);
        b.Property(x => x.RowsJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.InputJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.RulesJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.StepsJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.Method).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.SavedAtUtc).HasColumnType("datetimeoffset(7)");
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Period, x.Version }).IsUnique();
    }
}
