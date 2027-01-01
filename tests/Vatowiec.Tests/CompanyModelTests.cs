using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Identity;

namespace Vatowiec.Tests;

public sealed class CompanyModelTests
{
    [Fact]
    public void Domain_RejectsEmptyIdentityNameAndInvalidCountry()
    {
        Assert.Throws<ArgumentException>(() => new Company(Guid.Empty, "Firma testowa"));
        Assert.Throws<ArgumentException>(() => new Company(Guid.NewGuid(), " "));
        Assert.Throws<ArgumentException>(() => new CompanyProfile(Guid.Empty, "Firma testowa"));
        Assert.Throws<ArgumentException>(() => new CompanyProfile(Guid.NewGuid(), new string('X', 257)));
        Assert.Throws<ArgumentException>(() => new CompanyDatabaseRegistration(Guid.Empty, "sql", "db", "profile"));
        Assert.Throws<ArgumentException>(() => new CompanyDatabaseRegistration(Guid.NewGuid(), " ", "db", "profile"));
        // ADR-058: kod opcjonalny — pusty oznacza kontrahenta spoza kartoteki.
        Assert.Null(new Contractor(" ", "Test", "PL").Code);
        Assert.Throws<ArgumentException>(() => new Contractor(new string('K', 65), "Test", "PL"));
        Assert.Throws<ArgumentException>(() => new Contractor("A", "Test", "P1"));
        var contractor = new Contractor(" abc ", " Test ", "pl");
        Assert.Equal("ABC", contractor.Code);
        Assert.Equal("Test", contractor.Name);
        Assert.Equal("PL", contractor.CountryCode);
        Assert.Null(contractor.TaxId);
    }

    [Fact]
    public void Models_AreDisjointAndCompanyForeignKeysStayLocal()
    {
        using var system = new SystemDbContextFactory().CreateDbContext([]);
        using var company = new CompanyDbContextFactory().CreateDbContext([]);
        Assert.NotNull(system.Model.FindEntityType(typeof(ApplicationUser)));
        Assert.NotNull(system.Model.FindEntityType(typeof(CompanyAccess)));
        Assert.NotNull(system.Model.FindEntityType(typeof(UserSession)));
        Assert.Null(system.Model.FindEntityType(typeof(Contractor)));
        Assert.Null(system.Model.FindEntityType(typeof(CompanyProfile)));
        Assert.Null(system.Model.FindEntityType(typeof(ContractorChange)));
        Assert.NotNull(system.Model.FindEntityType(typeof(TaxIdentifierScheme)));
        Assert.Null(system.Model.FindEntityType(typeof(ExternalVerification)));
        Assert.Null(company.Model.FindEntityType(typeof(TaxIdentifierScheme)));
        Assert.Equal(new[] { typeof(AccountingCategory), typeof(AddressType), typeof(Asset), typeof(AssetEvent), typeof(AssetMethod), typeof(AssetStatement), typeof(AssetValuePart), typeof(AssetWriteOff), typeof(AuthorizationIncome), typeof(ClosedPeriod), typeof(CompanyProfile), typeof(CompanyProfileChange), typeof(ContactOwnerTerm), typeof(ContactPosition), typeof(Contractor), typeof(ContractorAddress),
                typeof(ContractorBankAccount), typeof(ContractorChange), typeof(ContractorContact), typeof(ContractorCreditLimit), typeof(ContractorName), typeof(ContractorTradeTerms), typeof(Currency), typeof(CurrencyOperation), typeof(DataPortConfiguration), typeof(DeadlineMark), typeof(Declaration), typeof(DeclarationDefinition), typeof(DeclarationEntry), typeof(DeclarationSubmission), typeof(DeclarationSubmissionPart),
                typeof(Document), typeof(DocumentBankAccount), typeof(DocumentChange), typeof(DocumentDescription), typeof(DocumentDescriptionKind), typeof(DocumentExchangeRate), typeof(DocumentKind), typeof(DocumentLine), typeof(DocumentParty), typeof(DocumentPartyNumber), typeof(DocumentPartyRole), typeof(DocumentPayment), typeof(DocumentRelation), typeof(DocumentRelationKind), typeof(DocumentSettlement), typeof(DocumentVatSummary), typeof(EuSummaryDecisionRow),
                typeof(ExchangeRateKind), typeof(ExternalVerification),
                typeof(FakturaXlConfiguration), typeof(FakturaXlDocumentLink), typeof(FakturaXlFetch), typeof(FakturaXlFetchDocument), typeof(FileStore), typeof(GtuCode), typeof(IdempotentOperation), typeof(IncomeTaxCalculation), typeof(IncomeTaxPayment), typeof(KpirEntry), typeof(KpirInventory), typeof(KpirInventoryItem), typeof(KsefConfiguration), typeof(KsefDownload), typeof(KsefInvoice), typeof(KsefSubmission), typeof(LegacyContractorDecision), typeof(LegacyDocumentDecision), typeof(LegacyImportBatch), typeof(LegacyMapping), typeof(LegacyRecordLink), typeof(LegacyVatSettlement), typeof(LegalForm), typeof(LumpSumAdjustment), typeof(LumpSumCalculation), typeof(LumpSumPayment), typeof(LumpSumYear), typeof(NumberingCounter), typeof(NumberingSeries), typeof(OwnFieldValue), typeof(PaymentMethod), typeof(PrivateRentRevenue), typeof(ProcedureCode), typeof(Product), typeof(ProductGroup), typeof(RevenueEntry), typeof(RevenueEntryAmount), typeof(SmsItemSetting), typeof(SmsSettings), typeof(SmsTemplateSetting), typeof(SocialContribution), typeof(TaxAdjustment), typeof(TaxLoss), typeof(TaxLossDeduction), typeof(TaxNotification), typeof(TaxNotificationDeadline), typeof(TaxOwnValue), typeof(TaxReturnEntry), typeof(TaxSimplifiedBase), typeof(TaxYearSetting), typeof(VatCategory), typeof(VatDeductionProportion), typeof(VatFaMapping), typeof(VatRate),
                typeof(VatRegister), typeof(VatRegisterAmount), typeof(VatRegisterCoverage), typeof(VatRegisterEntry), typeof(VatRegisterEntryBase), typeof(VatRegisterEntryLine), typeof(VatRegisterEntryMarginSource), typeof(VatRegisterImport), typeof(VatRegisterImportContractor), typeof(VatRegisterMarker) },
            company.Model.GetEntityTypes().Select(x => x.ClrType).OrderBy(x => x.Name));
        var contractor = company.Model.FindEntityType(typeof(Contractor))!;
        // Jednostka nadrzędna i forma działalności (ADR-067) — obie w bazie firmy.
        Assert.Equal(new[] { typeof(Contractor), typeof(LegalForm) }, contractor.GetForeignKeys().Select(x => x.PrincipalEntityType.ClrType).OrderBy(x => x.Name));
        Assert.Equal(new[] { "Id" }, contractor.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Null(contractor.FindProperty("CompanyId"));
        Assert.Equal(typeof(int), contractor.FindProperty("Id")!.ClrType);
        Assert.True(contractor.FindProperty("RowVersion")!.IsConcurrencyToken);
        var profile = company.Model.FindEntityType(typeof(CompanyProfile))!;
        Assert.Equal("SingletonKey", Assert.Single(profile.FindPrimaryKey()!.Properties).Name);
        Assert.Contains(profile.GetKeys(), x => x.Properties.Select(p => p.Name).SequenceEqual(new[] { "CompanyId" }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveChanges_RejectsMissingAndMismatchedCompanyBeforeConnecting(bool async)
    {
        var options = new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer().Options;
        var id = Guid.NewGuid();
        foreach (var scope in new Guid?[] { null, Guid.Empty, Guid.NewGuid() })
        {
            await using var context = new CompanyDbContext(options, new CompanyContext(scope));
            context.CompanyProfiles.Add(new CompanyProfile(id, "Firma testowa"));
            context.Contractors.Add(new Contractor("A", "Test", "PL"));
            if (async)
                await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            else
                Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        }
    }

    [Fact]
    public void QueryFilters_AreParameterizedPerContext()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer().Options;
        using var first = new CompanyDbContext(options, new CompanyContext(a));
        using var second = new CompanyDbContext(options, new CompanyContext(b));
        var firstSql = first.Contractors.ToQueryString();
        var secondSql = second.Contractors.ToQueryString();
        Assert.Contains(a.ToString(), firstSql);
        Assert.DoesNotContain(b.ToString(), firstSql);
        Assert.Contains(b.ToString(), secondSql);
    }

    [Fact]
    public void CurrencyModel_UsesOnlyImmutableIsoCodeAndRatesKeepTheirOwnIdentity()
    {
        using var company = new CompanyDbContextFactory().CreateDbContext([]);
        var currency = company.Model.FindEntityType(typeof(Currency))!;
        Assert.Equal("Code", Assert.Single(currency.FindPrimaryKey()!.Properties).Name);
        Assert.Null(currency.FindProperty("Id"));
        Assert.Equal("char(3)", currency.FindProperty("Code")!.GetColumnType());
        Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never, currency.FindProperty("Code")!.ValueGenerated);
        // ADR-048: kursy są wspólne dla instalacji — wyłącznie w modelu System, FK do słownika ISO System.
        using var system = new SystemDbContextFactory().CreateDbContext([]);
        Assert.Null(company.Model.FindEntityType(typeof(ExchangeRate)));
        Assert.Null(currency.FindProperty("DownloadA"));
        var reference = system.Model.FindEntityType(typeof(ReferenceCurrency))!;
        Assert.Equal("Code", Assert.Single(reference.FindPrimaryKey()!.Properties).Name);
        Assert.Null(system.Model.FindEntityType(typeof(Currency)));
        var rate = system.Model.FindEntityType(typeof(ExchangeRate))!;
        Assert.Null(rate.FindProperty("CurrencyId"));
        Assert.Equal("Id", Assert.Single(rate.FindPrimaryKey()!.Properties).Name);
        Assert.Equal(typeof(long), rate.FindProperty("Id")!.ClrType);
        var foreignKey = rate.GetForeignKeys().Single(x => x.PrincipalEntityType == reference);
        Assert.Equal("CurrencyCode", Assert.Single(foreignKey.Properties).Name);
        Assert.Equal("Code", Assert.Single(foreignKey.PrincipalKey.Properties).Name);
        Assert.Null(typeof(Vatowiec.SharedContracts.CurrencyResponse).GetProperty("Id"));
    }

    [Fact]
    public void MigrationSets_ContainOnlyTheirOwnTablesAndMatchSnapshots()
    {
        using var system = new SystemDbContextFactory().CreateDbContext([]);
        using var company = new CompanyDbContextFactory().CreateDbContext([]);
        Assert.Equal(36, system.Database.GetMigrations().Count());
        Assert.EndsWith("_OwnFieldPlacesAdr089", system.Database.GetMigrations().Last());
        Assert.Equal(68, company.Database.GetMigrations().Count());
        Assert.EndsWith("_ContractorNumberRepairAdr112", company.Database.GetMigrations().Last());
        Assert.False(system.Database.HasPendingModelChanges());
        Assert.False(company.Database.HasPendingModelChanges());
        // ADR-078: zmiana nazwy tabeli idempotencji — tylko sp_rename i klucze, bez usuwania i tworzenia tabeli (dane zostają).
        var companyMigrations = company.Database.GetMigrations().ToArray();
        string Script(string name)
        {
            var index = Array.FindIndex(companyMigrations, x => x.EndsWith(name, StringComparison.Ordinal));
            return company.GetService<IMigrator>().GenerateScript(companyMigrations[index - 1], companyMigrations[index]);
        }
        var renameSql = Script("_IdempotentOperationsRename");
        Assert.Contains("EXEC sp_rename N'[core].[ContractorCreateOperations]', N'IdempotentOperations'", renameSql);
        Assert.DoesNotContain("DROP TABLE", renameSql); Assert.DoesNotContain("CREATE TABLE", renameSql);
        // ADR-079 §13: ustawienia dokumentów — same nowe kolumny profilu firmy z wartościami domyślnymi (dane zostają).
        var settingsSql = Script("_DocumentSettingsAdr079");
        Assert.Contains("DocumentQuantityDecimals", settingsSql); Assert.Contains("CK_CompanyProfile_DocumentDecimals", settingsSql);
        Assert.DoesNotContain("DROP ", settingsSql); Assert.DoesNotContain("CREATE TABLE", settingsSql);
        // ADR-082: kategorie księgowe — nowe kolumny i kategorie domyślne dopisywane tylko, gdy kodu jeszcze nie ma.
        var categoriesSql = Script("_AccountingCategoriesAdr082");
        Assert.Contains("KPIR-SPRZEDAZ", categoriesSql); Assert.Contains("RYC-8.5", categoriesSql);
        Assert.DoesNotContain("DROP ", categoriesSql); Assert.DoesNotContain("CREATE TABLE", categoriesSql);
        // ADR-082 §9: procent kosztu — nowa kolumna i dwie kategorie samochodowe, tylko gdy kodu jeszcze nie ma.
        var percentSql = Script("_KpirCostPercentAdr082");
        Assert.Contains("AUTO-75", percentSql); Assert.Contains("WHERE NOT EXISTS", percentSql); Assert.DoesNotContain("DROP ", percentSql); Assert.DoesNotContain("UPDATE [ref]", percentSql);
        // ADR-080 §10.13: znacznik faktur do paragonów — sama nowa kolumna, dotychczasowe odpowiedniki bez znacznika.
        var receiptSql = Script("_LegacyReceiptInvoicesAdr080");
        Assert.Contains("ADD [IsReceiptInvoice] bit NOT NULL DEFAULT CAST(0 AS bit)", receiptSql); Assert.DoesNotContain("DROP ", receiptSql);
        // ADR-095: kursy tylko z większą dokładnością, a rodzaj INCOME dopisany wyłącznie wtedy, gdy słownik go nie ma.
        var ratesSql = Script("_DocumentRatesAdr095");
        Assert.Contains("ADD [IsAutomatic] bit NOT NULL DEFAULT CAST(0 AS bit)", ratesSql); Assert.Contains("IF NOT EXISTS (SELECT 1 FROM [ref].[ExchangeRateKinds]", ratesSql);
        Assert.DoesNotContain("DROP COLUMN", ratesSql); Assert.DoesNotContain("DROP TABLE", ratesSql); Assert.DoesNotContain("UPDATE ", ratesSql);
        // ADR-081: same nowe tabele (forma opodatkowania, zamknięte okresy, składki) — bez zmian istniejących.
        var periodsSql = Script("_TaxYearClosedPeriodsAdr081");
        Assert.Contains("CREATE TABLE [core].[ClosedPeriods]", periodsSql); Assert.DoesNotContain("DROP ", periodsSql); Assert.DoesNotContain("ALTER TABLE", periodsSql);
        // ADR-103: wpisy w zeznaniach — sama nowa tabela.
        var returnsSql = Script("_TaxReturnsAdr103");
        Assert.Contains("CREATE TABLE [tax].[ReturnEntries]", returnsSql); Assert.DoesNotContain("DROP ", returnsSql); Assert.DoesNotContain("ALTER TABLE", returnsSql);
        // ADR-105: SMS-y o podatkach — same nowe tabele, istniejące bez zmian.
        var smsSql = Script("_SmsAdr105");
        Assert.Contains("CREATE TABLE [tax].[TaxNotifications]", smsSql); Assert.DoesNotContain("DROP ", smsSql); Assert.DoesNotContain("ALTER TABLE", smsSql);
        // ADR-069 §7.3: znacznik kontrahenta — sama nowa kolumna, u dotychczasowych kontrahentów niezaznaczona.
        // ADR-099 §1: data ważności tokenu KSeF — sama nowa pusta kolumna.
        var tokenSql = Script("_KsefTokenValidToAdr099");
        Assert.Contains("ADD [TokenValidTo] date NULL", tokenSql); Assert.DoesNotContain("DROP ", tokenSql); Assert.DoesNotContain("UPDATE ", tokenSql);
        // ADR-109: tylko dwa indeksy — bez zmiany tabel i danych.
        var speedSql = Script("_WydajnoscAdr109");
        Assert.Equal(2, speedSql.Split("CREATE INDEX").Length - 1);
        Assert.DoesNotContain("DROP ", speedSql); Assert.DoesNotContain("ALTER TABLE", speedSql); Assert.DoesNotContain("UPDATE ", speedSql);
        var receiptMonthSql = Script("_VatByReceiptAdr069");
        Assert.Contains("ADD [VatByReceipt] bit NOT NULL DEFAULT CAST(0 AS bit)", receiptMonthSql); Assert.DoesNotContain("DROP ", receiptMonthSql); Assert.DoesNotContain("UPDATE [core]", receiptMonthSql);
        // ADR-082: księga — sama nowa tabela wpisów.
        var kpirSql = Script("_KpirEntriesAdr082");
        Assert.Contains("CREATE TABLE [doc].[KpirEntries]", kpirSql); Assert.DoesNotContain("DROP ", kpirSql); Assert.DoesNotContain("ALTER TABLE", kpirSql);
        var inventorySql = Script("_KpirInventoriesAdr082");
        Assert.Contains("CREATE TABLE [doc].[KpirInventories]", inventorySql); Assert.Contains("CREATE TABLE [doc].[KpirInventoryItems]", inventorySql);
        Assert.Contains("ON DELETE CASCADE", inventorySql); Assert.DoesNotContain("DROP ", inventorySql); Assert.DoesNotContain("ALTER TABLE [doc].[KpirEntries]", inventorySql);
        // ADR-084 §5.1: kontakt „Właściciel” — nowa kolumna urzędu i nowa tabela udziałów, dane kontaktów bez zmian.
        var ownerSql = Script("_ContactOwnerTaxAdr084");
        Assert.Contains("CREATE TABLE [core].[ContactOwnerTerms]", ownerSql); Assert.Contains("ADD [TaxOfficeCode]", ownerSql);
        Assert.DoesNotContain("DROP ", ownerSql); Assert.DoesNotContain("UPDATE [core].[ContractorContacts]", ownerSql);
        var ownerTaxIdSql = Script("_OwnerTaxIdAdr101");
        Assert.Contains("ADD [TaxId] char(10)", ownerTaxIdSql); Assert.DoesNotContain("DROP ", ownerTaxIdSql); Assert.DoesNotContain("UPDATE [core].[ContractorContacts]", ownerTaxIdSql);
        // ADR-084 §6: zaliczki — nowe tabele i dwie kolumny składek; przebudowane są tylko CHECK sposobu zaliczek.
        var incomeTaxSql = Script("_IncomeTaxAdr084");
        Assert.Contains("CREATE TABLE [tax].[IncomeTaxCalculations]", incomeTaxSql); Assert.Contains("TR_IncomeTaxCalculations_Immutable", incomeTaxSql);
        var lumpSumSql = Script("_LumpSumAdr085");
        Assert.Contains("CREATE TABLE [doc].[RevenueEntryAmounts]", lumpSumSql); Assert.Contains("TR_LumpSumCalculations_Immutable", lumpSumSql);
        Assert.DoesNotContain("DROP TABLE", incomeTaxSql); Assert.DoesNotContain("DROP COLUMN", incomeTaxSql);
        // ADR-087: środki trwałe — nowy schemat, wyzwalacze i dwie kategorie dopisywane tylko, gdy kodu jeszcze nie ma.
        var assetsSql = Script("_AssetsAdr087");
        Assert.Contains("CREATE TABLE [asset].[AssetWriteOffs]", assetsSql); Assert.Contains("TR_AssetWriteOffs_Immutable", assetsSql); Assert.Contains("WHERE NOT EXISTS", assetsSql);
        Assert.DoesNotContain("DROP ", assetsSql); Assert.DoesNotContain("ALTER TABLE", assetsSql);
        // ADR-088: same nowe kolumny; kraj uzupełniany tylko przy numerze zgodnym z dokumentem.
        var ledgerSql = Script("_JpkLedgerFilesAdr088");
        Assert.Contains("ADD [CounterpartyCountryCode] char(2) NULL", ledgerSql); Assert.Contains("CROSS APPLY", ledgerSql);
        Assert.DoesNotContain("DROP ", ledgerSql); Assert.DoesNotContain("CREATE TABLE", ledgerSql);
        // ADR-073: roczna baza plików ma własny kontekst, migracje i tylko swoje tabele.
        using (var files = new Vatowiec.Core.Infrastructure.Persistence.Files.CompanyFilesDbContextFactory().CreateDbContext([]))
        {
            Assert.EndsWith("_FileStoreInitialAdr073", Assert.Single(files.Database.GetMigrations()));
            Assert.False(files.Database.HasPendingModelChanges());
            var filesSql = files.GetService<IMigrator>().GenerateScript();
            Assert.Contains("[files].[Files]", filesSql); Assert.Contains("TR_Files_Immutable", filesSql);
            Assert.DoesNotContain("[core].", filesSql); Assert.DoesNotContain("[doc].", filesSql);
        }
        Assert.NotEqual(system.GetService<IMigrationsAssembly>().ModelSnapshot!.GetType(),
            company.GetService<IMigrationsAssembly>().ModelSnapshot!.GetType());
        var systemSql = system.GetService<IMigrator>().GenerateScript();
        var companySql = company.GetService<IMigrator>().GenerateScript();
        Assert.Contains("[core].[Companies]", systemSql);
        Assert.Contains("[core].[CompanyDatabases]", systemSql);
        Assert.Contains("[security].[Users]", systemSql);
        Assert.Contains("[security].[CompanyAccess]", systemSql);
        Assert.Contains("[security].[UserSessions]", systemSql);
        Assert.Contains("[audit].[UserAdministrationChanges]", systemSql);
        Assert.Contains("TR_UserAdministrationChanges_Immutable", systemSql);
        Assert.Contains("[security].[PasswordPolicy]", systemSql);
        Assert.Contains("TR_PasswordPolicyChanges_Immutable", systemSql);
        Assert.Contains("[ops].[CompanyOperations]", systemSql);
        Assert.Contains("TR_CompanyOperationEvents_Immutable", systemSql);
        Assert.Contains("[ops].[CompanyBackups]", systemSql);
        Assert.Contains("TR_BackupSettingChanges_Immutable", systemSql);
        Assert.Contains("[security].[ServerTlsConfiguration]", systemSql);
        Assert.Contains("[security].[ServerTlsState]", systemSql);
        Assert.Contains("TR_ServerTlsChanges_Immutable", systemSql);
        Assert.Contains("[ref].[ExchangeRates]", systemSql);
        Assert.Contains("[ops].[ExchangeRateSync]", systemSql);
        Assert.Contains("TR_ExchangeRateOperations_Immutable", systemSql);
        // ADR-067: słownik urzędów skarbowych w System (dane publiczne), parametry i ich audyt w bazie firmy.
        Assert.Contains("[ref].[TaxOffices]", systemSql);
        Assert.DoesNotContain("[ref].[TaxOffices]", companySql);
        Assert.Contains("TR_CompanyProfileChanges_Immutable", companySql);
        Assert.DoesNotContain("CompanyProfileChanges", systemSql);
        // ADR-068: komunikaty Latarni KSeF — dane publiczne w System.
        Assert.Contains("[ref].[KsefLighthouseMessages]", systemSql);
        Assert.Contains("[ops].[KsefLighthouseSync]", systemSql);
        Assert.DoesNotContain("KsefLighthouse", companySql);
        Assert.DoesNotContain("ExchangeRateOperations", companySql);
        Assert.DoesNotContain("ServerTls", companySql);
        Assert.DoesNotContain("[ops].", companySql);
        Assert.DoesNotContain("[security].[PasswordPolicy]", companySql);
        Assert.DoesNotContain("[audit].[UserAdministrationChanges]", companySql);
        Assert.DoesNotContain("[core].[Contractors]", systemSql);
        Assert.DoesNotContain("[core].[CompanyProfile]", systemSql);
        Assert.Contains("[core].[Contractors]", companySql);
        Assert.Contains("[core].[CompanyProfile]", companySql);
        Assert.Contains("[SingletonKey] = 1", companySql);
        Assert.DoesNotContain("[core].[Companies]", companySql);
        Assert.DoesNotContain("[core].[CompanyDatabases]", companySql);
        Assert.True(string.IsNullOrEmpty(system.Database.GetConnectionString()));
        Assert.True(string.IsNullOrEmpty(company.Database.GetConnectionString()));
    }
}
