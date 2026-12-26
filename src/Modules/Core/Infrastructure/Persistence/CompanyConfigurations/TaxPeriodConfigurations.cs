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
            t.HasCheckConstraint("CK_TaxYearSettings_LumpSumRate", "[LumpSumRate] IS NULL OR ([IncomeTaxForm] = 'LumpSum' AND [LumpSumRate] > 0 AND [LumpSumRate] < 100)");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.IncomeTaxForm).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.AdvancePayments).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.VatStatus).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.LumpSumRate).HasPrecision(5, 2);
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

internal sealed class DeadlineMarkConfiguration : IEntityTypeConfiguration<DeadlineMark>
{
    public void Configure(EntityTypeBuilder<DeadlineMark> b)
    {
        b.ToTable("DeadlineMarks", "tax", t =>
        {
            t.HasCheckConstraint("CK_DeadlineMarks_Kind", DocumentModel.NotBlank("Kind"));
            t.HasCheckConstraint("CK_DeadlineMarks_Period", TaxPeriodModel.Period);
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(32).IsUnicode(false);
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.MarkedAtUtc).HasColumnType("datetimeoffset(7)");
        // Bez filtra: termin całej firmy (bez podatnika) też ma najwyżej jedno oznaczenie.
        b.HasIndex(x => new { x.Period, x.Kind, x.ContactId }).IsUnique().HasFilter(null);
    }
}

internal sealed class TaxReturnEntryConfiguration : IEntityTypeConfiguration<TaxReturnEntry>
{
    public void Configure(EntityTypeBuilder<TaxReturnEntry> b)
    {
        b.ToTable("ReturnEntries", "tax", t =>
        {
            t.HasCheckConstraint("CK_ReturnEntries_Value", DocumentModel.NotBlank("Value"));
            t.HasCheckConstraint("CK_ReturnEntries_Year", "[Year] BETWEEN 2000 AND 9998");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Form).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Field).HasColumnType("varchar(80)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Value).HasMaxLength(TaxReturnFieldRequest.MaxLength);
        DocumentModel.Tracked(b);
        b.HasIndex(x => new { x.ContactId, x.Year, x.Form, x.Field }).IsUnique();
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
            t.HasCheckConstraint("CK_SocialContributions_Treatment", TaxPeriodModel.In("Treatment", SocialContributionTreatments.All));
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.PersonName).HasMaxLength(256);
        // ADR-084 §5.6: właściciel, którego dotyczy składka, i sposób ujęcia (istniejące wpisy — do odliczenia).
        b.Property(x => x.Treatment).HasMaxLength(16).IsUnicode(false).HasDefaultValue(SocialContributionTreatments.Deduct);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.NoAction);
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
            t.HasCheckConstraint("CK_KpirEntries_CounterpartyCountryCode", "[CounterpartyCountryCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z]'");
            t.HasCheckConstraint("CK_KpirEntries_LegacyNumber", "[LegacyNumber] >= 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.EventDate).HasColumnType("date");
        b.Property(x => x.EntryKind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.KsefNumber).HasMaxLength(64);
        b.Property(x => x.ProofNumber).HasMaxLength(256);
        b.Property(x => x.CounterpartyCountryCode).HasColumnType("char(2)");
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

// ADR-082 §8: spis z natury — doc.KpirInventories i doc.KpirInventoryItems (pozycje usuwane razem ze spisem).
internal sealed class KpirInventoryConfiguration : IEntityTypeConfiguration<KpirInventory>
{
    public void Configure(EntityTypeBuilder<KpirInventory> b)
    {
        b.ToTable("KpirInventories", "doc", t => t.HasCheckConstraint("CK_KpirInventories_Reason", TaxPeriodModel.In("Reason", KpirInventoryReasons.All)));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Date).HasColumnType("date");
        b.Property(x => x.Reason).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.OwnerName).HasMaxLength(512);
        b.Property(x => x.Participants).HasMaxLength(1000);
        b.Property(x => x.Reduction22p).HasPrecision(18, 2);
        b.Property(x => x.ReductionUnpaid).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasIndex(x => x.Date);
    }
}

internal sealed class KpirInventoryItemConfiguration : IEntityTypeConfiguration<KpirInventoryItem>
{
    public void Configure(EntityTypeBuilder<KpirInventoryItem> b)
    {
        b.ToTable("KpirInventoryItems", "doc", t => t.HasCheckConstraint("CK_KpirInventoryItems_Kind", TaxPeriodModel.In("Kind", KpirInventoryKinds.All)));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
        b.Property(x => x.Name).HasMaxLength(1000);
        b.Property(x => x.Unit).HasMaxLength(32);
        b.Property(x => x.Quantity).HasPrecision(19, 4);
        b.Property(x => x.UnitPrice).HasPrecision(18, 2);
        b.Property(x => x.OriginalUnitPrice).HasPrecision(18, 2);
        b.Property(x => x.ForeignOwner).HasMaxLength(512);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasOne<KpirInventory>().WithMany().HasForeignKey(x => x.InventoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.InventoryId, x.Ordinal }).IsUnique();
    }
}
