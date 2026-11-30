using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

// ADR-055: klucz publiczny usługi Operations i harmonogram pobierania z KSeF.
internal sealed class ServiceKeyConfiguration : IEntityTypeConfiguration<ServiceKey>
{
    public void Configure(EntityTypeBuilder<ServiceKey> builder)
    {
        builder.ToTable("ServiceKeys", "ops", t => t.HasCheckConstraint("CK_ServiceKeys_KeyId", "LEN([KeyId]) = 44"));
        builder.HasKey(x => x.Purpose);
        builder.Property(x => x.Purpose).HasColumnType("varchar(30)");
        builder.Property(x => x.PublicKey).HasColumnType("varbinary(2048)");
        builder.Property(x => x.KeyId).HasColumnType("char(44)");
    }
}

// Bez FK do firmy: to tylko indeks „kiedy zajrzeć”; wiersze firm usuniętych lub nieaktywnych usługa pomija i usuwa.
internal sealed class KsefScheduleConfiguration : IEntityTypeConfiguration<KsefSchedule>
{
    public void Configure(EntityTypeBuilder<KsefSchedule> builder)
    {
        builder.ToTable("KsefSchedules", "ops");
        builder.HasKey(x => x.CompanyId);
        builder.Property(x => x.CompanyId).ValueGeneratedNever();
        builder.HasIndex(x => x.NextRunAtUtc);
    }
}
