using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

// ADR-089 §6: schematy MF, definicje plików JPK i pola własne instalacji. Zatwierdzonej definicji, schematu i historii nie zmienia także SQL (wyzwalacze).
public sealed class JpkSchemaFileMapping : IEntityTypeConfiguration<JpkSchemaFile>
{
    public void Configure(EntityTypeBuilder<JpkSchemaFile> b)
    {
        b.ToTable("JpkSchemas", "tax", t => { t.HasTrigger("TR_JpkSchemas_Immutable"); t.UseSqlOutputClause(false); });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.FileName).HasMaxLength(260);
        b.Property(x => x.Sha256).HasColumnType("binary(32)");
        b.Property(x => x.Content).HasColumnType("varbinary(max)");
        b.Property(x => x.Source).HasMaxLength(1000);
        b.Property(x => x.AddedBy).HasMaxLength(256);
        b.HasIndex(x => new { x.Sha256, x.FileName }).IsUnique();
    }
}

public sealed class JpkDefinitionMapping : IEntityTypeConfiguration<JpkDefinitionEntry>
{
    public void Configure(EntityTypeBuilder<JpkDefinitionEntry> b)
    {
        b.ToTable("JpkDefinitions", "tax", t =>
        {
            t.HasTrigger("TR_JpkDefinitions_Approved");
            t.UseSqlOutputClause(false);
            t.HasCheckConstraint("CK_JpkDefinitions_Status", "[Status] IN ('Draft', 'Approved')");
            t.HasCheckConstraint("CK_JpkDefinitions_Json", "ISJSON([ContentJson]) = 1");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Status).HasColumnType("varchar(16)");
        b.Property(x => x.Kind).HasMaxLength(64);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.ContentJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.BasedOn).HasMaxLength(300);
        b.Property(x => x.ChangesJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.TestedHash).HasColumnType("char(64)");
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.Status, x.Kind, x.FromPeriod });
        b.HasMany(x => x.Schemas).WithOne().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class JpkDefinitionSchemaMapping : IEntityTypeConfiguration<JpkDefinitionSchema>
{
    public void Configure(EntityTypeBuilder<JpkDefinitionSchema> b)
    {
        b.ToTable("JpkDefinitionSchemas", "tax");
        b.HasKey(x => new { x.DefinitionId, x.SchemaId });
        b.HasOne(x => x.Schema).WithMany().HasForeignKey(x => x.SchemaId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OwnFieldMapping : IEntityTypeConfiguration<OwnFieldEntry>
{
    public void Configure(EntityTypeBuilder<OwnFieldEntry> b)
    {
        b.ToTable("OwnFields", "tax", t =>
        {
            t.HasCheckConstraint("CK_OwnFields_Place", "[Place] IN (" + string.Join(", ", OwnFieldPlaces.All.Select(x => $"'{x}'")) + ")");
            t.HasCheckConstraint("CK_OwnFields_Kind", "[Kind] IN ('Amount', 'Text', 'Date', 'Choice')");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Place).HasColumnType("varchar(16)");
        b.Property(x => x.Name).HasMaxLength(64);
        b.Property(x => x.Kind).HasColumnType("varchar(16)");
        b.Property(x => x.Label).HasMaxLength(100);
        b.Property(x => x.OptionsJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.Place, x.Name }).IsUnique();
    }
}

public sealed class JpkDefinitionChangeMapping : IEntityTypeConfiguration<JpkDefinitionChange>
{
    public void Configure(EntityTypeBuilder<JpkDefinitionChange> b)
    {
        b.ToTable("JpkDefinitionChanges", "audit", t => { t.HasTrigger("TR_JpkDefinitionChanges_Immutable"); t.UseSqlOutputClause(false); });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.RecordType).HasColumnType("varchar(16)");
        b.Property(x => x.Operation).HasColumnType("varchar(32)");
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.BeforeJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.AfterJson).HasColumnType("nvarchar(max)");
        b.HasIndex(x => new { x.RecordType, x.RecordId, x.OccurredAtUtc });
    }
}
