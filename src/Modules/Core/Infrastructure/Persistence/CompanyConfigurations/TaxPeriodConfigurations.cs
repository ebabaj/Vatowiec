using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-081: forma opodatkowania w czasie, zamknięte okresy i składki ZUS. Kody wewnętrzne Vatowca z CHECK.
internal static class TaxPeriodModel
{
    public static string In(string column, IEnumerable<string> values, bool nullable = false) =>
        (nullable ? $"[{column}] IS NULL OR " : "") + $"[{column}] IN (" + string.Join(", ", values.Select(x => $"'{x}'")) + ")";

    public const string Period = "[Period] / 100 BETWEEN 2000 AND 9999 AND [Period] % 100 BETWEEN 1 AND 12";
}

internal sealed class TaxYearSettingConfiguration : IEntityTypeConfiguration<TaxYearSetting>
{
    public void Configure(EntityTypeBuilder<TaxYearSetting> b)
    {
        b.ToTable("TaxYearSettings", "core", t =>
        {
            t.HasCheckConstraint("CK_TaxYearSettings_Year", "[Year] BETWEEN 2000 AND 9999");
            t.HasCheckConstraint("CK_TaxYearSettings_FromMonth", "[FromMonth] BETWEEN 1 AND 12");
            t.HasCheckConstraint("CK_TaxYearSettings_Form", TaxPeriodModel.In("IncomeTaxForm", IncomeTaxForms.All));
            t.HasCheckConstraint("CK_TaxYearSettings_Advance", TaxPeriodModel.In("AdvancePayments", AdvancePaymentModes.All, true));
            t.HasCheckConstraint("CK_TaxYearSettings_VatStatus", TaxPeriodModel.In("VatStatus", VatStatuses.All, true));
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.IncomeTaxForm).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.AdvancePayments).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.VatStatus).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Ignore(x => x.Period);
        DocumentModel.Tracked(b);
        b.HasIndex(x => new { x.Year, x.FromMonth }).IsUnique();
    }
}

internal sealed class ClosedPeriodConfiguration : IEntityTypeConfiguration<ClosedPeriod>
{
    public void Configure(EntityTypeBuilder<ClosedPeriod> b)
    {
        b.ToTable("ClosedPeriods", "core", t =>
        {
            t.HasCheckConstraint("CK_ClosedPeriods_Area", TaxPeriodModel.In("Area", ClosedPeriodAreas.All));
            t.HasCheckConstraint("CK_ClosedPeriods_Period", TaxPeriodModel.Period);
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Area).HasMaxLength(8).IsUnicode(false);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.ClosedAtUtc).HasColumnType("datetimeoffset(7)");
        b.HasIndex(x => new { x.Area, x.Period }).IsUnique();
    }
}

internal sealed class SocialContributionConfiguration : IEntityTypeConfiguration<SocialContribution>
{
    public void Configure(EntityTypeBuilder<SocialContribution> b)
    {
        b.ToTable("SocialContributions", "core", t =>
        {
            t.HasCheckConstraint("CK_SocialContributions_Kind", TaxPeriodModel.In("Kind", SocialContributionKinds.All));
            t.HasCheckConstraint("CK_SocialContributions_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_SocialContributions_Amount", "[Amount] > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.PersonName).HasMaxLength(256);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasIndex(x => new { x.Period, x.Kind });
    }
}

internal sealed class KpirEntryConfiguration : IEntityTypeConfiguration<KpirEntry>
{
    public void Configure(EntityTypeBuilder<KpirEntry> b)
    {
        b.ToTable("KpirEntries", "doc", t =>
        {
            t.HasCheckConstraint("CK_KpirEntries_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_KpirEntries_EntryKind", TaxPeriodModel.In("EntryKind", KpirEntryKinds.All));
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.EventDate).HasColumnType("date");
        b.Property(x => x.EntryKind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.KsefNumber).HasMaxLength(64);
        b.Property(x => x.ProofNumber).HasMaxLength(256);
        b.Property(x => x.CounterpartyTaxId).HasMaxLength(100);
        b.Property(x => x.CounterpartyName).HasMaxLength(512);
        b.Property(x => x.CounterpartyAddress).HasMaxLength(512);
        b.Property(x => x.Description).HasMaxLength(1000);
        foreach (var amount in new[] { nameof(KpirEntry.SalesRevenue), nameof(KpirEntry.OtherRevenue), nameof(KpirEntry.PurchaseGoods), nameof(KpirEntry.IncidentalCosts),
                     nameof(KpirEntry.Salaries), nameof(KpirEntry.OtherExpenses), nameof(KpirEntry.FreeAmount), nameof(KpirEntry.ResearchAmount) })
            b.Property<decimal?>(amount).HasPrecision(18, 2);
        b.Property(x => x.FreeText).HasMaxLength(500);
        b.Property(x => x.ResearchDescription).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.EventDate });
        b.HasIndex(x => x.DocumentId);
    }
}
