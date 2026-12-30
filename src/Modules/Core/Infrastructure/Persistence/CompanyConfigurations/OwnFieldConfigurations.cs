using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// ADR-089 §5–§6: wartości pól własnych przy rekordach firmy i kopia definicji, według której powstał plik.
internal sealed class OwnFieldValueConfiguration : IEntityTypeConfiguration<OwnFieldValue>
{
    public void Configure(EntityTypeBuilder<OwnFieldValue> b)
    {
        b.ToTable("OwnFieldValues", "core", t =>
        {
            t.HasCheckConstraint("CK_OwnFieldValues_Record",
                "(" + string.Join(" + ", OwnFieldRecords.Columns.Values.Select(x => $"CASE WHEN [{x}] IS NULL THEN 0 ELSE 1 END")) + ") = 1");
            t.HasCheckConstraint("CK_OwnFieldValues_Value", "[Amount] IS NOT NULL OR [Text] IS NOT NULL OR [Date] IS NOT NULL");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Name).HasMaxLength(64);
        b.Property(x => x.Amount).HasPrecision(24, 8);
        b.Property(x => x.Text).HasMaxLength(2000);
        DocumentModel.Tracked(b);
        b.HasOne<KpirEntry>().WithMany().HasForeignKey(x => x.KpirEntryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<RevenueEntry>().WithMany().HasForeignKey(x => x.RevenueEntryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<ContractorAddress>().WithMany().HasForeignKey(x => x.AddressId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ContractorContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ContractorBankAccount>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ProductGroup>().WithMany().HasForeignKey(x => x.ProductGroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        // Zapis dokumentu zakłada pozycje od nowa — wartości przenosi DocumentStore (ADR-089 §12), reszta znika razem z pozycją.
        b.HasOne<DocumentLine>().WithMany().HasForeignKey(x => x.DocumentLineId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<VatRegisterEntry>().WithMany().HasForeignKey(x => x.VatEntryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<KpirInventory>().WithMany().HasForeignKey(x => x.InventoryId).OnDelete(DeleteBehavior.Cascade);
        foreach (var column in OwnFieldRecords.Columns.Values)
            b.HasIndex(column, nameof(OwnFieldValue.Name)).IsUnique().HasFilter($"[{column}] IS NOT NULL");
    }
}

internal sealed class DeclarationDefinitionConfiguration : IEntityTypeConfiguration<DeclarationDefinition>
{
    public void Configure(EntityTypeBuilder<DeclarationDefinition> b)
    {
        b.ToTable("DeclarationDefinitions", "tax", t => t.HasCheckConstraint("CK_DeclarationDefinitions_Json", "ISJSON([ContentJson]) = 1"));
        b.HasKey(x => x.DeclarationId); b.Property(x => x.DeclarationId).ValueGeneratedNever();
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.ContentJson).HasColumnType("nvarchar(max)");
        b.HasOne<Declaration>().WithOne().HasForeignKey<DeclarationDefinition>(x => x.DeclarationId).OnDelete(DeleteBehavior.Cascade);
    }
}
