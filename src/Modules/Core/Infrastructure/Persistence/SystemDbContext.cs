using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence.SystemConfigurations;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class SystemDbContext(DbContextOptions<SystemDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<TableView> TableViews => Set<TableView>();
    public DbSet<TableViewChange> TableViewChanges => Set<TableViewChange>();
    public DbSet<CompanyDatabaseRegistration> CompanyDatabases => Set<CompanyDatabaseRegistration>();
    public DbSet<CompanyAccess> CompanyAccesses => Set<CompanyAccess>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<UserPasswordHistory> UserPasswordHistories => Set<UserPasswordHistory>();
    public DbSet<PasswordPolicy> PasswordPolicies => Set<PasswordPolicy>();
    public DbSet<PasswordPolicyChange> PasswordPolicyChanges => Set<PasswordPolicyChange>();
    public DbSet<UserAdministrationChange> UserAdministrationChanges => Set<UserAdministrationChange>();
    public DbSet<InstallationIdentity> InstallationIdentities => Set<InstallationIdentity>();
    public DbSet<TaxIdentifierScheme> TaxIdentifierSchemes => Set<TaxIdentifierScheme>();
    public DbSet<GusConfiguration> GusConfigurations => Set<GusConfiguration>();
    public DbSet<RegistryConfiguration> RegistryConfigurations => Set<RegistryConfiguration>();
    public DbSet<RegistryConfigurationChange> RegistryConfigurationChanges => Set<RegistryConfigurationChange>();
    // ADR-083: szablony wydruków instalacji.
    public DbSet<PrintTemplate> PrintTemplates => Set<PrintTemplate>();
    public DbSet<PrintTemplateChange> PrintTemplateChanges => Set<PrintTemplateChange>();
    // ADR-086: własne zestawy reguł podatkowych instalacji.
    public DbSet<TaxRuleSetEntry> TaxRuleSets => Set<TaxRuleSetEntry>();
    public DbSet<TaxRuleSetChange> TaxRuleSetChanges => Set<TaxRuleSetChange>();
    // ADR-089: schematy i definicje plików JPK oraz pola własne instalacji.
    public DbSet<JpkSchemaFile> JpkSchemas => Set<JpkSchemaFile>();
    public DbSet<JpkDefinitionEntry> JpkDefinitions => Set<JpkDefinitionEntry>();
    public DbSet<OwnFieldEntry> OwnFields => Set<OwnFieldEntry>();
    public DbSet<JpkDefinitionChange> JpkDefinitionChanges => Set<JpkDefinitionChange>();
    public DbSet<CompanyOperation> CompanyOperations => Set<CompanyOperation>();
    public DbSet<CompanyOperationEvent> CompanyOperationEvents => Set<CompanyOperationEvent>();
    public DbSet<CompanyBackup> CompanyBackups => Set<CompanyBackup>();
    public DbSet<BackupPolicy> BackupPolicies => Set<BackupPolicy>();
    public DbSet<CompanyBackupSchedule> CompanyBackupSchedules => Set<CompanyBackupSchedule>();
    public DbSet<BackupSettingChange> BackupSettingChanges => Set<BackupSettingChange>();
    public DbSet<BackupReminderSnooze> BackupReminderSnoozes => Set<BackupReminderSnooze>();
    public DbSet<DeletedCompany> DeletedCompanies => Set<DeletedCompany>();
    public DbSet<RestoreImportFile> RestoreImportFiles => Set<RestoreImportFile>();
    public DbSet<ServerTlsConfiguration> ServerTlsConfigurations => Set<ServerTlsConfiguration>();
    public DbSet<ServerTlsState> ServerTlsStates => Set<ServerTlsState>();
    public DbSet<ServerTlsChange> ServerTlsChanges => Set<ServerTlsChange>();
    // ADR-048: wspólne dane referencyjne (kursy NBP) instalacji.
    public DbSet<ReferenceCurrency> Currencies => Set<ReferenceCurrency>();
    public DbSet<TaxOffice> TaxOffices => Set<TaxOffice>();
    public DbSet<KsefLighthouseMessage> KsefLighthouseMessages => Set<KsefLighthouseMessage>();
    public DbSet<KsefLighthouseSync> KsefLighthouseSyncs => Set<KsefLighthouseSync>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<ExchangeRateSync> ExchangeRateSyncs => Set<ExchangeRateSync>();
    public DbSet<ExchangeRateConflict> ExchangeRateConflicts => Set<ExchangeRateConflict>();
    public DbSet<ExchangeRateOperation> ExchangeRateOperations => Set<ExchangeRateOperation>();
    // ADR-055: klucz usługi Operations i harmonogram pobierania z KSeF.
    public DbSet<ServiceKey> ServiceKeys => Set<ServiceKey>();
    public DbSet<KsefSchedule> KsefSchedules => Set<KsefSchedule>();
    // ADR-105: konto SMS-fly instalacji i wynik „Sprawdź połączenie”.
    public DbSet<SmsConfiguration> SmsConfigurations => Set<SmsConfiguration>();
    public DbSet<SmsGatewayState> SmsGatewayStates => Set<SmsGatewayState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<TableView>(b =>
        {
            b.ToTable("TableViews", "security", t => t.HasCheckConstraint("CK_TableViews_PageSize", "[PageSize] IS NULL OR [PageSize] IN (25,50,100,200)"));
            b.HasKey(x => x.Id);
            b.Property(x => x.TableId).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2");
            b.Property(x => x.ColumnsJson).HasMaxLength(TableView.LayoutLength);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => new { x.InstallationId, x.OwnerId, x.TableId }).IsUnique();
        });
        modelBuilder.Entity<TableViewChange>(b =>
        {
            b.ToTable("TableViewChanges", "audit", t => t.HasTrigger("TR_TableViewChanges_Immutable"));
            b.HasKey(x => x.Id);
            b.Property(x => x.TableId).HasMaxLength(64);
            b.Property(x => x.ActorName).HasMaxLength(256);
            b.Property(x => x.BeforeJson).HasMaxLength(TableView.LayoutLength); b.Property(x => x.AfterJson).HasMaxLength(TableView.LayoutLength);
        });
        modelBuilder.Entity<PasswordPolicy>(b =>
        {
            b.ToTable("PasswordPolicy", "security", t => t.HasCheckConstraint("CK_PasswordPolicy_Values", "[SingletonKey]=1 AND [MinimumLength] BETWEEN 1 AND 1024"));
            b.HasKey(x => x.SingletonKey); b.Property(x => x.SingletonKey).ValueGeneratedNever(); b.Property(x => x.RowVersion).IsRowVersion();
            b.HasData(new
            {
                SingletonKey = 1,
                IsEnabled = true,
                MinimumLength = 12,
                RequireUppercase = true,
                RequireLowercase = true,
                RequireDigit = true,
                RequireSpecialCharacter = true,
                PreventPasswordReuse = false,
                PreviousPasswordCount = 5,
                EnforcePasswordExpiration = false,
                PasswordValidityDays = 90
            });
            b.ToTable("PasswordPolicy", "security", t => t.HasCheckConstraint("CK_PasswordPolicy_Lifetime", "[PreviousPasswordCount] BETWEEN 1 AND 20 AND [PasswordValidityDays] BETWEEN 1 AND 3650"));
        });
        modelBuilder.Entity<UserPasswordHistory>(b =>
        {
            b.ToTable("UserPasswordHistory", "security"); b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.UserId, x.Id }); b.Property(x => x.PasswordHash).HasMaxLength(2048);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<PasswordPolicyChange>(b =>
        {
            b.ToTable("PasswordPolicyChanges", "audit", t => t.HasTrigger("TR_PasswordPolicyChanges_Immutable"));
            b.HasKey(x => x.Id); b.Property(x => x.ActorName).HasMaxLength(256);
            b.Property(x => x.BeforeJson).HasMaxLength(2048); b.Property(x => x.AfterJson).HasMaxLength(2048);
        });
        modelBuilder.Entity<UserAdministrationChange>(b =>
        {
            b.ToTable("UserAdministrationChanges", "audit", t => t.HasTrigger("TR_UserAdministrationChanges_Immutable"));
            b.HasKey(x => x.Id);
            b.Property(x => x.ActorName).HasMaxLength(256); b.Property(x => x.TargetName).HasMaxLength(256);
            b.Property(x => x.Operation).HasMaxLength(48);
            b.HasIndex(x => new { x.TargetId, x.Id });
        });
        modelBuilder.ApplyConfiguration(new RegistryConfigurationMapping());
        modelBuilder.ApplyConfiguration(new RegistryConfigurationChangeMapping());
        modelBuilder.ApplyConfiguration(new PrintTemplateMapping());
        modelBuilder.ApplyConfiguration(new PrintTemplateChangeMapping());
        modelBuilder.ApplyConfiguration(new TaxRuleSetMapping());
        modelBuilder.ApplyConfiguration(new TaxRuleSetChangeMapping());
        modelBuilder.ApplyConfiguration(new JpkSchemaFileMapping());
        modelBuilder.ApplyConfiguration(new JpkDefinitionMapping());
        modelBuilder.ApplyConfiguration(new JpkDefinitionSchemaMapping());
        modelBuilder.ApplyConfiguration(new OwnFieldMapping());
        modelBuilder.ApplyConfiguration(new JpkDefinitionChangeMapping());
        modelBuilder.Entity<GusConfiguration>(entity =>
        {
            entity.ToTable("GusConfiguration", "security", table =>
            {
                table.HasCheckConstraint("CK_GusConfiguration_Singleton", "[SingletonKey] = 1");
                table.HasCheckConstraint("CK_GusConfiguration_NameMatchThreshold", "[NameMatchThreshold] BETWEEN 1 AND 100");
            });
            entity.HasKey(x => x.SingletonKey);
            entity.Property(x => x.SingletonKey).ValueGeneratedNever();
            entity.Property(x => x.ProtectedApiKey).HasMaxLength(8192);
            // ADR-051: próg zgodności nazwy przy kilku podmiotach z GUS.
            entity.Property(x => x.NameMatchThreshold).HasDefaultValue(GusConfiguration.DefaultNameMatchThreshold).HasSentinel((byte)0);
            entity.Property(x => x.RowVersion).IsRowVersion();
        });
        modelBuilder.Entity<TaxIdentifierScheme>(b =>
        {
            b.ToTable("TaxIdentifierSchemes", "ref", t => t.HasCheckConstraint("CK_TaxIdentifierSchemes_Dates", "[ValidTo] IS NULL OR [ValidTo]>=[ValidFrom]"));
            b.HasKey(x => x.Id);
            b.Property(x => x.CountryCode).HasColumnType("char(2)");
            b.Property(x => x.IdentifierType).HasMaxLength(16);
            b.Property(x => x.VatPrefix).HasMaxLength(2);
            b.Property(x => x.FormatPattern).HasMaxLength(512);
            b.Property(x => x.AlgorithmKey).HasMaxLength(64);
            b.Property(x => x.Version).HasMaxLength(32);
            b.Property(x => x.SourceUrl).HasMaxLength(1024);
            b.HasIndex(x => new { x.CountryCode, x.IdentifierType, x.Version }).IsUnique();
            b.HasData(Vatowiec.Core.Application.TaxSchemeSeed.Rules());
        });
        modelBuilder.Entity<InstallationIdentity>(entity =>
        {
            entity.ToTable("Installation", "security", table =>
                table.HasCheckConstraint("CK_Installation_Singleton", "[SingletonKey] = 1 AND [Id] <> '00000000-0000-0000-0000-000000000000'"));
            entity.HasKey(x => x.SingletonKey);
            entity.Property(x => x.SingletonKey).ValueGeneratedNever();
            entity.HasIndex(x => x.Id).IsUnique();
        });
        modelBuilder.Entity<ApplicationUser>().ToTable("Users", "security");
        modelBuilder.Entity<ApplicationUser>().Property(x => x.HistoricalUserName).HasMaxLength(256);
        modelBuilder.Entity<ApplicationUser>().Property(x => x.HistoricalNormalizedUserName).HasMaxLength(256);
        modelBuilder.Entity<ApplicationUser>().Property(x => x.ArchivedByName).HasMaxLength(256);
        modelBuilder.Entity<IdentityRole<Guid>>().ToTable("Roles", "security");
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles", "security");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims", "security");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins", "security");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens", "security");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims", "security");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().Property(x => x.LoginProvider).HasMaxLength(128);
        modelBuilder.Entity<IdentityUserLogin<Guid>>().Property(x => x.ProviderKey).HasMaxLength(128);
        modelBuilder.Entity<IdentityUserToken<Guid>>().Property(x => x.LoginProvider).HasMaxLength(128);
        modelBuilder.Entity<IdentityUserToken<Guid>>().Property(x => x.Name).HasMaxLength(128);
        modelBuilder.ApplyConfiguration(new CompanyConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyDatabaseRegistrationConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyAccessConfiguration());
        modelBuilder.ApplyConfiguration(new UserSessionConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyOperationConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyOperationEventConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyBackupConfiguration());
        modelBuilder.ApplyConfiguration(new BackupPolicyConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyBackupScheduleConfiguration());
        modelBuilder.ApplyConfiguration(new BackupSettingChangeConfiguration());
        modelBuilder.ApplyConfiguration(new BackupReminderSnoozeConfiguration());
        modelBuilder.ApplyConfiguration(new DeletedCompanyConfiguration());
        modelBuilder.ApplyConfiguration(new RestoreImportFileConfiguration());
        modelBuilder.ApplyConfiguration(new ServerTlsConfigurationMapping());
        modelBuilder.ApplyConfiguration(new ServerTlsStateMapping());
        modelBuilder.ApplyConfiguration(new ServerTlsChangeMapping());
        modelBuilder.ApplyConfiguration(new ReferenceCurrencyMapping());
        modelBuilder.ApplyConfiguration(new TaxOfficeMapping());
        modelBuilder.ApplyConfiguration(new KsefLighthouseMessageMapping());
        modelBuilder.ApplyConfiguration(new KsefLighthouseSyncMapping());
        modelBuilder.ApplyConfiguration(new ExchangeRateMapping());
        modelBuilder.ApplyConfiguration(new ExchangeRateSyncMapping());
        modelBuilder.ApplyConfiguration(new ExchangeRateConflictMapping());
        modelBuilder.ApplyConfiguration(new ExchangeRateOperationMapping());
        modelBuilder.ApplyConfiguration(new ServiceKeyConfiguration());
        modelBuilder.ApplyConfiguration(new KsefScheduleConfiguration());
        modelBuilder.ApplyConfiguration(new SmsConfigurationMapping());
        modelBuilder.ApplyConfiguration(new SmsGatewayStateMapping());
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ProtectRegistryAudit();
        TrackedChanges.Prepare(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ProtectRegistryAudit();
        TrackedChanges.Prepare(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
    private void ProtectRegistryAudit()
    {
        if (ChangeTracker.Entries<TableViewChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia domyślnych widoków tabel jest niezmienna.");
        if (ChangeTracker.Entries<PasswordPolicyChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia polityki haseł jest niezmienna.");
        if (ChangeTracker.Entries<UserAdministrationChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia administracji użytkownikami jest niezmienna.");
        if (ChangeTracker.Entries<PrintTemplateChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia zmian szablonów wydruków jest niezmienna.");
        if (ChangeTracker.Entries<TaxRuleSetChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia reguł podatkowych jest niezmienna.");
        if (ChangeTracker.Entries<JpkDefinitionChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia definicji plików JPK jest niezmienna.");
        if (ChangeTracker.Entries<RegistryConfigurationChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audyt konfiguracji rejestrów jest niezmienny.");
        if (ChangeTracker.Entries<CompanyOperationEvent>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia operacji technicznych firm jest niezmienna.");
        if (ChangeTracker.Entries<BackupSettingChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia ustawień kopii zapasowych jest niezmienna.");
        if (ChangeTracker.Entries<ExchangeRateOperation>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia pobierania kursów NBP jest niezmienna.");
        if (ChangeTracker.Entries().Any(x => x.State == EntityState.Deleted && x.Entity is ExchangeRate or ReferenceCurrency or ExchangeRateConflict or ExchangeRateSync or TaxOffice))
            throw new InvalidOperationException("Nie usuwamy fizycznie kursów, walut ani konfliktów NBP.");
    }
}
