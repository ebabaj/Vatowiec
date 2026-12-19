using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-084 §5: straty, korekty, podstawy uproszczone, wpłaty i zapisane rozliczenia zaliczek na podatek dochodowy.
internal sealed class TaxLossConfiguration : IEntityTypeConfiguration<TaxLoss>
{
    public void Configure(EntityTypeBuilder<TaxLoss> b)
    {
        b.ToTable("TaxLosses", "core", t =>
        {
            t.HasCheckConstraint("CK_TaxLosses_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_TaxLosses_Amount", "[Amount] > 0 AND [DeductedBefore] BETWEEN 0 AND [Amount]");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.DeductedBefore).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.OwnsMany(x => x.Deductions, d =>
        {
            d.ToTable("TaxLossDeductions", "core", t =>
            {
                t.HasCheckConstraint("CK_TaxLossDeductions_Year", "[Year] BETWEEN 2000 AND 9999");
                t.HasCheckConstraint("CK_TaxLossDeductions_Amount", "[Amount] > 0");
                t.HasCheckConstraint("CK_TaxLossDeductions_Kind", TaxPeriodModel.In("Kind", TaxLossDeductionKinds.All));
            });
            d.WithOwner().HasForeignKey("LossId");
            d.HasKey("LossId", nameof(TaxLossDeduction.Year));
            d.Property(x => x.Year).ValueGeneratedNever();
            d.Property(x => x.Amount).HasPrecision(18, 2);
            d.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        });
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Year }).IsUnique();
    }
}

internal sealed class TaxAdjustmentConfiguration : IEntityTypeConfiguration<TaxAdjustment>
{
    public void Configure(EntityTypeBuilder<TaxAdjustment> b)
    {
        b.ToTable("TaxAdjustments", "core", t =>
        {
            t.HasCheckConstraint("CK_TaxAdjustments_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_TaxAdjustments_Kind", TaxPeriodModel.In("Kind", TaxAdjustmentKinds.All));
            t.HasCheckConstraint("CK_TaxAdjustments_Amount", "[Amount] > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(32).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Period });
        b.HasIndex(x => x.DocumentId);
    }
}

internal sealed class TaxSimplifiedBaseConfiguration : IEntityTypeConfiguration<TaxSimplifiedBase>
{
    public void Configure(EntityTypeBuilder<TaxSimplifiedBase> b)
    {
        b.ToTable("TaxSimplifiedBases", "core", t =>
        {
            t.HasCheckConstraint("CK_TaxSimplifiedBases_FromPeriod", TaxPeriodModel.Period.Replace("[Period]", "[FromPeriod]"));
            t.HasCheckConstraint("CK_TaxSimplifiedBases_ReturnYear", "[ReturnYear] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_TaxSimplifiedBases_Income", "[Income] >= 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Income).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.FromPeriod }).IsUnique();
    }
}

internal sealed class IncomeTaxPaymentConfiguration : IEntityTypeConfiguration<IncomeTaxPayment>
{
    public void Configure(EntityTypeBuilder<IncomeTaxPayment> b)
    {
        b.ToTable("IncomeTaxPayments", "tax", t =>
        {
            t.HasCheckConstraint("CK_IncomeTaxPayments_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_IncomeTaxPayments_Amount", "[Amount] > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Period });
    }
}

internal sealed class IncomeTaxCalculationConfiguration : IEntityTypeConfiguration<IncomeTaxCalculation>
{
    public void Configure(EntityTypeBuilder<IncomeTaxCalculation> b)
    {
        b.ToTable("IncomeTaxCalculations", "tax", t =>
        {
            t.HasTrigger("TR_IncomeTaxCalculations_Immutable");
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Version", "[Version] > 0");
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Form", TaxPeriodModel.In("Form", OwnerTaxRules.Forms));
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Mode", TaxPeriodModel.In("Mode", AdvancePaymentModes.All));
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Input", "ISJSON([InputJson]) = 1");
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Rules", "([RulesJson] IS NULL OR ISJSON([RulesJson]) = 1) AND ([StepsJson] IS NULL OR ISJSON([StepsJson]) = 1)");
            t.HasCheckConstraint("CK_IncomeTaxCalculations_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Form).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Mode).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.RulesVersion).HasMaxLength(32).IsUnicode(false);
        foreach (var property in typeof(IncomeTaxCalculation).GetProperties().Where(x => x.PropertyType == typeof(decimal) || x.PropertyType == typeof(decimal?)))
            b.Property(property.PropertyType, property.Name).HasPrecision(18, 2);
        b.Property(x => x.InputJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.RulesJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.StepsJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.SavedAtUtc).HasColumnType("datetimeoffset(7)");
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContactId, x.Period, x.Version }).IsUnique();
    }
}
