using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

// ADR-105 §4: konto SMS-fly instalacji. Wynik „Sprawdź połączenie” jest w osobnej tabeli, żeby nie zmieniał wersji ustawień.
internal sealed class SmsConfigurationMapping : IEntityTypeConfiguration<SmsConfiguration>
{
    public void Configure(EntityTypeBuilder<SmsConfiguration> b)
    {
        b.ToTable("SmsConfiguration", "security", t => t.HasCheckConstraint("CK_SmsConfiguration_Singleton", "[Id] = 1"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.ProtectedApiKey).HasColumnType("varbinary(4000)");
        b.Property(x => x.SenderName).HasColumnType("varchar(11)");
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasData(new { Id = 1 });
    }
}

internal sealed class SmsGatewayStateMapping : IEntityTypeConfiguration<SmsGatewayState>
{
    public void Configure(EntityTypeBuilder<SmsGatewayState> b)
    {
        b.ToTable("SmsGatewayState", "ops", t => t.HasCheckConstraint("CK_SmsGatewayState_Singleton", "[Id] = 1"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Problem).HasMaxLength(400);
        b.Property(x => x.Balance).HasPrecision(18, 4);
        b.Property(x => x.SenderNames).HasMaxLength(2200);
        b.Property(x => x.PartPrice).HasPrecision(9, 4);
        b.HasData(new { Id = 1 });
    }
}
