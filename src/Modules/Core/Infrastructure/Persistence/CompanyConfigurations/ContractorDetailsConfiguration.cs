using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

internal sealed class AddressTypeConfiguration : IEntityTypeConfiguration<AddressType>
{
    public void Configure(EntityTypeBuilder<AddressType> b)
    {
        b.ToTable("AddressTypes", "ref", t => t.HasCheckConstraint("CK_AddressTypes_Name", "LEN(LTRIM(RTRIM([Name]))) > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Name).IsUnique();
        b.HasData(new { Id = 1, Name = "Adres rejestrowy" }, new { Id = 2, Name = "Adres korespondencyjny" });
    }
}

internal sealed class ContractorAddressConfiguration : IEntityTypeConfiguration<ContractorAddress>
{
    public void Configure(EntityTypeBuilder<ContractorAddress> b)
    {
        b.ToTable("ContractorAddresses", "core");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Street).HasMaxLength(200);
        b.Property(x => x.BuildingNo).HasMaxLength(20);
        b.Property(x => x.ApartmentNo).HasMaxLength(20);
        b.Property(x => x.PostalCode).HasMaxLength(20);
        b.Property(x => x.City).HasMaxLength(150);
        b.Property(x => x.Region).HasMaxLength(100);
        b.Property(x => x.CountryCode).HasColumnType("char(2)");
        b.Property(x => x.ValidFrom).HasColumnType("date");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AddressType>().WithMany().HasForeignKey(x => x.AddressTypeId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ContractorId, x.AddressTypeId }).IsUnique().HasFilter("[IsDefault] = 1");
    }
}

internal sealed class ContractorBankAccountConfiguration : IEntityTypeConfiguration<ContractorBankAccount>
{
    public void Configure(EntityTypeBuilder<ContractorBankAccount> b)
    {
        b.ToTable("ContractorBankAccounts", "core");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.AccountNumber).HasMaxLength(100).IsRequired();
        b.Property(x => x.BankName).HasMaxLength(200);
        b.Property(x => x.Bic).HasColumnType("varchar(11)");
        b.Property(x => x.CurrencyCode).HasColumnType("char(3)");
        b.Property(x => x.AccountHolderName).HasMaxLength(256);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Notes).HasColumnType("nvarchar(max)");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
        // Jawny filtr zastępuje domyślny filtr EF "CurrencyCode IS NOT NULL".
        // SQL Server uwzględnia NULL w unikalności: osobna grupa bez waluty.
        b.HasIndex(x => new { x.ContractorId, x.CurrencyCode }).IsUnique().HasFilter("[IsDefault] = 1");
    }
}

internal sealed class ContractorContactConfiguration : IEntityTypeConfiguration<ContractorContact>
{
    public void Configure(EntityTypeBuilder<ContractorContact> b)
    {
        b.ToTable("ContractorContacts", "core", t => t.HasCheckConstraint("CK_ContractorContacts_Name", "LEN(LTRIM(RTRIM([Name]))) > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Name).HasMaxLength(256).IsRequired();
        b.Property(x => x.FirstName).HasMaxLength(100);
        b.Property(x => x.BirthDate).HasColumnType("date");
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.Phone).HasMaxLength(100);
        b.Property(x => x.Street).HasMaxLength(200);
        b.Property(x => x.BuildingNo).HasMaxLength(20);
        b.Property(x => x.ApartmentNo).HasMaxLength(20);
        b.Property(x => x.PostalCode).HasMaxLength(20);
        b.Property(x => x.City).HasMaxLength(150);
        b.Property(x => x.CountryCode).HasColumnType("char(2)");
        b.Property(x => x.Notes).HasColumnType("nvarchar(max)");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
        // ADR-067: stanowisko ze słownika; najwyżej jeden kontakt „Dla JPK” na kontrahenta.
        b.HasOne<ContactPosition>().WithMany().HasForeignKey(x => x.PositionId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.ContractorId, "IX_ContractorContacts_ContractorId");
        b.HasIndex(x => x.ContractorId, "UX_ContractorContacts_JpkContact").IsUnique().HasFilter($"[PositionId] = {ContactPosition.JpkContactId}");
    }
}

// ADR-067: otwarte słowniki kartoteki — nazwy unikalne (kolacja bazy firmy nie rozróżnia wielkości liter),
// pozycje programu ze stałym Code i Id.
internal static class ContractorDictionaryMapping
{
    public static void Configure<T>(EntityTypeBuilder<T> b, string table) where T : ContractorDictionaryItem
    {
        b.ToTable(table, "ref", t =>
        {
            t.HasCheckConstraint($"CK_{table}_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
            t.HasCheckConstraint($"CK_{table}_SystemActive", "[Code] IS NULL OR [IsActive] = 1");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.Code).HasColumnType("varchar(32)").UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Name).HasMaxLength(ContractorDictionaryItem.NameMaxLength).IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Ignore(x => x.IsSystem);
        b.HasIndex(x => x.Name).IsUnique();
        b.HasIndex(x => x.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
    }
}

internal sealed class ContactPositionConfiguration : IEntityTypeConfiguration<ContactPosition>
{
    public void Configure(EntityTypeBuilder<ContactPosition> b)
    {
        ContractorDictionaryMapping.Configure(b, "ContactPositions");
        b.HasData(
            new { Id = ContactPosition.OwnerId, Code = ContactPosition.OwnerCode, Name = "Właściciel", IsActive = true },
            new { Id = ContactPosition.JpkContactId, Code = ContactPosition.JpkContactCode, Name = "Dla JPK", IsActive = true });
    }
}

internal sealed class LegalFormConfiguration : IEntityTypeConfiguration<LegalForm>
{
    public void Configure(EntityTypeBuilder<LegalForm> b)
    {
        ContractorDictionaryMapping.Configure(b, "LegalForms");
        b.HasData(
            new { Id = LegalForm.NaturalPersonId, Code = LegalForm.NaturalPersonCode, Name = "Osoba fizyczna", IsActive = true },
            new { Id = 2, Code = (string?)null, Name = "Sp. cywilna", IsActive = true },
            new { Id = 3, Code = (string?)null, Name = "Sp. z o.o.", IsActive = true },
            new { Id = 4, Code = (string?)null, Name = "S.A.", IsActive = true },
            new { Id = 5, Code = (string?)null, Name = "Stowarzyszenie", IsActive = true },
            new { Id = 6, Code = (string?)null, Name = "Fundacja", IsActive = true });
    }
}

internal sealed class ContractorCreateOperationConfiguration : IEntityTypeConfiguration<ContractorCreateOperation>
{
    public void Configure(EntityTypeBuilder<ContractorCreateOperation> b)
    {
        b.ToTable("ContractorCreateOperations", "core");
        b.HasKey(x => new { x.ActorIssuerId, x.ActorId, x.OperationKind, x.OperationId });
        b.Property(x => x.OperationKind).HasMaxLength(32).HasDefaultValue("Contractor");
        b.Property(x => x.RequestHash).HasColumnType("varchar(64)").IsRequired();
        b.Property(x => x.ResponseJson).HasColumnType("nvarchar(max)").IsRequired();
        b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.NoAction);
    }
}
