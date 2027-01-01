using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class CompanyDbContext(
    DbContextOptions<CompanyDbContext> options,
    ICompanyContext companyContext) : DbContext(options)
{
    public Guid? CurrentCompanyId { get; } = companyContext.CompanyId;
    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();
    public DbSet<CompanyProfileChange> CompanyProfileChanges => Set<CompanyProfileChange>();
    public DbSet<Contractor> Contractors => Set<Contractor>();
    public DbSet<ContractorName> ContractorNames => Set<ContractorName>();
    public DbSet<ContractorChange> ContractorChanges => Set<ContractorChange>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<ContractorTradeTerms> ContractorTradeTerms => Set<ContractorTradeTerms>();
    public DbSet<ContractorCreditLimit> ContractorCreditLimits => Set<ContractorCreditLimit>();
    public DbSet<AddressType> AddressTypes => Set<AddressType>();
    public DbSet<ContactPosition> ContactPositions => Set<ContactPosition>();
    public DbSet<LegalForm> LegalForms => Set<LegalForm>();
    public DbSet<ContractorAddress> ContractorAddresses => Set<ContractorAddress>();
    public DbSet<ContractorBankAccount> ContractorBankAccounts => Set<ContractorBankAccount>();
    public DbSet<ContractorContact> ContractorContacts => Set<ContractorContact>();
    public DbSet<IdempotentOperation> IdempotentOperations => Set<IdempotentOperation>();
    public DbSet<ExternalVerification> ExternalVerifications => Set<ExternalVerification>();

    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<CurrencyOperation> CurrencyOperations => Set<CurrencyOperation>();

    public DbSet<DataPortConfiguration> DataPortConfigurations => Set<DataPortConfiguration>();

    // ADR-049: dokumenty, słowniki dokumentów i kartoteka towarów.
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentKind> DocumentKinds => Set<DocumentKind>();
    public DbSet<NumberingSeries> NumberingSeries => Set<NumberingSeries>();
    public DbSet<NumberingCounter> NumberingCounters => Set<NumberingCounter>();
    public DbSet<DocumentLine> DocumentLines => Set<DocumentLine>();
    public DbSet<DocumentVatSummary> DocumentVatSummaries => Set<DocumentVatSummary>();
    public DbSet<DocumentParty> DocumentParties => Set<DocumentParty>();
    public DbSet<DocumentPartyNumber> DocumentPartyNumbers => Set<DocumentPartyNumber>(); // ADR-112
    public DbSet<DocumentPartyRole> DocumentPartyRoles => Set<DocumentPartyRole>();
    public DbSet<DocumentRelation> DocumentRelations => Set<DocumentRelation>();
    public DbSet<DocumentRelationKind> DocumentRelationKinds => Set<DocumentRelationKind>();
    public DbSet<DocumentDescription> DocumentDescriptions => Set<DocumentDescription>();
    public DbSet<DocumentDescriptionKind> DocumentDescriptionKinds => Set<DocumentDescriptionKind>();
    public DbSet<DocumentBankAccount> DocumentBankAccounts => Set<DocumentBankAccount>();
    public DbSet<DocumentPayment> DocumentPayments => Set<DocumentPayment>();
    public DbSet<DocumentSettlement> DocumentSettlements => Set<DocumentSettlement>();
    public DbSet<DocumentExchangeRate> DocumentExchangeRates => Set<DocumentExchangeRate>();
    public DbSet<ExchangeRateKind> ExchangeRateKinds => Set<ExchangeRateKind>();
    public DbSet<VatRate> VatRates => Set<VatRate>();
    public DbSet<VatCategory> VatCategories => Set<VatCategory>();
    public DbSet<VatFaMapping> VatFaMappings => Set<VatFaMapping>();
    public DbSet<GtuCode> GtuCodes => Set<GtuCode>();
    public DbSet<ProcedureCode> ProcedureCodes => Set<ProcedureCode>();
    public DbSet<AccountingCategory> AccountingCategories => Set<AccountingCategory>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductGroup> ProductGroups => Set<ProductGroup>();
    public DbSet<DocumentChange> DocumentChanges => Set<DocumentChange>();

    // ADR-051: rejestr VAT i import JPK.
    public DbSet<VatRegisterImport> VatRegisterImports => Set<VatRegisterImport>();
    public DbSet<VatRegisterEntry> VatRegisterEntries => Set<VatRegisterEntry>();
    public DbSet<VatRegisterAmount> VatRegisterAmounts => Set<VatRegisterAmount>();
    public DbSet<VatRegisterMarker> VatRegisterMarkers => Set<VatRegisterMarker>();
    public DbSet<VatRegisterImportContractor> VatRegisterImportContractors => Set<VatRegisterImportContractor>();

    // ADR-069: ewidencja VAT z dokumentów i rejestry VAT.
    public DbSet<VatRegister> VatRegisters => Set<VatRegister>();
    public DbSet<VatDeductionProportion> VatDeductionProportions => Set<VatDeductionProportion>();
    public DbSet<TaxYearSetting> TaxYearSettings => Set<TaxYearSetting>();
    public DbSet<ClosedPeriod> ClosedPeriods => Set<ClosedPeriod>();
    public DbSet<DeadlineMark> DeadlineMarks => Set<DeadlineMark>();
    public DbSet<TaxReturnEntry> TaxReturnEntries => Set<TaxReturnEntry>(); // ADR-103
    // ADR-105: SMS-y o podatkach do zapłaty.
    public DbSet<SmsSettings> SmsSettings => Set<SmsSettings>();
    public DbSet<SmsTemplateSetting> SmsTemplates => Set<SmsTemplateSetting>();
    public DbSet<SmsItemSetting> SmsItems => Set<SmsItemSetting>();
    public DbSet<TaxNotification> TaxNotifications => Set<TaxNotification>();
    public DbSet<TaxNotificationDeadline> TaxNotificationDeadlines => Set<TaxNotificationDeadline>();
    public DbSet<SocialContribution> SocialContributions => Set<SocialContribution>();
    public DbSet<KpirEntry> KpirEntries => Set<KpirEntry>();
    public DbSet<KpirInventory> KpirInventories => Set<KpirInventory>();
    public DbSet<KpirInventoryItem> KpirInventoryItems => Set<KpirInventoryItem>();
    // ADR-084: zaliczki na podatek dochodowy.
    public DbSet<TaxLoss> TaxLosses => Set<TaxLoss>();
    public DbSet<TaxAdjustment> TaxAdjustments => Set<TaxAdjustment>();
    public DbSet<TaxSimplifiedBase> TaxSimplifiedBases => Set<TaxSimplifiedBase>();
    public DbSet<IncomeTaxPayment> IncomeTaxPayments => Set<IncomeTaxPayment>();
    public DbSet<IncomeTaxCalculation> IncomeTaxCalculations => Set<IncomeTaxCalculation>();
    // ADR-085: ewidencja przychodów i ryczałt.
    public DbSet<RevenueEntry> RevenueEntries => Set<RevenueEntry>();
    public DbSet<LumpSumYear> LumpSumYears => Set<LumpSumYear>();
    public DbSet<TaxOwnValue> TaxOwnValues => Set<TaxOwnValue>();
    public DbSet<PrivateRentRevenue> PrivateRentRevenues => Set<PrivateRentRevenue>();
    public DbSet<LumpSumAdjustment> LumpSumAdjustments => Set<LumpSumAdjustment>();
    public DbSet<LumpSumPayment> LumpSumPayments => Set<LumpSumPayment>();
    public DbSet<LumpSumCalculation> LumpSumCalculations => Set<LumpSumCalculation>();
    // ADR-089: wartości pól własnych i kopia definicji wytworzonego pliku JPK.
    public DbSet<OwnFieldValue> OwnFieldValues => Set<OwnFieldValue>();
    public DbSet<DeclarationDefinition> DeclarationDefinitions => Set<DeclarationDefinition>();
    // ADR-087: środki trwałe, wartości niematerialne i wyposażenie.
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetEvent> AssetEvents => Set<AssetEvent>();
    public DbSet<AssetStatement> AssetStatements => Set<AssetStatement>();
    public DbSet<AssetWriteOff> AssetWriteOffs => Set<AssetWriteOff>();
    public DbSet<VatRegisterEntryLine> VatRegisterEntryLines => Set<VatRegisterEntryLine>();
    public DbSet<VatRegisterEntryBase> VatRegisterEntryBases => Set<VatRegisterEntryBase>();
    public DbSet<VatRegisterEntryMarginSource> VatRegisterEntryMarginSources => Set<VatRegisterEntryMarginSource>();
    public DbSet<VatRegisterCoverage> VatRegisterCoverage => Set<VatRegisterCoverage>();
    public DbSet<Declaration> Declarations => Set<Declaration>();
    public DbSet<DeclarationEntry> DeclarationEntries => Set<DeclarationEntry>();
    public DbSet<EuSummaryDecisionRow> EuSummaryDecisions => Set<EuSummaryDecisionRow>(); // ADR-096
    public DbSet<DeclarationSubmission> DeclarationSubmissions => Set<DeclarationSubmission>();
    public DbSet<DeclarationSubmissionPart> DeclarationSubmissionParts => Set<DeclarationSubmissionPart>();
    public DbSet<AuthorizationIncome> AuthorizationIncomes => Set<AuthorizationIncome>();
    public DbSet<FileStore> FileStores => Set<FileStore>();
    public DbSet<LegacyImportBatch> LegacyImportBatches => Set<LegacyImportBatch>(); // ADR-080
    public DbSet<LegacyMapping> LegacyMappings => Set<LegacyMapping>();
    public DbSet<LegacyContractorDecision> LegacyContractorDecisions => Set<LegacyContractorDecision>();
    public DbSet<LegacyDocumentDecision> LegacyDocumentDecisions => Set<LegacyDocumentDecision>();
    public DbSet<LegacyVatSettlement> LegacyVatSettlements => Set<LegacyVatSettlement>();
    public DbSet<LegacyRecordLink> LegacyRecordLinks => Set<LegacyRecordLink>();

    // ADR-053: integracja z FakturaXL.
    public DbSet<FakturaXlConfiguration> FakturaXlConfigurations => Set<FakturaXlConfiguration>();
    public DbSet<FakturaXlFetch> FakturaXlFetches => Set<FakturaXlFetch>();
    public DbSet<FakturaXlFetchDocument> FakturaXlFetchDocuments => Set<FakturaXlFetchDocument>();
    public DbSet<FakturaXlDocumentLink> FakturaXlDocumentLinks => Set<FakturaXlDocumentLink>();

    // ADR-055: skrzynka faktur z KSeF.
    public DbSet<KsefConfiguration> KsefConfigurations => Set<KsefConfiguration>();
    public DbSet<KsefDownload> KsefDownloads => Set<KsefDownload>();
    public DbSet<KsefInvoice> KsefInvoices => Set<KsefInvoice>();
    public DbSet<KsefSubmission> KsefSubmissions => Set<KsefSubmission>();

    // ADR-050: nazwa kontrahenta na dzień — funkcja SQL core.ContractorNameOn (dzień pusty — dziś).
    // Tylko w zapytaniach LINQ; w kodzie ta sama reguła to ContractorHistory.NameOn.
    public static string? ContractorNameOn(int contractorId, DateOnly? day) =>
        throw new NotSupportedException("ContractorNameOn działa tylko w zapytaniach do bazy firmy.");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(CompanyDbContext).GetMethod(nameof(ContractorNameOn))!).HasSchema("core").HasName("ContractorNameOn");
        ApplyDocumentModel(modelBuilder);
        modelBuilder.ApplyConfiguration(new CurrencyConfiguration());
        modelBuilder.ApplyConfiguration(new PaymentMethodConfiguration());
        modelBuilder.ApplyConfiguration(new TradeTermsConfiguration());
        modelBuilder.ApplyConfiguration(new CreditLimitConfiguration());
        modelBuilder.Entity<PaymentMethod>().HasQueryFilter(x => CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<ContractorTradeTerms>().HasQueryFilter(x => CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<ContractorCreditLimit>().HasQueryFilter(x => CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.ApplyConfiguration(new CurrencyOperationConfiguration());
        modelBuilder.Entity<Currency>().HasQueryFilter(x => CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<CurrencyOperation>().HasQueryFilter(x => CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.ApplyConfiguration(new DataPortConfigurationMapping());
        modelBuilder.Entity<DataPortConfiguration>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.ApplyConfiguration(new CompanyProfileConfiguration());
        modelBuilder.ApplyConfiguration(new ContractorConfiguration());
        modelBuilder.ApplyConfiguration(new ContractorNameConfiguration());
        Filter<ContractorName>(modelBuilder);
        modelBuilder.ApplyConfiguration(new ContractorChangeConfiguration());
        modelBuilder.ApplyConfiguration(new AddressTypeConfiguration());
        modelBuilder.ApplyConfiguration(new ContactPositionConfiguration());
        modelBuilder.ApplyConfiguration(new LegalFormConfiguration());
        Filter<ContactPosition>(modelBuilder); Filter<LegalForm>(modelBuilder);
        modelBuilder.ApplyConfiguration(new ContractorAddressConfiguration());
        modelBuilder.ApplyConfiguration(new ContractorBankAccountConfiguration());
        modelBuilder.ApplyConfiguration(new ContractorContactConfiguration());
        modelBuilder.ApplyConfiguration(new IdempotentOperationConfiguration());
        modelBuilder.ApplyConfiguration(new ExternalVerificationConfiguration());
        modelBuilder.Entity<ExternalVerification>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<ContractorChange>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<CompanyProfile>().HasQueryFilter(x =>
            CurrentCompanyId != null && x.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<Contractor>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<AddressType>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<ContractorAddress>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<ContractorBankAccount>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<ContractorContact>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
        modelBuilder.Entity<IdempotentOperation>().HasQueryFilter(x =>
            CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));
    }

    private void ApplyDocumentModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new DocumentConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentKindConfiguration());
        modelBuilder.ApplyConfiguration(new NumberingSeriesConfiguration());
        modelBuilder.ApplyConfiguration(new NumberingCounterConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentLineConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentVatSummaryConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentPartyConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentPartyNumberConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentPartyRoleConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentRelationConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentRelationKindConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentDescriptionConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentDescriptionKindConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentBankAccountConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentPaymentConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentSettlementConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentExchangeRateConfiguration());
        modelBuilder.ApplyConfiguration(new ExchangeRateKindConfiguration());
        modelBuilder.ApplyConfiguration(new VatRateConfiguration());
        modelBuilder.ApplyConfiguration(new VatCategoryConfiguration());
        modelBuilder.ApplyConfiguration(new VatFaMappingConfiguration());
        modelBuilder.ApplyConfiguration(new GtuCodeConfiguration());
        modelBuilder.ApplyConfiguration(new ProcedureCodeConfiguration());
        modelBuilder.ApplyConfiguration(new AccountingCategoryConfiguration());
        modelBuilder.ApplyConfiguration(new ProductConfiguration());
        modelBuilder.ApplyConfiguration(new ProductGroupConfiguration());
        modelBuilder.ApplyConfiguration(new DocumentChangeConfiguration());
        modelBuilder.ApplyConfiguration(new CompanyProfileChangeConfiguration());
        Filter<CompanyProfileChange>(modelBuilder);
        Filter<DocumentChange>(modelBuilder);
        // Jak w pozostałych tabelach: odczyt tylko w zgodnym kontekście firmy.
        Filter<Document>(modelBuilder); Filter<DocumentKind>(modelBuilder); Filter<NumberingSeries>(modelBuilder);
        Filter<NumberingCounter>(modelBuilder); Filter<DocumentLine>(modelBuilder); Filter<DocumentVatSummary>(modelBuilder);
        Filter<DocumentParty>(modelBuilder); Filter<DocumentPartyNumber>(modelBuilder); Filter<DocumentPartyRole>(modelBuilder); Filter<DocumentRelation>(modelBuilder);
        Filter<DocumentRelationKind>(modelBuilder); Filter<DocumentDescription>(modelBuilder); Filter<DocumentDescriptionKind>(modelBuilder);
        Filter<DocumentBankAccount>(modelBuilder); Filter<DocumentPayment>(modelBuilder); Filter<DocumentSettlement>(modelBuilder);
        Filter<DocumentExchangeRate>(modelBuilder); Filter<ExchangeRateKind>(modelBuilder); Filter<VatRate>(modelBuilder);
        Filter<VatCategory>(modelBuilder); Filter<VatFaMapping>(modelBuilder); Filter<GtuCode>(modelBuilder);
        Filter<ProcedureCode>(modelBuilder); Filter<AccountingCategory>(modelBuilder); Filter<Product>(modelBuilder);
        Filter<ProductGroup>(modelBuilder);
        modelBuilder.ApplyConfiguration(new VatRegisterImportConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterEntryConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterAmountConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterMarkerConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterImportContractorConfiguration());
        Filter<VatRegisterImport>(modelBuilder); Filter<VatRegisterEntry>(modelBuilder); Filter<VatRegisterAmount>(modelBuilder);
        Filter<VatRegisterMarker>(modelBuilder); Filter<VatRegisterImportContractor>(modelBuilder);
        // ADR-069: rejestry VAT, współczynnik z art. 90 i ewidencja z dokumentów.
        modelBuilder.ApplyConfiguration(new VatRegisterConfiguration());
        modelBuilder.ApplyConfiguration(new VatDeductionProportionConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterEntryLineConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterEntryBaseConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterEntryMarginSourceConfiguration());
        modelBuilder.ApplyConfiguration(new VatRegisterCoverageConfiguration());
        Filter<VatRegister>(modelBuilder); Filter<VatDeductionProportion>(modelBuilder); Filter<VatRegisterEntryLine>(modelBuilder);
        Filter<VatRegisterEntryBase>(modelBuilder); Filter<VatRegisterEntryMarginSource>(modelBuilder); Filter<VatRegisterCoverage>(modelBuilder);
        modelBuilder.ApplyConfiguration(new FakturaXlConfigurationMapping());
        modelBuilder.ApplyConfiguration(new FakturaXlFetchConfiguration());
        modelBuilder.ApplyConfiguration(new FakturaXlFetchDocumentConfiguration());
        modelBuilder.ApplyConfiguration(new FakturaXlDocumentLinkConfiguration());
        Filter<FakturaXlConfiguration>(modelBuilder); Filter<FakturaXlFetch>(modelBuilder);
        Filter<FakturaXlFetchDocument>(modelBuilder); Filter<FakturaXlDocumentLink>(modelBuilder);
        modelBuilder.ApplyConfiguration(new KsefConfigurationMapping());
        modelBuilder.ApplyConfiguration(new KsefDownloadConfiguration());
        modelBuilder.ApplyConfiguration(new KsefInvoiceConfiguration());
        modelBuilder.ApplyConfiguration(new KsefSubmissionConfiguration());
        Filter<KsefConfiguration>(modelBuilder); Filter<KsefDownload>(modelBuilder); Filter<KsefInvoice>(modelBuilder); Filter<KsefSubmission>(modelBuilder);
        // ADR-072/073: deklaracje i katalog rocznych baz plików.
        modelBuilder.ApplyConfiguration(new DeclarationConfiguration());
        modelBuilder.ApplyConfiguration(new DeclarationEntryConfiguration());
        modelBuilder.ApplyConfiguration(new EuSummaryDecisionConfiguration());
        modelBuilder.ApplyConfiguration(new FileStoreConfiguration());
        Filter<Declaration>(modelBuilder); Filter<FileStore>(modelBuilder);
        // ADR-076: wysyłka deklaracji przez bramkę JPK MF i kwota przychodu do danych autoryzujących.
        modelBuilder.ApplyConfiguration(new DeclarationSubmissionConfiguration());
        modelBuilder.ApplyConfiguration(new DeclarationSubmissionPartConfiguration());
        modelBuilder.ApplyConfiguration(new AuthorizationIncomeConfiguration());
        Filter<DeclarationSubmission>(modelBuilder); Filter<DeclarationSubmissionPart>(modelBuilder); Filter<AuthorizationIncome>(modelBuilder);
        // ADR-081: forma opodatkowania w czasie, zamknięte okresy, składki ZUS.
        modelBuilder.ApplyConfiguration(new TaxYearSettingConfiguration());
        modelBuilder.ApplyConfiguration(new ClosedPeriodConfiguration());
        modelBuilder.ApplyConfiguration(new SocialContributionConfiguration());
        modelBuilder.ApplyConfiguration(new DeadlineMarkConfiguration());
        modelBuilder.ApplyConfiguration(new TaxReturnEntryConfiguration());
        modelBuilder.ApplyConfiguration(new KpirEntryConfiguration());
        Filter<TaxYearSetting>(modelBuilder); Filter<ClosedPeriod>(modelBuilder); Filter<SocialContribution>(modelBuilder); Filter<DeadlineMark>(modelBuilder); Filter<TaxReturnEntry>(modelBuilder); Filter<KpirEntry>(modelBuilder);
        modelBuilder.ApplyConfiguration(new SmsSettingsConfiguration());
        modelBuilder.ApplyConfiguration(new SmsTemplateSettingConfiguration());
        modelBuilder.ApplyConfiguration(new SmsItemSettingConfiguration());
        modelBuilder.ApplyConfiguration(new TaxNotificationConfiguration());
        modelBuilder.ApplyConfiguration(new TaxNotificationDeadlineConfiguration());
        Filter<SmsSettings>(modelBuilder); Filter<SmsTemplateSetting>(modelBuilder); Filter<SmsItemSetting>(modelBuilder); Filter<TaxNotification>(modelBuilder); Filter<TaxNotificationDeadline>(modelBuilder);
        // ADR-080: import historii ze starego VATowca.
        modelBuilder.ApplyConfiguration(new LegacyImportBatchConfiguration());
        Filter<LegacyImportBatch>(modelBuilder);
        modelBuilder.ApplyConfiguration(new LegacyMappingConfiguration());
        Filter<LegacyMapping>(modelBuilder);
        modelBuilder.ApplyConfiguration(new LegacyContractorDecisionConfiguration());
        Filter<LegacyContractorDecision>(modelBuilder);
        modelBuilder.ApplyConfiguration(new LegacyDocumentDecisionConfiguration());
        Filter<LegacyDocumentDecision>(modelBuilder);
        modelBuilder.ApplyConfiguration(new LegacyVatSettlementConfiguration());
        Filter<LegacyVatSettlement>(modelBuilder);
        modelBuilder.ApplyConfiguration(new LegacyRecordLinkConfiguration());
        Filter<LegacyRecordLink>(modelBuilder);
        // ADR-082 §8: spis z natury.
        modelBuilder.ApplyConfiguration(new KpirInventoryConfiguration());
        modelBuilder.ApplyConfiguration(new KpirInventoryItemConfiguration());
        Filter<KpirInventory>(modelBuilder); Filter<KpirInventoryItem>(modelBuilder);
        // ADR-084 §5: zaliczki na podatek dochodowy.
        modelBuilder.ApplyConfiguration(new TaxLossConfiguration());
        modelBuilder.ApplyConfiguration(new TaxAdjustmentConfiguration());
        modelBuilder.ApplyConfiguration(new TaxSimplifiedBaseConfiguration());
        modelBuilder.ApplyConfiguration(new IncomeTaxPaymentConfiguration());
        modelBuilder.ApplyConfiguration(new IncomeTaxCalculationConfiguration());
        Filter<TaxLoss>(modelBuilder); Filter<TaxAdjustment>(modelBuilder); Filter<TaxSimplifiedBase>(modelBuilder);
        Filter<IncomeTaxPayment>(modelBuilder); Filter<IncomeTaxCalculation>(modelBuilder);
        modelBuilder.ApplyConfiguration(new RevenueEntryConfiguration());
        modelBuilder.ApplyConfiguration(new LumpSumYearConfiguration());
        modelBuilder.ApplyConfiguration(new TaxOwnValueConfiguration());
        modelBuilder.ApplyConfiguration(new PrivateRentRevenueConfiguration());
        modelBuilder.ApplyConfiguration(new LumpSumAdjustmentConfiguration());
        modelBuilder.ApplyConfiguration(new LumpSumPaymentConfiguration());
        modelBuilder.ApplyConfiguration(new LumpSumCalculationConfiguration());
        Filter<RevenueEntry>(modelBuilder); Filter<LumpSumYear>(modelBuilder); Filter<TaxOwnValue>(modelBuilder); Filter<PrivateRentRevenue>(modelBuilder);
        Filter<LumpSumAdjustment>(modelBuilder); Filter<LumpSumPayment>(modelBuilder); Filter<LumpSumCalculation>(modelBuilder);
        modelBuilder.ApplyConfiguration(new AssetConfiguration());
        modelBuilder.ApplyConfiguration(new AssetEventConfiguration());
        modelBuilder.ApplyConfiguration(new AssetStatementConfiguration());
        modelBuilder.ApplyConfiguration(new AssetWriteOffConfiguration());
        modelBuilder.ApplyConfiguration(new OwnFieldValueConfiguration());
        modelBuilder.ApplyConfiguration(new DeclarationDefinitionConfiguration());
        Filter<OwnFieldValue>(modelBuilder); Filter<DeclarationDefinition>(modelBuilder);
        Filter<Asset>(modelBuilder); Filter<AssetEvent>(modelBuilder); Filter<AssetStatement>(modelBuilder); Filter<AssetWriteOff>(modelBuilder);
    }

    private void Filter<T>(ModelBuilder modelBuilder) where T : class =>
        modelBuilder.Entity<T>().HasQueryFilter(x => CurrentCompanyId != null && CompanyProfiles.Any(p => p.CompanyId == CurrentCompanyId));

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ChangeTracker.DetectChanges();
        foreach (var contractor in RenamedContractors())
            ApplyRename(contractor, ContractorNames.IgnoreQueryFilters().Where(x => x.ContractorId == contractor.Id).ToList());
        PrepareChanges();
        EnsureProfile(CompanyProfiles.IgnoreQueryFilters().AsNoTracking().Select(x => x.CompanyId).ToArray());
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        foreach (var contractor in RenamedContractors())
            ApplyRename(contractor, await ContractorNames.IgnoreQueryFilters().Where(x => x.ContractorId == contractor.Id).ToListAsync(cancellationToken));
        PrepareChanges();
        EnsureProfile(await CompanyProfiles.IgnoreQueryFilters().AsNoTracking().Select(x => x.CompanyId).ToArrayAsync(cancellationToken));
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // ADR-050: core.Contractors.Name jest wyliczana z historii nazw. Zmiana Name zapisanego
    // kontrahenta (formularz, GUS, provisioning) poprawia wpis obowiązujący dziś — jak poprawka
    // literówki. Nowy wpis z datą „obowiązuje od” dodaje się osobno, przez ContractorNames.
    // Bez zgodnego kontekstu firmy nic nie czytamy; odmowę zgłasza PrepareChanges przed połączeniem.
    private Contractor[] RenamedContractors() => CurrentCompanyId is null || CurrentCompanyId == Guid.Empty ? [] : ChangeTracker.Entries<Contractor>()
        .Where(x => x.State == EntityState.Modified && x.Property(c => c.Name).IsModified &&
            !Equals(x.Property(c => c.Name).OriginalValue, x.Property(c => c.Name).CurrentValue))
        .Select(x => x.Entity).ToArray();

    private void ApplyRename(Contractor contractor, List<ContractorName> names)
    {
        var current = ContractorHistory.NameOn(names, PolishTime.Date(DateTimeOffset.UtcNow));
        if (current is null) ContractorNames.Add(new ContractorName(contractor.Id, ContractorName.Always, contractor.Name));
        else current.Rename(contractor.Name);
        ChangeTracker.DetectChanges();
    }

    private void PrepareChanges()
    {
        ChangeTracker.DetectChanges();
        if (ChangeTracker.Entries<CurrencyOperation>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia walut jest niezmienna.");
        if (ChangeTracker.Entries().Any(x => x.State == EntityState.Deleted && x.Entity is Currency))
            throw new InvalidOperationException("Nie usuwamy fizycznie walut.");
        if (ChangeTracker.Entries<ExternalVerification>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia weryfikacji zewnętrznych jest niezmienna.");
        if (ChangeTracker.Entries<ContractorChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia kontrahenta jest niezmienna.");
        if (ChangeTracker.Entries<DocumentChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia dokumentów jest niezmienna.");
        if (ChangeTracker.Entries<CompanyProfileChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historia parametrów firmy jest niezmienna.");
        if (ChangeTracker.Entries<IncomeTaxCalculation>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<LumpSumCalculation>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Zapisane rozliczenie podatku jest niezmienne.");
        if (ChangeTracker.Entries<AssetEvent>().Any(x => x.State == EntityState.Modified) || ChangeTracker.Entries<AssetWriteOff>().Any(x => x.State == EntityState.Modified))
            throw new InvalidOperationException("Zdarzenia i odpisy środków trwałych są niezmienne.");
        if (ChangeTracker.Entries<TaxNotification>().Any(x => x.State == EntityState.Deleted) || ChangeTracker.Entries<TaxNotificationDeadline>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Wysłany SMS o podatkach jest niezmienny.");
        if (ChangeTracker.Entries<IdempotentOperation>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Wynik operacji tworzenia jest niezmienny.");
        if (CurrentCompanyId is null || CurrentCompanyId == Guid.Empty)
            throw new InvalidOperationException("Zapis wymaga zgodnego kontekstu firmy.");
        if (ChangeTracker.Entries<Contractor>().Any(x => x.State == EntityState.Deleted))
            throw new InvalidOperationException("Kontrahenta oznaczamy jako nieaktywnego, bez usuwania.");
        if (ChangeTracker.Entries().Any(x => x.State == EntityState.Deleted &&
            x.Entity is ContractorAddress or ContractorName or ContractorContact or ContractorBankAccount or AddressType or PaymentMethod or Vatowiec.Core.Domain.ContractorTradeTerms or ContractorCreditLimit))
            throw new InvalidOperationException("Nie usuwamy fizycznie danych kartotekowych.");
        if (ChangeTracker.Entries<ContractorDictionaryItem>().Any(x => x.State == EntityState.Deleted && x.Entity.IsSystem))
            throw new InvalidOperationException("Pozycji programu w słowniku nie można usunąć.");
        if (ChangeTracker.Entries<CompanyProfile>().Any(x => x.State == EntityState.Deleted))
            throw new InvalidOperationException("Nie można usunąć tożsamości bazy firmy.");
        foreach (var entry in ChangeTracker.Entries<ICompanyEntity>()
                     .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (CurrentCompanyId is null || CurrentCompanyId == Guid.Empty ||
                entry.Entity.CompanyId != CurrentCompanyId ||
                (entry.State != EntityState.Added &&
                 entry.Property(nameof(ICompanyEntity.CompanyId)).OriginalValue is Guid original &&
                 original != CurrentCompanyId))
            {
                throw new InvalidOperationException("Zapis wymaga zgodnego kontekstu firmy.");
            }
        }

        TrackedChanges.Prepare(this);
    }

    private void EnsureProfile(Guid[] stored)
    {
        var added = ChangeTracker.Entries<CompanyProfile>().Where(x => x.State == EntityState.Added).Select(x => x.Entity.CompanyId).ToArray();
        if (stored.Concat(added).Count() != 1 || stored.Concat(added).Single() != CurrentCompanyId)
            throw new InvalidOperationException("Tożsamość fizycznej bazy nie pasuje do firmy.");
    }
}
