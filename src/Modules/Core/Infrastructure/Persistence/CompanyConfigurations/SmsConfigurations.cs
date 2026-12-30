using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-105: włącznik SMS-ów w firmie i wiadomości o podatkach wysłane do właścicieli.
internal sealed class SmsSettingsConfiguration : IEntityTypeConfiguration<SmsSettings>
{
    public void Configure(EntityTypeBuilder<SmsSettings> b)
    {
        b.ToTable("SmsSettings", "core", t => t.HasCheckConstraint("CK_SmsSettings_Singleton", "[Id] = 1"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.SenderName).HasColumnType("varchar(11)");
        b.Property(x => x.DateFormat).HasColumnType("varchar(20)");
        b.Property(x => x.SendTime).HasColumnType("time(0)");
        b.Property(x => x.RowVersion).IsRowVersion();
    }
}

internal sealed class SmsTemplateSettingConfiguration : IEntityTypeConfiguration<SmsTemplateSetting>
{
    public void Configure(EntityTypeBuilder<SmsTemplateSetting> b)
    {
        b.ToTable("SmsTemplates", "core", t => t.HasCheckConstraint("CK_SmsTemplates_Name", DocumentModel.NotBlank("Name")));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Name).HasMaxLength(SmsTemplates.MaxName);
        b.Property(x => x.Content).HasMaxLength(SmsTemplates.MaxContent);
        b.HasIndex(x => x.Name).IsUnique();
        b.HasIndex(x => x.IsDefault).IsUnique().HasFilter("[IsDefault] = 1");
    }
}

internal sealed class SmsItemSettingConfiguration : IEntityTypeConfiguration<SmsItemSetting>
{
    public void Configure(EntityTypeBuilder<SmsItemSetting> b)
    {
        b.ToTable("SmsItems", "core", t =>
        {
            t.HasCheckConstraint("CK_SmsItems_Name", DocumentModel.NotBlank("Name"));
            t.HasCheckConstraint("CK_SmsItems_Type", TaxPeriodModel.In("Type", SmsItemTypes.All));
            t.HasCheckConstraint("CK_SmsItems_Decimals", "[Decimals] <= 2");
        });
        b.HasKey(x => x.Code); b.Property(x => x.Code).HasColumnType($"varchar({SmsItems.MaxCode})").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Name).HasMaxLength(SmsItems.MaxName);
        b.Property(x => x.Type).HasColumnType("varchar(10)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Thousands).HasMaxLength(1);
        b.Property(x => x.DecimalSeparator).HasMaxLength(1);
    }
}

internal sealed class TaxNotificationConfiguration : IEntityTypeConfiguration<TaxNotification>
{
    public void Configure(EntityTypeBuilder<TaxNotification> b)
    {
        b.ToTable("TaxNotifications", "tax", t =>
        {
            t.HasTrigger("TR_TaxNotifications_Content");
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_TaxNotifications_Status", TaxPeriodModel.In("Status", SmsStatuses.All));
            t.HasCheckConstraint("CK_TaxNotifications_Text", DocumentModel.NotBlank("Text"));
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Recipient).HasMaxLength(512);
        b.Property(x => x.PhoneNumber).HasColumnType("varchar(20)");
        b.Property(x => x.Text).HasMaxLength(SmsText.MaxLength);
        b.Property(x => x.Provider).HasColumnType("varchar(20)");
        b.Property(x => x.SenderName).HasColumnType("varchar(11)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.Status).HasColumnType("varchar(16)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.StatusCode).HasMaxLength(60);
        b.Property(x => x.StatusText).HasMaxLength(400);
        b.Property(x => x.ProviderMessageId).HasColumnType("varchar(60)").UseCollation(DocumentModel.Bin2);
        b.Property(x => x.Cost).HasPrecision(9, 4);
        b.Property(x => x.RequestHash).HasColumnType("binary(32)");
        b.Property(x => x.RowVersion).IsRowVersion();
        // Jedna odpowiedź serwisu nie może potwierdzić dwóch wiadomości (ADR-105 §3.1 pkt 4).
        b.HasIndex(x => new { x.Provider, x.ProviderMessageId }).IsUnique().HasFilter("[ProviderMessageId] IS NOT NULL");
        b.HasIndex(x => new { x.Status, x.NextAttemptAtUtc });
        b.HasIndex(x => new { x.PhoneNumber, x.CreatedAtUtc });
    }
}

internal sealed class TaxNotificationDeadlineConfiguration : IEntityTypeConfiguration<TaxNotificationDeadline>
{
    public void Configure(EntityTypeBuilder<TaxNotificationDeadline> b)
    {
        b.ToTable("TaxNotificationDeadlines", "tax", t =>
        {
            t.HasTrigger("TR_TaxNotificationDeadlines_Immutable");
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_TaxNotificationDeadlines_Kind", DocumentModel.NotBlank("Kind"));
            t.HasCheckConstraint("CK_TaxNotificationDeadlines_Period", TaxPeriodModel.Period);
            t.HasCheckConstraint("CK_TaxNotificationDeadlines_Amount", "[Amount] > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Kind).HasMaxLength(32).IsUnicode(false);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasOne<TaxNotification>().WithMany(x => x.Deadlines).HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.Period, x.Kind, x.TaxpayerId });
    }
}
