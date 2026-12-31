using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Application;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed class TableViewTests
{
    [Theory]
    [InlineData("Contractors", "Kontrahenci")]
    [InlineData("Currencies", "Waluty")]
    [InlineData("CurrencyRates", "Kursy walut")]
    public async Task ResetLayout_UsesPolishNameAndSavesOriginalId(string tableId, string label)
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        Assert.Equal(label, TableDisplayNames.For(tableId));
        await model.SaveTableLayoutAs(tableId, installation: false, reset: true);
        Assert.Equal(tableId, api.LastSavedTable);
        Assert.Equal("Przywrócono domyślny układ tabeli.", model.TableLayoutStatus);
    }

    // ADR-079 §14: kwoty dokumentu mają jednoznaczne nazwy — cena jednostkowa, wartość netto, kwota VAT, wartość brutto.
    [Theory]
    [InlineData("Documents")]
    [InlineData("KsefInvoices")]
    [InlineData("DocumentLines")]
    [InlineData("DocumentVatSummaries")]
    [InlineData("DocumentAdvances")]
    [InlineData("KpirPendingDocuments")]
    [InlineData("RevenuePendingDocuments")]
    [InlineData("VatPendingDocuments")]
    [InlineData("VatBadDebtCandidates")]
    [InlineData("LegacyDocuments")]
    public void DocumentTables_HaveUnambiguousAmountNames(string tableId)
    {
        var labels = TableCatalog.Find(tableId)!.Columns.Select(x => x.Label).ToArray();
        Assert.Empty(labels.Intersect(["Kwota", "Kwota ogółem", "Netto", "VAT", "Brutto", "Cena", "Cena netto", "Cena brutto"]));
        Assert.Equal(labels.Length, labels.Distinct().Count());
    }

    [Fact]
    public void Catalog_HierarchyPermissionLossAndFutureColumnsAreSafe()
    {
        var table = TableCatalog.Contractors;
        Assert.Equal(new[] { "Code", "Name", "TaxId", "CountryCode", "IsActive", "AddressCity" },
            TableCatalog.EffectiveColumns(table, [], null, null));
        Assert.Equal(new[] { "Regon" }, TableCatalog.EffectiveColumns(table, [], ["Regon"], ["Name"]));
        Assert.Equal(new[] { "Name" }, TableCatalog.EffectiveColumns(table, [], null, ["Name"]));
        Assert.DoesNotContain(table.Available([]), c => c.Id == "Pesel");
        Assert.DoesNotContain("Pesel", TableCatalog.EffectiveColumns(table, [], ["Pesel", "RemovedInFuture"], null));
        Assert.Equal(new[] { "Pesel" }, TableCatalog.EffectiveColumns(table, ["ManageContractorPesel"], ["Pesel"], null));
        Assert.Equal(new[] { "Name" }, TableCatalog.EffectiveColumns(table, [], ["Name"], null));
        Assert.All(new[] { table, TableCatalog.Currencies, TableCatalog.CurrencyRates }, t =>
            Assert.Equal(t.Columns.Length, t.Columns.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count()));
    }

    [Fact]
    public void EverySearchColumnTranslatesToParameterizedSql_BeforePaging()
    {
        using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer().Options, new CompanyContext(Guid.NewGuid()));
        foreach (var column in TableCatalog.Contractors.Columns)
        {
            var sql = ContractorTableQuery.Search(ContractorTableQuery.Rows(db), [column.Id], "fictional-search")
                .OrderBy(x => x.Contractor.Code).ThenBy(x => x.Contractor.Id).Skip(25).Take(26).ToQueryString();
            Assert.Contains("OFFSET", sql); Assert.Contains("FETCH NEXT", sql);
            Assert.Contains("AddressTypeId] = 1", sql);
            Assert.Contains("DECLARE @", sql);
            Assert.DoesNotContain("fictional-search", sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..]);
        }
    }

    [Fact]
    public void EverySortColumnTranslatesToSql_EmptyValuesLast_UniqueKeyLast()
    {
        using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer().Options, new CompanyContext(Guid.NewGuid()));
        foreach (var column in TableCatalog.Contractors.Columns)
        {
            var sql = TableSorting.Apply(ContractorTableQuery.Rows(db), [new(column.Id, true)], ContractorTableQuery.SortKey, ContractorTableQuery.UniqueKey)
                .Skip(100).Take(101).ToQueryString();
            Assert.Contains("ORDER BY", sql); Assert.Contains("DESC", sql); Assert.Contains("OFFSET", sql);
            var order = sql[sql.LastIndexOf("ORDER BY", StringComparison.Ordinal)..];
            Assert.EndsWith("[Id]", order[..order.IndexOf("OFFSET", StringComparison.Ordinal)].TrimEnd());
            if (column.DataType == "Text") Assert.Contains("CASE", order);
        }
        Assert.Throws<ArgumentException>(() => ContractorTableQuery.SortKey("Removed"));
    }

    [Fact]
    public void SortingInMemory_KeepsEmptyValuesLastInBothDirections_AndIsStable()
    {
        var rows = new[] { new SortRow(3, "B"), new SortRow(1, ""), new SortRow(2, "A"), new SortRow(5, null), new SortRow(4, "B") }.AsQueryable();
        System.Linq.Expressions.Expression<Func<SortRow, string?>> code = x => x.Code;
        System.Linq.Expressions.Expression<Func<SortRow, int>> id = x => x.Id;
        var asc = TableSorting.Apply(rows, [new("Code")], _ => code, id).Select(x => x.Id).ToArray();
        Assert.Equal(new[] { 2, 3, 4 }, asc[..3]); Assert.Equal(new[] { 1, 5 }, asc[3..].Order()); // puste (null i "") na końcu
        var desc = TableSorting.Apply(rows, [new("Code", true)], _ => code, id).Select(x => x.Id).ToArray();
        Assert.Equal(new[] { 3, 4, 2 }, desc[..3]); Assert.Equal(new[] { 1, 5 }, desc[3..].Order());
        var local = MainViewModel.SortLocally(new[] { ("b", 1), ("", 2), ("Ą", 3), ("a", 4) }, [new("Text", true)], (x, _) => x.Item1);
        Assert.Equal(new[] { 1, 3, 4, 2 }, local.Select(x => x.Item2));
    }

    [Fact]
    public void SortToggleParseAndValidation_FollowHeaderClickRules()
    {
        var sort = TableSorts.Toggle(null, "Name", false); Assert.Equal(new[] { new TableSort("Name") }, sort);
        sort = TableSorts.Toggle(sort, "Name", false); Assert.Equal(new[] { new TableSort("Name", true) }, sort);
        Assert.Empty(TableSorts.Toggle(sort, "Name", false));
        sort = TableSorts.Toggle(TableSorts.Toggle(TableSorts.Toggle(sort, "Code", true), "TaxId", true), "City", true);
        Assert.Equal(new[] { "Name", "Code", "TaxId" }, sort.Select(s => s.Column)); // najwyżej trzy poziomy
        Assert.Equal(new[] { new TableSort("Code") }, TableSorts.Toggle(sort, "Code", false));
        Assert.Equal("Name:desc,Code,TaxId", TableSorts.Format(sort));
        Assert.Equal(sort, TableSorts.Parse(TableSorts.Format(sort)));
        Assert.Empty(TableSorts.Parse(null)!);
        foreach (var bad in new[] { "Name:up", "Na me", "Name;drop", ":desc", "a:b:c" }) Assert.Null(TableSorts.Parse(bad));
        Assert.False(TableSorts.Valid([new("Pesel")], TableCatalog.Contractors.Available([]).Select(c => c.Id)));
        Assert.True(TableSorts.Valid([new("Pesel")], TableCatalog.Contractors.Available(["ManageContractorPesel"]).Select(c => c.Id)));
        Assert.False(TableSorts.Valid([new("Name"), new("Name", true)], ["Name"]));
        Assert.False(TableSorts.Valid([new("A"), new("B"), new("C"), new("D")], ["A", "B", "C", "D"]));
    }

    [Fact]
    public async Task HeaderClickSort_IsSentToServer_ShiftAddsLevels_KeptForFilters_ClearedWithCompany()
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        Assert.Null(api.LastSearch!.Sort);
        await model.ChangeSort("Contractors", "Name", false);
        Assert.Equal(new[] { new TableSort("Name") }, api.LastSearch!.Sort); Assert.Equal(0, api.LastSearch.Offset);
        await model.ChangeSort("Contractors", "Name", false);
        Assert.Equal(new[] { new TableSort("Name", true) }, api.LastSearch.Sort);
        await model.ChangeSort("Contractors", "TaxId", true);
        Assert.Equal(new[] { new TableSort("Name", true), new TableSort("TaxId") }, model.ContractorSort);
        await model.ChangeSort("Contractors", "Pesel", false); // kolumna niewidoczna i bez prawa
        Assert.Equal(2, model.ContractorSort.Length);
        model.SearchText = "nowy filtr"; Assert.Equal(model.ContractorSort, api.LastSearch.Sort);
        for (var i = 0; i < 3; i++) await model.ChangeSort("Contractors", "Name", false);
        Assert.Empty(model.ContractorSort); Assert.Null(api.LastSearch.Sort);
        await model.ChangeSort("Contractors", "Name", false);
        await model.ChangeCompany(); model.SelectedCompany = model.Companies[1]; await model.OpenCompany(); await model.NavigateContractors();
        Assert.Empty(model.ContractorSort); Assert.Null(api.LastSearch.Sort);
    }

    [Fact]
    public async Task Workspace_AutomaticallyLoads_ReadOnlyCannotWrite_ExplicitEditUsesOriginalVersion()
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        Assert.Single(model.Contractors); Assert.Equal(1, api.SearchCalls); Assert.True(api.LastSearch!.Active);
        Assert.Equal(101, api.LastSearch.Limit); Assert.Contains("AddressCity", api.LastSearch.VisibleColumns!);
        Assert.Contains("Użytkownik: fixture", model.StatusBarText); Assert.Contains("Firma: Firma A", model.StatusBarText);
        Assert.Contains("Sesja do:", model.StatusBarText);
        Assert.False(model.CanShowSelectedContractor); Assert.False(model.CanEditSelectedContractor);
        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor();
        Assert.True(model.IsContractorReadOnly); Assert.False(model.Card!.CanModifyContractor); Assert.False(model.Card!.CanSaveContractor);
        Assert.True(model.Card!.CanStartContractorEdit); var version = model.Card!.Editor!.RowVersion;
        await model.Card!.SaveContractor(); await model.Card!.AcceptIdentifierWarning(); model.Card!.NewDetail(); await model.Card!.AddAddressType();
        Assert.Equal(0, api.Writes); Assert.False(model.Card!.IsDetailEditing);
        await model.StartContractorEdit(); Assert.False(model.IsContractorReadOnly); Assert.True(model.Card!.CanSaveContractor);
        Assert.Equal(version, model.Card!.Editor!.RowVersion);
        await model.Logout(); Assert.Empty(model.StatusBarText); Assert.Empty(model.Contractors);
    }

    [Fact]
    public async Task Reader_HasPreview_ButCannotExecuteEditingOperations()
    {
        var api = new WorkspaceTestApi { Editable = false }; using var model = await Open(api);
        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor();
        Assert.True(model.IsContractorReadOnly); Assert.False(model.Card!.CanStartContractorEdit); Assert.Empty(model.Card!.DetailEditableColumns);
        await model.StartContractorEdit(); await model.Card!.SaveContractor(); Assert.Equal(0, api.Writes);
        model.CancelEditor(); model.NewContractorManually(); Assert.False(model.IsEditing);
    }

    // ADR-062: podgląd — podsumowanie nad zakładkami i zakładka Adresy (bez „Dane główne”); edycja na dane główne,
    // a wybrana w podglądzie zakładka przechodzi do edycji. Numery tożsamości kontrahenta z dokumentami zablokowane.
    [Fact]
    public async Task Card_PreviewSummaryAboveTabs_IdentityLockedWithDocuments()
    {
        var api = new WorkspaceTestApi { ContractorHasDocuments = true }; using var model = await Open(api);
        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor();
        Assert.True(model.Card!.IsContractorPreview); Assert.True(model.Card!.IsAddressesTab); Assert.False(model.Card!.IsMainTabAvailable);
        Assert.False(model.Card!.IsContractorForm); Assert.False(model.Card!.ShowContractorFacts); Assert.NotEmpty(model.Card!.DetailRows);
        Assert.Contains("BuildingNo", model.Card!.DetailEditableColumns); Assert.DoesNotContain("AddressType", model.Card!.DetailEditableColumns); // komórki pozycji w podglądzie
        await model.Card!.WriteDetailCell(model.Card!.DetailTableRows[0], "BuildingNo", "14");
        Assert.Equal("14", Assert.Single(api.DetailWrites).Data.BuildingNo); Assert.True(model.IsContractorReadOnly);
        Assert.Equal(["Dane", "Numery", "Adres"], model.Card!.ContractorPreview.Select(x => x.Title));
        Assert.Equal(["NIP", "IDWew"], model.Card!.ContractorPreview[1].Facts.Select(x => x.Label));
        var address = Assert.Single(model.Card!.ContractorPreview[2].Facts); // tylko rejestrowy, bez korespondencyjnego
        Assert.Equal(("ul. Fikcyjna 12A/4, 00-001 Testowo", true), (address.Value, address.Note!.StartsWith("(rejestrowy", StringComparison.Ordinal)));

        await model.StartContractorEdit();
        Assert.True(model.Card!.IsMainTab); Assert.True(model.Card!.IsMainTabAvailable); Assert.True(model.Card!.IsContractorForm);
        Assert.False(model.Card!.CanModifyTaxId); Assert.False(model.Card!.CanModifyKsefIdWew); Assert.True(model.Card!.CanModifyVatEuId);
        Assert.True(model.Card!.CanModifyContractor); Assert.Contains("załóż nowego kontrahenta", model.Card!.IdentityLockNotice);
        model.CancelEditor();

        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor();
        model.Card!.SelectedTab = 2; await Task.Yield();
        await model.StartContractorEdit(); Assert.True(model.Card!.IsContactsTab); model.CancelEditor();

        api.ContractorHasDocuments = false;
        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor(); await model.StartContractorEdit();
        Assert.True(model.Card!.CanModifyTaxId); Assert.Empty(model.Card!.IdentityLockNotice);

        var row = model.Contractors[0] with { HasDocuments = true, IdentifierWarnings = new() { ["TaxId"] = "Błędna suma kontrolna." } };
        Assert.Contains("nowego kontrahenta", model.ContractorCellLock(row, "TaxId"));
        Assert.Null(model.ContractorCellLock(row, "Name")); Assert.Null(model.ContractorCellLock(row, "VatEuId"));
        Assert.Contains("nowego kontrahenta", model.ContractorCellLock(row with { CountryCode = "DE" }, "VatEuId"));
        Assert.Null(model.ContractorCellLock(model.Contractors[0], "TaxId"));
        Assert.Equal("Błędna suma kontrolna.", model.ContractorCellWarning(row, "TaxId"));
        Assert.Null(model.ContractorCellWarning(row, "Name"));
    }

    // ADR-062: komórka adresu rejestrowego — „widziana” wartość z adresu wiersza, adres z odpowiedzi trafia do wiersza.
    [Fact]
    public async Task AddressCell_WritesRegisteredAddress_AndRowShowsServerAddress()
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        Assert.Contains("AddressCity", model.ContractorEditableColumns);
        api.FieldWrite = value => new(new ContractorResponse(1, WorkspaceTestApi.A, "FIXTURE", "Dane fikcyjne", "PL", RowVersion: "AAAAAAAAAAI=")
        { RegisteredAddress = new(null, null, null, null, null, value.Value, null, "PL", true, true) });
        await model.WriteContractorCell(model.Contractors[0], "AddressCity", " Testowo ");
        var write = Assert.Single(api.FieldWrites);
        Assert.Equal(("AddressCity", "Testowo", (string?)null), (write.Field, write.Value, write.Seen));
        Assert.Equal("Testowo", model.Contractors[0].RegisteredAddress?.City);
        await model.WriteContractorCell(model.Contractors[0], "AddressCity", "Testowo");
        Assert.Single(api.FieldWrites); // bez zmiany — bez zapisu
    }

    [Fact]
    public async Task FiltersAndColumns_ReloadFromTop_WithChunkLimit()
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        model.SearchText = "nowy filtr"; Assert.Equal("nowy filtr", api.LastSearch!.Query); Assert.Equal(0, api.LastSearch.Offset);
        Assert.Equal(MainViewModel.TableChunk + 1, api.LastSearch.Limit);
        Assert.True(api.LastSearch.Active);
        model.ShowInactiveContractors = true; Assert.Null(api.LastSearch.Active);
        await model.ChangeColumnVisibility("Contractors", "Regon", true);
        foreach (var id in model.ContractorColumns.Select(c => c.Id).Where(id => id != "Regon").ToArray()) await model.ChangeColumnVisibility("Contractors", id, false);
        Assert.Equal(new[] { "Regon" }, api.LastSearch.VisibleColumns);
        Assert.False(model.HasMoreContractors); await model.LoadMoreContractors(); Assert.Equal(0, api.LastSearch.Offset);
    }

    [Fact]
    public async Task ObsoleteResponsesCannotRestoreOldCompanyOrOldFilter()
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        var old = new TaskCompletionSource<ContractorResponse[]>(); api.PendingSearch = old.Task;
        var load = model.LoadContractors(); Assert.True(model.IsContractorLoading);
        api.PendingSearch = null; model.SearchText = "new"; Assert.Single(model.Contractors);
        old.SetResult([new(99, WorkspaceTestApi.A, "OLD", "Old", "PL")]); await load;
        Assert.DoesNotContain(model.Contractors, c => c.Code == "OLD");
        old = new(); api.PendingSearch = old.Task; load = model.LoadContractors();
        await model.ChangeCompany(); Assert.Empty(model.Contractors); Assert.Empty(model.CurrentCompany);
        api.PendingSearch = null; model.SelectedCompany = model.Companies[1]; await model.OpenCompany(); await model.NavigateContractors();
        old.SetResult([new(99, WorkspaceTestApi.A, "OLD", "Old", "PL")]); await load;
        Assert.Equal(WorkspaceTestApi.B, Assert.Single(model.Contractors).CompanyId);
    }
    [Theory]
    [InlineData(401, null)]
    [InlineData(403, null)]
    [InlineData(403, "user_password_change_required")]
    public async Task LoadingAuthorizationFailureNotifiesBindingsAfterRemovingPreviousContext(int status, string? code)
    {
        var api = new WorkspaceTestApi(); using var model = await Open(api);
        var notifiedAfterClear = false;
        model.PropertyChanged += (_, _) => { if (!model.IsWorkspace) notifiedAfterClear = true; };
        api.SearchError = new ApiException(status, "Odmowa") { Code = code };
        await model.LoadContractors();
        Assert.True(notifiedAfterClear); Assert.Empty(model.Contractors); Assert.False(model.IsWorkspace);
        Assert.Equal(status == 401, model.IsLogin);
        Assert.Equal(code != null, model.IsOwnPasswordChange);
    }
    internal static async Task<MainViewModel> Open(WorkspaceTestApi api, ILoginPreferencesStore? preferences = null)
    {
        var model = new MainViewModel(_ => api, preferencesStore: preferences) { UserName = "fixture" }; await model.Login("memory-only");
        model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors(); return model;
    }
}

internal class WorkspaceTestApi : IVatowiecApiClient
{
    public readonly OwnFieldFake Own = new();
    public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => Own.Read(place, recordId);
    public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => Own.Save(place, recordId, value);
    public static readonly Guid A = Guid.Parse("cccccccc-0000-4000-8000-000000000001");
    public static readonly Guid B = Guid.Parse("cccccccc-0000-4000-8000-000000000002");
    public bool Editable = true;
    public string[] AdditionalPermissions = [];
    public CurrencyResponse[] CurrencyData = [new(A, "EUR", "Waluta testowa", true, "AAAAAAAAAAE=")];
    public Func<CurrencyActivityRequest, CurrencyActivityResponse>? CurrencyActivity;
    public int Writes, SearchCalls;
    public ContractorSearchRequest? LastSearch;
    public TableViewRequest? SavedView;
    public string? LastSavedTable;
    public List<TableViewRequest> LayoutWrites = [];
    public Func<Task>? BeforeTableSave;
    public Exception? TableSaveError;
    public Task<ContractorResponse[]>? PendingSearch;
    public ApiException? SearchError;
    private readonly Dictionary<string, TableViewResponse> views = [];
    private readonly Guid userId = Guid.NewGuid();
    // ADR-059: atrapa sprawdzenia w GUS (dane fikcyjne) — zrzuty karty i zakładki Weryfikacje.
    // Status VAT dostawców przed JPK (uwaga właściciela 2026-12-13): fikcyjny dostawca.
    public Task<JpkVatPreviewResponse> JpkVatPreview(Guid companyId, JpkVatFileRequest value) =>
        Task.FromResult(new JpkVatPreviewResponse("JPK_V7M", value.Period, 1, true, true, true, null, null, new JpkVatDeclarationInput(), null,
            [], [], 0, 0, 0m, 0m, 0, [], []));
    public Task<VatSupplierItem[]> VatSuppliers(Guid companyId, int from, int to) =>
        Task.FromResult(new[] { new VatSupplierItem(5, "ALFA", "Fikcyjna Alfa sp. z o.o.", "PL", "1234563218", null, "AAAAAAAAAAE=", 2, "MfStatus", null, null) });
    // ADR-092 §11.9: historia nazwy i historia zmian na karcie (dane fikcyjne).
    public ContractorNameItem[] NameItems = [];
    public Task<ContractorNameItem[]> ContractorNames(Guid companyId, int contractorId) => Task.FromResult(NameItems);
    public ContractorChangeItem[] ChangeItems = [];
    public Task<ContractorChangesResponse> ContractorChanges(Guid companyId, int contractorId, int offset, int limit) =>
        Task.FromResult(new ContractorChangesResponse(contractorId, ChangeItems.Skip(offset).Take(limit).ToArray(), ChangeItems.Length > offset + limit));
    public readonly List<VerificationResponse> VerificationHistory = [];
    public Task<VerificationResponse[]> Verifications(Guid companyId, int id, int offset = 0) => Task.FromResult(VerificationHistory.ToArray());
    public Task<VerificationResponse> Verify(Guid companyId, int id, VerificationRequest value)
    {
        var now = DateTimeOffset.UtcNow;
        var result = new VerificationResponse(Guid.NewGuid(), companyId, id, null, "GUS", value.Operation, "Mock", value.TaxId ?? "1234563218", null, null, null, now, now,
            "Information", "Completed", null, "MOCK — dane fikcyjne", null,
            new(Name: "Fikcyjna Alfa sp. z o.o.", Regon: "123456785", Street: "ul. Fikcyjna", BuildingNo: "1", PostalCode: "00-001", City: "Testowo", CountryCode: "PL"),
            "test-adapter", "test-rule", false);
        VerificationHistory.Insert(0, result); return Task.FromResult(result);
    }
    // ADR-060: fikcyjne adresy kontrahenta — tabela pozycji i zwarty formularz na zrzutach.
    public Task<AddressTypeResponse[]> AddressTypes(Guid companyId) =>
        Task.FromResult(new[] { new AddressTypeResponse(1, "Adres rejestrowy"), new AddressTypeResponse(2, "Adres korespondencyjny") });
    private DetailResponse[] FixtureAddresses(Guid companyId, int contractorId) => [
        new(11, companyId, contractorId, "addresses", new() { AddressTypeId = 1, Street = "ul. Fikcyjna", BuildingNo = "12A", ApartmentNo = "4",
            PostalCode = "00-001", City = "Testowo", CountryCode = "PL", IsDefault = true }, "AAAAAAAAAAE="),
        new(12, companyId, contractorId, "addresses", new() { AddressTypeId = 2, Name = "Oddział", Street = "ul. Próbna", BuildingNo = "7",
            PostalCode = "11-222", City = "Przykładowo", CountryCode = "PL", ValidFrom = new DateOnly(2025, 1, 1) }, "AAAAAAAAAAE=")];
    public Task<DetailResponse[]> Details(Guid companyId, int contractorId, string kind, int offset = 0, int limit = 50) =>
        Task.FromResult(kind == "addresses" && offset == 0 ? FixtureAddresses(companyId, contractorId)
            : kind == "bank-accounts" && offset == 0 && BankAccountsByContractor.TryGetValue(contractorId, out var accounts) ? accounts : []);
    // ADR-066: rachunki kontrahentów (domyślny rachunek sprzedawcy przy przelewie).
    public Dictionary<int, DetailResponse[]> BankAccountsByContractor = [];
    public List<DetailWriteRequest> DetailWrites = [];
    public Task<DetailResponse> SaveDetail(Guid companyId, int contractorId, string kind, DetailWriteRequest value, bool isNew)
    { DetailWrites.Add(value); return Task.FromResult(new DetailResponse(value.Id, companyId, contractorId, kind, value.Data, "AAAAAAAAAAI=")); }
    public Task<DetailResponse> Detail(Guid companyId, int contractorId, string kind, int id) =>
        Task.FromResult(FixtureAddresses(companyId, contractorId).Single(x => x.Id == id));
    // „Dodaj firmę”: zlecenie gotowe przy pierwszym sprawdzeniu.
    public CompanyOperationResponse? Provisioned;
    public Task<ServerProfileResponse[]> ServerProfiles() => Task.FromResult<ServerProfileResponse[]>([new("LocalWindows", "serwer testowy")]);
    public Task<CompanyOperationResponse> ProvisionCompany(ProvisionCompanyRequest value) => Task.FromResult(Provisioned = new(value.OperationKey, "Provision", Guid.NewGuid(), value.CompanyName,
        "Requested", "Pending", 0, null, "fixture", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, "v1"));
    public Task<CompanyOperationResponse[]> CompanyOperations(int offset) => Task.FromResult<CompanyOperationResponse[]>(Provisioned is { } row ? [row with { Stage = "Ready", Status = "Completed" }] : []);
    public Task<SessionResponse> Login(string u, string p) => Task.FromResult(new SessionResponse(u, Expires ?? DateTimeOffset.UtcNow.AddHours(1), true, UserId: userId));
    public Task<CompanyResponse[]> Companies() => Task.FromResult(new[] { A, B }.Select((id, i) =>
        new CompanyResponse(id, "Firma " + (i == 0 ? "A" : "B"), Editable ? ["ViewProfile", "ViewContractors", "EditContractors", "ViewExchangeRates", .. AdditionalPermissions] : ["ViewProfile", "ViewContractors"])).ToArray());
    public Task<CompanyProfileResponse> Profile(Guid id) => Task.FromResult(new CompanyProfileResponse(id, id == A ? "Firma A" : "Firma B", null, null));
    public Task<ContractorResponse[]> Contractors(Guid id, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) =>
        Task.FromResult<ContractorResponse[]>([new(1, id, "FIXTURE", "Dane fikcyjne", "PL", RowVersion: "AAAAAAAAAAE=")]);
    // ADR-079: słownik form działalności — edytor wyboru w komórce tabeli kontrahentów.
    public ContractorDictionaryItemResponse[] LegalForms = [];
    public Task<ContractorDictionaryItemResponse[]> ContractorDictionary(Guid companyId, string name) => Task.FromResult(name == ContractorDictionaries.LegalForms ? LegalForms : []);
    public List<ContractorFieldWriteRequest> FieldWrites = [];
    public Func<ContractorFieldWriteRequest, ContractorFieldWriteResponse>? FieldWrite;
    public Task<ContractorFieldWriteResponse> WriteContractorField(Guid companyId, int contractorId, ContractorFieldWriteRequest value)
    { FieldWrites.Add(value); return Task.FromResult(FieldWrite!(value)); }
    public ContractorColumnValuesRequest? LastValues;
    public Task<TableColumnValuesResponse> ContractorColumnValues(Guid companyId, ContractorColumnValuesRequest value)
    {
        LastValues = value;
        return Task.FromResult(new TableColumnValuesResponse(value.Column, [new("FIXTURE", 3), new("INNY", 1), new(null, 2)], false));
    }
    public Task<ContractorResponse[]> SearchContractors(Guid companyId, ContractorSearchRequest value, CancellationToken ct)
    { SearchCalls++; LastSearch = value; if (SearchError != null) throw SearchError; return PendingSearch ?? Contractors(companyId); } // Deliberately ignores cancellation: generation guards must still work.
    public string? ContractorCode = "FIXTURE";
    public bool ContractorHasDocuments;
    public Task<ContractorResponse> Contractor(Guid id, int contractor) => Task.FromResult(new ContractorResponse(contractor, id, ContractorCode, "Dane fikcyjne", "PL",
        "1234563218", RowVersion: "AAAAAAAAAAE=", KsefIdWew: "1234563218-00001")
    { HasDocuments = ContractorHasDocuments });
    public Func<ContractorWriteRequest, ContractorResponse>? ContractorSave;
    public Task<ContractorResponse> SaveContractor(Guid id, ContractorWriteRequest value, bool create)
    { Writes++; return ContractorSave is { } save ? Task.FromResult(save(value)) : throw new InvalidOperationException("Unexpected write"); }
    // ADR-061: okienka stron dokumentu — dane z kartoteki (fikcyjne), kod jak w ContractorCode.
    public List<DocumentPartyViewsRequest> PartyViewRequests = [];
    // Dane własnej firmy (kontrahent 0) — podmiana, np. firma bez NIP (ostrzeżenie przy nowym dokumencie).
    public DocumentPartyView? OwnCompanyView;
    // ADR-092 §11.20: parametry podatkowe do pierwszych kroków na pulpicie (null — jak starsze API bez tej metody).
    public CompanyTaxSettingsResponse? TaxSettingsData;
    public Task<CompanyTaxSettingsResponse> TaxSettings(Guid companyId) =>
        TaxSettingsData is { } tax ? Task.FromResult(tax with { CompanyId = companyId }) : throw new NotSupportedException();
    public Task<DocumentPartyView[]> DocumentPartyViews(Guid companyId, DocumentPartyViewsRequest value)
    {
        PartyViewRequests.Add(value);
        return Task.FromResult(value.ContractorIds.Select(id => id == 0 && OwnCompanyView is { } own ? own : new DocumentPartyView(id, "Dane fikcyjne", "ul. Fikcyjna 1, 00-001 Testowo, PL", null)
        { Code = id == 0 ? null : ContractorCode, CountryCode = "PL", TaxId = "1234563218" }).ToArray());
    }
    public Task<TableViewResponse> TableView(Guid id, string table) => Task.FromResult(views.GetValueOrDefault(table) ?? (Own.Fields.Length == 0 ? TableCatalog.Factory(table, []) : Own.View(table)));
    public async Task<TableViewResponse> SaveTableView(Guid id, string table, TableViewRequest value, bool global)
    {
        SavedView = value; LastSavedTable = table;
        LayoutWrites.Add(value);
        if (BeforeTableSave != null) await BeforeTableSave();
        if (TableSaveError != null) throw TableSaveError;
        var current = await TableView(id, table);
        if (value.Reset) { views.Remove(table); return TableCatalog.Factory(table, []); }
        return views[table] = current with
        {
            PageSize = value.PageSize ?? current.PageSize,
            VisibleColumns = value.Columns ?? current.VisibleColumns,
            ColumnOrder = value.ColumnOrder ?? current.ColumnOrder,
            ColumnWidths = value.ColumnWidths ?? current.ColumnWidths,
            Source = global ? "Installation" : "User",
            UserVersion = Guid.NewGuid().ToString()
        };
    }
    public Task Logout() => Task.CompletedTask;
    // ADR-049: dokumenty i słowniki dokumentów (DocumentDesktopTests).
    public List<DocumentWriteRequest> SavedDocuments = [];
    public List<DocumentDictionaryWriteRequest> SavedDictionaryRows = [];
    public DocumentListItem[] DocumentList = [new(7, 1, "FS", "Sale", "FV 1/2026", "S/1", new(2026, 11, 2), null, "PLN", 123m, null, "Usługa", 1, "Dane fikcyjne", "AAAAAAAAAAE=")];
    public Task<DocumentLookups> DocumentLookups(Guid companyId) => Task.FromResult(new DocumentLookups(
        [new(1, "FS", "Faktura sprzedaży", "Sale", DocumentInvoiceKind, null, null, true), .. HasPurchaseKind ? new DocumentKindItem[] { new(2, "FZ", "Faktura zakupu", "Purchase", "VAT", null, null, true) } : []],
        [new(1, "Seller", "Sprzedawca", true), new(2, "Buyer", "Nabywca", true)], [new(1, "COR", "Korekta", true)],
        [new(1, "DESC", "Dodatkowy opis", true)], [new(4, "LINE", "Kurs dla pozycji", true)], [new(1, "23", 23m, "23%", true)],
        [new(1, "KR", "Transakcja krajowa", true)], [], [], AccountingCategoryList, [], [new("TRANSFER", "Przelew", 6, true)], ["PLN", "EUR"])
    { KsefSending = KsefSending });
    public string? DocumentInvoiceKind = "VAT";
    public bool HasPurchaseKind;
    public DocumentLookupItem[] AccountingCategoryList = [];
    public List<DocumentSearchRequest> DocumentSearches = [];
    public List<DocumentColumnValuesRequest> DocumentValueRequests = [];
    public virtual Task<DocumentListItem[]> SearchDocuments(Guid companyId, DocumentSearchRequest value)
    {
        DocumentSearches.Add(value);
        return Task.FromResult(DocumentList.Skip(value.Offset).Take(value.Limit).ToArray());
    }
    // ADR-079 §9: liczba dokumentów na pasek stanu (null — jak starsze API bez tej metody).
    public TableCountResponse? DocumentCount;
    public Task<TableCountResponse> CountDocuments(Guid companyId, DocumentSearchRequest value) =>
        DocumentCount is { } count ? Task.FromResult(count) : throw new NotSupportedException();
    public Task<TableColumnValuesResponse> DocumentColumnValues(Guid companyId, DocumentColumnValuesRequest value)
    {
        DocumentValueRequests.Add(value);
        return Task.FromResult(new TableColumnValuesResponse(value.Column, [new("FS", DocumentList.Length)], false));
    }
    // Dokument zwracany przy otwarciu (null — domyślny).
    public DocumentResponse? OpenedDocument;
    // Osobna treść dokumentów, gdy test używa kilku naraz.
    public Dictionary<int, DocumentResponse> DocumentContents = [];
    public Task<DocumentResponse> Document(Guid companyId, int documentId) => Task.FromResult(DocumentContents.GetValueOrDefault(documentId) ?? OpenedDocument ?? new DocumentResponse(documentId, companyId,
        new DocumentData(new DocumentHeaderData(1, Number: "FV 1/2026"), Lines: [new(1, Name: "Usługa", NetAmount: 100m)]), "FV1/2026",
        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE="));
    public Task<DocumentResponse> SaveDocument(Guid companyId, int? documentId, DocumentWriteRequest value)
    {
        SavedDocuments.Add(value);
        var saved = new DocumentResponse(documentId ?? 8, companyId, value.Data, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAI=");
        if (KeepNewDocuments && documentId is null && DocumentList.All(x => x.Id != 8))
        {
            DocumentContents[8] = saved;
            DocumentList = [DocumentPatchFake.Row(saved, new DocumentListItem(8, 1, "FS", "Sale", null, null, null, null, null, null, null, null, null, null, saved.RowVersion)), .. DocumentList];
        }
        return Task.FromResult(saved);
    }
    // ADR-092 §11.19: nowy dokument jest od razu na liście.
    public bool KeepNewDocuments;
    public Task DeleteDocument(Guid companyId, int documentId, string rowVersion, DocumentAgreement? agreement = null, bool ask = false)
    {
        Removals.Add((documentId, agreement, ask));
        if (RemovalQuestion is { } question && agreement?.Token != question.Token) throw new ApiException(409, "Potwierdź.") { Code = DocumentConfirmation.Code, Confirmation = question };
        DocumentList = [.. DocumentList.Where(x => x.Id != documentId)]; return Task.CompletedTask;
    }
    // ADR-092 §11.29: usuwanie wielu dokumentów naraz; RemovalAnswer — odmowa serwera, a domyślnie pytanie „zgoda-<Id>”.
    public Func<DocumentRemovalItem, bool, DocumentRemovalResult?>? RemovalAnswer;
    public List<DocumentRemovalRequest> RemovalBatches = [];
    public Task<DocumentRemovalResult[]> RemoveDocuments(Guid companyId, DocumentRemovalRequest value)
    {
        Assert.InRange(value.Items.Length, 1, DocumentBatchRequest.MaxItems);
        RemovalBatches.Add(value);
        List<DocumentRemovalResult> results = [];
        foreach (var item in value.Items)
        {
            if (RemovalAnswer?.Invoke(item, value.Preview) is { } answer) { results.Add(answer); continue; }
            if (value.Preview || item.Agreement != $"zgoda-{item.DocumentId}") { results.Add(new(item.DocumentId, Questions: new($"zgoda-{item.DocumentId}", [new("document_removal", "Usunąć?") { InRegisters = true }]))); continue; }
            DocumentList = [.. DocumentList.Where(x => x.Id != item.DocumentId)];
            results.Add(new(item.DocumentId, true));
        }
        return Task.FromResult(results.ToArray());
    }
    // ADR-092 §11.24: pytanie serwera przed usunięciem.
    public DocumentConfirmation? RemovalQuestion;
    public List<(int Id, DocumentAgreement? Agreement, bool Ask)> Removals = [];
    // ADR-092: zapis pojedynczych pól z tabeli i liczby przy miesiącach.
    public List<DocumentFieldsRequest> DocumentPatches = [];
    // Odpowiedź serwera po chwili, jak w prawdziwej pracy.
    public TimeSpan PatchDelay;
    public async Task<DocumentFieldsResponse> PatchDocument(Guid companyId, int documentId, DocumentFieldsRequest value)
    {
        if (PatchDelay > TimeSpan.Zero) await Task.Delay(PatchDelay);
        var index = Array.FindIndex(DocumentList, x => x.Id == documentId);
        var (saved, response) = DocumentPatchFake.Apply(Document(companyId, documentId).Result, DocumentList[index], value, CatalogProducts);
        DocumentPatches.Add(value); DocumentList[index] = response.Item;
        if (DocumentContents.ContainsKey(documentId)) DocumentContents[documentId] = saved; else OpenedDocument = saved;
        return response;
    }
    // ADR-092 §4.7: zapis hurtowy na DocumentContents; BatchAnswer — odpowiedź zamiast zapisu, LoseBatchResponse — zapisano, ale odpowiedź przepadła.
    public List<DocumentBatchRequest> DocumentBatches = [];
    public Func<DocumentBatchItem, DocumentBatchResult?>? BatchAnswer;
    public bool LoseBatchResponse;
    private readonly Dictionary<Guid, DocumentBatchResult> batchSaved = [];
    public async Task<DocumentBatchResult[]> BatchDocuments(Guid companyId, DocumentBatchRequest value)
    {
        Assert.InRange(value.Items.Length, 1, DocumentBatchRequest.MaxItems);
        DocumentBatches.Add(value);
        List<DocumentBatchResult> results = [];
        foreach (var item in value.Items)
        {
            if (batchSaved.TryGetValue(item.Request.OperationId, out var replay)) { results.Add(replay); continue; }
            if (BatchAnswer?.Invoke(item) is { } answer) { results.Add(answer); continue; }
            var index = Array.FindIndex(DocumentList, x => x.Id == item.DocumentId);
            try
            {
                var (saved, response) = DocumentPatchFake.Apply(await Document(companyId, item.DocumentId), DocumentList[index], item.Request, CatalogProducts);
                results.Add(new(item.DocumentId, response));
                if (value.Preview) continue;
                DocumentContents[item.DocumentId] = saved; DocumentList[index] = response.Item; batchSaved[item.Request.OperationId] = results[^1];
            }
            catch (ApiException error) { results.Add(new(item.DocumentId, Code: error.Code, Message: error.Message)); }
        }
        if (LoseBatchResponse && !value.Preview) { LoseBatchResponse = false; throw new HttpRequestException("fikcyjny brak odpowiedzi"); }
        return [.. results];
    }
    // ADR-092 §4.7 B: kartoteka towarów — powiązane pozycje i te o tej samej nazwie.
    public ProductDefaults[] CatalogProducts = [];
    public Task<ProductDefaults> DocumentProduct(Guid companyId, int productId) => Task.FromResult(CatalogProducts.Single(x => x.Id == productId));
    public Task<DocumentCatalogLine[]> DocumentCatalog(Guid companyId, DocumentCatalogRequest value) => Task.FromResult<DocumentCatalogLine[]>([.. value.DocumentIds.SelectMany(id =>
        (DocumentContents[id].Data.Lines ?? []).Select((x, i) => (Line: x, Place: i + 1, Product: CatalogProducts.FirstOrDefault(p => x.ProductId is null ? p.Name == x.Name : p.Id == x.ProductId)))
            .Where(x => x.Product is not null).Select(x => new DocumentCatalogLine(id, DocumentContents[id].RowVersion, x.Place, x.Line.Name, x.Product!.Id, x.Product.Label, x.Line.ProductId is null ? ProductMatches.Name : null,
                x.Line.VatRateId is { } r && x.Product.VatRateId is { } e && r != e ? "23%" : null, x.Line.VatRateId is { } r2 && x.Product.VatRateId is { } e2 && r2 != e2 ? "8%" : null)))]);
    public Task<DocumentListItem> DocumentRow(Guid companyId, int documentId) => Task.FromResult(DocumentList.Single(x => x.Id == documentId));
    public DocumentDictionaryRow[] MoreRegisters = [];
    public List<DocumentMonthsRequest> MonthRequests = [];
    public DocumentMonthCount[] MonthCounts = [];
    public Task<DocumentMonthCount[]> DocumentMonths(Guid companyId, DocumentMonthsRequest value) { MonthRequests.Add(value); return Task.FromResult(MonthCounts); }
    // ADR-079: stan ewidencji VAT dokumentu dla edycji komórek (null — jak starsze API: brak tej metody).
    public VatDocumentRegister? VatState;
    public Task<VatDocumentRegister> VatEntryState(Guid companyId, int documentId) => VatState is { } state ? Task.FromResult(state) : throw new NotSupportedException();
    // ADR-065: wizualizacja PDF dokumentów (domyślnie — brak danych FA(3)).
    public Dictionary<int, DocumentPdfCheck> DocumentPdfChecks = [];
    public List<int> DocumentPdfs = [];
    public Task<DocumentPdfCheck> DocumentPdfCheck(Guid companyId, int documentId) => Task.FromResult(DocumentPdfChecks.TryGetValue(documentId, out var check)
        ? check : new DocumentPdfCheck(documentId, false, DocumentPdfSources.Document, null, ["Brak numeru faktury (P_2)."]));
    public Task<DocumentPdfFile> DocumentPdf(Guid companyId, int documentId)
    {
        DocumentPdfs.Add(documentId);
        return Task.FromResult(new DocumentPdfFile("%PDF-fikcyjny"u8.ToArray(), DocumentPdfChecks[documentId].Source!));
    }
    public Task<DocumentDictionaryDefinition[]> DocumentDictionaryDefinitions(Guid companyId) => Task.FromResult(Vatowiec.SharedContracts.DocumentDictionaries.All);
    // Odpowiedź serwera po narysowaniu ekranu (null — od razu).
    public TimeSpan? DictionaryDelay;
    public async Task<DocumentDictionaryRow[]> DocumentDictionaryRows(Guid companyId, string name, string? text = null, int offset = 0, int limit = 1000)
    {
        if (DictionaryDelay is { } delay) await Task.Delay(delay);
        return await DictionaryRows(name);
    }
    private Task<DocumentDictionaryRow[]> DictionaryRows(string name) =>
        Task.FromResult<DocumentDictionaryRow[]>(name switch
        {
            "VatRates" => [new(1, new() { ["Code"] = "23", ["Rate"] = "23.00", ["Name"] = "23%", ["IsActive"] = "true" }, "AAAAAAAAAAE=")],
            "NumberingSeries" => [new(5, new() { ["Code"] = "FS", ["Name"] = "Faktury", ["Pattern"] = "{NR}/{RRRR}", ["CheckContinuity"] = "true", ["IsActive"] = "true" }, "AAAAAAAAAAE=")],
            "DocumentKinds" => [new(1, new() { ["Symbol"] = "FS", ["Name"] = "Faktura sprzedaży", ["Direction"] = "Sale", ["DocumentNumberSeriesId"] = "5", ["IsActive"] = "true" }, "AAAAAAAAAAE=")],
            "ProductGroups" => [new(4, new() { ["Code"] = "USL", ["Name"] = "Usługi", ["IsActive"] = "true" }, "AAAAAAAAAAE=")],
            "VatRegisters" => [new(1, new() { ["Code"] = "SPRZEDAZ", ["Name"] = "Sprzedaż", ["Kind"] = "Sale", ["IsActive"] = "true" }, "AAAAAAAAAAE="), .. MoreRegisters],
            "Products" => [.. Enumerable.Range(1, ProductCount).Select(i => new DocumentDictionaryRow(i, new()
            {
                ["Code"] = $"T{i}", ["Name"] = $"Towar {i}", ["ProductType"] = "Service", ["ProductGroupId"] = i == 1 ? "4" : null, ["IsActive"] = "true"
            }, "AAAAAAAAAAE="))],
            _ => []
        });
    public int ProductCount = 1;
    // ADR-079 §10: Rejestry VAT i Deklaracje w teście wspólnego szablonu ekranów (puste listy).
    public VatEntryTableItem[] VatEntryRows = [];
    public readonly List<VatEntrySearchRequest> VatEntrySearches = [];
    public Task<VatEntryTableItem[]> SearchVatEntries(Guid companyId, VatEntrySearchRequest value)
    {
        VatEntrySearches.Add(value);
        return Task.FromResult(VatEntryRows);
    }
    // ADR-092 krok 6: listy do ujęcia, księga i liczby przy miesiącach.
    public VatPendingDocument[] VatPendingRows = [];
    public Task<VatPendingDocument[]> VatPending(Guid companyId, VatPendingRequest value) => Task.FromResult(VatPendingRows);
    public KpirEntryItem[] KpirRows = [];
    public (KpirTotals Month, KpirTotals Year)? KpirSums;
    // ADR-092 §11.17: wpisy dokumentu dla odsyłacza z listy (domyślnie — jak starsze API).
    public bool HasLedgerState;
    public Task<KpirDocumentEntries> KpirState(Guid companyId, int documentId) => HasLedgerState
        ? Task.FromResult(new KpirDocumentEntries(documentId, [.. KpirRows.Where(x => x.DocumentId == documentId)])) : throw new NotSupportedException();
    public Task<KpirMonthResponse> KpirMonth(Guid companyId, int from, int to) => Task.FromResult(new KpirMonthResponse(from, KpirRows,
        KpirSums?.Month ?? KpirTotals.Of(KpirRows.Select(x => x.Entry)), KpirSums?.Year ?? KpirTotals.Of(KpirRows.Select(x => x.Entry)), null, null, to));
    public RevenueEntryItem[] RevenueRows = [];
    public Task<RevenueMonthResponse> RevenueMonth(Guid companyId, int from, int to) => Task.FromResult(new RevenueMonthResponse(from, RevenueRows, [], [], null, null, to, null));
    public DocumentMonthCount[] PendingMonths = [];
    public Task<DocumentMonthCount[]> VatPendingMonths(Guid companyId, VatPendingRequest value) => Task.FromResult(PendingMonths);
    public Task<DocumentMonthCount[]> KpirPendingMonths(Guid companyId, int from, int to) => Task.FromResult(PendingMonths);
    public Task<DocumentMonthCount[]> RevenuePendingMonths(Guid companyId, int from, int to) => Task.FromResult(PendingMonths);
    public Task<DocumentMonthCount[]> KsefInvoiceMonths(Guid companyId, KsefInvoiceSearchRequest value) => Task.FromResult(PendingMonths);
    public virtual Task<VatEntryTotals> VatEntryTotals(Guid companyId, VatEntrySearchRequest value) => Task.FromResult(new VatEntryTotals(0, 0, [], 0));
    public DeclarationResponse[] DeclarationList = [];
    public Task<DeclarationResponse[]> Declarations(Guid companyId) => Task.FromResult(DeclarationList);
    public Task<DeclarationSubmissionOptionsResponse> DeclarationSubmissionOptions(Guid companyId, int id) => Task.FromResult(new DeclarationSubmissionOptionsResponse(id,
        DeclarationGatewayEnvironments.Test, true, null, false, "0000000000", null, null, null, 2024, true, null, ["Dane autoryzujące są tylko dla osoby fizycznej."], []));
    // ADR-057 krok 6: tabela słownika (porcje, sortowanie, filtr z nagłówka).
    public List<(string Name, DocumentDictionarySearchRequest Request)> DictionarySearches = [];
    public async Task<DocumentDictionaryRow[]> SearchDocumentDictionary(Guid companyId, string name, DocumentDictionarySearchRequest value)
    {
        DictionarySearches.Add((name, value));
        return (await DocumentDictionaryRows(companyId, name)).Where(x => !DeletedDictionaryRows.Contains((name, x.Id)))
            .Select(x => InactiveDictionaryRows.Contains((name, x.Id)) ? x with { Values = new(x.Values) { ["IsActive"] = "false" } } : x)
            .Where(x => !value.OnlyActive || x.Values.GetValueOrDefault("IsActive") != "false").Skip(value.Offset).Take(value.Limit).ToArray();
    }
    public Task<TableColumnValuesResponse> DocumentDictionaryColumnValues(Guid companyId, string name, DocumentDictionaryColumnValuesRequest value) =>
        Task.FromResult(new TableColumnValuesResponse(value.Column, [new("Aktywny", 1)], false));
    public Task<DocumentSeriesGaps[]> NumberingGaps(Guid companyId, int seriesId) => Task.FromResult<DocumentSeriesGaps[]>([new(DocumentFields.Number, ["15/2026", "17/2026"])]);
    public Task<DocumentDictionaryRow> SaveDocumentDictionaryRow(Guid companyId, string name, int? id, DocumentDictionaryWriteRequest value)
    {
        if (DictionaryConflict?.Invoke(id, value) is { } current) throw new ApiException(409, "Inna osoba zmieniła wpis.") { Code = "dictionary_conflict", DictionaryCurrent = current };
        SavedDictionaryRows.Add(value); return Task.FromResult(new DocumentDictionaryRow(id ?? 2, value.Values, "AAAAAAAAAAI="));
    }
    public Func<int?, DocumentDictionaryWriteRequest, DocumentDictionaryRow?>? DictionaryConflict;
    // ADR-092 §11.25: usuwanie wpisu — pytanie serwera albo odmowa, gdy wpis jest używany.
    public readonly HashSet<(string Name, int Id)> DeletedDictionaryRows = [], InactiveDictionaryRows = [];
    public string? DictionaryUsed;
    public Task<DocumentDictionaryRow> DeleteDocumentDictionaryRow(Guid companyId, string name, int id, string rowVersion, string? agreement = null)
    {
        if (DictionaryUsed is { } used) throw new ApiException(409, used) { Code = "dictionary_item_used" };
        if (agreement != "zgoda") throw new ApiException(409, "Usunąć wpis?") { Code = DocumentConfirmation.Code, Confirmation = new("zgoda", [new("dictionary_delete", "Usunąć wpis?")]) };
        DeletedDictionaryRows.Add((name, id));
        return Task.FromResult(new DocumentDictionaryRow(id, [], rowVersion));
    }
    // ADR-051: import rejestru VAT (VatImportDesktopTests).
    public List<VatImportRequest> VatImportRequests = [];
    public List<VatImportItem> VatImportList = [];
    public int GusResumes;
    public static VatImportItem ImportItem(int id, bool enrich, int pending) => new(id, 209910, "JPK_V7M (3)", 1, "jpk.xml", "Fikcyjny system",
        DateTimeOffset.UtcNow, "fikcyjny", 4, 2, 5, 4, enrich, null, new(pending, 1, 0, 0, 2, false, null));
    public Task<VatImportItem[]> VatImports(Guid companyId) => Task.FromResult(VatImportList.ToArray());
    public Task<VatImportPreview> PreviewVatImport(Guid companyId, VatImportRequest value)
    {
        VatImportRequests.Add(value);
        if (value.FileName == "zly.xml") throw new ApiException(400, "Plik nie jest poprawnym XML.") { Code = "vat_import_invalid" };
        if (value.FileName == "fa.xml")
            return Task.FromResult(new VatImportPreview(209904, "JPK_FA (4)", 1, null, 34, 0, 30, 3, 22, 20, 0, [], [])
            { DocumentsToComplete = 1, Lines = 90, Addresses = 23, DateFrom = new(2099, 4, 1), DateTo = new(2099, 6, 30) });
        return Task.FromResult(new VatImportPreview(209910, "JPK_V7M (3)", 1, "Fikcyjny system", 4, 2, 5, 0, 4, 2, 0, [], ["Nie można sprawdzić NIP."]));
    }
    public Task<VatImportItem> ImportVatRegister(Guid companyId, VatImportRequest value)
    {
        VatImportRequests.Add(value);
        var item = ImportItem(VatImportList.Count + 1, value.EnrichFromGus, value.EnrichFromGus ? 1 : 0);
        VatImportList.Insert(0, item);
        return Task.FromResult(item);
    }
    public Task<VatImportItem> ResumeVatImportGus(Guid companyId, int importId) { GusResumes++; return Task.FromResult(VatImportList.Single(x => x.Id == importId)); }
    // ADR-055 §11: faktury bez dokumentu i powiązanie z dokumentami, które już są.
    public KsefPending PendingKsef = new(0, 0);
    public KsefLinkRow[] KsefLinkRows = [];
    public List<KsefLinkItem> KsefLinked = [];
    public Task<KsefPending> KsefPending(Guid companyId) => Task.FromResult(PendingKsef);
    // ADR-099 §4: wysyłka do KSeF.
    public bool KsefSending;
    public Func<int[], KsefSendPreview>? KsefPreview;
    public Func<KsefSendRequest, KsefSendPreview>? KsefCreate;
    public Func<int[], KsefSubmissionItem[]>? KsefStates;
    public List<KsefSendRequest> KsefSendRequests { get; } = [];
    public List<(int Id, string? Reason)> KsefClosed { get; } = [];
    public Task<KsefSendPreview> PreviewKsefSubmissions(Guid companyId, int[] documentIds) => Task.FromResult(KsefPreview!(documentIds));
    public Task<KsefSendPreview> CreateKsefSubmissions(Guid companyId, KsefSendRequest value) { var answer = KsefCreate!(value); KsefSendRequests.Add(value); return Task.FromResult(answer); }
    public Task<KsefSubmissionItem[]> KsefSubmissionStates(Guid companyId, int[] documentIds) => Task.FromResult(KsefStates!(documentIds));
    public Task<KsefSubmissionItem> CloseKsefSubmission(Guid companyId, int submissionId, KsefCloseSubmissionRequest value)
    {
        KsefClosed.Add((submissionId, value.Reason));
        return Task.FromResult(new KsefSubmissionItem(submissionId, submissionId - 100, "Production", "Cancelled", null, null, value.Reason, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, false, false));
    }
    public Task<byte[]> KsefSubmissionUpo(Guid companyId, int submissionId) => Task.FromResult("<UPO/>"u8.ToArray());
    public Task<KsefLinkResult> PreviewKsefLinks(Guid companyId) => Task.FromResult(new KsefLinkResult(0, KsefLinkRows));
    public Task<KsefLinkResult> LinkKsefDocuments(Guid companyId, KsefLinkRequest value)
    {
        KsefLinked.AddRange(value.Items); PendingKsef = new(PendingKsef.Missing - value.Items.Length, 0);
        return Task.FromResult(new KsefLinkResult(value.Items.Length, []));
    }
    // ADR-055: skrzynka KSeF (KsefScreenTests).
    public string? KsefRole;
    public int KsefRequests;
    public List<int[]> KsefAdded = [];
    private KsefDownloadItem ksefDownload = new(3, "Schedule", "Done", DateTimeOffset.UtcNow.AddMinutes(-5), null, DateTimeOffset.UtcNow.AddMinutes(-4), 1, 2, null, null, null);
    public Task<KsefDownloadItem[]> KsefDownloads(Guid companyId) => Task.FromResult<KsefDownloadItem[]>([ksefDownload]);
    public Task<KsefDownloadItem> RequestKsefDownload(Guid companyId)
    {
        KsefRequests++;
        ksefDownload = new(4, "Manual", "Requested", DateTimeOffset.UtcNow, null, null, null, null, null, null, "tester");
        return Task.FromResult(ksefDownload);
    }
    public List<KsefInvoiceSearchRequest> KsefSearches = [];
    public Task<TableColumnValuesResponse> KsefColumnValues(Guid companyId, KsefColumnValuesRequest value) =>
        Task.FromResult(new TableColumnValuesResponse(value.Column, [new("PLN", 2)], false));
    public Task<KsefInvoiceItem[]> SearchKsefInvoices(Guid companyId, KsefInvoiceSearchRequest value)
    {
        KsefSearches.Add(value);
        var role = KsefRole = value.Role;
        return Task.FromResult<KsefInvoiceItem[]>(
        [
            new(11, "5555555555-20990105-0123456789AB-01", role, "FZ 8/2099", "Vat", new(2099, 1, 5), new(2099, 1, 5, 9, 0, 0, TimeSpan.Zero), "5555555555", "Dostawca fikcyjny", "4444444444", "Firma", 100m, 23m, 123m, "PLN", 7),
            new(12, "5555555555-20990106-0123456789AB-02", role, "FZ 9/2099", "Vat", new(2099, 1, 6), new(2099, 1, 6, 9, 0, 0, TimeSpan.Zero), "5555555555", "Dostawca fikcyjny", "4444444444", "Firma", 200m, 46m, 246m, "PLN", null)
        ]);
    }
    public Task<byte[]> KsefInvoiceXml(Guid companyId, int invoiceId) => Task.FromResult("<Faktura>fikcyjna</Faktura>"u8.ToArray());
    // ADR-064: wizualizacja PDF; faktura 11 kończy się błędem generatora.
    public List<int> KsefPdfs = [];
    public Task<byte[]> KsefInvoicePdf(Guid companyId, int invoiceId)
    {
        KsefPdfs.Add(invoiceId);
        return invoiceId == 11 ? throw new ApiException(422, "generator fikcyjny") : Task.FromResult("%PDF-fikcyjny"u8.ToArray());
    }
    public Task<KsefDocumentsPreview> PreviewKsefDocuments(Guid companyId, KsefDocumentsRequest value) => Task.FromResult(new KsefDocumentsPreview(
        [.. value.InvoiceIds.Select(id => new KsefDocumentPreviewRow(id, "K", "FZ 9/2099", "Buyer", "Dostawca fikcyjny", KsefQuestion is null ? "New" : "Present", null, null) { Attention = KsefAttention, Question = KsefQuestion })], 0, 0, []));
    public string? KsefAttention;
    public ImportQuestion? KsefQuestion;
    public string[]? KsefAgreements;
    public Task<KsefDocumentsResult> AddKsefDocuments(Guid companyId, KsefDocumentsRequest value)
    {
        KsefAdded.Add(value.InvoiceIds); KsefAgreements = value.Agreements;
        return Task.FromResult(new KsefDocumentsResult(value.InvoiceIds.Length, 0,
            [.. value.InvoiceIds.Select(id => new KsefDocumentPreviewRow(id, "K", "FZ 9/2099", "Buyer", "Dostawca fikcyjny", "New", 99, null) { Attention = KsefAttention })]));
    }
    // ADR-053: FakturaXL (FakturaXlDesktopTests).
    public List<FakturaXlFetchItem> FxlFetches = [];
    public List<(long Id, int Kpir)> FxlAdded = [];
    public Guid? FxlSaved;
    public string[] FxlAgreements = [];
    public Task<FakturaXlFetchItem[]> FakturaXlFetches(Guid companyId) => Task.FromResult(FxlFetches.ToArray());
    public Task<FakturaXlFetchItem> StartFakturaXlFetch(Guid companyId, FakturaXlFetchRequest value)
    {
        var item = new FakturaXlFetchItem(Guid.NewGuid(), value.Period, value.IncludeReceipts, "Running", 0, 0, null, DateTimeOffset.UtcNow, "fikcyjny", null);
        FxlFetches.Insert(0, item);
        return Task.FromResult(item);
    }
    public Task<FakturaXlPreview> FakturaXlPreview(Guid companyId, Guid fetchId) => Task.FromResult(new FakturaXlPreview(fetchId, 209910, 2, 1,
        [new(101, "FV 1/10/2099", false, "Fikcyjny Nabywca", new(2099, 10, 5), 123m, "PLN", "New", null, null),
         new(102, "FV 2/10/2099", false, "Fikcyjny Nabywca", new(2099, 10, 6), 49.2m, "PLN", "Edited", 7, null) { Question = new("zmieniony w VATowcu", "zgoda-7") },
         new(201, "FZ 9/2099", true, "Fikcyjny Dostawca", new(2099, 10, 8), 369m, "PLN", "Fill", 8, null)], 1, 1, []));
    public Task<VatImportItem> SaveFakturaXlFetch(Guid companyId, Guid fetchId, string[] agreements) { FxlSaved = fetchId; FxlAgreements = agreements; return Task.FromResult(ImportItem(9, false, 0) with { FormCode = "FAKTURAXL", DocumentsCreated = 1, DocumentsCompleted = 1 }); }
    public Task<FakturaXlKsefInvoice[]> FakturaXlKsef(Guid companyId, int period) => Task.FromResult<FakturaXlKsefInvoice[]>(
        [new(900, "5555555555-20991012-AAAA1111BBBB-01", "KSEF/1/2099", "VAT", "Dostawca z KSeF", "5555555555", new(2099, 10, 12), 50m, 11.5m, 61.5m, "PLN")]);
    public Task<FakturaXlAddToCostsResponse> AddFakturaXlToCosts(Guid companyId, long ksefId, FakturaXlAddToCostsRequest value)
    { FxlAdded.Add((ksefId, value.KpirKind)); return Task.FromResult(new FakturaXlAddToCostsResponse(301, 55, "KSEF/1/2099")); }
    public List<(int Import, int Contractor, string Regon)> GusChoices = [];
    public Task<VatImportProblem[]> VatImportProblems(Guid companyId, int importId) => Task.FromResult<VatImportProblem[]>(GusChoices.Count > 0 ? [] :
        [new(31, "PL9876543210", "Fikcyjny Dostawca", "9876543210", "Choice", "GUS zwrócił kilka podmiotów (2). Wybierz właściwy podmiot.",
            [new("ALFA", "111111111", "P", City: "Alfa", Score: 20), new("BETA", "222222222", "P", City: "Beta", Score: 25)]),
         new(32, "PL1111111111", "Nieznany", "1111111111", "NotFound", "GUS nie zna tego NIP — sprawdź numer w kartotece.", [])]);
    public Task ChooseVatImportGus(Guid companyId, int importId, int contractorId, string regon) { GusChoices.Add((importId, contractorId, regon)); return Task.CompletedTask; }
    public Task<VatRegisterEntryItem[]> DocumentVatRegister(Guid companyId, int documentId) => Task.FromResult<VatRegisterEntryItem[]>(
        [new(1, "Sale", 209910, 3, 12, null, null, [new("K_19", 1000m), new("K_20", 230m)], ["GTU_13"])]);
    public Task<CurrencyResponse[]> Currencies(Guid companyId) => Task.FromResult(CurrencyData.Select(c => c with { CompanyId = companyId }).ToArray());
    public Task<CurrencyActivityResponse> ChangeCurrencyActivity(Guid companyId, CurrencyActivityRequest value) =>
        Task.FromResult(CurrencyActivity?.Invoke(value) ?? throw new InvalidOperationException("Unexpected currency activity write"));
    public Task<CurrencyHistoryResponse[]> CurrencyHistory(Guid companyId, int offset) => Task.FromResult<CurrencyHistoryResponse[]>([]);
    public Task<RatePage> Rates(Guid companyId, string? code, string? table, DateOnly? from, DateOnly? to, int offset, bool descending, TableSort[]? sort = null, int limit = 51, TableFilter[]? filters = null) =>
        Task.FromResult(new RatePage(companyId,
            [new(1, companyId, "EUR", "Mock", "A", "fixture", new DateOnly(2026, 10, 23), null, 4m, null, null, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")], null, null, null));
    public DateTimeOffset? Expires { get; set; }
    public bool Disposed { get; private set; }
    public void Dispose() => Disposed = true;
}

internal sealed record SortRow(int Id, string? Code);
