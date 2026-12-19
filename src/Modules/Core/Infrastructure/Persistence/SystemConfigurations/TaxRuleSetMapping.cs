using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

// ADR-086 §4: własne zestawy reguł podatkowych i niezmienna historia ich zmian. Zatwierdzonego wiersza nie zmienia także SQL (wyzwalacz).
public sealed class TaxRuleSetMapping : IEntityTypeConfiguration<TaxRuleSetEntry>
{
    public void Configure(EntityTypeBuilder<TaxRuleSetEntry> b)
    {
        b.ToTable("TaxRuleSets", "tax", t =>
        {
            t.HasTrigger("TR_TaxRuleSets_Approved");
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_TaxRuleSets_Status", "[Status] IN ('Draft', 'Approved')");
            t.HasCheckConstraint("CK_TaxRuleSets_Json", "ISJSON([ContentJson]) = 1");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Status).HasColumnType("varchar(16)");
        b.Property(x => x.Form).HasColumnType("varchar(16)");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.ContentJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.Status, x.Form, x.FromPeriod });
    }
}

public sealed class TaxRuleSetChangeMapping : IEntityTypeConfiguration<TaxRuleSetChange>
{
    public void Configure(EntityTypeBuilder<TaxRuleSetChange> b)
    {
        b.ToTable("TaxRuleSetChanges", "audit", t => { t.HasTrigger("TR_TaxRuleSetChanges_Immutable"); t.UseSqlOutputClause(false); });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Operation).HasColumnType("varchar(32)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.BeforeJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.AfterJson).HasColumnType("nvarchar(max)");
        b.HasIndex(x => new { x.SetId, x.OccurredAtUtc });
    }
}
