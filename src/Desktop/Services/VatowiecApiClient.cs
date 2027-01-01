using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.Desktop.Services;

public interface IVatowiecApiClient : IDisposable
{
    // ADR-054: termin sesji z ostatniej odpowiedzi serwera (przesuwa się przy pracy).
    DateTimeOffset? SessionExpiresAtUtc => null;
    Task<TableViewResponse> TableView(Guid companyId, string tableId) => Task.FromResult(TableCatalog.Factory(tableId, []));
    Task<TableViewResponse> SaveTableView(Guid companyId, string tableId, TableViewRequest value, bool installation) => throw new NotSupportedException();
    Task<ContractorResponse[]> SearchContractors(Guid companyId, ContractorSearchRequest value, CancellationToken ct) =>
        Contractors(companyId, value.Query, value.Country, value.Active, value.Offset, value.Limit).WaitAsync(ct);
    Task<TableCountResponse> CountContractors(Guid companyId, ContractorSearchRequest value) => throw new NotSupportedException();
    Task<TableColumnValuesResponse> ContractorColumnValues(Guid companyId, ContractorColumnValuesRequest value) => throw new NotSupportedException();
    Task<ContractorFieldWriteResponse> WriteContractorField(Guid companyId, int contractorId, ContractorFieldWriteRequest value) => throw new NotSupportedException();
    Task<TableColumnValuesResponse> RateColumnValues(Guid companyId, string column, string? search, string? code, string? table, DateOnly? from, DateOnly? to, TableFilter[]? filters) => throw new NotSupportedException();
    Task<SessionResponse> Login(string userName, string password);
    Task<UserSummary[]> Users(string search, int offset, bool includeArchived = false) => throw new NotSupportedException();
    Task<UserAdministrationLookups> UserLookups() => throw new NotSupportedException();
    Task<UserAdministrationDetail> UserDetail(Guid id) => throw new NotSupportedException();
    Task<TemporaryPasswordResponse> CreateUser(UserCreateRequest value) => throw new NotSupportedException();
    Task<TemporaryPasswordResponse> ResetUserPassword(Guid id, UserVersionRequest value) => throw new NotSupportedException();
    Task<UserAdministrationDetail> ArchiveUser(Guid id, UserVersionRequest value) => throw new NotSupportedException();
    Task<TemporaryPasswordResponse> RestoreUser(Guid id, UserVersionRequest value, bool newPerson) => throw new NotSupportedException();
    Task<UserAdministrationDetail> BlockUser(Guid id, UserBlockRequest value) => throw new NotSupportedException();
    Task<UserAdministrationDetail> SaveUserAccess(Guid id, UserAccessRequest value) => throw new NotSupportedException();
    Task<UserAdministrationDetail> SaveAdministratorRole(Guid id, AdministratorRoleRequest value) => throw new NotSupportedException();
    Task<PasswordPolicyResponse> PasswordPolicy() => throw new NotSupportedException();
    Task<PasswordPolicyResponse> SavePasswordPolicy(PasswordPolicyRequest value) => throw new NotSupportedException();
    Task<PasswordPolicyHistory[]> PasswordPolicyHistory(int offset) => throw new NotSupportedException();
    Task<UserAdministrationHistory[]> UserHistory(Guid? id, int offset) => throw new NotSupportedException();
    Task ChangeOwnPassword(OwnPasswordRequest value) => throw new NotSupportedException();
    Task<CompanyResponse[]> Companies();
    Task<CompanyProfileResponse> Profile(Guid companyId);
    Task<ServerAboutResponse> About() => throw new NotSupportedException();
    // ADR-090: opis własnego nieudanego żądania (bez treści wyjątku) i wersja serwera z ostatniej odpowiedzi.
    Task<ServerErrorResponse> ServerError(string correlationId) => throw new NotSupportedException();
    ProductVersionInfo? ServerVersion => null;
    Task<CompanyDatabaseVersionResponse> CompanyAbout(Guid companyId) => throw new NotSupportedException();
    Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50);
    Task<ContractorResponse> Contractor(Guid companyId, int id);
    Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew);
    Task<IdentifierPreview> ValidateIdentifiers(Guid companyId, ContractorWriteRequest value) => Task.FromResult(new IdentifierPreview([], [], "", false));
    Task<RegistryEnvironmentResponse> RegistryEnvironments(Guid companyId) => Task.FromResult(new RegistryEnvironmentResponse("Test", "Test", "Test"));
    Task<VerificationResponse[]> Verifications(Guid companyId, int id, int offset = 0) => Task.FromResult<VerificationResponse[]>([]);
    Task<VerificationResponse> Verify(Guid companyId, int id, VerificationRequest value) => throw new NotSupportedException();
    Task<VatSupplierItem[]> VatSuppliers(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<DetailResponse[]> Details(Guid companyId, int contractorId, string kind, int offset = 0, int limit = 50) => Task.FromResult<DetailResponse[]>([]);
    Task<DetailResponse> Detail(Guid companyId, int contractorId, string kind, int id) => throw new NotSupportedException();
    Task<DetailResponse> SaveDetail(Guid companyId, int contractorId, string kind, DetailWriteRequest value, bool isNew) => throw new NotSupportedException();
    Task<BankAccountValidationResponse> ValidateBankAccount(Guid companyId, int contractorId, string number) => throw new NotSupportedException();
    Task<AddressTypeResponse[]> AddressTypes(Guid companyId) => Task.FromResult<AddressTypeResponse[]>([]);
    // ADR-067: słowniki kartoteki (stanowiska kontaktu, formy działalności), urzędy skarbowe i parametry podatkowe firmy.
    Task<ContractorDictionaryItemResponse[]> ContractorDictionary(Guid companyId, string name) => Task.FromResult<ContractorDictionaryItemResponse[]>([]);
    Task<ContractorDictionaryItemResponse> AddContractorDictionaryItem(Guid companyId, string name, ContractorDictionaryCreateRequest value) => throw new NotSupportedException();
    Task<ContractorDictionaryItemResponse> UpdateContractorDictionaryItem(Guid companyId, string name, int id, ContractorDictionaryUpdateRequest value) => throw new NotSupportedException();
    Task DeleteContractorDictionaryItem(Guid companyId, string name, int id, string rowVersion) => throw new NotSupportedException();
    Task<TaxOfficeResponse[]> TaxOffices() => Task.FromResult<TaxOfficeResponse[]>([]);
    Task<CompanyTaxSettingsResponse> TaxSettings(Guid companyId) => throw new NotSupportedException();
    Task<CompanyTaxSettingsResponse> SaveTaxSettings(Guid companyId, CompanyTaxSettingsRequest value) => throw new NotSupportedException();
    Task<CompanyTaxSettingsResponse> SaveVatDeductionProportion(Guid companyId, int year, VatDeductionProportionRequest value) => throw new NotSupportedException();
    // ADR-081: forma opodatkowania w czasie, zamknięte okresy i składki ZUS.
    Task<CompanyTaxSettingsResponse> SaveTaxYear(Guid companyId, int year, int month, TaxYearSettingRequest value) => throw new NotSupportedException();
    Task<CompanyTaxSettingsResponse> DeleteTaxYear(Guid companyId, int year, int month, string rowVersion) => throw new NotSupportedException();
    Task<CompanyTaxSettingsResponse> ClosePeriods(Guid companyId, ClosedPeriodsRequest value) => throw new NotSupportedException();
    Task<CompanyTaxSettingsResponse> OpenPeriod(Guid companyId, string area, int period) => throw new NotSupportedException();
    Task<SocialContributionResponse[]> SocialContributions(Guid companyId, int? year) => Task.FromResult<SocialContributionResponse[]>([]);
    Task<SocialContributionResponse> SaveSocialContribution(Guid companyId, int? id, SocialContributionRequest value) => throw new NotSupportedException();
    Task DeleteSocialContribution(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    // ADR-084: zaliczki na podatek dochodowy; path — rodzaj danych z IncomeTaxItems.
    Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory) => throw new NotSupportedException();
    Task<IncomeTaxYearResponse[]> IncomeTaxEveryone(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory) => throw new NotSupportedException();
    Task<CompanyTaxYearResponse> IncomeTaxCompany(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory) => throw new NotSupportedException();
    Task<string> IncomeTaxPrint(Guid companyId, int year, int contactId, bool? yearEndInventory) => throw new NotSupportedException();
    Task<IncomeTaxUnpaidCandidate[]> IncomeTaxUnpaid(Guid companyId, int year, int contactId) => throw new NotSupportedException();
    Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) => throw new NotSupportedException();
    Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value) => throw new NotSupportedException();
    Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class => throw new NotSupportedException();
    Task DeleteIncomeTaxItem(Guid companyId, string path, int id, string rowVersion) => throw new NotSupportedException();
    // ADR-082: księga przychodów i rozchodów.
    Task<KpirMonthResponse> KpirMonth(Guid companyId, int from, int to) => throw new NotSupportedException();
    // ADR-085: ewidencja przychodów i ryczałt; path — rodzaj danych z LumpSumItems.
    Task<RevenueMonthResponse> RevenueMonth(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<RevenuePendingDocument[]> RevenuePending(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<RevenueBatchResponse> RevenueBatch(Guid companyId, RevenueBatchRequest value) => throw new NotSupportedException();
    Task CreateRevenueEntry(Guid companyId, RevenueCreateRequest value) => throw new NotSupportedException();
    Task UpdateRevenueEntry(Guid companyId, int id, RevenueUpdateRequest value) => throw new NotSupportedException();
    Task WithdrawRevenueEntry(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    Task<RevenueDocumentEntries> RevenueState(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<RevenueProposal> RevenuePropose(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<RevenueDocumentEntries> RevenueSave(Guid companyId, int documentId, RevenueSaveRequest value) => throw new NotSupportedException();
    Task<string> RevenuePrint(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<string> LumpSumPrint(Guid companyId, int year, int contactId) => throw new NotSupportedException();
    Task<LumpSumYearResponse> LumpSumYear(Guid companyId, int year, int? contactId) => throw new NotSupportedException();
    Task<LumpSumYearResponse[]> LumpSumEveryone(Guid companyId, int year) => throw new NotSupportedException();
    Task<CompanyTaxYearResponse> LumpSumCompany(Guid companyId, int year) => throw new NotSupportedException();
    Task<LumpSumSaved[]> LumpSumHistory(Guid companyId, int contactId, int period) => throw new NotSupportedException();
    Task<LumpSumSaved> SaveLumpSum(Guid companyId, LumpSumSaveRequest value) => throw new NotSupportedException();
    Task SaveLumpSumItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class => throw new NotSupportedException();
    Task DeleteLumpSumItem(Guid companyId, string path, int id, string rowVersion) => throw new NotSupportedException();
    Task<KpirPendingDocument[]> KpirPending(Guid companyId, int from, int to) => Task.FromResult<KpirPendingDocument[]>([]);
    Task<KpirBatchResponse> KpirBatch(Guid companyId, KpirBatchRequest value) => throw new NotSupportedException();
    Task<KpirEntryItem> UpdateKpirEntry(Guid companyId, int id, KpirUpdateRequest value) => throw new NotSupportedException();
    Task<KpirDocumentEntries> WithdrawKpirEntry(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    Task<KpirDocumentEntries> KpirState(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<KpirProposal> KpirPropose(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<KpirDocumentEntries> KpirSave(Guid companyId, int documentId, KpirSaveRequest value) => throw new NotSupportedException();
    // ADR-089 §5: pola własne przy rekordach firmy (bez recordId — wartości wszystkich rekordów miejsca; contractorId — pozycje karty kontrahenta).
    Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => throw new NotSupportedException();
    Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => throw new NotSupportedException();
    Task<KpirInventorySummary[]> KpirInventories(Guid companyId, int fromYear, int toYear) => throw new NotSupportedException();
    Task<KpirInventoryResponse> KpirInventory(Guid companyId, int id) => throw new NotSupportedException();
    Task<KpirInventoryResponse> SaveKpirInventory(Guid companyId, int? id, KpirInventoryWriteRequest value) => throw new NotSupportedException();
    Task DeleteKpirInventory(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    Task<KpirIncidentalIndex> KpirIncidentalIndex(Guid companyId, DateOnly date) => throw new NotSupportedException();
    // ADR-083: wydruki według szablonów instalacji (HTML) i szablony (Ustawienia instalacji → Wydruki).
    Task<string> KpirPrint(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<string> KpirInventoryPrint(Guid companyId, KpirInventoryDraft draft) => throw new NotSupportedException();
    Task<string> VatRegisterPrint(Guid companyId, VatEntrySearchRequest value) => throw new NotSupportedException();
    Task<string> VatRecordsPrint(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<PrintTemplateSummary[]> PrintTemplates() => throw new NotSupportedException();
    Task<PrintTemplateResponse> PrintTemplate(string code) => throw new NotSupportedException();
    Task<PrintTemplateResponse> SavePrintTemplate(string code, PrintTemplateWriteRequest value) => throw new NotSupportedException();
    Task<PrintTemplateResponse> ResetPrintTemplate(string code, string rowVersion) => throw new NotSupportedException();
    Task<string> PreviewPrintTemplate(string code, string content) => throw new NotSupportedException();
    Task<PrintFooterSetting> PrintFooter() => throw new NotSupportedException();
    Task<PrintFooterSetting> SavePrintFooter(PrintFooterSetting value) => throw new NotSupportedException();
    // ADR-087: środki trwałe, wartości niematerialne i wyposażenie.
    Task<AssetListItem[]> Assets(Guid companyId) => throw new NotSupportedException();
    Task<AssetDetails> Asset(Guid companyId, int id) => throw new NotSupportedException();
    Task<AssetDraft> NewAsset(Guid companyId, int? documentId = null, int? lineId = null) => throw new NotSupportedException();
    Task<AssetPreview> PreviewAsset(Guid companyId, AssetPreviewRequest value) => throw new NotSupportedException();
    Task<AssetDetails> SaveAsset(Guid companyId, int? id, AssetWriteRequest value) => throw new NotSupportedException();
    Task<AssetListItem> SaveAssetField(Guid companyId, int id, AssetFieldRequest value) => throw new NotSupportedException();
    Task DeleteAsset(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    Task<AssetDetails> AddAssetEvent(Guid companyId, int id, AssetEventRequest value) => throw new NotSupportedException();
    Task<AssetDetails> ReverseAssetEvent(Guid companyId, int id, int eventId, AssetReversalRequest value) => throw new NotSupportedException();
    Task<AssetProposal> AssetProposal(Guid companyId, int period) => throw new NotSupportedException();
    Task<AssetStatementItem[]> AssetStatements(Guid companyId, int? year = null) => throw new NotSupportedException();
    Task<AssetStatementItem> ApproveAssetStatement(Guid companyId, AssetStatementRequest value) => throw new NotSupportedException();
    Task<AssetStatementItem> CorrectAsset(Guid companyId, AssetCorrectionRequest value) => throw new NotSupportedException();
    Task WithdrawAssetStatement(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    Task<string> AssetPrint(Guid companyId, string query) => throw new NotSupportedException();
    // ADR-086: Ustawienia instalacji → Reguły podatkowe.
    Task<JpkDefinitionsResponse> JpkDefinitions() => throw new NotSupportedException();
    Task<JpkDefinitionDetails> JpkDefinition(int id) => throw new NotSupportedException();
    Task<JpkDefinitionDetails> BuiltInJpkDefinition(string code) => throw new NotSupportedException();
    Task<JpkDefinitionDetails> CreateJpkDefinition(JpkDefinitionCreateRequest value) => throw new NotSupportedException();
    Task<JpkDefinitionDetails> ImportJpkDefinition(JpkDefinitionImportRequest value) => throw new NotSupportedException();
    Task<JpkDefinitionFile> ExportJpkDefinition(int id) => throw new NotSupportedException();
    Task<JpkDefinitionDetails> SaveJpkDefinition(int id, JpkDefinitionWriteRequest value) => throw new NotSupportedException();
    Task<JpkDefinitionDetails> ApproveJpkDefinition(int id, JpkDefinitionVersionRequest value) => throw new NotSupportedException();
    Task DeleteJpkDefinition(int id, string rowVersion) => throw new NotSupportedException();
    Task<JpkDefinitionTrial> TryJpkDefinition(int id, JpkDefinitionTrialRequest value) => throw new NotSupportedException();
    Task<OwnFieldItem[]> OwnFieldDefinitions() => throw new NotSupportedException();
    Task<OwnFieldItem> CreateOwnField(OwnFieldWriteRequest value) => throw new NotSupportedException();
    Task<OwnFieldItem> SaveOwnField(int id, OwnFieldWriteRequest value) => throw new NotSupportedException();
    Task<TaxRuleSetSummary[]> TaxRuleSets() => throw new NotSupportedException();
    Task<TaxRuleSetDetails> TaxRuleSet(int id) => throw new NotSupportedException();
    Task<TaxRuleSetDetails> BuiltInTaxRuleSet(string form, string version) => throw new NotSupportedException();
    Task<TaxRuleSetDetails> CopyTaxRuleSet(TaxRuleCopyRequest value) => throw new NotSupportedException();
    Task<TaxRuleSetDetails> SaveTaxRuleSet(int id, TaxRuleWriteRequest value) => throw new NotSupportedException();
    Task<TaxRuleSetDetails> ApproveTaxRuleSet(int id, TaxRuleVersionRequest value) => throw new NotSupportedException();
    Task DeleteTaxRuleSet(int id, string rowVersion) => throw new NotSupportedException();
    Task<TaxRuleTrialResponse> TryTaxRuleSet(int id, TaxRuleTrialRequest value) => throw new NotSupportedException();
    Task<CompanyDocumentSettingsResponse> DocumentSettings(Guid companyId) => throw new NotSupportedException();
    Task<CompanyDocumentSettingsResponse> SaveDocumentSettings(Guid companyId, CompanyDocumentSettingsRequest value) => throw new NotSupportedException();
    // ADR-068: komunikaty Latarni KSeF (żądanie bierne — nie przedłuża sesji).
    Task<KsefLighthouseResponse> KsefLighthouse() => throw new NotSupportedException();
    // ADR-050: historia nazwy kontrahenta.
    Task<ContractorNameItem[]> ContractorNames(Guid companyId, int contractorId) => Task.FromResult<ContractorNameItem[]>([]);
    Task<ContractorChangesResponse> ContractorChanges(Guid companyId, int contractorId, int offset, int limit) => Task.FromResult(new ContractorChangesResponse(contractorId, [], false));
    Task<ContractorNameImpactResponse> ContractorNameImpact(Guid companyId, int contractorId, ContractorNameImpactRequest value) => throw new NotSupportedException();
    Task<ContractorNameItem> SaveContractorName(Guid companyId, int contractorId, int? nameId, ContractorNameWriteRequest value) => throw new NotSupportedException();
    // ADR-112: naprawa numeru kontrahenta z dokumentami.
    Task<ContractorNumberRepairStart> NumberRepairStart(Guid companyId, int contractorId) => throw new NotSupportedException();
    Task<ContractorNumberRepairPreview> NumberRepairPreview(Guid companyId, int contractorId, ContractorNumberRepairRequest value) => throw new NotSupportedException();
    Task<ContractorNumberRepairResult> RepairNumber(Guid companyId, int contractorId, ContractorNumberRepairRequest value) => throw new NotSupportedException();
    Task<AddressTypeResponse> AddAddressType(Guid companyId, AddressTypeWriteRequest value) => throw new NotSupportedException();
    Task<ContractorResponse[]> ParentCandidates(Guid companyId, string search, int excludeId, int offset = 0) => Task.FromResult<ContractorResponse[]>([]);
    Task<ContractorResponse[]> Children(Guid companyId, int parentId, int offset = 0) => Task.FromResult<ContractorResponse[]>([]);
    Task Logout();
    Task<FinanceLookups> FinanceLookups(Guid companyId) => throw new NotSupportedException();
    Task<TradeTermsResponse> TradeTerms(Guid companyId, int contractorId, string direction) => throw new NotSupportedException();
    Task<TradeTermsResponse> SaveTradeTerms(Guid companyId, int contractorId, string direction, TradeTermsRequest value) => throw new NotSupportedException();
    Task<CreditLimitResponse[]> CreditLimits(Guid companyId, int contractorId, string direction, int offset) => throw new NotSupportedException();
    Task<CreditLimitResponse> SaveCreditLimit(Guid companyId, int contractorId, CreditLimitRequest value) => throw new NotSupportedException();
    Task<PaymentMethodResponse> SavePaymentMethod(Guid companyId, PaymentMethodRequest value, bool create) => throw new NotSupportedException();
    Task<GusConfigurationResponse> GusConfiguration() => throw new NotSupportedException();
    Task<RegistryConfigurationResponse[]> RegistryConfigurations() => Task.FromResult<RegistryConfigurationResponse[]>([]);
    Task<RegistryConfigurationResponse> SaveRegistryConfiguration(string source, RegistryConfigurationRequest value) => throw new NotSupportedException();
    Task<GusConfigurationResponse> SaveGusKey(SaveGusKeyRequest value) => throw new NotSupportedException();
    Task<GusConfigurationResponse> DeleteGusKey(DeleteGusKeyRequest value) => throw new NotSupportedException();
    Task<CurrencyResponse[]> Currencies(Guid companyId) => throw new NotSupportedException();
    Task<CurrencyResponse[]> CurrenciesWithRates(Guid companyId) => throw new NotSupportedException();
    Task<CurrencyResponse> SaveCurrency(Guid companyId, string currencyCode, CurrencyWriteRequest value) => throw new NotSupportedException();
    Task<CurrencyActivityResponse> ChangeCurrencyActivity(Guid companyId, CurrencyActivityRequest value) => throw new NotSupportedException();
    Task<RatePage> Rates(Guid companyId, string? code, string? table, DateOnly? from, DateOnly? to, int offset, bool descending, TableSort[]? sort = null, int limit = 51, TableFilter[]? filters = null) => throw new NotSupportedException();
    Task<TableCountResponse> CountRates(Guid companyId, string? code, string? table, DateOnly? from, DateOnly? to, TableFilter[]? filters = null) => throw new NotSupportedException();
    Task<CurrencyHistoryResponse[]> CurrencyHistory(Guid companyId, int offset) => throw new NotSupportedException();
    Task<DataPortConfigurationResponse> DataPortConfiguration(Guid companyId) => throw new NotSupportedException();
    Task<DataPortConfigurationResponse> SaveDataPortKey(Guid companyId, SaveDataPortKeyRequest value) => throw new NotSupportedException();
    Task<DataPortConfigurationResponse> DeleteDataPortKey(Guid companyId, DeleteDataPortKeyRequest value) => throw new NotSupportedException();
    Task<CompanyOperationResponse[]> CompanyOperations(int offset) => throw new NotSupportedException();
    Task<ServerProfileResponse[]> ServerProfiles() => throw new NotSupportedException();
    Task<CompanyOperationResponse> ProvisionCompany(ProvisionCompanyRequest value) => throw new NotSupportedException();
    Task<CompanyOperationResponse> RetryCompanyOperation(Guid operationId, CompanyOperationRetryRequest value) => throw new NotSupportedException();
    Task<CompanyBackupStatusResponse> CompanyBackups(Guid companyId) => throw new NotSupportedException();
    Task<CompanyOperationResponse> RequestCompanyBackup(Guid companyId, CompanyBackupRequest value) => throw new NotSupportedException();
    Task<CompanyBackupStatusResponse> SaveBackupSchedule(Guid companyId, CompanyBackupScheduleRequest value) => throw new NotSupportedException();
    Task<CompanyBackupStatusResponse> SnoozeBackupReminder(Guid companyId) => throw new NotSupportedException();
    Task<BackupPolicyResponse> BackupPolicy() => throw new NotSupportedException();
    Task<BackupPolicyResponse> SaveBackupPolicy(BackupPolicyRequest value) => throw new NotSupportedException();
    Task<InstallationCompanyResponse[]> InstallationCompanies() => throw new NotSupportedException();
    Task<DeletedCompanyResponse[]> DeletedCompanies() => throw new NotSupportedException();
    Task<CompanyOperationResponse> DeleteCompany(DeleteCompanyRequest value) => throw new NotSupportedException();
    Task<CompanyOperationResponse> CancelCompanyOperation(Guid operationId, CompanyOperationRetryRequest value) => throw new NotSupportedException();
    Task<RestoreSourceResponse[]> RestoreSources() => throw new NotSupportedException();
    Task<CompanyOperationResponse> RestoreCompany(RestoreCompanyRequest value) => throw new NotSupportedException();
    Task<SharedContracts.ServerTls.ServerTlsResponse> ServerCertificate() => throw new NotSupportedException();
    Task<SharedContracts.ServerTls.ServerTlsResponse> SaveServerCertificate(SharedContracts.ServerTls.ServerTlsRequest value) => throw new NotSupportedException();
    Task<SharedContracts.ServerTls.ServerTlsResponse> RequestCaReplacement(SharedContracts.ServerTls.ServerTlsCaReplacementRequest value) => throw new NotSupportedException();
    Task<SharedContracts.ServerTls.ConnectionFileContent> ServerConnectionFile() => throw new NotSupportedException();
    // ADR-049: dokumenty, słowniki dokumentów i kartoteka towarów.
    Task<DocumentLookups> DocumentLookups(Guid companyId) => throw new NotSupportedException();
    Task<DocumentListItem[]> SearchDocuments(Guid companyId, DocumentSearchRequest value) => throw new NotSupportedException();
    Task<TableCountResponse> CountDocuments(Guid companyId, DocumentSearchRequest value) => throw new NotSupportedException();
    Task<DocumentPartyView[]> DocumentPartyViews(Guid companyId, DocumentPartyViewsRequest value) => throw new NotSupportedException();
    Task<TableColumnValuesResponse> DocumentColumnValues(Guid companyId, DocumentColumnValuesRequest value) => throw new NotSupportedException();
    Task<DocumentResponse> Document(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<DocumentResponse> SaveDocument(Guid companyId, int? documentId, DocumentWriteRequest value) => throw new NotSupportedException();
    // ADR-092 §11.24: ask — serwer pyta także o dokument, którego nie ma w ewidencjach.
    Task DeleteDocument(Guid companyId, int documentId, string rowVersion, DocumentAgreement? agreement = null, bool ask = false) => throw new NotSupportedException();
    Task<DocumentRemovalResult[]> RemoveDocuments(Guid companyId, DocumentRemovalRequest value) => throw new NotSupportedException();
    Task<DocumentSeriesGaps[]> NumberingGaps(Guid companyId, int seriesId) => throw new NotSupportedException();
    // ADR-092: pola dokumentu z tabeli razem z ewidencją VAT i księgą; liczby przy zakładkach miesięcy.
    Task<DocumentFieldsResponse> PatchDocument(Guid companyId, int documentId, DocumentFieldsRequest value) => throw new NotSupportedException();
    Task<DocumentBatchResult[]> BatchDocuments(Guid companyId, DocumentBatchRequest value) => throw new NotSupportedException();
    Task<DocumentMonthCount[]> DocumentMonths(Guid companyId, DocumentMonthsRequest value) => throw new NotSupportedException();
    Task<DocumentMonthCount[]> KsefInvoiceMonths(Guid companyId, KsefInvoiceSearchRequest value) => throw new NotSupportedException();
    Task<DocumentMonthCount[]> VatPendingMonths(Guid companyId, VatPendingRequest value) => throw new NotSupportedException();
    Task<DocumentMonthCount[]> KpirPendingMonths(Guid companyId, int from, int to) => throw new NotSupportedException();
    Task<DocumentMonthCount[]> RevenuePendingMonths(Guid companyId, int from, int to) => throw new NotSupportedException();
    // ADR-092 §4.7 B: pozycje i propozycje powiązań z kartoteką; wartości domyślne towaru.
    Task<DocumentCatalogLine[]> DocumentCatalog(Guid companyId, DocumentCatalogRequest value) => throw new NotSupportedException();
    Task<ProductDefaults> DocumentProduct(Guid companyId, int productId) => throw new NotSupportedException();
    Task<DocumentListItem> DocumentRow(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<DocumentDictionaryDefinition[]> DocumentDictionaryDefinitions(Guid companyId) => throw new NotSupportedException();
    Task<DocumentDictionaryRow[]> DocumentDictionaryRows(Guid companyId, string name, string? text = null, int offset = 0, int limit = 1000) => throw new NotSupportedException();
    Task<DocumentDictionaryRow[]> SearchDocumentDictionary(Guid companyId, string name, DocumentDictionarySearchRequest value) => throw new NotSupportedException();
    Task<TableCountResponse> CountDocumentDictionary(Guid companyId, string name, DocumentDictionarySearchRequest value) => throw new NotSupportedException();
    Task<TableColumnValuesResponse> DocumentDictionaryColumnValues(Guid companyId, string name, DocumentDictionaryColumnValuesRequest value) => throw new NotSupportedException();
    Task<DocumentDictionaryRow> SaveDocumentDictionaryRow(Guid companyId, string name, int? id, DocumentDictionaryWriteRequest value) => throw new NotSupportedException();
    // ADR-092 §11.25: usunięcie nieużywanego wpisu — z pytaniem serwera (agreement).
    Task<DocumentDictionaryRow> DeleteDocumentDictionaryRow(Guid companyId, string name, int id, string rowVersion, string? agreement = null) => throw new NotSupportedException();
    // ADR-051: import rejestru VAT z JPK.
    Task<VatImportItem[]> VatImports(Guid companyId) => throw new NotSupportedException();
    Task<VatImportPreview> PreviewVatImport(Guid companyId, VatImportRequest value) => throw new NotSupportedException();
    Task<VatImportItem> ImportVatRegister(Guid companyId, VatImportRequest value) => throw new NotSupportedException();
    Task<VatImportItem> ResumeVatImportGus(Guid companyId, int importId) => throw new NotSupportedException();
    Task<VatRegisterEntryItem[]> DocumentVatRegister(Guid companyId, int documentId) => throw new NotSupportedException();
    // ADR-069: „Do ewidencji” i działania na wierszach ewidencji dokumentu.
    Task<VatDocumentRegister> VatEntryState(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<VatEntryProposal> VatEntryPropose(Guid companyId, int documentId, VatEntryProposalRequest value) => throw new NotSupportedException();
    Task<VatEntryProposal> VatBadDebtPropose(Guid companyId, int documentId, VatBadDebtRequest value) => throw new NotSupportedException();
    Task<VatDocumentRegister> VatEntrySave(Guid companyId, int documentId, VatEntrySaveRequest value) => throw new NotSupportedException();
    Task<VatDocumentRegister> VatEntryUpdate(Guid companyId, int entryId, VatEntryUpdateRequest value) => throw new NotSupportedException();
    Task<VatDocumentRegister> VatEntryWithdraw(Guid companyId, int entryId, string rowVersion, string? agreement = null) => throw new NotSupportedException();
    Task<VatDocumentRegister> VatCoverageReview(Guid companyId, int documentId, string register, VatCoverageRequest value) => throw new NotSupportedException();
    Task<VatDocumentRegister> VatCoverageUnreview(Guid companyId, int documentId, string register, string rowVersion) => throw new NotSupportedException();
    // ADR-069 §8: ekran DOKUMENTY → Rejestry VAT.
    Task<VatEntryTableItem[]> SearchVatEntries(Guid companyId, VatEntrySearchRequest value) => throw new NotSupportedException();
    Task<VatEntryTotals> VatEntryTotals(Guid companyId, VatEntrySearchRequest value) => throw new NotSupportedException();
    Task<TableColumnValuesResponse> VatEntryColumnValues(Guid companyId, VatEntryColumnValuesRequest value) => throw new NotSupportedException();
    Task<VatPendingDocument[]> VatPending(Guid companyId, VatPendingRequest value) => throw new NotSupportedException();
    Task<VatBadDebtCandidate[]> VatBadDebtCandidates(Guid companyId, VatPendingRequest value) => throw new NotSupportedException();
    // ADR-072: tabela wytworzonych deklaracji.
    Task<DeclarationResponse[]> Declarations(Guid companyId) => throw new NotSupportedException();
    Task<DeclarationResponse> AddDeclaration(Guid companyId, DeclarationAddRequest value) => throw new NotSupportedException();
    Task<DeclarationResponse> WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value) => throw new NotSupportedException();
    Task<DeclarationResponse> AttachDeclarationUpo(Guid companyId, int id, DeclarationUpoRequest value) => throw new NotSupportedException();
    Task DeleteDeclaration(Guid companyId, int id, string rowVersion) => throw new NotSupportedException();
    Task<DeclarationFileResponse> DeclarationFile(Guid companyId, int id, string kind) => throw new NotSupportedException();
    // ADR-076: wysyłka deklaracji do bramki JPK MF.
    Task<DeclarationSubmissionOptionsResponse> DeclarationSubmissionOptions(Guid companyId, int id) => throw new NotSupportedException();
    Task<DeclarationSubmissionResponse> CreateDeclarationSubmission(Guid companyId, int id, DeclarationSubmissionRequest value) => throw new NotSupportedException();
    Task<DeclarationSubmissionFileResponse> DeclarationSubmissionInitUpload(Guid companyId, int submissionId) => throw new NotSupportedException();
    Task<DeclarationSubmissionResponse> SignDeclarationSubmission(Guid companyId, int submissionId, DeclarationSignedRequest value) => throw new NotSupportedException();
    Task<DeclarationSubmissionResponse> CancelDeclarationSubmission(Guid companyId, int submissionId, DeclarationSubmissionCancelRequest value) => throw new NotSupportedException();
    Task<DeclarationSubmissionResponse> AbandonDeclarationSubmission(Guid companyId, int submissionId, DeclarationSubmissionAbandonRequest value) => throw new NotSupportedException();
    // ADR-080: import ze starego VATowca.
    Task<LegacyBatch[]> LegacyBatches(Guid companyId) => throw new NotSupportedException();
    Task<LegacyScan> LegacyBatchScan(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyScan> ScanLegacyPackage(Guid companyId, LegacyPackageRequest value) => throw new NotSupportedException();
    Task<LegacyBatch> AcceptLegacyPackage(Guid companyId, LegacyPackageRequest value) => throw new NotSupportedException();
    Task<LegacyMappingView> LegacyMappings(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyMappingView> SaveLegacyMappings(Guid companyId, int batchId, LegacyMappingWrite[] values) => throw new NotSupportedException();
    // allYears — wszyscy kontrahenci starego programu, bez zawężenia do roku początkowego (import samej kartoteki).
    Task<LegacyContractorView> LegacyContractors(Guid companyId, int batchId, bool allYears = false) => throw new NotSupportedException();
    Task<LegacyContractorView> DecideLegacyContractors(Guid companyId, int batchId, LegacyContractorDecisions value) => throw new NotSupportedException();
    Task<LegacyContractorMoved> MoveLegacyContractors(Guid companyId, int batchId, LegacyContractorMove value) => throw new NotSupportedException();
    Task<LegacyProductView> LegacyProducts(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyProductMoved> MoveLegacyProducts(Guid companyId, int batchId, LegacyProductMove value) => throw new NotSupportedException();
    Task<LegacyDocumentView> LegacyDocuments(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacySourceRecord> LegacyDocumentSource(Guid companyId, int batchId, string key) => throw new NotSupportedException();
    Task<LegacyDocumentView> SetLegacyStartYear(Guid companyId, int batchId, LegacyStartYear value) => throw new NotSupportedException();
    Task<LegacyDocumentView> DecideLegacyDocuments(Guid companyId, int batchId, LegacyDocumentDecisions value) => throw new NotSupportedException();
    Task<LegacyDocumentMoved> MoveLegacyDocuments(Guid companyId, int batchId, LegacyDocumentMove value) => throw new NotSupportedException();
    Task<LegacyVatCheck> LegacyVatCheck(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyLedgerView> LegacyLedger(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyLedgerMoved> MoveLegacyLedger(Guid companyId, int batchId, LegacyLedgerMove value) => throw new NotSupportedException();
    Task<LegacyLedgerView> ResolveLegacyLedger(Guid companyId, int batchId, LegacyLedgerResolve value) => throw new NotSupportedException();
    Task<LegacyLedgerView> AcceptLegacyTaxForms(Guid companyId, int batchId, LegacyLedgerMove value) => throw new NotSupportedException();
    Task<LegacyTaxCheck> LegacyTaxCheck(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyAssetView> LegacyAssets(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyAssetMoved> MoveLegacyAssets(Guid companyId, int batchId, LegacyAssetMove value) => throw new NotSupportedException();
    Task<LegacyAssetView> ResolveLegacyAsset(Guid companyId, int batchId, LegacyAssetResolve value) => throw new NotSupportedException();
    Task<LegacyClosingView> LegacyClosing(Guid companyId, int batchId) => throw new NotSupportedException();
    Task<LegacyClosingView> CloseLegacyMonths(Guid companyId, int batchId, LegacyClosingRequest value) => throw new NotSupportedException();
    Task<LegacyClosingView> CompleteLegacyImport(Guid companyId, int batchId, LegacyCompletion value) => throw new NotSupportedException();
    Task<LegacyRollbackView> LegacyRollback(Guid companyId) => throw new NotSupportedException();
    Task<LegacyRollbackView> RollbackLegacyImport(Guid companyId, LegacyRollbackRequest value) => throw new NotSupportedException();
    // ADR-088: pliki JPK księgi, ewidencji przychodów i środków trwałych.
    Task<JpkLedgerChoice[]> JpkLedgerChoices(Guid companyId) => throw new NotSupportedException();
    Task<JpkLedgerPreview> JpkLedgerPreview(Guid companyId, JpkLedgerRequest value) => throw new NotSupportedException();
    Task<JpkLedgerGenerated> GenerateJpkLedger(Guid companyId, JpkLedgerRequest value) => throw new NotSupportedException();
    Task<JpkCounterpartyFillResult> FillJpkCounterparties(Guid companyId, JpkCounterpartyFillRequest value) => throw new NotSupportedException();
    Task<string> JpkLedgerPrint(Guid companyId, JpkLedgerRequest value) => throw new NotSupportedException();
    // ADR-096: informacja podsumowująca VAT-UE.
    Task<EuSummaryPreviewResponse> EuSummaryPreview(Guid companyId, EuSummaryRequest value) => throw new NotSupportedException();
    Task<EuSummaryGenerateResponse> GenerateEuSummary(Guid companyId, EuSummaryRequest value) => throw new NotSupportedException();
    Task DecideEuSummary(Guid companyId, EuSummaryDecisionRequest value) => throw new NotSupportedException();
    // ADR-103: zeznania roczne PIT-28, PIT-36 i PIT-36L.
    Task<TaxReturnResponse> TaxReturnPreview(Guid companyId, TaxReturnRequest value) => throw new NotSupportedException();
    Task<TaxReturnGenerateResponse> GenerateTaxReturn(Guid companyId, TaxReturnRequest value) => throw new NotSupportedException();
    Task SaveTaxReturnField(Guid companyId, TaxReturnFieldRequest value) => throw new NotSupportedException();
    // ADR-102: zgodność przychodu z ewidencją VAT.
    Task<LedgerVatResponse> LedgerVat(Guid companyId, int period) => throw new NotSupportedException();
    Task<VatYearResponse> VatYear(Guid companyId, int year) => throw new NotSupportedException(); // ADR-108
    Task<DocumentMonthCount[]> LedgerVatMonths(Guid companyId, int from, int to) => throw new NotSupportedException();
    // ADR-100: kalendarz terminów podatkowych.
    Task<TaxCalendarResponse> TaxCalendar(Guid companyId, DateOnly from, DateOnly to) => throw new NotSupportedException();
    Task MarkTaxDeadline(Guid companyId, TaxDeadlineMarkRequest value) => throw new NotSupportedException();
    // ADR-105: SMS-y o podatkach. SmsGatewayState i TaxSmsStates to żądania bierne — nie przedłużają sesji.
    Task<SmsInstallationResponse> SmsInstallation() => throw new NotSupportedException();
    Task<SmsInstallationResponse> SaveSmsInstallation(SaveSmsInstallationRequest value) => throw new NotSupportedException();
    Task<SmsInstallationResponse> DeleteSmsKey(DeleteSmsKeyRequest value) => throw new NotSupportedException();
    Task<SmsGatewayStatus> CheckSmsGateway() => throw new NotSupportedException();
    Task<SmsGatewayStatus> SmsGatewayState() => throw new NotSupportedException();
    Task<SmsCompanyResponse> SmsCompany(Guid companyId) => throw new NotSupportedException();
    Task<SmsCompanyResponse> SaveSmsCompany(Guid companyId, SaveSmsCompanyRequest value) => throw new NotSupportedException();
    Task<SmsTemplateTest> TestSmsTemplate(Guid companyId, SmsTemplateTestRequest value) => throw new NotSupportedException();
    Task<TaxSmsPreview> PreviewTaxSms(Guid companyId, TaxSmsPreviewRequest value) => throw new NotSupportedException();
    Task<TaxSmsItem[]> SendTaxSms(Guid companyId, TaxSmsRequest value) => throw new NotSupportedException();
    Task<TaxSmsItem[]> CancelTaxSms(Guid companyId, int id) => throw new NotSupportedException();
    Task<TaxSmsItem[]> TaxSmsStates(Guid companyId, int[] ids) => throw new NotSupportedException();
    Task<JpkVatPreviewResponse> JpkVatPreview(Guid companyId, JpkVatFileRequest value) => throw new NotSupportedException();
    Task<JpkVatGenerateResponse> GenerateJpkVat(Guid companyId, JpkVatFileRequest value) => throw new NotSupportedException();
    Task<VatImportProblem[]> VatImportProblems(Guid companyId, int importId) => throw new NotSupportedException();
    Task ChooseVatImportGus(Guid companyId, int importId, int contractorId, string regon) => throw new NotSupportedException();
    Task<GusConfigurationResponse> SaveGusNameMatch(SaveGusNameMatchRequest value) => throw new NotSupportedException();
    // ADR-053: integracja z FakturaXL.
    // ADR-055: skrzynka faktur z KSeF.
    Task<KsefSettingsResponse> KsefSettings(Guid companyId) => throw new NotSupportedException();
    Task<KsefSettingsResponse> SaveKsefSettings(Guid companyId, SaveKsefSettingsRequest value) => throw new NotSupportedException();
    Task<KsefSettingsResponse> DeleteKsefToken(Guid companyId, DeleteKsefTokenRequest value) => throw new NotSupportedException();
    Task<KsefSettingsResponse> SaveKsefCertificate(Guid companyId, SaveKsefCertificateRequest value) => throw new NotSupportedException();
    Task<KsefSettingsResponse> DeleteKsefCertificate(Guid companyId, DeleteKsefTokenRequest value) => throw new NotSupportedException();
    // ADR-099 §4: wysyłka faktur do KSeF. Stan — żądanie bierne (nie przedłuża sesji).
    Task<KsefSendPreview> PreviewKsefSubmissions(Guid companyId, int[] documentIds) => throw new NotSupportedException();
    Task<KsefSendPreview> CreateKsefSubmissions(Guid companyId, KsefSendRequest value) => throw new NotSupportedException();
    Task<KsefSubmissionItem[]> KsefSubmissionStates(Guid companyId, int[] documentIds) => throw new NotSupportedException();
    Task<KsefSubmissionItem> CloseKsefSubmission(Guid companyId, int submissionId, KsefCloseSubmissionRequest value) => throw new NotSupportedException();
    Task<byte[]> KsefSubmissionUpo(Guid companyId, int submissionId) => throw new NotSupportedException();
    Task<KsefDownloadItem[]> KsefDownloads(Guid companyId) => throw new NotSupportedException();
    Task<KsefDownloadItem> RequestKsefDownload(Guid companyId) => throw new NotSupportedException();
    Task<KsefInvoiceItem[]> SearchKsefInvoices(Guid companyId, KsefInvoiceSearchRequest value) => throw new NotSupportedException();
    Task<TableCountResponse> CountKsefInvoices(Guid companyId, KsefInvoiceSearchRequest value) => throw new NotSupportedException();
    Task<TableColumnValuesResponse> KsefColumnValues(Guid companyId, KsefColumnValuesRequest value) => throw new NotSupportedException();
    Task<byte[]> KsefInvoiceXml(Guid companyId, int invoiceId) => throw new NotSupportedException();
    Task<byte[]> KsefInvoicePdf(Guid companyId, int invoiceId) => throw new NotSupportedException();
    Task<DocumentPdfCheck> DocumentPdfCheck(Guid companyId, int documentId) => throw new NotSupportedException();
    Task<DocumentPdfFile> DocumentPdf(Guid companyId, int documentId) => throw new NotSupportedException();
    // ADR-055 §11: faktury bez dokumentu (żądanie bierne) i powiązanie ich z dokumentami, które już są.
    Task<KsefPending> KsefPending(Guid companyId) => Task.FromResult(new KsefPending(0, 0));
    Task<KsefLinkResult> PreviewKsefLinks(Guid companyId) => throw new NotSupportedException();
    Task<KsefLinkResult> LinkKsefDocuments(Guid companyId, KsefLinkRequest value) => throw new NotSupportedException();
    Task<KsefDocumentsPreview> PreviewKsefDocuments(Guid companyId, KsefDocumentsRequest value) => throw new NotSupportedException();
    Task<KsefDocumentsResult> AddKsefDocuments(Guid companyId, KsefDocumentsRequest value) => throw new NotSupportedException();
    Task<FakturaXlConfigurationResponse> FakturaXlConfiguration(Guid companyId) => throw new NotSupportedException();
    Task<FakturaXlConfigurationResponse> SaveFakturaXlToken(Guid companyId, SaveFakturaXlTokenRequest value) => throw new NotSupportedException();
    Task<FakturaXlConfigurationResponse> DeleteFakturaXlToken(Guid companyId, DeleteFakturaXlTokenRequest value) => throw new NotSupportedException();
    Task<FakturaXlFetchItem[]> FakturaXlFetches(Guid companyId) => throw new NotSupportedException();
    Task<FakturaXlFetchItem> StartFakturaXlFetch(Guid companyId, FakturaXlFetchRequest value) => throw new NotSupportedException();
    Task<FakturaXlPreview> FakturaXlPreview(Guid companyId, Guid fetchId) => throw new NotSupportedException();
    Task<VatImportItem> SaveFakturaXlFetch(Guid companyId, Guid fetchId, string[] agreements) => throw new NotSupportedException();
    Task<FakturaXlKsefInvoice[]> FakturaXlKsef(Guid companyId, int period) => throw new NotSupportedException();
    Task<FakturaXlAddToCostsResponse> AddFakturaXlToCosts(Guid companyId, long ksefId, FakturaXlAddToCostsRequest value) => throw new NotSupportedException();
    Task<ExchangeRateAdministrationResponse> ExchangeRateAdministration() => throw new NotSupportedException();
    Task<ExchangeRateAdministrationResponse> RequestExchangeRateRun() => throw new NotSupportedException();
    Task<ExchangeRateAdministrationResponse> SaveExchangeRateHistoryStart(ExchangeRateHistoryStartRequest value) => throw new NotSupportedException();
    Task<ExchangeRateAdministrationResponse> ResolveExchangeRateConflict(long conflictId, ExchangeRateConflictResolution value) => throw new NotSupportedException();
    Task<ExchangeRateOperationResponse[]> ExchangeRateHistory(int offset) => throw new NotSupportedException();
}

public sealed class ApiException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string? Code { get; init; }
    public ContractorResponse? Current { get; init; }
    // ADR-092 §4.7 B: wpis słownika zapisany przez inną osobę (409 dictionary_conflict).
    public DocumentDictionaryRow? DictionaryCurrent { get; init; }
    public DetailResponse? DetailCurrent { get; init; }
    public string? WarningHash { get; init; }
    public BankAccountValidationResponse? BankValidation { get; init; }
    public FinanceConflictResponse? FinanceCurrent { get; init; }
    public ContractorFieldConflictResponse? FieldConflict { get; init; }
    public Dictionary<string, string[]>? Errors { get; init; }
    // ADR-092: pytania przed zapisem dokumentu — ponów to samo żądanie z Agreement = Token.
    public DocumentConfirmation? Confirmation { get; init; }
    // ADR-090: identyfikator żądania i wzorzec trasy z nagłówków odpowiedzi — do zgłoszenia błędu.
    public string? CorrelationId { get; init; }
    public string? Operation { get; init; }
}

public sealed class VatowiecApiClient : IVatowiecApiClient
{
    private readonly HttpClient http;

    public static Uri ValidateAddress(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
            throw new ArgumentException("Podaj adres HTTPS API, np. https://localhost:7243 (bez ścieżki).");
        return uri;
    }

    public static VatowiecApiClient Connect(string address) => Connect(address, null);

    // ADR-016/047: standardowa walidacja certyfikatu HTTPS; dla adresu z przypiętą kotwicą CA instalacji
    // dodatkowo walidacja względem tej kotwicy (nazwa, terminy, podpisy i EKU zawsze wymagane). Cookie tylko w pamięci.
    public static VatowiecApiClient Connect(string address, SharedContracts.ServerTls.InstallationTrustAnchor? anchor)
    {
        var uri = ValidateAddress(address);
        var handler = new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            UseCookies = true,
            AllowAutoRedirect = false
        };
        if (anchor != null)
        {
            var host = uri.IdnHost;
            handler.ServerCertificateCustomValidationCallback = (request, certificate, chain, errors) =>
                request.RequestUri is { } target && string.Equals(target.IdnHost, host, StringComparison.OrdinalIgnoreCase) && target.Port == uri.Port &&
                SharedContracts.ServerTls.InstallationCertificateValidation.Validate(certificate,
                    chain?.ChainPolicy.ExtraStore.Cast<System.Security.Cryptography.X509Certificates.X509Certificate2>() ?? [],
                    host, errors, anchor) != SharedContracts.ServerTls.InstallationTrustResult.Rejected;
        }
        return new VatowiecApiClient(new HttpClient(handler)
        {
            BaseAddress = uri,
            Timeout = TimeSpan.FromSeconds(20)
        });
    }

    // HttpClient jest własnością adaptera; w testach może wskazywać TestServer.
    public VatowiecApiClient(HttpClient http)
    {
        ValidateAddress(http.BaseAddress?.AbsoluteUri ?? "");
        this.http = http;
    }
    internal static VatowiecApiClient ForPersonal(HttpClient http, PersonalApiConnection endpoint) => new(http, endpoint);
    private VatowiecApiClient(HttpClient http, PersonalApiConnection endpoint)
    {
        if (http.BaseAddress?.AbsoluteUri != endpoint.HttpOrigin) throw new ArgumentException("Niezgodny kanał instalacji Personal.");
        this.http = http;
    }

    public async Task<SessionResponse> Login(string userName, string password)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/login");
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        request.Content = JsonContent.Create(new { userName, password });
        SessionExpiresAtUtc = null;
        var session = await Send<SessionResponse>(request, login: true);
        SessionExpiresAtUtc = session.ExpiresAtUtc;
        return session;
    }

    public Task<CompanyResponse[]> Companies() => Get<CompanyResponse[]>("api/v1/companies");
    public Task<TableViewResponse> TableView(Guid companyId, string tableId) => Get<TableViewResponse>($"api/v1/companies/{companyId}/table-views/{Uri.EscapeDataString(tableId)}");
    public Task<TableViewResponse> SaveTableView(Guid companyId, string tableId, TableViewRequest value, bool installation) =>
        Write<TableViewResponse>($"api/v1/companies/{companyId}/table-views/{Uri.EscapeDataString(tableId)}/" + (installation ? "installation" : "mine"), value, true);
    // ADR-057 krok 4: zapis jednej komórki (PATCH, CSRF).
    public async Task<ContractorFieldWriteResponse> WriteContractorField(Guid companyId, int contractorId, ContractorFieldWriteRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"api/v1/companies/{companyId}/contractors/{contractorId}/fields") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<ContractorFieldWriteResponse>(request);
    }
    public async Task<TableColumnValuesResponse> ContractorColumnValues(Guid companyId, ContractorColumnValuesRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/companies/{companyId}/contractors/column-values") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<TableColumnValuesResponse>(request);
    }
    public Task<TableColumnValuesResponse> RateColumnValues(Guid companyId, string column, string? search, string? code, string? table, DateOnly? from, DateOnly? to, TableFilter[]? filters) =>
        Get<TableColumnValuesResponse>($"api/v1/companies/{companyId}/exchange-rates/column-values?column={Uri.EscapeDataString(column)}" +
            RateQuery(code, table, from, to, filters) + (string.IsNullOrWhiteSpace(search) ? "" : "&search=" + Uri.EscapeDataString(search.Trim())));
    private static string RateQuery(string? code, string? table, DateOnly? from, DateOnly? to, TableFilter[]? filters)
    {
        var query = "";
        if (code != null) query += "&code=" + Uri.EscapeDataString(code);
        if (table != null) query += "&table=" + Uri.EscapeDataString(table);
        if (from != null) query += "&from=" + from.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (to != null) query += "&to=" + to.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (filters is { Length: > 0 }) query += "&filters=" + Uri.EscapeDataString(System.Text.Json.JsonSerializer.Serialize(filters, System.Text.Json.JsonSerializerOptions.Web));
        return query;
    }
    public async Task<ContractorResponse[]> SearchContractors(Guid companyId, ContractorSearchRequest value, CancellationToken ct)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/companies/{companyId}/contractors/search") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<ContractorResponse[]>(request, cancellationToken: ct);
    }
    public Task<TableCountResponse> CountContractors(Guid companyId, ContractorSearchRequest value) => Post<TableCountResponse>($"api/v1/companies/{companyId}/contractors/count", value);
    public Task<UserSummary[]> Users(string search, int offset, bool includeArchived = false) => Get<UserSummary[]>($"api/v1/installation/users?search={Uri.EscapeDataString(search)}&offset={offset}&includeArchived={includeArchived.ToString().ToLowerInvariant()}");
    public Task<UserAdministrationLookups> UserLookups() => Get<UserAdministrationLookups>("api/v1/installation/users/lookups");
    public Task<UserAdministrationDetail> UserDetail(Guid id) => Get<UserAdministrationDetail>($"api/v1/installation/users/{id}");
    public Task<TemporaryPasswordResponse> CreateUser(UserCreateRequest value) => Post<TemporaryPasswordResponse>("api/v1/installation/users", value);
    public Task<TemporaryPasswordResponse> ResetUserPassword(Guid id, UserVersionRequest value) => Post<TemporaryPasswordResponse>($"api/v1/installation/users/{id}/password-reset", value);
    public Task<UserAdministrationDetail> ArchiveUser(Guid id, UserVersionRequest value) => Post<UserAdministrationDetail>($"api/v1/installation/users/{id}/archive", value);
    public Task<TemporaryPasswordResponse> RestoreUser(Guid id, UserVersionRequest value, bool newPerson) => Post<TemporaryPasswordResponse>($"api/v1/installation/users/{id}/" + (newPerson ? "reuse-login" : "restore"), value);
    public Task<UserAdministrationDetail> BlockUser(Guid id, UserBlockRequest value) => Write<UserAdministrationDetail>($"api/v1/installation/users/{id}/state", value, true);
    public Task<UserAdministrationDetail> SaveUserAccess(Guid id, UserAccessRequest value) => Write<UserAdministrationDetail>($"api/v1/installation/users/{id}/access", value, true);
    public Task<UserAdministrationDetail> SaveAdministratorRole(Guid id, AdministratorRoleRequest value) => Write<UserAdministrationDetail>($"api/v1/installation/users/{id}/administrator-role", value, true);
    public Task<PasswordPolicyResponse> PasswordPolicy() => Get<PasswordPolicyResponse>("api/v1/installation/security/password-policy");
    public Task<PasswordPolicyResponse> SavePasswordPolicy(PasswordPolicyRequest value) => Write<PasswordPolicyResponse>("api/v1/installation/security/password-policy", value, true);
    public Task<PasswordPolicyHistory[]> PasswordPolicyHistory(int offset) => Get<PasswordPolicyHistory[]>($"api/v1/installation/security/password-policy/history?offset={offset}");
    public Task<UserAdministrationHistory[]> UserHistory(Guid? id, int offset) => Get<UserAdministrationHistory[]>($"api/v1/installation/users/history?offset={offset}" + (id == null ? "" : $"&userId={id}"));
    public async Task ChangeOwnPassword(OwnPasswordRequest value) => await Post<System.Text.Json.JsonElement>("api/v1/auth/password", value);
    public Task<GusConfigurationResponse> GusConfiguration() => Get<GusConfigurationResponse>("api/v1/installation/integrations/gus");
    public Task<CompanyOperationResponse[]> CompanyOperations(int offset) => Get<CompanyOperationResponse[]>($"api/v1/installation/company-operations?offset={offset}");
    public Task<ServerProfileResponse[]> ServerProfiles() => Get<ServerProfileResponse[]>("api/v1/installation/company-operations/server-profiles");
    public Task<CompanyOperationResponse> ProvisionCompany(ProvisionCompanyRequest value) => Post<CompanyOperationResponse>("api/v1/installation/company-operations/provision", value);
    public Task<CompanyOperationResponse> RetryCompanyOperation(Guid operationId, CompanyOperationRetryRequest value) =>
        Post<CompanyOperationResponse>($"api/v1/installation/company-operations/{operationId}/retry", value);
    public Task<CompanyBackupStatusResponse> CompanyBackups(Guid companyId) => Get<CompanyBackupStatusResponse>($"api/v1/companies/{companyId}/backups");
    public Task<CompanyOperationResponse> RequestCompanyBackup(Guid companyId, CompanyBackupRequest value) =>
        Post<CompanyOperationResponse>($"api/v1/companies/{companyId}/backups", value);
    public Task<CompanyBackupStatusResponse> SaveBackupSchedule(Guid companyId, CompanyBackupScheduleRequest value) =>
        Write<CompanyBackupStatusResponse>($"api/v1/companies/{companyId}/backups/schedule", value, true);
    public Task<CompanyBackupStatusResponse> SnoozeBackupReminder(Guid companyId) =>
        Post<CompanyBackupStatusResponse>($"api/v1/companies/{companyId}/backups/reminder/snooze", new { });
    public Task<BackupPolicyResponse> BackupPolicy() => Get<BackupPolicyResponse>("api/v1/installation/backup-policy");
    public Task<BackupPolicyResponse> SaveBackupPolicy(BackupPolicyRequest value) => Write<BackupPolicyResponse>("api/v1/installation/backup-policy", value, true);
    public Task<SharedContracts.ServerTls.ServerTlsResponse> ServerCertificate() => Get<SharedContracts.ServerTls.ServerTlsResponse>("api/v1/installation/server-certificate");
    public Task<SharedContracts.ServerTls.ServerTlsResponse> SaveServerCertificate(SharedContracts.ServerTls.ServerTlsRequest value) =>
        Write<SharedContracts.ServerTls.ServerTlsResponse>("api/v1/installation/server-certificate", value, true);
    public Task<SharedContracts.ServerTls.ServerTlsResponse> RequestCaReplacement(SharedContracts.ServerTls.ServerTlsCaReplacementRequest value) =>
        Post<SharedContracts.ServerTls.ServerTlsResponse>("api/v1/installation/server-certificate/ca-replacement", value);
    public Task<SharedContracts.ServerTls.ConnectionFileContent> ServerConnectionFile() =>
        Get<SharedContracts.ServerTls.ConnectionFileContent>("api/v1/installation/server-certificate/connection-file");
    // ADR-048: Ustawienia instalacji → Kursy NBP.
    public Task<DocumentLookups> DocumentLookups(Guid companyId) => Get<DocumentLookups>($"api/v1/companies/{companyId}/document-lookups");
    public Task<DocumentListItem[]> SearchDocuments(Guid companyId, DocumentSearchRequest value) => Post<DocumentListItem[]>($"api/v1/companies/{companyId}/documents/search", value);
    public Task<TableCountResponse> CountDocuments(Guid companyId, DocumentSearchRequest value) => Post<TableCountResponse>($"api/v1/companies/{companyId}/documents/count", value);
    public Task<DocumentPartyView[]> DocumentPartyViews(Guid companyId, DocumentPartyViewsRequest value) => Post<DocumentPartyView[]>($"api/v1/companies/{companyId}/documents/party-views", value);
    public Task<TableColumnValuesResponse> DocumentColumnValues(Guid companyId, DocumentColumnValuesRequest value) => Post<TableColumnValuesResponse>($"api/v1/companies/{companyId}/documents/column-values", value);
    public Task<DocumentResponse> Document(Guid companyId, int documentId) => Get<DocumentResponse>($"api/v1/companies/{companyId}/documents/{documentId}");
    public Task<DocumentResponse> SaveDocument(Guid companyId, int? documentId, DocumentWriteRequest value) =>
        Write<DocumentResponse>($"api/v1/companies/{companyId}/documents" + (documentId is { } id ? $"/{id}" : ""), value, documentId.HasValue);
    public Task<DocumentMonthCount[]> KsefInvoiceMonths(Guid companyId, KsefInvoiceSearchRequest value) => Post<DocumentMonthCount[]>($"api/v1/companies/{companyId}/ksef/invoices/months", value);
    public Task<DocumentMonthCount[]> VatPendingMonths(Guid companyId, VatPendingRequest value) => Post<DocumentMonthCount[]>($"api/v1/companies/{companyId}/vat-register/pending/months", value);
    public Task<DocumentMonthCount[]> KpirPendingMonths(Guid companyId, int from, int to) => Get<DocumentMonthCount[]>($"api/v1/companies/{companyId}/kpir/{from}/pending/months?to={to}");
    public Task<DocumentMonthCount[]> RevenuePendingMonths(Guid companyId, int from, int to) => Get<DocumentMonthCount[]>($"api/v1/companies/{companyId}/revenue-entries/{from}/pending/months?to={to}");
    public Task<DocumentListItem> DocumentRow(Guid companyId, int documentId) => Get<DocumentListItem>($"api/v1/companies/{companyId}/documents/{documentId}/row");
    public Task<DocumentMonthCount[]> DocumentMonths(Guid companyId, DocumentMonthsRequest value) => Post<DocumentMonthCount[]>($"api/v1/companies/{companyId}/documents/months", value);
    public Task<DocumentCatalogLine[]> DocumentCatalog(Guid companyId, DocumentCatalogRequest value) => Post<DocumentCatalogLine[]>($"api/v1/companies/{companyId}/documents/catalog", value);
    public Task<ProductDefaults> DocumentProduct(Guid companyId, int productId) => Get<ProductDefaults>($"api/v1/companies/{companyId}/documents/products/{productId}");
    public Task<DocumentBatchResult[]> BatchDocuments(Guid companyId, DocumentBatchRequest value) => Post<DocumentBatchResult[]>($"api/v1/companies/{companyId}/documents/fields/batch", value);
    public async Task<DocumentFieldsResponse> PatchDocument(Guid companyId, int documentId, DocumentFieldsRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"api/v1/companies/{companyId}/documents/{documentId}/fields") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<DocumentFieldsResponse>(request);
    }
    public Task<DocumentSeriesGaps[]> NumberingGaps(Guid companyId, int seriesId) => Get<DocumentSeriesGaps[]>($"api/v1/companies/{companyId}/numbering-series/{seriesId}/gaps");
    public Task<DocumentRemovalResult[]> RemoveDocuments(Guid companyId, DocumentRemovalRequest value) => Post<DocumentRemovalResult[]>($"api/v1/companies/{companyId}/documents/removal", value);
    public async Task DeleteDocument(Guid companyId, int documentId, string rowVersion, DocumentAgreement? agreement = null, bool ask = false)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/companies/{companyId}/documents/{documentId}?rowVersion={Uri.EscapeDataString(rowVersion)}" + (ask ? "&ask=true" : "") +
            (agreement is null ? "" : $"&agreement={Uri.EscapeDataString(agreement.Token)}&renumber={Uri.EscapeDataString(string.Join(',', agreement.Renumber))}"));
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task<DocumentDictionaryDefinition[]> DocumentDictionaryDefinitions(Guid companyId) => Get<DocumentDictionaryDefinition[]>($"api/v1/companies/{companyId}/document-dictionaries");
    public Task<DocumentDictionaryRow[]> SearchDocumentDictionary(Guid companyId, string name, DocumentDictionarySearchRequest value) =>
        Post<DocumentDictionaryRow[]>($"api/v1/companies/{companyId}/document-dictionaries/{Uri.EscapeDataString(name)}/search", value);
    public Task<TableCountResponse> CountDocumentDictionary(Guid companyId, string name, DocumentDictionarySearchRequest value) =>
        Post<TableCountResponse>($"api/v1/companies/{companyId}/document-dictionaries/{Uri.EscapeDataString(name)}/count", value);
    public Task<TableColumnValuesResponse> DocumentDictionaryColumnValues(Guid companyId, string name, DocumentDictionaryColumnValuesRequest value) =>
        Post<TableColumnValuesResponse>($"api/v1/companies/{companyId}/document-dictionaries/{Uri.EscapeDataString(name)}/column-values", value);
    public Task<DocumentDictionaryRow[]> DocumentDictionaryRows(Guid companyId, string name, string? text = null, int offset = 0, int limit = 1000) =>
        Get<DocumentDictionaryRow[]>($"api/v1/companies/{companyId}/document-dictionaries/{Uri.EscapeDataString(name)}?offset={offset}&limit={limit}" +
            (string.IsNullOrWhiteSpace(text) ? "" : "&text=" + Uri.EscapeDataString(text.Trim())));
    public Task<DocumentDictionaryRow> SaveDocumentDictionaryRow(Guid companyId, string name, int? id, DocumentDictionaryWriteRequest value) =>
        Write<DocumentDictionaryRow>($"api/v1/companies/{companyId}/document-dictionaries/{Uri.EscapeDataString(name)}" + (id is { } x ? $"/{x}" : ""), value, id.HasValue);
    public Task<DocumentDictionaryRow> DeleteDocumentDictionaryRow(Guid companyId, string name, int id, string rowVersion, string? agreement = null) =>
        Remove<DocumentDictionaryRow>($"api/v1/companies/{companyId}/document-dictionaries/{Uri.EscapeDataString(name)}/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}" +
            (agreement is null ? "" : $"&agreement={Uri.EscapeDataString(agreement)}"));
    public Task<VatImportItem[]> VatImports(Guid companyId) => Get<VatImportItem[]>($"api/v1/companies/{companyId}/vat-register/imports");
    public Task<VatImportPreview> PreviewVatImport(Guid companyId, VatImportRequest value) => Write<VatImportPreview>($"api/v1/companies/{companyId}/vat-register/imports/preview", value, false);
    public Task<VatImportItem> ImportVatRegister(Guid companyId, VatImportRequest value) => Write<VatImportItem>($"api/v1/companies/{companyId}/vat-register/imports", value, false);
    public Task<VatImportItem> ResumeVatImportGus(Guid companyId, int importId) => Write<VatImportItem>($"api/v1/companies/{companyId}/vat-register/imports/{importId}/gus", new { }, false);
    public Task<VatRegisterEntryItem[]> DocumentVatRegister(Guid companyId, int documentId) => Get<VatRegisterEntryItem[]>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register");
    public Task<VatDocumentRegister> VatEntryState(Guid companyId, int documentId) =>
        Get<VatDocumentRegister>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register/state");
    public Task<VatEntryProposal> VatEntryPropose(Guid companyId, int documentId, VatEntryProposalRequest value) =>
        Post<VatEntryProposal>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register/proposal", value);
    public Task<VatEntryProposal> VatBadDebtPropose(Guid companyId, int documentId, VatBadDebtRequest value) =>
        Post<VatEntryProposal>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register/bad-debt/proposal", value);
    public Task<VatDocumentRegister> VatEntrySave(Guid companyId, int documentId, VatEntrySaveRequest value) =>
        Post<VatDocumentRegister>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register", value);
    public Task<VatDocumentRegister> VatEntryUpdate(Guid companyId, int entryId, VatEntryUpdateRequest value) =>
        Write<VatDocumentRegister>($"api/v1/companies/{companyId}/vat-register/entries/{entryId}", value, true);
    public Task<VatDocumentRegister> VatEntryWithdraw(Guid companyId, int entryId, string rowVersion, string? agreement = null) =>
        Remove<VatDocumentRegister>($"api/v1/companies/{companyId}/vat-register/entries/{entryId}?rowVersion={Uri.EscapeDataString(rowVersion)}" +
            (agreement is null ? "" : $"&agreement={Uri.EscapeDataString(agreement)}"));
    public Task<VatDocumentRegister> VatCoverageReview(Guid companyId, int documentId, string register, VatCoverageRequest value) =>
        Write<VatDocumentRegister>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register/coverage/{register}", value, true);
    public Task<VatDocumentRegister> VatCoverageUnreview(Guid companyId, int documentId, string register, string rowVersion) =>
        Remove<VatDocumentRegister>($"api/v1/companies/{companyId}/documents/{documentId}/vat-register/coverage/{register}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<VatEntryTableItem[]> SearchVatEntries(Guid companyId, VatEntrySearchRequest value) =>
        Post<VatEntryTableItem[]>($"api/v1/companies/{companyId}/vat-register/entries/search", value);
    public Task<VatEntryTotals> VatEntryTotals(Guid companyId, VatEntrySearchRequest value) =>
        Post<VatEntryTotals>($"api/v1/companies/{companyId}/vat-register/entries/totals", value);
    public Task<TableColumnValuesResponse> VatEntryColumnValues(Guid companyId, VatEntryColumnValuesRequest value) =>
        Post<TableColumnValuesResponse>($"api/v1/companies/{companyId}/vat-register/entries/column-values", value);
    public Task<VatPendingDocument[]> VatPending(Guid companyId, VatPendingRequest value) =>
        Post<VatPendingDocument[]>($"api/v1/companies/{companyId}/vat-register/pending", value);
    // ADR-072: tabela wytworzonych deklaracji.
    public Task<DeclarationResponse[]> Declarations(Guid companyId) => Get<DeclarationResponse[]>($"api/v1/companies/{companyId}/declarations");
    public Task<DeclarationResponse> AddDeclaration(Guid companyId, DeclarationAddRequest value) => Post<DeclarationResponse>($"api/v1/companies/{companyId}/declarations", value);
    public async Task<DeclarationResponse> WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"api/v1/companies/{companyId}/declarations/{id}/fields") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<DeclarationResponse>(request);
    }
    public Task<DeclarationResponse> AttachDeclarationUpo(Guid companyId, int id, DeclarationUpoRequest value) =>
        Post<DeclarationResponse>($"api/v1/companies/{companyId}/declarations/{id}/upo", value);
    public async Task DeleteDeclaration(Guid companyId, int id, string rowVersion)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/companies/{companyId}/declarations/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task<DeclarationFileResponse> DeclarationFile(Guid companyId, int id, string kind) =>
        Get<DeclarationFileResponse>($"api/v1/companies/{companyId}/declarations/{id}/files/{Uri.EscapeDataString(kind)}");
    // ADR-076: wysyłka deklaracji do bramki JPK MF.
    public Task<DeclarationSubmissionOptionsResponse> DeclarationSubmissionOptions(Guid companyId, int id) =>
        Get<DeclarationSubmissionOptionsResponse>($"api/v1/companies/{companyId}/declarations/{id}/submission-options");
    public Task<DeclarationSubmissionResponse> CreateDeclarationSubmission(Guid companyId, int id, DeclarationSubmissionRequest value) =>
        Post<DeclarationSubmissionResponse>($"api/v1/companies/{companyId}/declarations/{id}/submissions", value);
    public Task<DeclarationSubmissionFileResponse> DeclarationSubmissionInitUpload(Guid companyId, int submissionId) =>
        Get<DeclarationSubmissionFileResponse>($"api/v1/companies/{companyId}/declaration-submissions/{submissionId}/init-upload");
    public Task<DeclarationSubmissionResponse> SignDeclarationSubmission(Guid companyId, int submissionId, DeclarationSignedRequest value) =>
        Post<DeclarationSubmissionResponse>($"api/v1/companies/{companyId}/declaration-submissions/{submissionId}/signed", value);
    public Task<DeclarationSubmissionResponse> CancelDeclarationSubmission(Guid companyId, int submissionId, DeclarationSubmissionCancelRequest value) =>
        Post<DeclarationSubmissionResponse>($"api/v1/companies/{companyId}/declaration-submissions/{submissionId}/cancel", value);
    public Task<DeclarationSubmissionResponse> AbandonDeclarationSubmission(Guid companyId, int submissionId, DeclarationSubmissionAbandonRequest value) =>
        Post<DeclarationSubmissionResponse>($"api/v1/companies/{companyId}/declaration-submissions/{submissionId}/abandon", value);
    private static string LegacyPath(Guid companyId) => $"api/v1/companies/{companyId}/legacy-import";
    public Task<LegacyBatch[]> LegacyBatches(Guid companyId) => Get<LegacyBatch[]>(LegacyPath(companyId));
    public Task<LegacyScan> LegacyBatchScan(Guid companyId, int batchId) => Get<LegacyScan>($"{LegacyPath(companyId)}/{batchId}/scan");
    public Task<LegacyScan> ScanLegacyPackage(Guid companyId, LegacyPackageRequest value) => Post<LegacyScan>(LegacyPath(companyId) + "/scan", value);
    public Task<LegacyBatch> AcceptLegacyPackage(Guid companyId, LegacyPackageRequest value) => Post<LegacyBatch>(LegacyPath(companyId), value);
    public Task<LegacyMappingView> LegacyMappings(Guid companyId, int batchId) => Get<LegacyMappingView>($"{LegacyPath(companyId)}/{batchId}/mappings");
    public Task<LegacyMappingView> SaveLegacyMappings(Guid companyId, int batchId, LegacyMappingWrite[] values) => Write<LegacyMappingView>($"{LegacyPath(companyId)}/{batchId}/mappings", values, true);
    public Task<LegacyContractorView> LegacyContractors(Guid companyId, int batchId, bool allYears = false) =>
        Get<LegacyContractorView>($"{LegacyPath(companyId)}/{batchId}/contractors" + (allYears ? "?all=true" : ""));
    public Task<LegacyContractorView> DecideLegacyContractors(Guid companyId, int batchId, LegacyContractorDecisions value) => Write<LegacyContractorView>($"{LegacyPath(companyId)}/{batchId}/contractors/decisions", value, true);
    public Task<LegacyContractorMoved> MoveLegacyContractors(Guid companyId, int batchId, LegacyContractorMove value) => Post<LegacyContractorMoved>($"{LegacyPath(companyId)}/{batchId}/contractors", value);
    public Task<LegacyProductView> LegacyProducts(Guid companyId, int batchId) => Get<LegacyProductView>($"{LegacyPath(companyId)}/{batchId}/products");
    public Task<LegacyProductMoved> MoveLegacyProducts(Guid companyId, int batchId, LegacyProductMove value) => Post<LegacyProductMoved>($"{LegacyPath(companyId)}/{batchId}/products", value);
    public Task<LegacyDocumentView> LegacyDocuments(Guid companyId, int batchId) => Get<LegacyDocumentView>($"{LegacyPath(companyId)}/{batchId}/documents");
    public Task<LegacySourceRecord> LegacyDocumentSource(Guid companyId, int batchId, string key) => Get<LegacySourceRecord>($"{LegacyPath(companyId)}/{batchId}/documents/source?key={Uri.EscapeDataString(key)}");
    public Task<LegacyDocumentView> SetLegacyStartYear(Guid companyId, int batchId, LegacyStartYear value) => Write<LegacyDocumentView>($"{LegacyPath(companyId)}/{batchId}/start-year", value, true);
    public Task<LegacyDocumentView> DecideLegacyDocuments(Guid companyId, int batchId, LegacyDocumentDecisions value) => Write<LegacyDocumentView>($"{LegacyPath(companyId)}/{batchId}/documents/decisions", value, true);
    public Task<LegacyDocumentMoved> MoveLegacyDocuments(Guid companyId, int batchId, LegacyDocumentMove value) => Post<LegacyDocumentMoved>($"{LegacyPath(companyId)}/{batchId}/documents", value);
    public Task<LegacyVatCheck> LegacyVatCheck(Guid companyId, int batchId) => Get<LegacyVatCheck>($"{LegacyPath(companyId)}/{batchId}/vat-check");
    public Task<LegacyLedgerView> LegacyLedger(Guid companyId, int batchId) => Get<LegacyLedgerView>($"{LegacyPath(companyId)}/{batchId}/ledger");
    public Task<LegacyLedgerMoved> MoveLegacyLedger(Guid companyId, int batchId, LegacyLedgerMove value) => Post<LegacyLedgerMoved>($"{LegacyPath(companyId)}/{batchId}/ledger", value);
    public Task<LegacyLedgerView> ResolveLegacyLedger(Guid companyId, int batchId, LegacyLedgerResolve value) => Post<LegacyLedgerView>($"{LegacyPath(companyId)}/{batchId}/ledger/resolve", value);
    public Task<LegacyLedgerView> AcceptLegacyTaxForms(Guid companyId, int batchId, LegacyLedgerMove value) => Post<LegacyLedgerView>($"{LegacyPath(companyId)}/{batchId}/ledger/forms", value);
    public Task<LegacyTaxCheck> LegacyTaxCheck(Guid companyId, int batchId) => Get<LegacyTaxCheck>($"{LegacyPath(companyId)}/{batchId}/tax-check");
    public Task<LegacyAssetView> LegacyAssets(Guid companyId, int batchId) => Get<LegacyAssetView>($"{LegacyPath(companyId)}/{batchId}/assets");
    public Task<LegacyAssetMoved> MoveLegacyAssets(Guid companyId, int batchId, LegacyAssetMove value) => Post<LegacyAssetMoved>($"{LegacyPath(companyId)}/{batchId}/assets", value);
    public Task<LegacyAssetView> ResolveLegacyAsset(Guid companyId, int batchId, LegacyAssetResolve value) => Post<LegacyAssetView>($"{LegacyPath(companyId)}/{batchId}/assets/resolve", value);
    public Task<LegacyClosingView> LegacyClosing(Guid companyId, int batchId) => Get<LegacyClosingView>($"{LegacyPath(companyId)}/{batchId}/closing");
    public Task<LegacyClosingView> CloseLegacyMonths(Guid companyId, int batchId, LegacyClosingRequest value) => Post<LegacyClosingView>($"{LegacyPath(companyId)}/{batchId}/closing", value);
    public Task<LegacyClosingView> CompleteLegacyImport(Guid companyId, int batchId, LegacyCompletion value) => Post<LegacyClosingView>($"{LegacyPath(companyId)}/{batchId}/completion", value);
    public Task<LegacyRollbackView> LegacyRollback(Guid companyId) => Get<LegacyRollbackView>($"{LegacyPath(companyId)}/rollback");
    public Task<LegacyRollbackView> RollbackLegacyImport(Guid companyId, LegacyRollbackRequest value) => Post<LegacyRollbackView>($"{LegacyPath(companyId)}/rollback", value);
    // ADR-075: RAPORTY → „Plik JPK_VAT” — podgląd i wytworzenie pliku na serwerze.
    private static string JpkLedgerPath(Guid companyId) => $"api/v1/companies/{companyId}/jpk-ledgers";
    public Task<JpkLedgerChoice[]> JpkLedgerChoices(Guid companyId) => Get<JpkLedgerChoice[]>(JpkLedgerPath(companyId) + "/choices");
    public Task<JpkLedgerPreview> JpkLedgerPreview(Guid companyId, JpkLedgerRequest value) => Post<JpkLedgerPreview>(JpkLedgerPath(companyId) + "/preview", value);
    public Task<JpkLedgerGenerated> GenerateJpkLedger(Guid companyId, JpkLedgerRequest value) => Post<JpkLedgerGenerated>(JpkLedgerPath(companyId), value);
    public Task<JpkCounterpartyFillResult> FillJpkCounterparties(Guid companyId, JpkCounterpartyFillRequest value) =>
        Post<JpkCounterpartyFillResult>(JpkLedgerPath(companyId) + "/counterparties", value);
    public Task<string> JpkLedgerPrint(Guid companyId, JpkLedgerRequest value) => PostText(JpkLedgerPath(companyId) + "/print", value);
    public Task<EuSummaryPreviewResponse> EuSummaryPreview(Guid companyId, EuSummaryRequest value) => Post<EuSummaryPreviewResponse>($"api/v1/companies/{companyId}/eu-summary/preview", value);
    public Task<EuSummaryGenerateResponse> GenerateEuSummary(Guid companyId, EuSummaryRequest value) => Post<EuSummaryGenerateResponse>($"api/v1/companies/{companyId}/eu-summary", value);
    public Task<TaxReturnResponse> TaxReturnPreview(Guid companyId, TaxReturnRequest value) => Post<TaxReturnResponse>($"api/v1/companies/{companyId}/tax-returns/preview", value);
    public Task<TaxReturnGenerateResponse> GenerateTaxReturn(Guid companyId, TaxReturnRequest value) => Post<TaxReturnGenerateResponse>($"api/v1/companies/{companyId}/tax-returns", value);
    public Task<VatYearResponse> VatYear(Guid companyId, int year) => Get<VatYearResponse>($"api/v1/companies/{companyId}/vat-year/{year}");
    public Task<LedgerVatResponse> LedgerVat(Guid companyId, int period) => Get<LedgerVatResponse>($"api/v1/companies/{companyId}/ledger-vat/{period}");
    public Task<DocumentMonthCount[]> LedgerVatMonths(Guid companyId, int from, int to) => Get<DocumentMonthCount[]>($"api/v1/companies/{companyId}/ledger-vat/{from}/months?to={to}");
    public Task<TaxCalendarResponse> TaxCalendar(Guid companyId, DateOnly from, DateOnly to) =>
        Get<TaxCalendarResponse>($"api/v1/companies/{companyId}/tax-calendar?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
    private const string SmsPath = "api/v1/installation/integrations/sms";
    public Task<SmsInstallationResponse> SmsInstallation() => Get<SmsInstallationResponse>(SmsPath);
    public Task<SmsInstallationResponse> SaveSmsInstallation(SaveSmsInstallationRequest value) => Write<SmsInstallationResponse>(SmsPath, value, true);
    public async Task<SmsInstallationResponse> DeleteSmsKey(DeleteSmsKeyRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, SmsPath) { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<SmsInstallationResponse>(request);
    }
    public Task<SmsGatewayStatus> CheckSmsGateway() => Write<SmsGatewayStatus>(SmsPath + "/check", new { }, false);
    public Task<SmsGatewayStatus> SmsGatewayState() => Get<SmsGatewayStatus>(SmsPath + "/state");
    public Task<SmsCompanyResponse> SmsCompany(Guid companyId) => Get<SmsCompanyResponse>($"api/v1/companies/{companyId}/integrations/sms");
    public Task<SmsCompanyResponse> SaveSmsCompany(Guid companyId, SaveSmsCompanyRequest value) => Write<SmsCompanyResponse>($"api/v1/companies/{companyId}/integrations/sms", value, true);
    public Task<SmsTemplateTest> TestSmsTemplate(Guid companyId, SmsTemplateTestRequest value) => Write<SmsTemplateTest>($"api/v1/companies/{companyId}/integrations/sms/template-test", value, false);
    public Task<TaxSmsPreview> PreviewTaxSms(Guid companyId, TaxSmsPreviewRequest value) => Write<TaxSmsPreview>($"api/v1/companies/{companyId}/tax-calendar/sms/preview", value, false);
    public Task<TaxSmsItem[]> SendTaxSms(Guid companyId, TaxSmsRequest value) => Write<TaxSmsItem[]>($"api/v1/companies/{companyId}/tax-calendar/sms", value, false);
    public Task<TaxSmsItem[]> CancelTaxSms(Guid companyId, int id) => Write<TaxSmsItem[]>($"api/v1/companies/{companyId}/tax-calendar/sms/{id}/cancel", new { }, false);
    public Task<TaxSmsItem[]> TaxSmsStates(Guid companyId, int[] ids) => Get<TaxSmsItem[]>($"api/v1/companies/{companyId}/tax-calendar/sms/state?ids={string.Join(',', ids)}");
    public async Task MarkTaxDeadline(Guid companyId, TaxDeadlineMarkRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/companies/{companyId}/tax-calendar/marks") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task SaveTaxReturnField(Guid companyId, TaxReturnFieldRequest value) => PostOnly($"api/v1/companies/{companyId}/tax-returns/fields", value);
    public Task DecideEuSummary(Guid companyId, EuSummaryDecisionRequest value) => PostOnly($"api/v1/companies/{companyId}/eu-summary/decisions", value);
    // Zapis bez treści odpowiedzi (204).
    private async Task PostOnly<T>(string path, T value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task<JpkVatPreviewResponse> JpkVatPreview(Guid companyId, JpkVatFileRequest value) => Post<JpkVatPreviewResponse>($"api/v1/companies/{companyId}/jpk-vat/preview", value);
    public Task<JpkVatGenerateResponse> GenerateJpkVat(Guid companyId, JpkVatFileRequest value) => Post<JpkVatGenerateResponse>($"api/v1/companies/{companyId}/jpk-vat", value);
    public Task<VatBadDebtCandidate[]> VatBadDebtCandidates(Guid companyId, VatPendingRequest value) =>
        Post<VatBadDebtCandidate[]>($"api/v1/companies/{companyId}/vat-register/bad-debt/candidates", value);
    private async Task<T> Remove<T>(string path)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<T>(request);
    }
    public Task<VatImportProblem[]> VatImportProblems(Guid companyId, int importId) => Get<VatImportProblem[]>($"api/v1/companies/{companyId}/vat-register/imports/{importId}/problems");
    public async Task ChooseVatImportGus(Guid companyId, int importId, int contractorId, string regon)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/companies/{companyId}/vat-register/imports/{importId}/contractors/{contractorId}/gus-choice")
        { Content = JsonContent.Create(new VatImportChoiceRequest(regon)) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task<KsefSettingsResponse> KsefSettings(Guid companyId) => Get<KsefSettingsResponse>($"api/v1/companies/{companyId}/integrations/ksef");
    public Task<KsefSettingsResponse> SaveKsefSettings(Guid companyId, SaveKsefSettingsRequest value) =>
        Write<KsefSettingsResponse>($"api/v1/companies/{companyId}/integrations/ksef", value, true);
    public Task<KsefSettingsResponse> SaveKsefCertificate(Guid companyId, SaveKsefCertificateRequest value) =>
        Write<KsefSettingsResponse>($"api/v1/companies/{companyId}/integrations/ksef/certificate", value, true);
    public Task<KsefSettingsResponse> DeleteKsefCertificate(Guid companyId, DeleteKsefTokenRequest value) => DeleteKsefLogin(companyId, "certificate", value);
    public Task<KsefSettingsResponse> DeleteKsefToken(Guid companyId, DeleteKsefTokenRequest value) => DeleteKsefLogin(companyId, "token", value);
    private async Task<KsefSettingsResponse> DeleteKsefLogin(Guid companyId, string kind, DeleteKsefTokenRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/companies/{companyId}/integrations/ksef/{kind}") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<KsefSettingsResponse>(request);
    }
    public Task<KsefSendPreview> PreviewKsefSubmissions(Guid companyId, int[] documentIds) => Write<KsefSendPreview>($"api/v1/companies/{companyId}/ksef/submissions/preview", documentIds, false);
    public Task<KsefSendPreview> CreateKsefSubmissions(Guid companyId, KsefSendRequest value) => Write<KsefSendPreview>($"api/v1/companies/{companyId}/ksef/submissions", value, false);
    public Task<KsefSubmissionItem[]> KsefSubmissionStates(Guid companyId, int[] documentIds) =>
        Get<KsefSubmissionItem[]>($"api/v1/companies/{companyId}/ksef/submissions/state?ids={string.Join(',', documentIds)}");
    public Task<KsefSubmissionItem> CloseKsefSubmission(Guid companyId, int submissionId, KsefCloseSubmissionRequest value) =>
        Write<KsefSubmissionItem>($"api/v1/companies/{companyId}/ksef/submissions/{submissionId}/close", value, false);
    public Task<byte[]> KsefSubmissionUpo(Guid companyId, int submissionId) => GetBytes($"api/v1/companies/{companyId}/ksef/submissions/{submissionId}/upo");
    public Task<KsefDownloadItem[]> KsefDownloads(Guid companyId) => Get<KsefDownloadItem[]>($"api/v1/companies/{companyId}/ksef/downloads");
    public Task<KsefDownloadItem> RequestKsefDownload(Guid companyId) => Write<KsefDownloadItem>($"api/v1/companies/{companyId}/ksef/downloads", new { }, false);
    public Task<KsefInvoiceItem[]> SearchKsefInvoices(Guid companyId, KsefInvoiceSearchRequest value) => Post<KsefInvoiceItem[]>($"api/v1/companies/{companyId}/ksef/invoices/search", value);
    public Task<TableCountResponse> CountKsefInvoices(Guid companyId, KsefInvoiceSearchRequest value) => Post<TableCountResponse>($"api/v1/companies/{companyId}/ksef/invoices/count", value);
    public Task<TableColumnValuesResponse> KsefColumnValues(Guid companyId, KsefColumnValuesRequest value) => Post<TableColumnValuesResponse>($"api/v1/companies/{companyId}/ksef/invoices/column-values", value);
    public Task<byte[]> KsefInvoiceXml(Guid companyId, int invoiceId) => GetBytes($"api/v1/companies/{companyId}/ksef/invoices/{invoiceId}/xml");
    public Task<byte[]> KsefInvoicePdf(Guid companyId, int invoiceId) => GetBytes($"api/v1/companies/{companyId}/ksef/invoices/{invoiceId}/pdf");
    // ADR-065: wizualizacja PDF dokumentu; źródło (oryginał z KSeF albo dane dokumentu) w nagłówku odpowiedzi.
    public Task<DocumentPdfCheck> DocumentPdfCheck(Guid companyId, int documentId) => Get<DocumentPdfCheck>($"api/v1/companies/{companyId}/documents/{documentId}/pdf-check");
    public async Task<DocumentPdfFile> DocumentPdf(Guid companyId, int documentId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/companies/{companyId}/documents/{documentId}/pdf");
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
        var source = response.Headers.TryGetValues(DocumentPdfSources.Header, out var values) ? values.FirstOrDefault() : null;
        return new(await response.Content.ReadAsByteArrayAsync(), source ?? DocumentPdfSources.Document);
    }
    public Task<IncomeTaxUnpaidCandidate[]> IncomeTaxUnpaid(Guid companyId, int year, int contactId) =>
        Get<IncomeTaxUnpaidCandidate[]>($"api/v1/companies/{companyId}/income-tax/{year}/unpaid?contactId={contactId}");
    public async Task<string> IncomeTaxPrint(Guid companyId, int year, int contactId, bool? yearEndInventory) =>
        Encoding.UTF8.GetString(await GetBytes($"api/v1/companies/{companyId}/income-tax/{year}/print?contactId={contactId}"
            + (yearEndInventory is { } choice ? $"&yearEndInventory={(choice ? "true" : "false")}" : "")));
    public async Task<string> KpirPrint(Guid companyId, int from, int to) =>
        Encoding.UTF8.GetString(await GetBytes($"api/v1/companies/{companyId}/kpir/print?from={from}&to={to}"));
    public Task<string> KpirInventoryPrint(Guid companyId, KpirInventoryDraft draft) => PostText($"api/v1/companies/{companyId}/kpir/inventories/print", draft);
    public Task<string> VatRegisterPrint(Guid companyId, VatEntrySearchRequest value) => PostText($"api/v1/companies/{companyId}/vat-register/entries/print", value);
    public async Task<string> VatRecordsPrint(Guid companyId, int from, int to) =>
        Encoding.UTF8.GetString(await GetBytes($"api/v1/companies/{companyId}/vat-register/print?from={from}&to={to}"));
    public Task<PrintTemplateSummary[]> PrintTemplates() => Get<PrintTemplateSummary[]>("api/v1/installation/print-templates");
    public Task<PrintTemplateResponse> PrintTemplate(string code) => Get<PrintTemplateResponse>($"api/v1/installation/print-templates/{Uri.EscapeDataString(code)}");
    public Task<PrintTemplateResponse> SavePrintTemplate(string code, PrintTemplateWriteRequest value) =>
        Write<PrintTemplateResponse>($"api/v1/installation/print-templates/{Uri.EscapeDataString(code)}", value, true);
    public Task<PrintTemplateResponse> ResetPrintTemplate(string code, string rowVersion) =>
        Remove<PrintTemplateResponse>($"api/v1/installation/print-templates/{Uri.EscapeDataString(code)}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<PrintFooterSetting> PrintFooter() => Get<PrintFooterSetting>("api/v1/installation/print-templates/footer");
    public Task<PrintFooterSetting> SavePrintFooter(PrintFooterSetting value) => Write<PrintFooterSetting>("api/v1/installation/print-templates/footer", value, true);
    public Task<string> PreviewPrintTemplate(string code, string content) =>
        PostText($"api/v1/installation/print-templates/{Uri.EscapeDataString(code)}/preview", new PrintTemplatePreviewRequest(content));
    private static string AssetsPath(Guid companyId) => $"api/v1/companies/{companyId}/assets";
    public Task<AssetListItem[]> Assets(Guid companyId) => Get<AssetListItem[]>(AssetsPath(companyId) + "/");
    public Task<AssetDetails> Asset(Guid companyId, int id) => Get<AssetDetails>($"{AssetsPath(companyId)}/{id}");
    public Task<AssetDraft> NewAsset(Guid companyId, int? documentId = null, int? lineId = null) =>
        Get<AssetDraft>(AssetsPath(companyId) + "/new" + (documentId is { } document ? $"?documentId={document}" + (lineId is { } line ? $"&lineId={line}" : "") : ""));
    public Task<AssetPreview> PreviewAsset(Guid companyId, AssetPreviewRequest value) => Post<AssetPreview>(AssetsPath(companyId) + "/preview", value);
    public Task<AssetDetails> SaveAsset(Guid companyId, int? id, AssetWriteRequest value) => Write<AssetDetails>(AssetsPath(companyId) + "/" + id, value, id.HasValue);
    public async Task<AssetListItem> SaveAssetField(Guid companyId, int id, AssetFieldRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"{AssetsPath(companyId)}/{id}/fields") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<AssetListItem>(request);
    }
    public Task DeleteAsset(Guid companyId, int id, string rowVersion) => Remove<AssetDeleted>($"{AssetsPath(companyId)}/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<AssetDetails> AddAssetEvent(Guid companyId, int id, AssetEventRequest value) => Post<AssetDetails>($"{AssetsPath(companyId)}/{id}/events", value);
    public Task<AssetDetails> ReverseAssetEvent(Guid companyId, int id, int eventId, AssetReversalRequest value) =>
        Post<AssetDetails>($"{AssetsPath(companyId)}/{id}/events/{eventId}/reverse", value);
    public Task<AssetProposal> AssetProposal(Guid companyId, int period) => Get<AssetProposal>($"{AssetsPath(companyId)}/proposal?period={period}");
    public Task<AssetStatementItem[]> AssetStatements(Guid companyId, int? year = null) => Get<AssetStatementItem[]>(AssetsPath(companyId) + "/statements" + (year is { } x ? $"?year={x}" : ""));
    public Task<AssetStatementItem> ApproveAssetStatement(Guid companyId, AssetStatementRequest value) => Post<AssetStatementItem>(AssetsPath(companyId) + "/statements", value);
    public Task<AssetStatementItem> CorrectAsset(Guid companyId, AssetCorrectionRequest value) => Post<AssetStatementItem>(AssetsPath(companyId) + "/statements/corrections", value);
    public Task WithdrawAssetStatement(Guid companyId, int id, string rowVersion) => Remove<AssetDeleted>($"{AssetsPath(companyId)}/statements/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public async Task<string> AssetPrint(Guid companyId, string query) => Encoding.UTF8.GetString(await GetBytes($"{AssetsPath(companyId)}/print/{query}"));
    private const string JpkDefinitionsPath = "api/v1/installation/jpk-definitions";
    public Task<JpkDefinitionsResponse> JpkDefinitions() => Get<JpkDefinitionsResponse>(JpkDefinitionsPath);
    public Task<JpkDefinitionDetails> JpkDefinition(int id) => Get<JpkDefinitionDetails>($"{JpkDefinitionsPath}/{id}");
    public Task<JpkDefinitionDetails> BuiltInJpkDefinition(string code) => Get<JpkDefinitionDetails>($"{JpkDefinitionsPath}/built-in?code={Uri.EscapeDataString(code)}");
    public Task<JpkDefinitionDetails> CreateJpkDefinition(JpkDefinitionCreateRequest value) => Post<JpkDefinitionDetails>(JpkDefinitionsPath, value);
    public Task<JpkDefinitionDetails> ImportJpkDefinition(JpkDefinitionImportRequest value) => Post<JpkDefinitionDetails>(JpkDefinitionsPath + "/import", value);
    public Task<JpkDefinitionFile> ExportJpkDefinition(int id) => Get<JpkDefinitionFile>($"{JpkDefinitionsPath}/{id}/export");
    public Task<JpkDefinitionDetails> SaveJpkDefinition(int id, JpkDefinitionWriteRequest value) => Write<JpkDefinitionDetails>($"{JpkDefinitionsPath}/{id}", value, true);
    public Task<JpkDefinitionDetails> ApproveJpkDefinition(int id, JpkDefinitionVersionRequest value) => Post<JpkDefinitionDetails>($"{JpkDefinitionsPath}/{id}/approve", value);
    public Task DeleteJpkDefinition(int id, string rowVersion) => Remove<IncomeTaxDeleted>($"{JpkDefinitionsPath}/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<JpkDefinitionTrial> TryJpkDefinition(int id, JpkDefinitionTrialRequest value) => Post<JpkDefinitionTrial>($"{JpkDefinitionsPath}/{id}/trial", value);
    private const string OwnFieldDefinitionsPath = "api/v1/installation/own-fields"; // ADR-089 §12
    public Task<OwnFieldItem[]> OwnFieldDefinitions() => Get<OwnFieldItem[]>(OwnFieldDefinitionsPath);
    public Task<OwnFieldItem> CreateOwnField(OwnFieldWriteRequest value) => Post<OwnFieldItem>(OwnFieldDefinitionsPath, value);
    public Task<OwnFieldItem> SaveOwnField(int id, OwnFieldWriteRequest value) => Write<OwnFieldItem>($"{OwnFieldDefinitionsPath}/{id}", value, true);
    private const string TaxRulesPath = "api/v1/installation/tax-rules";
    public Task<TaxRuleSetSummary[]> TaxRuleSets() => Get<TaxRuleSetSummary[]>(TaxRulesPath);
    public Task<TaxRuleSetDetails> TaxRuleSet(int id) => Get<TaxRuleSetDetails>($"{TaxRulesPath}/{id}");
    public Task<TaxRuleSetDetails> BuiltInTaxRuleSet(string form, string version) =>
        Get<TaxRuleSetDetails>($"{TaxRulesPath}/built-in?form={Uri.EscapeDataString(form)}&version={Uri.EscapeDataString(version)}");
    public Task<TaxRuleSetDetails> CopyTaxRuleSet(TaxRuleCopyRequest value) => Post<TaxRuleSetDetails>(TaxRulesPath, value);
    public Task<TaxRuleSetDetails> SaveTaxRuleSet(int id, TaxRuleWriteRequest value) => Write<TaxRuleSetDetails>($"{TaxRulesPath}/{id}", value, true);
    public Task<TaxRuleSetDetails> ApproveTaxRuleSet(int id, TaxRuleVersionRequest value) => Post<TaxRuleSetDetails>($"{TaxRulesPath}/{id}/approve", value);
    public Task DeleteTaxRuleSet(int id, string rowVersion) => Remove<IncomeTaxDeleted>($"{TaxRulesPath}/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<TaxRuleTrialResponse> TryTaxRuleSet(int id, TaxRuleTrialRequest value) => Post<TaxRuleTrialResponse>($"{TaxRulesPath}/{id}/trial", value);
    private async Task<string> PostText(string path, object value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
    }
    private async Task<byte[]> GetBytes(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
        return await response.Content.ReadAsByteArrayAsync();
    }
    public Task<KsefPending> KsefPending(Guid companyId) => Get<KsefPending>($"api/v1/companies/{companyId}/ksef/pending");
    public Task<KsefLinkResult> PreviewKsefLinks(Guid companyId) => Write<KsefLinkResult>($"api/v1/companies/{companyId}/ksef/documents/links/preview", new { }, false);
    public Task<KsefLinkResult> LinkKsefDocuments(Guid companyId, KsefLinkRequest value) => Write<KsefLinkResult>($"api/v1/companies/{companyId}/ksef/documents/links", value, false);
    public Task<KsefDocumentsPreview> PreviewKsefDocuments(Guid companyId, KsefDocumentsRequest value) =>
        Write<KsefDocumentsPreview>($"api/v1/companies/{companyId}/ksef/documents/preview", value, false);
    public Task<KsefDocumentsResult> AddKsefDocuments(Guid companyId, KsefDocumentsRequest value) =>
        Write<KsefDocumentsResult>($"api/v1/companies/{companyId}/ksef/documents", value, false);
    public Task<FakturaXlConfigurationResponse> FakturaXlConfiguration(Guid companyId) => Get<FakturaXlConfigurationResponse>($"api/v1/companies/{companyId}/integrations/fakturaxl");
    public Task<FakturaXlConfigurationResponse> SaveFakturaXlToken(Guid companyId, SaveFakturaXlTokenRequest value) => FakturaXlTokenWrite(companyId, value, HttpMethod.Put);
    public Task<FakturaXlConfigurationResponse> DeleteFakturaXlToken(Guid companyId, DeleteFakturaXlTokenRequest value) => FakturaXlTokenWrite(companyId, value, HttpMethod.Delete);
    private async Task<FakturaXlConfigurationResponse> FakturaXlTokenWrite(Guid companyId, object value, HttpMethod method)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(method, $"api/v1/companies/{companyId}/integrations/fakturaxl") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<FakturaXlConfigurationResponse>(request);
    }
    public Task<FakturaXlFetchItem[]> FakturaXlFetches(Guid companyId) => Get<FakturaXlFetchItem[]>($"api/v1/companies/{companyId}/fakturaxl/fetches");
    public Task<FakturaXlFetchItem> StartFakturaXlFetch(Guid companyId, FakturaXlFetchRequest value) => Write<FakturaXlFetchItem>($"api/v1/companies/{companyId}/fakturaxl/fetches", value, false);
    public Task<FakturaXlPreview> FakturaXlPreview(Guid companyId, Guid fetchId) => Get<FakturaXlPreview>($"api/v1/companies/{companyId}/fakturaxl/fetches/{fetchId}/preview");
    public Task<VatImportItem> SaveFakturaXlFetch(Guid companyId, Guid fetchId, string[] agreements) =>
        Write<VatImportItem>($"api/v1/companies/{companyId}/fakturaxl/fetches/{fetchId}/save", new FakturaXlSaveRequest(agreements), false);
    public Task<FakturaXlKsefInvoice[]> FakturaXlKsef(Guid companyId, int period) => Get<FakturaXlKsefInvoice[]>($"api/v1/companies/{companyId}/fakturaxl/ksef?period={period}");
    public Task<FakturaXlAddToCostsResponse> AddFakturaXlToCosts(Guid companyId, long ksefId, FakturaXlAddToCostsRequest value) =>
        Write<FakturaXlAddToCostsResponse>($"api/v1/companies/{companyId}/fakturaxl/ksef/{ksefId}/costs", value, false);
    public async Task<GusConfigurationResponse> SaveGusNameMatch(SaveGusNameMatchRequest value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Put, "api/v1/installation/integrations/gus/name-match") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<GusConfigurationResponse>(request);
    }
    public Task<ExchangeRateAdministrationResponse> ExchangeRateAdministration() => Get<ExchangeRateAdministrationResponse>("api/v1/installation/exchange-rates");
    public Task<ExchangeRateAdministrationResponse> RequestExchangeRateRun() => Post<ExchangeRateAdministrationResponse>("api/v1/installation/exchange-rates/run", new { });
    public Task<ExchangeRateAdministrationResponse> SaveExchangeRateHistoryStart(ExchangeRateHistoryStartRequest value) => Write<ExchangeRateAdministrationResponse>("api/v1/installation/exchange-rates/history-start", value, true);
    public Task<ExchangeRateAdministrationResponse> ResolveExchangeRateConflict(long conflictId, ExchangeRateConflictResolution value) => Post<ExchangeRateAdministrationResponse>($"api/v1/installation/exchange-rates/conflicts/{conflictId}/resolve", value);
    public Task<ExchangeRateOperationResponse[]> ExchangeRateHistory(int offset) => Get<ExchangeRateOperationResponse[]>($"api/v1/installation/exchange-rates/history?offset={offset}");
    public Task<InstallationCompanyResponse[]> InstallationCompanies() => Get<InstallationCompanyResponse[]>("api/v1/installation/companies");
    public Task<DeletedCompanyResponse[]> DeletedCompanies() => Get<DeletedCompanyResponse[]>("api/v1/installation/deleted-companies");
    public Task<CompanyOperationResponse> DeleteCompany(DeleteCompanyRequest value) =>
        Post<CompanyOperationResponse>("api/v1/installation/company-operations/delete", value);
    public Task<RestoreSourceResponse[]> RestoreSources() => Get<RestoreSourceResponse[]>("api/v1/installation/restore-sources");
    public Task<CompanyOperationResponse> RestoreCompany(RestoreCompanyRequest value) =>
        Post<CompanyOperationResponse>("api/v1/installation/company-operations/restore", value);
    public Task<CompanyOperationResponse> CancelCompanyOperation(Guid operationId, CompanyOperationRetryRequest value) =>
        Post<CompanyOperationResponse>($"api/v1/installation/company-operations/{operationId}/cancel", value);
    public Task<RegistryConfigurationResponse[]> RegistryConfigurations() => Get<RegistryConfigurationResponse[]>("api/v1/installation/integrations/registries");
    public Task<RegistryConfigurationResponse> SaveRegistryConfiguration(string source, RegistryConfigurationRequest value) =>
        Write<RegistryConfigurationResponse>($"api/v1/installation/integrations/registries/{Uri.EscapeDataString(source)}", value, true);
    public Task<GusConfigurationResponse> SaveGusKey(SaveGusKeyRequest value) => GusWrite(value, HttpMethod.Put);
    public Task<GusConfigurationResponse> DeleteGusKey(DeleteGusKeyRequest value) => GusWrite(value, HttpMethod.Delete);
    private async Task<GusConfigurationResponse> GusWrite(object value, HttpMethod method)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(method, "api/v1/installation/integrations/gus") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<GusConfigurationResponse>(request);
    }
    public Task<CurrencyResponse[]> Currencies(Guid companyId) => Get<CurrencyResponse[]>($"api/v1/companies/{companyId}/currencies");
    public Task<CurrencyResponse[]> CurrenciesWithRates(Guid companyId) => Get<CurrencyResponse[]>($"api/v1/companies/{companyId}/currencies?withRatesOnly=true");
    public Task<CurrencyResponse> SaveCurrency(Guid companyId, string currencyCode, CurrencyWriteRequest value) => Write<CurrencyResponse>($"api/v1/companies/{companyId}/currencies/{Uri.EscapeDataString(currencyCode)}", value, true);
    public Task<CurrencyActivityResponse> ChangeCurrencyActivity(Guid companyId, CurrencyActivityRequest value) => Write<CurrencyActivityResponse>($"api/v1/companies/{companyId}/currencies/activity", value, false);
    public Task<RatePage> Rates(Guid companyId, string? code, string? table, DateOnly? from, DateOnly? to, int offset, bool descending, TableSort[]? sort = null, int limit = 51, TableFilter[]? filters = null)
    {
        var query = $"offset={offset}&limit={limit}&descending={descending.ToString().ToLowerInvariant()}";
        if (TableSorts.Format(sort) is { } order) query += "&sort=" + Uri.EscapeDataString(order);
        query += RateQuery(code, table, from, to, filters);
        return Get<RatePage>($"api/v1/companies/{companyId}/exchange-rates?{query}");
    }
    public Task<TableCountResponse> CountRates(Guid companyId, string? code, string? table, DateOnly? from, DateOnly? to, TableFilter[]? filters = null) =>
        Get<TableCountResponse>($"api/v1/companies/{companyId}/exchange-rates/count?{RateQuery(code, table, from, to, filters).TrimStart('&')}");
    public Task<CurrencyHistoryResponse[]> CurrencyHistory(Guid companyId, int offset) => Get<CurrencyHistoryResponse[]>($"api/v1/companies/{companyId}/exchange-rates/history?offset={offset}");
    public Task<DataPortConfigurationResponse> DataPortConfiguration(Guid companyId) => Get<DataPortConfigurationResponse>($"api/v1/companies/{companyId}/integrations/dataport");
    public Task<DataPortConfigurationResponse> SaveDataPortKey(Guid companyId, SaveDataPortKeyRequest value) => DataPortWrite(companyId, value, HttpMethod.Put);
    public Task<DataPortConfigurationResponse> DeleteDataPortKey(Guid companyId, DeleteDataPortKeyRequest value) => DataPortWrite(companyId, value, HttpMethod.Delete);
    private async Task<DataPortConfigurationResponse> DataPortWrite(Guid companyId, object value, HttpMethod method)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(method, $"api/v1/companies/{companyId}/integrations/dataport") { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<DataPortConfigurationResponse>(request);
    }
    public Task<IdentifierPreview> ValidateIdentifiers(Guid companyId, ContractorWriteRequest value) => Post<IdentifierPreview>($"api/v1/companies/{companyId}/contractors/identifiers/validate", value);
    public Task<RegistryEnvironmentResponse> RegistryEnvironments(Guid companyId) => Get<RegistryEnvironmentResponse>($"api/v1/companies/{companyId}/registry-environments");
    public Task<VerificationResponse[]> Verifications(Guid companyId, int id, int offset = 0) => Get<VerificationResponse[]>($"api/v1/companies/{companyId}/contractors/{id}/verifications?offset={offset}&limit=51");
    public Task<VerificationResponse> Verify(Guid companyId, int id, VerificationRequest value) => Post<VerificationResponse>($"api/v1/companies/{companyId}/contractors/{id}/verifications", value);
    public Task<VatSupplierItem[]> VatSuppliers(Guid companyId, int from, int to) => Get<VatSupplierItem[]>($"api/v1/companies/{companyId}/vat-register/suppliers?from={from}&to={to}");
    private async Task<T> Post<T>(string path, object value)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(value) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        return await Send<T>(request);
    }
    public Task<FinanceLookups> FinanceLookups(Guid companyId) => Get<FinanceLookups>($"api/v1/companies/{companyId}/financial-lookups");
    public Task<TradeTermsResponse> TradeTerms(Guid companyId, int contractorId, string direction) => Get<TradeTermsResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/trade-terms/{Uri.EscapeDataString(direction)}");
    public Task<TradeTermsResponse> SaveTradeTerms(Guid companyId, int contractorId, string direction, TradeTermsRequest value) => Write<TradeTermsResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/trade-terms/{Uri.EscapeDataString(direction)}", value, true);
    public Task<CreditLimitResponse[]> CreditLimits(Guid companyId, int contractorId, string direction, int offset) => Get<CreditLimitResponse[]>($"api/v1/companies/{companyId}/contractors/{contractorId}/credit-limits?direction={Uri.EscapeDataString(direction)}&offset={offset}&limit=51");
    public Task<CreditLimitResponse> SaveCreditLimit(Guid companyId, int contractorId, CreditLimitRequest value) => Write<CreditLimitResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/credit-limits" + (value.Id == 0 ? "" : "/" + value.Id), value, value.Id != 0);
    public Task<PaymentMethodResponse> SavePaymentMethod(Guid companyId, PaymentMethodRequest value, bool create) => Write<PaymentMethodResponse>($"api/v1/companies/{companyId}/payment-methods" + (create ? "" : "/" + Uri.EscapeDataString(value.Code)), value, !create);
    public Task<CompanyProfileResponse> Profile(Guid companyId) => Get<CompanyProfileResponse>($"api/v1/companies/{companyId:D}/profile");
    public Task<ServerAboutResponse> About() => Get<ServerAboutResponse>("api/v1/about");
    public Task<ServerErrorResponse> ServerError(string correlationId) =>
        Get<ServerErrorResponse>("api/v1/diagnostics/errors/" + Uri.EscapeDataString(correlationId));
    public Task<CompanyDatabaseVersionResponse> CompanyAbout(Guid companyId) => Get<CompanyDatabaseVersionResponse>($"api/v1/companies/{companyId:D}/about");
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50)
        => Post<ContractorResponse[]>($"api/v1/companies/{companyId:D}/contractors/search",
            new ContractorSearchRequest(search?.Trim(), country?.Trim(), active, Offset: offset, Limit: limit));

    public Task<ContractorResponse> Contractor(Guid companyId, int id) => Get<ContractorResponse>($"api/v1/companies/{companyId:D}/contractors/{id:D}");

    public async Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(isNew ? HttpMethod.Post : HttpMethod.Put,
            $"api/v1/companies/{companyId:D}/contractors" + (isNew ? "" : $"/{value.Id:D}"));
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        request.Content = JsonContent.Create(value);
        return await Send<ContractorResponse>(request);
    }

    public Task<DetailResponse[]> Details(Guid companyId, int contractorId, string kind, int offset = 0, int limit = 50) =>
        Get<DetailResponse[]>($"api/v1/companies/{companyId}/contractors/{contractorId}/{kind}?offset={offset}&limit={limit}");
    public Task<DetailResponse> Detail(Guid companyId, int contractorId, string kind, int id) =>
        Get<DetailResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/{kind}/{id}");
    public Task<DetailResponse> SaveDetail(Guid companyId, int contractorId, string kind, DetailWriteRequest value, bool isNew) =>
        Write<DetailResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/{kind}" + (isNew ? "" : $"/{value.Id}"), value, !isNew);
    public Task<BankAccountValidationResponse> ValidateBankAccount(Guid companyId, int contractorId, string number) =>
        Write<BankAccountValidationResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/bank-accounts/validate", new BankAccountValidationRequest(number), false);
    public Task<AddressTypeResponse[]> AddressTypes(Guid companyId) => Get<AddressTypeResponse[]>($"api/v1/companies/{companyId}/address-types");
    public Task<ContractorDictionaryItemResponse[]> ContractorDictionary(Guid companyId, string name) =>
        Get<ContractorDictionaryItemResponse[]>($"api/v1/companies/{companyId}/contractor-dictionaries/{Uri.EscapeDataString(name)}");
    public Task<ContractorDictionaryItemResponse> AddContractorDictionaryItem(Guid companyId, string name, ContractorDictionaryCreateRequest value) =>
        Write<ContractorDictionaryItemResponse>($"api/v1/companies/{companyId}/contractor-dictionaries/{Uri.EscapeDataString(name)}", value, false);
    public Task<ContractorDictionaryItemResponse> UpdateContractorDictionaryItem(Guid companyId, string name, int id, ContractorDictionaryUpdateRequest value) =>
        Write<ContractorDictionaryItemResponse>($"api/v1/companies/{companyId}/contractor-dictionaries/{Uri.EscapeDataString(name)}/{id}", value, true);
    public async Task DeleteContractorDictionaryItem(Guid companyId, string name, int id, string rowVersion)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/companies/{companyId}/contractor-dictionaries/{Uri.EscapeDataString(name)}/{id}")
        { Content = JsonContent.Create(new ContractorDictionaryDeleteRequest(rowVersion)) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task<TaxOfficeResponse[]> TaxOffices() => Get<TaxOfficeResponse[]>("api/v1/tax-offices");
    public Task<CompanyTaxSettingsResponse> TaxSettings(Guid companyId) => Get<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings");
    public Task<KsefLighthouseResponse> KsefLighthouse() => Get<KsefLighthouseResponse>("api/v1/ksef-lighthouse");
    public Task<CompanyTaxSettingsResponse> SaveTaxSettings(Guid companyId, CompanyTaxSettingsRequest value) =>
        Write<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings", value, true);
    public Task<CompanyTaxSettingsResponse> SaveVatDeductionProportion(Guid companyId, int year, VatDeductionProportionRequest value) =>
        Write<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings/proportions/{year}", value, true);
    public Task<CompanyTaxSettingsResponse> SaveTaxYear(Guid companyId, int year, int month, TaxYearSettingRequest value) =>
        Write<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings/years/{year}/{month}", value, true);
    public Task<CompanyTaxSettingsResponse> DeleteTaxYear(Guid companyId, int year, int month, string rowVersion) =>
        Remove<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings/years/{year}/{month}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<CompanyTaxSettingsResponse> ClosePeriods(Guid companyId, ClosedPeriodsRequest value) =>
        Post<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings/closed-periods", value);
    public Task<CompanyTaxSettingsResponse> OpenPeriod(Guid companyId, string area, int period) =>
        Remove<CompanyTaxSettingsResponse>($"api/v1/companies/{companyId}/tax-settings/closed-periods/{Uri.EscapeDataString(area)}/{period}");
    public Task<SocialContributionResponse[]> SocialContributions(Guid companyId, int? year) =>
        Get<SocialContributionResponse[]>($"api/v1/companies/{companyId}/social-contributions" + (year is { } y ? $"?year={y}" : ""));
    public Task<SocialContributionResponse> SaveSocialContribution(Guid companyId, int? id, SocialContributionRequest value) =>
        Write<SocialContributionResponse>($"api/v1/companies/{companyId}/social-contributions" + (id is { } i ? $"/{i}" : ""), value, id.HasValue);
    public async Task DeleteSocialContribution(Guid companyId, int id, string rowVersion)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/companies/{companyId}/social-contributions/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }
    public Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory) =>
        Get<IncomeTaxYearResponse>($"api/v1/companies/{companyId}/income-tax/{year}?" + (contactId is { } id ? $"contactId={id}&" : "")
            + (yearEndInventory is { } value ? $"yearEndInventory={(value ? "true" : "false")}" : ""));
    public Task<IncomeTaxYearResponse[]> IncomeTaxEveryone(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory) =>
        Get<IncomeTaxYearResponse[]>($"api/v1/companies/{companyId}/income-tax/{year}/all?" + InventoryChoice(yearEndInventory));
    public Task<CompanyTaxYearResponse> IncomeTaxCompany(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory) =>
        Get<CompanyTaxYearResponse>($"api/v1/companies/{companyId}/income-tax/{year}/company?" + InventoryChoice(yearEndInventory));
    private static string InventoryChoice(IReadOnlyDictionary<int, bool> yearEndInventory) => string.Join("&", yearEndInventory.Select(x => $"{(x.Value ? "withInventory" : "withoutInventory")}={x.Key}"));
    public Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) =>
        Get<IncomeTaxSaved[]>($"api/v1/companies/{companyId}/income-tax/calculations?contactId={contactId}&period={period}");
    public Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value) =>
        Post<IncomeTaxSaved>($"api/v1/companies/{companyId}/income-tax/calculations", value);
    public Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class =>
        Write<System.Text.Json.JsonElement>($"api/v1/companies/{companyId}/income-tax/{path}" + (id is { } x ? $"/{x}" : ""), value, id.HasValue);
    public Task DeleteIncomeTaxItem(Guid companyId, string path, int id, string rowVersion) =>
        Remove<IncomeTaxDeleted>($"api/v1/companies/{companyId}/income-tax/{path}/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<RevenueMonthResponse> RevenueMonth(Guid companyId, int from, int to) =>
        Get<RevenueMonthResponse>($"api/v1/companies/{companyId}/revenue-entries/{from}?to={to}");
    public Task<RevenuePendingDocument[]> RevenuePending(Guid companyId, int from, int to) =>
        Get<RevenuePendingDocument[]>($"api/v1/companies/{companyId}/revenue-entries/{from}/pending?to={to}");
    public Task<RevenueBatchResponse> RevenueBatch(Guid companyId, RevenueBatchRequest value) =>
        Post<RevenueBatchResponse>($"api/v1/companies/{companyId}/revenue-entries/batch", value);
    public Task CreateRevenueEntry(Guid companyId, RevenueCreateRequest value) =>
        Post<RevenueEntryItem>($"api/v1/companies/{companyId}/revenue-entries", value);
    public Task UpdateRevenueEntry(Guid companyId, int id, RevenueUpdateRequest value) =>
        Write<RevenueEntryItem>($"api/v1/companies/{companyId}/revenue-entries/entries/{id}", value, true);
    public Task WithdrawRevenueEntry(Guid companyId, int id, string rowVersion) =>
        Remove<IncomeTaxDeleted>($"api/v1/companies/{companyId}/revenue-entries/entries/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<RevenueDocumentEntries> RevenueState(Guid companyId, int documentId) =>
        Get<RevenueDocumentEntries>($"api/v1/companies/{companyId}/documents/{documentId}/revenue-entries");
    public Task<RevenueProposal> RevenuePropose(Guid companyId, int documentId) =>
        Post<RevenueProposal>($"api/v1/companies/{companyId}/documents/{documentId}/revenue-entries/proposal", new { });
    public Task<RevenueDocumentEntries> RevenueSave(Guid companyId, int documentId, RevenueSaveRequest value) =>
        Post<RevenueDocumentEntries>($"api/v1/companies/{companyId}/documents/{documentId}/revenue-entries", value);
    public async Task<string> RevenuePrint(Guid companyId, int from, int to) =>
        Encoding.UTF8.GetString(await GetBytes($"api/v1/companies/{companyId}/revenue-entries/print?from={from}&to={to}"));
    public async Task<string> LumpSumPrint(Guid companyId, int year, int contactId) =>
        Encoding.UTF8.GetString(await GetBytes($"api/v1/companies/{companyId}/lump-sum/{year}/print?contactId={contactId}"));
    public Task<LumpSumYearResponse> LumpSumYear(Guid companyId, int year, int? contactId) =>
        Get<LumpSumYearResponse>($"api/v1/companies/{companyId}/lump-sum/{year}" + (contactId is { } id ? $"?contactId={id}" : ""));
    public Task<LumpSumYearResponse[]> LumpSumEveryone(Guid companyId, int year) =>
        Get<LumpSumYearResponse[]>($"api/v1/companies/{companyId}/lump-sum/{year}/all");
    public Task<CompanyTaxYearResponse> LumpSumCompany(Guid companyId, int year) =>
        Get<CompanyTaxYearResponse>($"api/v1/companies/{companyId}/lump-sum/{year}/company");
    public Task<LumpSumSaved[]> LumpSumHistory(Guid companyId, int contactId, int period) =>
        Get<LumpSumSaved[]>($"api/v1/companies/{companyId}/lump-sum/calculations?contactId={contactId}&period={period}");
    public Task<LumpSumSaved> SaveLumpSum(Guid companyId, LumpSumSaveRequest value) =>
        Post<LumpSumSaved>($"api/v1/companies/{companyId}/lump-sum/calculations", value);
    public Task SaveLumpSumItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class =>
        Write<System.Text.Json.JsonElement>($"api/v1/companies/{companyId}/lump-sum/{path}" + (id is { } x ? $"/{x}" : ""), value, id.HasValue);
    public Task DeleteLumpSumItem(Guid companyId, string path, int id, string rowVersion) =>
        Remove<IncomeTaxDeleted>($"api/v1/companies/{companyId}/lump-sum/{path}/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<KpirMonthResponse> KpirMonth(Guid companyId, int from, int to) =>
        Get<KpirMonthResponse>($"api/v1/companies/{companyId}/kpir/{from}?to={to}");
    public Task<KpirPendingDocument[]> KpirPending(Guid companyId, int from, int to) =>
        Get<KpirPendingDocument[]>($"api/v1/companies/{companyId}/kpir/{from}/pending?to={to}");
    public Task<KpirBatchResponse> KpirBatch(Guid companyId, KpirBatchRequest value) =>
        Post<KpirBatchResponse>($"api/v1/companies/{companyId}/kpir/batch", value);
    public Task<KpirEntryItem> UpdateKpirEntry(Guid companyId, int id, KpirUpdateRequest value) =>
        Write<KpirEntryItem>($"api/v1/companies/{companyId}/kpir/entries/{id}", value, true);
    public Task<KpirDocumentEntries> WithdrawKpirEntry(Guid companyId, int id, string rowVersion) =>
        Remove<KpirDocumentEntries>($"api/v1/companies/{companyId}/kpir/entries/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<KpirDocumentEntries> KpirState(Guid companyId, int documentId) =>
        Get<KpirDocumentEntries>($"api/v1/companies/{companyId}/documents/{documentId}/kpir");
    public Task<KpirProposal> KpirPropose(Guid companyId, int documentId) =>
        Post<KpirProposal>($"api/v1/companies/{companyId}/documents/{documentId}/kpir/proposal", new { });
    public Task<KpirDocumentEntries> KpirSave(Guid companyId, int documentId, KpirSaveRequest value) =>
        Post<KpirDocumentEntries>($"api/v1/companies/{companyId}/documents/{documentId}/kpir", value);
    public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) =>
        Get<OwnFieldsResponse>($"api/v1/companies/{companyId}/own-fields/{place}" + (recordId is { } id ? $"?recordId={id}" : contractorId is { } owner ? $"?contractorId={owner}" : ""));
    public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) =>
        Write<OwnFieldsResponse>($"api/v1/companies/{companyId}/own-fields/{place}/{recordId}", value, true);
    public Task<KpirInventorySummary[]> KpirInventories(Guid companyId, int fromYear, int toYear) =>
        Get<KpirInventorySummary[]>($"api/v1/companies/{companyId}/kpir/inventories?from={fromYear}&to={toYear}");
    public Task<KpirInventoryResponse> KpirInventory(Guid companyId, int id) =>
        Get<KpirInventoryResponse>($"api/v1/companies/{companyId}/kpir/inventories/{id}");
    public Task<KpirInventoryResponse> SaveKpirInventory(Guid companyId, int? id, KpirInventoryWriteRequest value) =>
        Write<KpirInventoryResponse>($"api/v1/companies/{companyId}/kpir/inventories" + (id is { } x ? $"/{x}" : ""), value, id.HasValue);
    public Task DeleteKpirInventory(Guid companyId, int id, string rowVersion) =>
        Remove<KpirInventoryDeleted>($"api/v1/companies/{companyId}/kpir/inventories/{id}?rowVersion={Uri.EscapeDataString(rowVersion)}");
    public Task<KpirIncidentalIndex> KpirIncidentalIndex(Guid companyId, DateOnly date) =>
        Get<KpirIncidentalIndex>($"api/v1/companies/{companyId}/kpir/incidental-index?date={date:yyyy-MM-dd}");
    public Task<CompanyDocumentSettingsResponse> DocumentSettings(Guid companyId) => Get<CompanyDocumentSettingsResponse>($"api/v1/companies/{companyId}/document-settings");
    public Task<CompanyDocumentSettingsResponse> SaveDocumentSettings(Guid companyId, CompanyDocumentSettingsRequest value) =>
        Write<CompanyDocumentSettingsResponse>($"api/v1/companies/{companyId}/document-settings", value, true);
    public Task<ContractorNameItem[]> ContractorNames(Guid companyId, int contractorId) =>
        Get<ContractorNameItem[]>($"api/v1/companies/{companyId}/contractors/{contractorId}/names");
    public Task<ContractorChangesResponse> ContractorChanges(Guid companyId, int contractorId, int offset, int limit) =>
        Get<ContractorChangesResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/changes?offset={offset}&limit={limit}");
    public Task<ContractorNameImpactResponse> ContractorNameImpact(Guid companyId, int contractorId, ContractorNameImpactRequest value) =>
        Write<ContractorNameImpactResponse>($"api/v1/companies/{companyId}/contractors/{contractorId}/names/impact", value, false);
    public Task<ContractorNameItem> SaveContractorName(Guid companyId, int contractorId, int? nameId, ContractorNameWriteRequest value) =>
        Write<ContractorNameItem>($"api/v1/companies/{companyId}/contractors/{contractorId}/names" + (nameId is { } id ? $"/{id}" : ""), value, nameId.HasValue);
    public Task<ContractorNumberRepairStart> NumberRepairStart(Guid companyId, int contractorId) =>
        Get<ContractorNumberRepairStart>($"api/v1/companies/{companyId}/contractors/{contractorId}/number-repair");
    public Task<ContractorNumberRepairPreview> NumberRepairPreview(Guid companyId, int contractorId, ContractorNumberRepairRequest value) =>
        Write<ContractorNumberRepairPreview>($"api/v1/companies/{companyId}/contractors/{contractorId}/number-repair/preview", value, false);
    public Task<ContractorNumberRepairResult> RepairNumber(Guid companyId, int contractorId, ContractorNumberRepairRequest value) =>
        Write<ContractorNumberRepairResult>($"api/v1/companies/{companyId}/contractors/{contractorId}/number-repair", value, false);
    public Task<AddressTypeResponse> AddAddressType(Guid companyId, AddressTypeWriteRequest value) => Write<AddressTypeResponse>($"api/v1/companies/{companyId}/address-types", value, false);
    public Task<ContractorResponse[]> ParentCandidates(Guid companyId, string search, int excludeId, int offset = 0) =>
        Post<ContractorResponse[]>($"api/v1/companies/{companyId}/contractors/search", new ContractorSearchRequest(search, ExcludeId: excludeId, Offset: offset, Limit: 51));
    public Task<ContractorResponse[]> Children(Guid companyId, int parentId, int offset = 0) =>
        Get<ContractorResponse[]>($"api/v1/companies/{companyId}/contractors?parentId={parentId}&limit=51&offset={offset}");
    private async Task<T> Write<T>(string path, object value, bool update)
    {
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(update ? HttpMethod.Put : HttpMethod.Post, path);
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        request.Content = JsonContent.Create(value);
        return await Send<T>(request);
    }

    public async Task Logout()
    {
        // Token anonimowy sprzed login nie jest tokenem uwierzytelnionego użytkownika.
        var csrf = await Get<CsrfResponse>("api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/logout");
        request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        using var response = await http.SendAsync(request);
        await EnsureSuccess(response, false, request.RequestUri);
    }

    private async Task<T> Get<T>(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        return await Send<T>(request);
    }

    private async Task<T> Send<T>(HttpRequestMessage request, bool login = false, CancellationToken cancellationToken = default)
    {
        using var response = await http.SendAsync(request, cancellationToken);
        await EnsureSuccess(response, login, request.RequestUri);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>() ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ApiException(502, "API zwróciło nieprawidłową odpowiedź. Spróbuj ponownie.")
            { CorrelationId = Header(response, ApiDiagnosticHeaders.CorrelationId), Operation = Header(response, ApiDiagnosticHeaders.Operation) };
        }
    }

    public DateTimeOffset? SessionExpiresAtUtc { get; private set; }
    public ProductVersionInfo? ServerVersion { get; private set; }
    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private async Task EnsureSuccess(HttpResponseMessage response, bool login, Uri? uri)
    {
        if (response.Headers.TryGetValues("X-Vatowiec-Session-Expires", out var values) &&
            DateTimeOffset.TryParse(values.FirstOrDefault(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var expires))
            SessionExpiresAtUtc = expires;
        ServerVersion = ProductVersionInfo.FromHeader(Header(response, ApiDiagnosticHeaders.ServerVersion)) ?? ServerVersion;
        if (response.IsSuccessStatusCode) return;
        ApiError? error = null;
        try { error = await response.Content.ReadFromJsonAsync<ApiError>(); }
        catch (JsonException) { }
        var userAdministration = uri?.AbsolutePath.StartsWith("/api/v1/installation/users", StringComparison.Ordinal) == true;
        var companyOperations = uri?.AbsolutePath.StartsWith("/api/v1/installation/company-operations", StringComparison.Ordinal) == true ||
            uri?.AbsolutePath.StartsWith("/api/v1/installation/backup-policy", StringComparison.Ordinal) == true ||
            uri?.AbsolutePath.Contains("/backups", StringComparison.Ordinal) == true;
        var message = response.StatusCode switch
        {
            _ when companyOperations && error?.Message is { Length: > 0 } => error.Message,
            _ when error?.Code is "contractor_field_conflict" or "field_warning_denied" => error.Message ?? "Nie zapisano wartości komórki.",
            HttpStatusCode.Forbidden when companyOperations => "Tworzenie firm wymaga aktualnej roli administratora instalacji.",
            HttpStatusCode.NotFound when companyOperations => "API nie udostępnia tworzenia firm. Uruchom aktualną wersję API.",
            _ when error?.Code?.StartsWith("table_", StringComparison.Ordinal) == true => error.Message ?? "Nie potwierdzono ustawień tabeli. Odśwież widok.",
            HttpStatusCode.NotFound when error?.Code == "user_missing" => error.Message ?? "Nie znaleziono użytkownika. Odśwież listę użytkowników.",
            HttpStatusCode.Conflict when error?.Code == "user_stale" => error.Message ?? "Inny administrator zmienił użytkownika lub jego prawa. Odśwież szczegóły i porównaj aktualny stan.",
            _ when error?.Code?.StartsWith("user_", StringComparison.Ordinal) == true => error.Message ?? "Sprawdź konto, prawa i aktualną wersję danych.",
            _ when error?.Code?.StartsWith("password_policy_", StringComparison.Ordinal) == true => error.Message ?? "Sprawdź politykę haseł i aktualną wersję ustawień.",
            HttpStatusCode.ServiceUnavailable when error?.Code == "system_unavailable" => "Baza systemowa instalacji jest niedostępna lub niezgodna. Spróbuj później lub skontaktuj się z administratorem.",
            HttpStatusCode.NotFound when userAdministration => "API nie udostępnia żądanej operacji zarządzania użytkownikami. Sprawdź zgodność wersji serwera i aplikacji oraz uruchom aktualną wersję API.",
            HttpStatusCode.Forbidden when userAdministration => "Brak uprawnień do zarządzania użytkownikami. Wymagana jest aktualna rola administratora instalacji.",
            HttpStatusCode.Conflict when userAdministration => "Inny administrator zmienił użytkownika lub jego prawa. Odśwież szczegóły i porównaj aktualny stan.",
            HttpStatusCode.ServiceUnavailable when userAdministration => "Zarządzanie użytkownikami jest chwilowo niedostępne. Nie potwierdzono operacji; odśwież stan przed ponowieniem.",
            _ when error?.Code?.StartsWith("currency_", StringComparison.Ordinal) == true => error.Message ?? "Sprawdź ustawienia, daty i aktualną wersję danych walutowych.",
            _ when error?.Code?.StartsWith("vat_import_", StringComparison.Ordinal) == true => error.Message ?? "Nie zaimportowano pliku JPK.",
            // ADR-072/073: deklaracje i baza plików roku.
            _ when error?.Code?.StartsWith("declaration", StringComparison.Ordinal) == true || error?.Code?.StartsWith("file_store_", StringComparison.Ordinal) == true =>
                error.Message ?? "Nie wykonano operacji na tabeli deklaracji.",
            _ when error?.Code == "gus_threshold_invalid" => error.Message ?? "Próg zgodności nazwy: liczba od 1 do 100.",
            _ when error?.Code?.StartsWith("fakturaxl_", StringComparison.Ordinal) == true => error.Message ?? "FakturaXL odrzucił operację.",
            _ when error?.Code?.StartsWith("ksef_", StringComparison.Ordinal) == true => error.Message ?? "Nie wykonano operacji na skrzynce KSeF.",
            HttpStatusCode.Forbidden when uri?.AbsolutePath.Contains("/integrations/ksef", StringComparison.Ordinal) == true =>
                "Ustawienia KSeF wymagają prawa do zarządzania integracjami firmy.",
            HttpStatusCode.Forbidden when uri?.AbsolutePath.Contains("/ksef/", StringComparison.Ordinal) == true =>
                "Skrzynka KSeF wymaga prawa do odczytu dokumentów; pobieranie i dodawanie — także do edycji dokumentów.",
            HttpStatusCode.Forbidden when uri?.AbsolutePath.Contains("/fakturaxl", StringComparison.Ordinal) == true =>
                "Pobieranie z FakturaXL wymaga praw do odczytu i edycji dokumentów oraz kontrahentów.",
            HttpStatusCode.Forbidden when uri?.AbsolutePath.Contains("/vat-register", StringComparison.Ordinal) == true =>
                "Import rejestru VAT wymaga praw do odczytu i edycji dokumentów oraz kontrahentów; uzupełnianie z GUS — także prawa do sprawdzania w rejestrach.",
            _ when error?.Code?.StartsWith("document_", StringComparison.Ordinal) == true || error?.Code?.StartsWith("dictionary_", StringComparison.Ordinal) == true =>
                error.Message ?? "Sprawdź dokument lub słownik i jego bieżącą wersję.",
            HttpStatusCode.Forbidden when uri?.AbsolutePath.Contains("/document", StringComparison.Ordinal) == true =>
                "Brak uprawnienia do dokumentów w tej firmie (odczyt albo edycja dokumentów).",
            _ when error?.Code?.StartsWith("finance_", StringComparison.Ordinal) == true => error.Message ?? "Sprawdź ustawienia finansowe i bieżącą wersję.",
            _ when error?.Code?.StartsWith("name_", StringComparison.Ordinal) == true || error?.Code == "documents_affected" => error.Message ?? "Sprawdź wpis historii nazwy i jego bieżącą wersję.",
            HttpStatusCode.Conflict when error?.Code == "configuration_stale" => error.Message ?? "Ustawienia zmieniły się. Odśwież stan i ponownie sprawdź wartości.",
            HttpStatusCode.BadRequest when error?.Code is "dataport_key_invalid" or "confirmation_required" => error.Message ?? "Sprawdź konfigurację DataPort.",
            HttpStatusCode.BadRequest when error?.Code is "verification_unsupported" or "verification_invalid" or "verification_date" => error.Message ?? "Sprawdź dane wejściowe weryfikacji.",
            HttpStatusCode.Conflict when error?.Code == "verification_stale" => "Dane zmieniły się. Otwórz aktualną wersję przed sprawdzeniem rejestru.",
            HttpStatusCode.ServiceUnavailable when error?.Code == "verification_history_failed" => "Nie zapisano historii odpowiedzi. Wynik nie został potwierdzony w VATowcu.",
            HttpStatusCode.ServiceUnavailable when error?.Code == "key_protection_unavailable" => "Serwer nie może trwale zabezpieczyć klucza. Sprawdź konfigurację kryptograficzną serwera.",
            HttpStatusCode.BadRequest when error?.Code == "production_confirmation_required" => error.Message ?? "Potwierdź świadome włączenie PRODUKCJI.",
            HttpStatusCode.ServiceUnavailable when error?.Code is "configuration_audit_failed" or "registry_configuration_missing" => error.Message ?? "Nie zapisano konfiguracji rejestru.",
            HttpStatusCode.Unauthorized when login => "Nieprawidłowy login lub hasło albo konto jest zablokowane.",
            HttpStatusCode.Unauthorized => "Sesja wygasła lub została unieważniona. Zaloguj się ponownie.",
            HttpStatusCode.Forbidden when error?.Code == "pesel_permission_denied" => "Brak uprawnienia do odczytu i edycji PESEL w tej firmie.",
            // Stabilizacja 2 (przegląd §5.1 A9/A10): kod błędu bez własnego tekstu w kliencie — komunikat serwera (API przekazuje
            // wyłącznie opisy błędów biznesowych, bez treści wyjątków). Teksty zastępcze niżej — tylko dla odpowiedzi bez opisu.
            _ when ((int)response.StatusCode is >= 400 and < 500 or 503) && response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests) &&
                error is { Code.Length: > 0, Message.Length: > 0 } && !ClientWorded.Contains(error.Code) => Shorten(error.Message),
            HttpStatusCode.Forbidden when uri?.AbsolutePath.Contains("/contractors", StringComparison.Ordinal) == true => "Brak uprawnień do firmy lub kartoteki kontrahentów.",
            HttpStatusCode.Forbidden => "Brak uprawnień do tej operacji w wybranej firmie.",
            HttpStatusCode.BadRequest when error?.Code is "hierarchy_cycle" or "invalid_parent" or "invalid_address_type" => error.Message ?? "Sprawdź wybrane powiązanie.",
            HttpStatusCode.BadRequest => "API odrzuciło żądanie. Spróbuj ponownie; sprawdź wersję aplikacji i API.",
            HttpStatusCode.TooManyRequests when login => "Zbyt wiele prób logowania. Odczekaj minutę i spróbuj ponownie.",
            HttpStatusCode.TooManyRequests => "Zbyt wiele żądań do API. Odczekaj minutę przed kolejną próbą; to ograniczenie API VATowca, a nie saldo konta DataPort.",
            HttpStatusCode.ServiceUnavailable => "Baza firmy jest niedostępna lub niezgodna. Spróbuj później lub skontaktuj się z administratorem.",
            HttpStatusCode.NotFound when error?.Code == "detail_not_found" => "Nie znaleziono pozycji u tego kontrahenta. Odśwież listę.",
            HttpStatusCode.NotFound when error?.Code == "contractor_not_found" => "Nie znaleziono kontrahenta w tej firmie. Odśwież listę.",
            HttpStatusCode.NotFound => "Nie znaleziono żądanego zasobu lub operacji w API. Sprawdź zgodność wersji serwera i aplikacji.",
            HttpStatusCode.Conflict when error?.Code == "contractor_conflict" => "Inna osoba zmieniła kontrahenta. Porównaj wersje i wybierz sposób rozwiązania konfliktu.",
            HttpStatusCode.Conflict when error?.Code == "contractor_code_exists" => "Ten kod jest już zajęty w tej firmie. Wpisz inny kod.",
            HttpStatusCode.Conflict when error?.Code == "operation_payload_mismatch" => "Ta operacja została już zapisana z innymi danymi. Anuluj formularz, wyszukaj kontrahenta i otwórz jego edycję.",
            HttpStatusCode.UnprocessableEntity when error?.Code == "bank_warning" => error.Message ?? "Numer wymaga świadomego potwierdzenia ostrzeżenia.",
            HttpStatusCode.Conflict when error?.Code == "detail_conflict" => "Inna osoba zmieniła pozycję. Porównaj wersje i świadomie rozstrzygnij konflikt.",
            HttpStatusCode.Conflict when error?.Code == "address_type_exists" => "Taki rodzaj adresu już istnieje. Wybierz go z listy.",
            HttpStatusCode.Conflict when error?.Code == "detail_default_conflict" => "Inna osoba zmieniła preferencję. Odśwież pozycję przed ponownym zapisem.",
            HttpStatusCode.Conflict when uri?.AbsolutePath.Contains("/contractors", StringComparison.Ordinal) == true => "Pozycja już istnieje. Odśwież listę przed ponowieniem.",
            HttpStatusCode.Conflict => "Dane zmieniły się albo operacja koliduje z innym zapisem. Odśwież widok i sprawdź stan przed ponowieniem.",
            _ => "API nie może wykonać operacji. Spróbuj ponownie."
        };
        if (response.StatusCode == HttpStatusCode.BadRequest && error?.Code == "validation_failed" && error.Errors is not null)
            message = uri?.AbsolutePath.Contains("/document", StringComparison.Ordinal) == true
                ? string.Join(Environment.NewLine, error.Errors.SelectMany(x => x.Value.Select(v => DocumentFieldLabel(x.Key) + ": " + v)))
                : string.Join(Environment.NewLine, error.Errors.Values.SelectMany(x => x));
        throw new ApiException((int)response.StatusCode, message)
        {
            Code = error?.Code,
            Current = error?.Code == DictionaryConflict ? null : Current<ContractorResponse>(error),
            DictionaryCurrent = error?.Code == DictionaryConflict ? Current<DocumentDictionaryRow>(error) : null,
            DetailCurrent = error?.DetailCurrent,
            WarningHash = error?.WarningHash,
            BankValidation = error?.BankValidation,
            Errors = error?.Errors,
            FinanceCurrent = error?.FinanceCurrent,
            FieldConflict = error?.FieldConflict,
            Confirmation = error?.Confirmation,
            CorrelationId = Header(response, ApiDiagnosticHeaders.CorrelationId),
            Operation = Header(response, ApiDiagnosticHeaders.Operation)
        };
    }

    // „Lines[2].Quantity” → „Pozycje, wiersz 3: Quantity” — wskazanie wiersza bez zmiany kontraktu API.
    internal static string DocumentFieldLabel(string key)
    {
        var sections = new Dictionary<string, string>
        {
            ["Header"] = "Nagłówek",
            ["Lines"] = "Pozycje",
            ["VatSummaries"] = "Stopka VAT",
            ["Parties"] = "Strony",
            ["Relations"] = "Powiązania",
            ["Descriptions"] = "Opisy",
            ["BankAccounts"] = "Rachunki",
            ["Payments"] = "Płatności",
            ["Settlements"] = "Rozliczenie",
            ["ExchangeRates"] = "Kursy"
        };
        var match = System.Text.RegularExpressions.Regex.Match(key, @"^(?<s>[A-Za-z]+)(\[(?<i>\d+)\])?(\.(?<f>.+))?$");
        if (!match.Success || !sections.TryGetValue(match.Groups["s"].Value, out var section)) return key;
        var row = match.Groups["i"].Success ? $", wiersz {int.Parse(match.Groups["i"].Value, System.Globalization.CultureInfo.InvariantCulture) + 1}" : "";
        return section + row + (match.Groups["f"].Success ? " — " + match.Groups["f"].Value : "");
    }

    // Kody, dla których klient ma własny, dokładniejszy tekst (kartoteka kontrahentów, walidacja pól, weryfikacje).
    private static readonly HashSet<string> ClientWorded = new(StringComparer.Ordinal)
    {
        "hierarchy_cycle", "invalid_parent", "invalid_address_type", "detail_not_found", "contractor_not_found", "contractor_conflict",
        "contractor_code_exists", "operation_payload_mismatch", "detail_conflict", "address_type_exists", "detail_default_conflict",
        "validation_failed", "verification_stale", "verification_history_failed", "key_protection_unavailable", "pesel_permission_denied"
    };

    // „current” w odpowiedzi 409 to rekord, którego dotyczył zapis — jego postać wynika z kodu błędu.
    private const string DictionaryConflict = "dictionary_conflict";
    private static T? Current<T>(ApiError? error) where T : class
    {
        if (error?.Current is not { ValueKind: System.Text.Json.JsonValueKind.Object } json) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<T>(json, System.Text.Json.JsonSerializerOptions.Web); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static string Shorten(string text) => text.Length <= 2000 ? text : text[..2000] + "…";

    private sealed record ApiError(string? Code, Dictionary<string, string[]>? Errors, System.Text.Json.JsonElement? Current,
        DetailResponse? DetailCurrent, string? WarningHash, string? Message, BankAccountValidationResponse? BankValidation, FinanceConflictResponse? FinanceCurrent,
        ContractorFieldConflictResponse? FieldConflict = null, DocumentConfirmation? Confirmation = null);

    public void Dispose() => http.Dispose();
}
