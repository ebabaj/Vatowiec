using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

// ADR-083: szablony wydruków instalacji i niezmienna historia ich zmian.
public sealed class PrintTemplateMapping : IEntityTypeConfiguration<PrintTemplate>
{
    public void Configure(EntityTypeBuilder<PrintTemplate> b)
    {
        b.ToTable("PrintTemplates", "print");
        b.HasKey(x => x.Code);
        b.Property(x => x.Code).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2").ValueGeneratedNever();
        b.Property(x => x.Content).HasColumnType("nvarchar(max)");
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.RowVersion).IsRowVersion();
    }
}

public sealed class PrintTemplateChangeMapping : IEntityTypeConfiguration<PrintTemplateChange>
{
    public void Configure(EntityTypeBuilder<PrintTemplateChange> b)
    {
        b.ToTable("PrintTemplateChanges", "audit", t => { t.HasTrigger("TR_PrintTemplateChanges_Immutable"); t.UseSqlOutputClause(false); });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(64)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.BeforeContent).HasColumnType("nvarchar(max)");
        b.Property(x => x.AfterContent).HasColumnType("nvarchar(max)");
        b.HasIndex(x => new { x.Code, x.OccurredAtUtc });
    }
}
