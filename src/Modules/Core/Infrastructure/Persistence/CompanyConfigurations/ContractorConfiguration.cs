using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

internal sealed class ContractorConfiguration : IEntityTypeConfiguration<Contractor>
{
    public void Configure(EntityTypeBuilder<Contractor> builder)
    {
        builder.ToTable("Contractors", "core", table =>
        {
            table.UseSqlOutputClause(false); // Tabela ma trigger chroniący hierarchię.
            table.HasCheckConstraint("CK_Contractors_Parent", "[ParentId] IS NULL OR [ParentId] <> [Id]");
            // ADR-058: kod opcjonalny (kartoteka = kontrahenci z kodem); wpisany nie może być pusty.
            table.HasCheckConstraint("CK_Contractors_Code", "[Code] IS NULL OR LEN(LTRIM(RTRIM([Code]))) > 0");
            table.HasCheckConstraint("CK_Contractors_CountryCode",
                "LEN([CountryCode]) = 2 AND [CountryCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%'");
            table.HasCheckConstraint("CK_Contractors_Dates", "[UpdatedAtUtc] >= [CreatedAtUtc]");
            // ADR-049/050: Twoja firma (Id 0) jest zawsze aktywna.
            table.HasCheckConstraint("CK_Contractors_OwnCompanyActive", "[Id] <> 0 OR [IsActive] = 1");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();
        builder.Property(x => x.Code).HasMaxLength(64);
        // ADR-050: nazwa obowiązująca dziś, wyliczana z core.ContractorNames (bez drugiej kopii).
        // EF jej nie zapisuje ani nie odczytuje po zapisie; zmianę nazwy przenosi CompanyDbContext.
        var name = builder.Property(x => x.Name).HasMaxLength(ContractorName.MaxLength).IsRequired()
            .HasComputedColumnSql("[core].[ContractorNameOn]([Id], NULL)", stored: false);
        name.ValueGeneratedNever();
        name.Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        name.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        // ClientCascade: w bazie bez kaskady (NO ACTION); w EF usunięcie kontrahenta oznacza też wpisy,
        // a zapis i tak odrzuca CompanyDbContext (kontrahentów nie usuwamy).
        builder.HasMany(x => x.Names).WithOne().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.ClientCascade);
        builder.Navigation(x => x.Names).HasField("names").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Property(x => x.CountryCode).HasMaxLength(2).IsRequired();
        builder.Property(x => x.TaxId).HasMaxLength(100);
        builder.Property(x => x.VatEuId).HasMaxLength(100);
        builder.Property(x => x.KsefIdWew).HasMaxLength(100);
        builder.Property(x => x.Regon).HasMaxLength(100);
        builder.Property(x => x.Krs).HasMaxLength(100);
        builder.Property(x => x.Bdo).HasMaxLength(100);
        builder.Property(x => x.Pesel).HasMaxLength(100);
        builder.Property(x => x.EoriNumber).HasMaxLength(256);
        // ADR-067: podmiot powiązany (TP) i forma działalności ze słownika firmy.
        builder.Property(x => x.IsRelatedParty).HasDefaultValue(false);
        builder.Property(x => x.VatByReceipt).HasDefaultValue(false);
        builder.HasOne<LegalForm>().WithMany().HasForeignKey(x => x.LegalFormId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
        builder.HasIndex(x => new { x.IsActive, x.Code });
    }
}

internal sealed class ContractorNameConfiguration : IEntityTypeConfiguration<ContractorName>
{
    public void Configure(EntityTypeBuilder<ContractorName> builder)
    {
        builder.ToTable("ContractorNames", "core", table =>
        {
            table.HasCheckConstraint("CK_ContractorNames_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
            table.HasCheckConstraint("CK_ContractorNames_ValidFrom", "[ValidFrom] >= '19000101'");
            table.HasCheckConstraint("CK_ContractorNames_Dates", "[UpdatedAtUtc] >= [CreatedAtUtc]");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();
        builder.Property(x => x.ValidFrom).HasColumnType("date");
        builder.Property(x => x.Name).HasMaxLength(ContractorName.MaxLength).IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => new { x.ContractorId, x.ValidFrom }).IsUnique();
    }
}
