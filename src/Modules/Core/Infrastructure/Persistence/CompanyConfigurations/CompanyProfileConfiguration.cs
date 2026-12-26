using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

internal sealed class CompanyProfileConfiguration : IEntityTypeConfiguration<CompanyProfile>
{
    public void Configure(EntityTypeBuilder<CompanyProfile> builder)
    {
        builder.ToTable("CompanyProfile", "core", table =>
        {
            table.HasCheckConstraint("CK_CompanyProfile_Singleton", "[SingletonKey] = 1");
            table.HasCheckConstraint("CK_CompanyProfile_CompanyId", "[CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CompanyProfile_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
            table.HasCheckConstraint("CK_CompanyProfile_Dates", "[UpdatedAtUtc] >= [CreatedAtUtc]");
            // ADR-067: kody US — 4 cyfry (słownik w System, bez FK między bazami); JPK_VAT: 0 nie dotyczy, 1 V7M, 2 V7K.
            table.HasCheckConstraint("CK_CompanyProfile_TaxOffices", "([VatTaxOfficeCode] IS NULL OR [VatTaxOfficeCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%') AND ([IncomeTaxOfficeCode] IS NULL OR [IncomeTaxOfficeCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");
            table.HasCheckConstraint("CK_CompanyProfile_JpkVatForm", "[JpkVatForm] IS NULL OR [JpkVatForm] IN (0, 1, 2)");
            // ADR-079 §13: miejsca po przecinku — ilość do 6, cena do 8 (typy TIlosci i TKwotowy2 wzoru FA(3)).
            table.HasCheckConstraint("CK_CompanyProfile_DocumentDecimals", "[DocumentQuantityDecimals] <= 6 AND [DocumentPriceDecimals] <= 8");
        });
        builder.HasKey(x => x.SingletonKey);
        builder.Property(x => x.SingletonKey).ValueGeneratedNever();
        builder.HasAlternateKey(x => x.CompanyId);
        builder.Property(x => x.CompanyId).ValueGeneratedNever();
        builder.Property(x => x.Name).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Nip).HasMaxLength(32);
        builder.Property(x => x.Regon).HasMaxLength(14);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.Property(x => x.VatTaxOfficeCode).HasColumnType("char(4)").UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.IncomeTaxOfficeCode).HasColumnType("char(4)").UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.JpkVatForm).HasConversion<byte?>();
        // ADR-069 §7.6: domyślnie włączone; wartość domyślna kolumny (1) tylko w migracji dla istniejących profili,
        // bez HasDefaultValue — inaczej EF pomijałby jawne „false” przy wstawianiu profilu.
        builder.Property(x => x.JpkMergeEntryParts);
        // ADR-079 §13: ustawienia dokumentów firmy (wartość domyślna kolumn tylko w migracji, jak wyżej).
        builder.Property(x => x.DocumentQuantityDecimals);
        builder.Property(x => x.DocumentPriceDecimals);
        builder.Property(x => x.DocumentHiddenFields).HasMaxLength(400);
        builder.HasOne<VatRate>().WithMany().HasForeignKey(x => x.DefaultPurchaseVatRateId).OnDelete(DeleteBehavior.NoAction);
    }
}

// ADR-067: niezmienna historia parametrów firmy (wyzwalacz w migracji blokuje UPDATE/DELETE).
internal sealed class CompanyProfileChangeConfiguration : IEntityTypeConfiguration<CompanyProfileChange>
{
    public void Configure(EntityTypeBuilder<CompanyProfileChange> b)
    {
        b.ToTable("CompanyProfileChanges", "audit", t =>
        {
            t.HasTrigger("TR_CompanyProfileChanges_Immutable");
            t.HasCheckConstraint("CK_CompanyProfileChanges_Json", "ISJSON([AfterJson]) = 1 AND ISJSON([BeforeJson]) = 1");
            t.HasCheckConstraint("CK_CompanyProfileChanges_Actor", "[ActorId] <> '00000000-0000-0000-0000-000000000000' AND [ActorIssuerId] <> '00000000-0000-0000-0000-000000000000'");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.ActorName).HasMaxLength(256);
        b.Property(x => x.OccurredAtUtc).HasColumnType("datetimeoffset(7)");
        b.Property(x => x.CorrelationId).HasMaxLength(128);
        b.HasIndex(x => x.OccurredAtUtc);
    }
}
