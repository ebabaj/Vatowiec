using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

// ADR-068: komunikaty Latarni KSeF — publiczne dane MF w Vatowiec_System (zasada ADR-048).
internal sealed class KsefLighthouseMessageMapping : IEntityTypeConfiguration<KsefLighthouseMessage>
{
    public void Configure(EntityTypeBuilder<KsefLighthouseMessage> b)
    {
        b.ToTable("KsefLighthouseMessages", "ref", t =>
        {
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_KsefLighthouseMessages_Category", "[Category] IN ('MAINTENANCE', 'FAILURE', 'TOTAL_FAILURE')");
            t.HasCheckConstraint("CK_KsefLighthouseMessages_Type", "[Type] IN ('MAINTENANCE_ANNOUNCEMENT', 'FAILURE_START', 'FAILURE_END')");
        });
        b.HasKey(x => x.MessageId);
        b.Property(x => x.MessageId).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").ValueGeneratedNever();
        b.Property(x => x.Category).HasMaxLength(20).IsUnicode(false).IsRequired();
        b.Property(x => x.Type).HasMaxLength(30).IsUnicode(false).IsRequired();
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Text).HasMaxLength(4000).IsRequired();
        b.HasIndex(x => new { x.EventId, x.Category });
    }
}

internal sealed class KsefLighthouseSyncMapping : IEntityTypeConfiguration<KsefLighthouseSync>
{
    public void Configure(EntityTypeBuilder<KsefLighthouseSync> b)
    {
        b.ToTable("KsefLighthouseSync", "ops", t =>
        {
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_KsefLighthouseSync_Singleton", "[Id] = 1");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Environment).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.Status).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.ErrorText).HasMaxLength(400);
    }
}
