using System.Text.Json;
using System.Net.Http.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public async Task BulkCurrencyTransport_PostsOneCompanyOperationWithFreshCsrfAndUnchangedPayload()
    {
        var value = new CurrencyActivityRequest(Guid.NewGuid(), false, true, [new("PLN", "AAAAAAAAAAE="), new("EUR", "AAAAAAAAAAE=")], true);
        var calls = new List<string>();
        using var client = new VatowiecApiClient(new HttpClient(new Handler(async request =>
        {
            calls.Add(request.RequestUri!.AbsolutePath);
            if (calls.Count == 1) return Json(new CsrfResponse("fixture-token", "X-CSRF-TOKEN"));
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("fixture-token", request.Headers.GetValues("X-CSRF-TOKEN").Single());
            Assert.Equal(JsonSerializer.Serialize(value), JsonSerializer.Serialize(await request.Content!.ReadFromJsonAsync<CurrencyActivityRequest>()));
            return Json(new CurrencyActivityResponse(A, false, [], ["PLN"]));
        }))
        { BaseAddress = new("https://localhost") });
        await client.ChangeCurrencyActivity(A, value);
        Assert.Equal(new[] { "/api/v1/auth/csrf", $"/api/v1/companies/{A}/currencies/activity" }, calls);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task CompanyDoubleClick_RespectsExistingAccessDenial(int status)
    {
        var api = new FakeApi { ProfileError = new ApiException(status, "odmowa") };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary"); model.SelectedCompany = model.Companies[0];
        await model.OpenClickedCompany(model.Companies[1]);
        Assert.Equal(B, Assert.Single(api.ProfileCalls)); Assert.False(model.IsWorkspace); Assert.Empty(model.CurrentCompany);
        Assert.Equal(status == 401, model.IsLogin);
    }

    private static FakeApi BulkApi(bool manage = true) => new()
    {
        Permissions = manage ? ["ViewProfile", "ViewExchangeRates", "ManageCurrencies"] : ["ViewProfile", "ViewExchangeRates"],
        CurrencyData = [new(A, "PLN", "złoty", true, "AAAAAAAAAAE="),
            new(A, "EUR", "euro", true, "AAAAAAAAAAE="),
            new(A, "USD", "dolar", true, "AAAAAAAAAAE="),
            new(A, "JPY", "jen", false, "AAAAAAAAAAE=")]
    };

    [Fact]
    public async Task BulkCurrencies_SelectionIsIndependentAndAllIncludesHiddenRows_PreservesFilterAndNoNbp()
    {
        var api = BulkApi(); using var model = await Open(api); await model.OpenCurrencies(true);
        var editor = model.Currencies!.SelectedCurrency;
        // ADR-092 §11.25: domyślnie tylko aktywne; o ukrytej walucie, której użytkownik szuka, mówi napis.
        Assert.DoesNotContain(model.Currencies!.VisibleCurrencyRows, x => x.Code == "JPY");
        model.Currencies!.CurrencySearch = "JPY"; Assert.Contains("Pokaż nieaktywne", model.Currencies!.HiddenCurrencyNotice);
        model.Currencies!.ShowInactive = true; Assert.Equal("", model.Currencies!.HiddenCurrencyNotice);
        Assert.Equal("JPY", Assert.Single(model.Currencies!.VisibleCurrencyRows).Code);
        model.Currencies!.CurrencySearch = "USD"; model.Currencies!.SelectCurrencies(false);
        Assert.Equal("USD", Assert.Single(model.Currencies!.VisibleCurrencySelections, x => x.IsChecked).Code);
        Assert.Same(editor, model.Currencies!.SelectedCurrency);
        model.Currencies!.SelectCurrencies(true); Assert.Contains("4 z 4", model.Currencies!.CurrencySelectionCount);
        model.Currencies!.BeginCurrencyActivity(false); Assert.True(model.Currencies!.CurrencyActivityPrompt);
        Assert.Contains("Do zmiany: 2", model.Currencies!.CurrencyActivityConfirmation); Assert.Empty(api.ActivityWrites);
        model.Currencies!.CancelCurrencyActivity(); Assert.Empty(api.ActivityWrites);
        model.Currencies!.BeginCurrencyActivity(false); await model.Currencies!.ConfirmCurrencyActivity();
        Assert.Equal(4, Assert.Single(api.ActivityWrites).Currencies.Length);
        Assert.Equal("USD", model.Currencies!.CurrencySearch); Assert.Single(model.Currencies!.VisibleCurrencyRows);
        Assert.True(model.Currencies!.CurrencyRows.Single(x => x.Code == "PLN").IsActive);
        Assert.All(model.Currencies!.CurrencyRows.Where(x => x.Code != "PLN"), x => Assert.False(x.IsActive));
        model.Currencies!.ClearCurrencySelection(); Assert.Contains("0 z 4", model.Currencies!.CurrencySelectionCount);
        model.Currencies!.BeginCurrencyActivity(true, true); await model.Currencies!.ConfirmCurrencyActivity();
        Assert.True(api.ActivityWrites.Last().All); Assert.Equal(4, api.ActivityWrites.Last().Currencies.Length);
        Assert.All(model.Currencies!.CurrencyRows, x => Assert.True(x.IsActive));
        model.Currencies!.BeginCurrencyActivity(false, true); Assert.Contains("PLN zostanie pominięty", model.Currencies!.CurrencyActivityConfirmation);
    }

    [Theory]
    [InlineData(409)]
    [InlineData(503)]
    public async Task BulkCurrencies_FailedAttemptKeepsSameIdempotencyKeyAndRequiresConfirmation(int status)
    {
        var api = BulkApi(); api.ActivityError = new Vatowiec.Desktop.Services.ApiException(status, "test");
        using var model = await Open(api); await model.OpenCurrencies(true);
        await model.Currencies!.ConfirmCurrencyActivity(); Assert.Empty(api.ActivityWrites);
        model.Currencies!.BeginCurrencyActivity(false, true); await model.Currencies!.ConfirmCurrencyActivity();
        Assert.True(model.Currencies!.CurrencyActivityPrompt); Assert.All(model.Currencies!.CurrencyRows, x => Assert.Equal(x.Code != "JPY", x.IsActive));
        api.ActivityError = null; await model.Currencies!.ConfirmCurrencyActivity();
        Assert.Equal(api.ActivityWrites[0], api.ActivityWrites[1]); Assert.False(model.Currencies!.CurrencyActivityPrompt);
    }

    [Fact]
    public async Task BulkCurrencies_DirtyEditorReadOnlyAndExpiryPreventWrites()
    {
        var api = BulkApi(); using var model = await Open(api); await model.OpenCurrencies(true);
        model.Currencies!.CurrencyEditor!.IsActive = !model.Currencies!.CurrencyEditor.IsActive; model.Currencies!.BeginCurrencyActivity(false, true);
        Assert.False(model.Currencies!.CurrencyActivityPrompt); Assert.Contains("Najpierw", model.Message);
        model.Currencies!.CancelCurrencyChanges(); model.Currencies!.BeginCurrencyActivity(false, true);
        var closed = model.Currencies!; await model.Logout(); Assert.Null(model.Currencies);
        await closed.ConfirmCurrencyActivity(); Assert.Empty(api.ActivityWrites);
        using var reader = await Open(BulkApi(false)); await reader.OpenCurrencies(true); var readerCurrencies = reader.Currencies!;
        readerCurrencies.SelectCurrencies(true); readerCurrencies.BeginCurrencyActivity(false, true); await readerCurrencies.ConfirmCurrencyActivity();
        Assert.False(readerCurrencies.CurrencyActivityPrompt); Assert.False(readerCurrencies.CanStartCurrencyActivity);
        Assert.Contains("0 z 4", readerCurrencies.CurrencySelectionCount);
    }

    [Fact]
    public async Task CompanyDoubleClick_OpensClickedCompanyOnceThroughExistingAccessPath()
    {
        var api = new FakeApi(); using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary"); model.SelectedCompany = model.Companies[0];
        Assert.Empty(api.ProfileCalls); // Single selection never opens a company.
        var pending = new TaskCompletionSource<CompanyProfileResponse>(); api.PendingProfile = pending.Task;
        var clicked = model.Companies[1]; var opening = model.OpenClickedCompany(clicked);
        await model.OpenClickedCompany(model.Companies[0]); await model.OpenCompany();
        Assert.Equal(B, Assert.Single(api.ProfileCalls)); Assert.Same(clicked, model.SelectedCompany);
        pending.SetResult(new(B, "Firma B", null, null)); await opening;
        await model.OpenClickedCompany(clicked); Assert.Single(api.ProfileCalls); Assert.Equal("Firma B", model.CurrentCompany);
        await model.ChangeCompany(); api.PendingProfile = null; model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); Assert.Equal(A, api.ProfileCalls.Last());
    }

    [Fact]
    public async Task CurrencyEditorNotifications_KeepFilteredListStableAndDoNotReenterDiscardPrompt()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewExchangeRates", "ManageCurrencies"] };
        using var model = await Open(api); await model.OpenCurrencies(true);
        var rows = model.Currencies!.VisibleCurrencyRows;
        var selected = model.Currencies!.SelectedCurrency;
        model.Currencies!.CurrencyEditor!.IsActive = !model.Currencies!.CurrencyEditor.IsActive;
        Assert.Same(rows, model.Currencies!.VisibleCurrencyRows);
        Assert.Same(selected, model.Currencies!.SelectedCurrency);
        model.Currencies!.SelectedCurrency = null;
        Assert.True(model.DiscardPrompt);
        var notifications = 0;
        model.PropertyChanged += (_, _) => notifications++;
        model.Currencies!.SelectedCurrency = null;
        Assert.Equal(0, notifications);
        Assert.Same(rows, model.Currencies!.VisibleCurrencyRows);
        model.KeepEditing(); model.Currencies!.CancelCurrencyChanges();
        model.Currencies!.SelectedCurrency = null;
        Assert.Same(selected, model.Currencies!.SelectedCurrency);
        Assert.NotNull(model.Currencies!.CurrencyEditor);
        model.Currencies!.CurrencySearch = "EUR";
        Assert.NotSame(rows, model.Currencies!.VisibleCurrencyRows);
        Assert.All(model.Currencies!.VisibleCurrencyRows, x => Assert.Contains("EUR", x.Code));
    }

    [Fact]
    public async Task CurrencyViews_UnsavedActivityRequiresDecisionAndCompanyScreenHasNoImport()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "ViewExchangeRates", "ManageCurrencies"] };
        using var model = await Open(api); await model.OpenCurrencies(true);
        Assert.True(model.Currencies!.IsCurrencySettings); Assert.False(model.IsBrowsingWorkspace);
        model.Currencies!.CurrencyEditor!.IsActive = !model.Currencies!.CurrencyEditor.IsActive; Assert.True(model.HasUnsavedChanges);
        model.CloseCurrencies(); Assert.True(model.DiscardPrompt); model.KeepEditing();
        await model.Currencies!.SaveCurrencySettings(); Assert.Single(api.CurrencyWrites); Assert.False(model.HasUnsavedChanges);
        model.Currencies!.ShowCurrencySettings(false); await model.Currencies!.LoadRates();
        Assert.Contains("VATowiec Operations", model.Currencies!.StoredRateDates);
        model.NewContractorManually(); Assert.False(model.IsEditing);
        model.CloseCurrencies(); Assert.False(model.IsCurrencyScreen); Assert.Null(model.Currencies);
        Assert.DoesNotContain(typeof(MainViewModel).GetMethods(), x => x.Name.Contains("Import", StringComparison.Ordinal) && x.Name.Contains("Nbp", StringComparison.Ordinal));
    }
    [Fact]
    public async Task CurrencyReadOnlyUser_CannotTriggerWritesEvenByCallingCommands()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewExchangeRates"] };
        using var model = await Open(api); await model.OpenCurrencies(true);
        Assert.False(model.Currencies!.CanConfigureCurrencies);
        await model.Currencies!.SaveCurrencySettings();
        Assert.Empty(api.CurrencyWrites);
        Assert.False(model.IsInstallationAdministrator); await model.OpenExchangeRateAdministration();
        Assert.False(model.IsExchangeRateAdministrationScreen); Assert.Equal(0, api.ExchangeRateAdministrationReads);
    }
    [Fact]
    public async Task CurrencyState_IsRemovedOnSessionExpiry()
    {
        var clock = new Clock(); var api = new FakeApi { Permissions = ["ViewProfile", "ViewExchangeRates"], Expires = clock.Now.AddMinutes(1) };
        using var model = new MainViewModel(_ => api, clock) { UserName = "operator" };
        await model.Login("temporary"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.OpenCurrencies();
        Assert.NotEmpty(model.Currencies!.CurrencyRows); clock.Now = clock.Now.AddMinutes(2); model.CheckExpiry();
        Assert.True(model.IsLogin); Assert.Null(model.Currencies); Assert.False(model.IsCurrencyScreen);
    }
    [Fact]
    public async Task ExchangeRateAdministration_ShowsStatusResolvesWithConfirmationAndGuardsUnsavedStart()
    {
        var api = new FakeApi { InstallationAdmin = true, Permissions = ["ViewProfile"] };
        using var model = new MainViewModel(_ => api) { UserName = "admin" };
        await model.Login("temporary"); Assert.True(model.IsInstallationAdministrator);
        await model.OpenExchangeRateAdministration();
        var screen = model.ExchangeRateAdministration!;
        Assert.True(model.IsExchangeRateAdministrationScreen); Assert.True(screen.IsLoaded); Assert.False(model.IsCompanySelection);
        Assert.Contains("18.11.2026", screen.StatusSummary); Assert.Single(screen.History);
        Assert.True(screen.HasConflicts); Assert.False(screen.CanResolve);
        screen.SelectedConflict = screen.Conflicts[0]; Assert.Contains("NBP opublikował", screen.ConflictComparison);
        await model.ResolveExchangeRateConflict(true); Assert.Empty(api.ExchangeRateResolutions);
        screen.ConfirmResolution = true; await model.ResolveExchangeRateConflict(true);
        var resolution = Assert.Single(api.ExchangeRateResolutions);
        Assert.True(resolution.Value.AcceptIncoming); Assert.True(resolution.Value.Confirm); Assert.Equal("AAAAAAAAAAE=", resolution.Value.RateRowVersion);
        Assert.False(screen.HasConflicts);
        await model.RequestExchangeRateRun(); Assert.Equal(1, api.ExchangeRateRuns); Assert.Contains("Zlecono", model.Message);
        screen.HistoryStart = new DateTimeOffset(new DateTime(2024, 12, 1)); Assert.True(model.HasUnsavedChanges);
        model.CloseExchangeRateAdministration(); Assert.True(model.DiscardPrompt); model.KeepEditing();
        await model.SaveExchangeRateHistoryStart();
        Assert.Equal(new DateOnly(2024, 12, 1), Assert.Single(api.HistoryStartWrites).HistoryStartDate);
        Assert.False(model.HasUnsavedChanges);
        model.CloseExchangeRateAdministration(); Assert.False(model.IsExchangeRateAdministrationScreen); Assert.True(model.IsGusSettings);
    }

    private sealed partial class FakeApi
    {
        public int ExchangeRateAdministrationReads { get; private set; }
        public int ExchangeRateRuns { get; private set; }
        public List<(long Id, ExchangeRateConflictResolution Value)> ExchangeRateResolutions { get; } = [];
        public List<ExchangeRateHistoryStartRequest> HistoryStartWrites { get; } = [];
        private DateOnly rateHistoryStart = new(2025, 1, 1);
        private bool rateConflictOpen = true;
        private ExchangeRateAdministrationResponse RateAdministration() => new(rateHistoryStart, false,
            new(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, new(2026, 11, 18), new(2026, 11, 18), new(2026, 11, 18), ExchangeRateRuns > 0),
            rateConflictOpen ? [new(5, "EUR", "A", new("222/A/NBP/2026", new(2026, 11, 18), null, 4.1m, null, null),
                new("222/A/NBP/2026", new(2026, 11, 18), null, 4.2m, null, null), DateTimeOffset.UtcNow, "AAAAAAAAAAI=", "AAAAAAAAAAE=")] : [],
            "AAAAAAAAAAM=");
        public Task<ExchangeRateAdministrationResponse> ExchangeRateAdministration() { ExchangeRateAdministrationReads++; return Task.FromResult(RateAdministration()); }
        public Task<ExchangeRateAdministrationResponse> RequestExchangeRateRun() { ExchangeRateRuns++; return Task.FromResult(RateAdministration()); }
        public Task<ExchangeRateAdministrationResponse> SaveExchangeRateHistoryStart(ExchangeRateHistoryStartRequest value)
        { HistoryStartWrites.Add(value); rateHistoryStart = value.HistoryStartDate; return Task.FromResult(RateAdministration()); }
        public Task<ExchangeRateAdministrationResponse> ResolveExchangeRateConflict(long conflictId, ExchangeRateConflictResolution value)
        { ExchangeRateResolutions.Add((conflictId, value)); rateConflictOpen = false; return Task.FromResult(RateAdministration()); }
        public Task<ExchangeRateOperationResponse[]> ExchangeRateHistory(int offset) =>
            Task.FromResult<ExchangeRateOperationResponse[]>([new(1, "Download", DateTimeOffset.UtcNow, "VATowiec Operations (kursy NBP)",
                """{"table":"A","from":"2026-11-11","to":"2026-11-18","tables":6,"added":4,"skipped":20,"conflicts":0,"unknownCodes":[]}""")]);
    }
}
