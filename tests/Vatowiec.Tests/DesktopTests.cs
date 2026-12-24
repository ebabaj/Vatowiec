using System.Net;
using System.Net.Http.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    [Theory]
    [InlineData("http://localhost:7243")]
    [InlineData("https://user:password@localhost:7243")]
    [InlineData("https://localhost:7243/api")]
    [InlineData("https://localhost:7243?companyId=1")]
    [InlineData("https://localhost:7243/#secret")]
    public void ApiAddress_RejectsUnsafeOrAmbiguousValues(string address) =>
        Assert.Throws<ArgumentException>(() => VatowiecApiClient.ValidateAddress(address));

    [Fact]
    public async Task Transport_UsesFreshCsrfForLoginAndLogout_AndRouteCompanyId()
    {
        var requests = new List<string>();
        using var client = new VatowiecApiClient(new HttpClient(new Handler(async request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            requests.Add(path);
            if (path.EndsWith("/csrf", StringComparison.Ordinal))
                return Json(new CsrfResponse(requests.Count == 1 ? "anonymous" : "authenticated", "X-CSRF-TOKEN"));
            if (path.EndsWith("/login", StringComparison.Ordinal))
            {
                Assert.Equal("anonymous", request.Headers.GetValues("X-CSRF-TOKEN").Single());
                var body = await request.Content!.ReadFromJsonAsync<Dictionary<string, string>>();
                Assert.Equal("fictional", body!["userName"]);
                return Json(new SessionResponse("fictional", DateTimeOffset.UtcNow.AddMinutes(30)));
            }
            if (path.EndsWith("/logout", StringComparison.Ordinal))
            {
                Assert.Equal("authenticated", request.Headers.GetValues("X-CSRF-TOKEN").Single());
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            Assert.Equal($"/api/v1/companies/{A:D}/contractors/search", path);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("authenticated", request.Headers.GetValues("X-CSRF-TOKEN").Single());
            Assert.False(request.Headers.Contains("X-Company-Id"));
            return Json(Array.Empty<ContractorResponse>());
        }))
        { BaseAddress = new Uri("https://localhost") });
        await client.Login("fictional", "temporary-fictional-password");
        Assert.Empty(await client.Contractors(A));
        await client.Logout();
        Assert.Equal(new[] { "/api/v1/auth/csrf", "/api/v1/auth/login", "/api/v1/auth/csrf", $"/api/v1/companies/{A:D}/contractors/search",
            "/api/v1/auth/csrf", "/api/v1/auth/logout" }, requests);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(302)]
    public async Task Transport_MapsErrorsWithoutExposingServerContent(int status)
    {
        using var client = new VatowiecApiClient(new HttpClient(new Handler(_ => Task.FromResult(
            new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("secret SQL details") })))
        { BaseAddress = new Uri("https://localhost") });
        var error = await Assert.ThrowsAsync<ApiException>(() => client.Companies());
        Assert.Equal(status, error.StatusCode);
        Assert.DoesNotContain("secret", error.Message);
    }

    [Fact]
    public async Task Transport_RejectsMalformedJson()
    {
        using var client = new VatowiecApiClient(new HttpClient(new Handler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("broken") })))
        { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(502, (await Assert.ThrowsAsync<ApiException>(() => client.Companies())).StatusCode);
    }

    [Fact]
    public async Task Workflow_LoginSwitchCompaniesAndLogout_ClearPreviousData()
    {
        var api = new FakeApi();
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary");
        Assert.True(model.IsCompanySelection);
        Assert.Equal("operator", model.CurrentUser);
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); await model.NavigateContractors();
        await model.LoadContractors();
        Assert.Equal(A, Assert.Single(model.Contractors).CompanyId);
        await model.ChangeCompany();
        Assert.Empty(model.Contractors);
        Assert.Empty(model.CurrentCompany);
        Assert.Null(model.SelectedCompany);
        model.SelectedCompany = model.Companies[1];
        await model.OpenCompany(); await model.NavigateContractors();
        await model.LoadContractors();
        Assert.Equal(B, Assert.Single(model.Contractors).CompanyId);
        await model.Logout();
        Assert.True(model.IsLogin);
        Assert.Empty(model.Companies);
        Assert.Empty(model.Contractors);
        Assert.True(api.LoggedOut);
        Assert.True(api.Disposed);
    }

    [Fact]
    public async Task Reader_CannotRequestContractors()
    {
        var api = new FakeApi { Permissions = ["ViewProfile"] };
        using var model = await Open(api);
        Assert.False(model.CanViewContractors);
        await model.NavigateContractors();
        await model.LoadContractors();
        Assert.Equal(0, api.ContractorCalls);
        Assert.Empty(model.Contractors);
        Assert.True(model.IsDashboard); // ADR-056: bez prawa kartoteka się nie otwiera, zostaje pulpit.
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(503)]
    public async Task RefreshFailure_NeverLeavesOldContractorsVisible(int status)
    {
        var api = new FakeApi();
        using var model = await Open(api);
        await model.LoadContractors();
        api.ContractorError = new ApiException(status, "odmowa");
        await model.LoadContractors();
        Assert.Empty(model.Contractors);
        Assert.Equal(status == 401, model.IsLogin);
        if (status == 403) Assert.True(model.IsCompanySelection);
    }

    [Fact]
    public async Task OfflineRefresh_ClearsDataAndAllowsRetry()
    {
        var api = new FakeApi();
        using var model = await Open(api);
        await model.LoadContractors();
        api.ContractorError = new HttpRequestException();
        await model.LoadContractors();
        Assert.Empty(model.Contractors);
        Assert.Contains("połączyć", model.Message);
        api.ContractorError = null;
        await model.LoadContractors();
        Assert.Single(model.Contractors);
    }

    [Fact]
    public async Task ResponseFromDifferentCompany_IsNeverDisplayed()
    {
        var api = new FakeApi { WrongCompany = true };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary");
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany();
        Assert.True(model.IsCompanySelection);
        Assert.Contains("innej firmy", model.Message);
        api.WrongCompany = false;
        await model.OpenCompany(); await model.NavigateContractors();
        api.WrongCompany = true;
        await model.LoadContractors();
        Assert.Empty(model.Contractors);
        Assert.Contains("innej firmy", model.Message);
    }

    [Fact]
    public async Task ExpiryWhileIdle_ClearsSessionAndCompanyData()
    {
        var clock = new Clock();
        var api = new FakeApi { Expires = clock.GetUtcNow().AddMinutes(1) };
        using var model = new MainViewModel(_ => api, clock) { UserName = "operator" };
        await model.Login("temporary");
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); await model.NavigateContractors();
        await model.LoadContractors();
        clock.Now += TimeSpan.FromMinutes(2);
        model.CheckExpiry();
        Assert.True(model.IsLogin);
        Assert.Empty(model.Contractors);
        Assert.Empty(model.Companies);
        Assert.Contains("wygasła", model.Message);
        Assert.True(api.Disposed);
    }

    // ADR-054: praca przesuwa termin sesji podany przez serwer; bez pracy sesja wygasa.
    [Fact]
    public async Task ServerExtendedExpiry_KeepsSessionWhileWorking()
    {
        var clock = new Clock();
        var api = new FakeApi { Expires = clock.Now.AddMinutes(30) };
        using var model = new MainViewModel(_ => api, clock) { UserName = "operator" };
        await model.Login("temporary");
        clock.Now += TimeSpan.FromMinutes(25);
        api.SessionExpiresAtUtc = clock.Now.AddMinutes(30);
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); await model.NavigateContractors();
        clock.Now += TimeSpan.FromMinutes(25); // 50 min od zalogowania, 25 od ostatniej pracy
        model.CheckExpiry();
        Assert.False(model.IsLogin);
        Assert.Contains($"Sesja do: {api.SessionExpiresAtUtc.Value.ToLocalTime():HH:mm}", model.StatusBarText);
        clock.Now += TimeSpan.FromMinutes(6);
        model.CheckExpiry();
        Assert.True(model.IsLogin);
        Assert.Contains("wygasła", model.Message);
    }

    [Fact]
    public async Task SlowRequest_CanSwitchCompany_AndDiscardsObsoleteResult()
    {
        var clock = new Clock();
        var pending = new TaskCompletionSource<ContractorResponse[]>();
        var api = new FakeApi { Expires = clock.Now.AddMinutes(1) };
        using var model = new MainViewModel(_ => api, clock) { UserName = "operator" };
        await model.Login("temporary");
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); await model.NavigateContractors();
        api.Pending = pending.Task;
        var load = model.LoadContractors();
        Assert.True(model.IsContractorLoading);
        await model.ChangeCompany();
        Assert.True(model.IsCompanySelection);
        clock.Now += TimeSpan.FromMinutes(2);
        model.CheckExpiry();
        pending.SetResult([new(1, A, "x", "old", "PL")]);
        await load;
        Assert.True(model.IsLogin);
        Assert.Empty(model.Contractors);
    }

    [Fact]
    public async Task OfflineLogout_DiscardsLocalSessionAndExplainsServerExpiry()
    {
        var api = new FakeApi { LogoutError = true };
        using var model = await Open(api);
        await model.LoadContractors();
        await model.Logout();
        Assert.True(model.IsLogin);
        Assert.Empty(model.Contractors);
        Assert.True(api.Disposed);
        Assert.Contains("Nie potwierdzono", model.Message);
    }

    [Fact]
    public async Task CompanyListFailureAfterLogin_CanBeRetriedWithoutPassword()
    {
        var api = new FakeApi { CompanyListError = true };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary");
        Assert.True(model.IsCompanySelection);
        Assert.Empty(model.Companies);
        api.CompanyListError = false;
        await model.RefreshCompanies();
        Assert.Equal(2, model.Companies.Length);
    }

    private static async Task<MainViewModel> Open(FakeApi api)
    {
        var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary");
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); await model.NavigateContractors();
        return model;
    }

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed partial class FakeApi : IVatowiecApiClient
    {
        public BankAccountValidationResponse? BankCheck { get; set; }
        public Task<BankAccountValidationResponse>? PendingBankCheck { get; set; }
        public Task<BankAccountValidationResponse> ValidateBankAccount(Guid companyId, int contractorId, string number) =>
            PendingBankCheck ?? Task.FromResult(BankCheck!);
        public List<CurrencyWriteRequest> CurrencyWrites { get; } = [];
        public CurrencyHistoryResponse[] CurrencyHistoryData { get; set; } = [];
        public CurrencyResponse[]? CurrencyData { get; set; }
        public CurrencyResponse[] CurrenciesWithRatesData { get; set; } = [];
        public int ArchiveCurrencyReads { get; private set; }
        public Task<CurrencyResponse[]> CurrenciesWithRates(Guid companyId)
        { ArchiveCurrencyReads++; return Task.FromResult(CurrenciesWithRatesData); }
        public RateResponse[] StoredRates { get; set; } = [];
        public (string? Code, string? Table, DateOnly? From, DateOnly? To, int Offset, bool Descending) LastRateQuery { get; private set; }
        public TableSort[]? LastRateSort { get; private set; }
        public Task<CurrencyResponse[]> Currencies(Guid companyId) => Task.FromResult<CurrencyResponse[]>(CurrencyData ?? [
            new(companyId, "PLN", "złoty", true, "AAAAAAAAAAE="),
            new(companyId, "EUR", "euro", true, "AAAAAAAAAAE=")]);
        public Task<CurrencyResponse> SaveCurrency(Guid companyId, string currencyCode, CurrencyWriteRequest value)
        { CurrencyWrites.Add(value); return Task.FromResult(new CurrencyResponse(companyId, currencyCode, "euro", value.IsActive, "AAAAAAAAAAI=")); }
        public List<CurrencyActivityRequest> ActivityWrites { get; } = [];
        public Exception? ActivityError { get; set; }
        public Task<CurrencyActivityResponse> ChangeCurrencyActivity(Guid companyId, CurrencyActivityRequest value)
        {
            ActivityWrites.Add(value);
            if (ActivityError != null) throw ActivityError;
            var rows = CurrencyData!;
            var changed = rows.Where(x => value.Currencies.Any(v => v.Code == x.Code) && x.IsActive != value.IsActive && (value.IsActive || x.Code != "PLN"))
                .Select(x => x with { IsActive = value.IsActive, RowVersion = "AAAAAAAAAAI=" }).ToArray();
            CurrencyData = rows.Select(x => changed.FirstOrDefault(c => c.Code == x.Code) ?? x).ToArray();
            return Task.FromResult(new CurrencyActivityResponse(companyId, value.IsActive, changed, value.Currencies.Where(x => changed.All(c => c.Code != x.Code)).Select(x => x.Code).ToArray()));
        }
        public Task<RatePage> Rates(Guid companyId, string? code, string? table, DateOnly? from, DateOnly? to, int offset, bool descending, TableSort[]? sort = null, int limit = 51, TableFilter[]? filters = null)
        {
            LastRateQuery = (code, table, from, to, offset, descending); LastRateSort = sort;
            return Task.FromResult(new RatePage(companyId, StoredRates.Where(x => (code == null || x.CurrencyCode == code) &&
                (table == null || x.TableType == table) && (from == null || x.EffectiveDate >= from) && (to == null || x.EffectiveDate <= to)).Skip(offset).Take(limit).ToArray(), null, null, null));
        }
        public Task<CurrencyHistoryResponse[]> CurrencyHistory(Guid companyId, int offset) => Task.FromResult(CurrencyHistoryData);
        private bool keyConfigured;
        private int keyVersion;
        public int KeySaves { get; private set; }
        public int KeyDeletes { get; private set; }
        public Task<DataPortConfigurationResponse> DataPortConfiguration(Guid companyId) => Task.FromResult(new DataPortConfigurationResponse(companyId, keyConfigured, keyVersion.ToString()));
        public Task<DataPortConfigurationResponse> SaveDataPortKey(Guid companyId, SaveDataPortKeyRequest value)
        { KeySaves++; keyVersion++; keyConfigured = true; return DataPortConfiguration(companyId); }
        public Task<DataPortConfigurationResponse> DeleteDataPortKey(Guid companyId, DeleteDataPortKeyRequest value)
        { KeyDeletes++; keyVersion++; keyConfigured = false; return DataPortConfiguration(companyId); }
        public string[] Permissions { get; set; } = ["ViewProfile", "ViewContractors"];
        public DateTimeOffset Expires { get; set; } = DateTimeOffset.UtcNow.AddMinutes(30);
        public DateTimeOffset? SessionExpiresAtUtc { get; set; }
        public Exception? ContractorError { get; set; }
        public bool WrongCompany { get; set; }
        public bool CompanyListError { get; set; }
        public bool LogoutError { get; set; }
        public bool LoggedOut { get; private set; }
        public bool Disposed { get; private set; }
        public int ContractorCalls { get; private set; }
        public Task<ContractorResponse[]>? Pending { get; set; }
        public Exception? SaveError { get; set; }
        // Błędy kolejnych zapisów pozycji (np. konflikt, a po nim sukces) — ADR-060.
        public Queue<Exception> DetailSaveErrors { get; } = new();
        public List<ContractorWriteRequest> Writes { get; } = [];
        public List<DetailWriteRequest> DetailWrites { get; } = [];
        public DetailResponse[] DetailData { get; set; } = [];
        // ADR-067: słownik stanowisk kontaktu (pozostałe słowniki karty puste).
        public ContractorDictionaryItemResponse[] ContactPositionData { get; set; } = [];
        public TaxOfficeResponse[] TaxOfficeData { get; set; } = [];
        public Task<TaxOfficeResponse[]> TaxOffices() => Task.FromResult(TaxOfficeData);
        public Task<ContractorDictionaryItemResponse[]> ContractorDictionary(Guid companyId, string name) =>
            Task.FromResult(name == ContractorDictionaries.ContactPositions ? ContactPositionData : []);
        public VerificationResponse[] VerificationData { get; set; } = [];
        public VerificationResponse? VerificationResult { get; set; }
        public Task<VerificationResponse[]> Verifications(Guid companyId, int id, int offset = 0) => Task.FromResult(VerificationData);
        public List<VerificationRequest> VerifyRequests { get; } = [];
        public Task<VerificationResponse> Verify(Guid companyId, int id, VerificationRequest value)
        {
            VerifyRequests.Add(value);
            var result = VerificationResult ?? throw new InvalidOperationException();
            VerificationData = [result, .. VerificationData]; return Task.FromResult(result);
        }
        public Task<DetailResponse[]> Details(Guid companyId, int contractorId, string kind, int offset = 0, int limit = 50) => Task.FromResult(DetailData);
        public Task<DetailResponse> Detail(Guid companyId, int contractorId, string kind, int id) => Task.FromResult(DetailData.Single(x => x.Id == id));
        public Task<DetailResponse> SaveDetail(Guid companyId, int contractorId, string kind, DetailWriteRequest value, bool isNew)
        {
            DetailWrites.Add(value);
            if (DetailSaveErrors.TryDequeue(out var queued)) throw queued;
            if (SaveError is not null) throw SaveError;
            return Task.FromResult(new DetailResponse(value.Id == 0 ? 1 : value.Id, companyId, contractorId, kind, value.Data, "AAAAAAAAAAE="));
        }
        public (string? Search, string? Country, bool? Active, int Offset, int Limit) LastQuery { get; private set; }
        public int LoginCalls { get; private set; }
        public Exception? LoginError { get; set; }
        public Task<SessionResponse>? PendingLogin { get; set; }
        public Action<string, string>? CheckLoginInput { get; set; }
        public Guid LoginUserId { get; set; } = FixtureUserId;
        public Task<SessionResponse> Login(string userName, string password)
        {
            LoginCalls++; CheckLoginInput?.Invoke(userName, password);
            if (LoginError != null) throw LoginError;
            return PendingLogin ?? Task.FromResult(new SessionResponse(userName, Expires, InstallationAdmin, PasswordChangeRequired, LoginUserId));
        }
        public Task<CompanyResponse[]>? PendingCompanies { get; set; }
        public Task<CompanyResponse[]> Companies() => CompanyListError ? throw new HttpRequestException() : PendingCompanies ?? (AddedCompanies is { } added ? Task.FromResult(added) : null) ?? Task.FromResult<CompanyResponse[]>(
            [new(A, "Firma A", Permissions), new(B, "Firma B", Permissions)]);
        public List<Guid> ProfileCalls { get; } = [];
        public Task<CompanyProfileResponse>? PendingProfile { get; set; }
        public Exception? ProfileError { get; set; }
        public Task<CompanyProfileResponse> Profile(Guid id)
        { ProfileCalls.Add(id); if (ProfileError != null) throw ProfileError; return PendingProfile ?? Task.FromResult(new CompanyProfileResponse(WrongCompany ? B : id, $"Firma {id}", null, null)); }
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => Task.FromResult(ContractorRow?.Invoke(companyId, id) ?? new ContractorResponse(id, companyId, "DEMO", "Kontrahent", "PL", RowVersion: "AAAAAAAAAAE="));
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew)
        {
            Writes.Add(value);
            if (SaveError is not null) throw SaveError;
            return Task.FromResult(new ContractorResponse(value.Id, companyId, value.Code, value.Name, value.CountryCode, null, value.IsActive, "AAAAAAAAAAI="));
        }
        public Task<ContractorResponse[]> Contractors(Guid id, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50)
        {
            ContractorCalls++;
            LastQuery = (search, country, active, offset, limit);
            if (ContractorError is not null) return Task.FromException<ContractorResponse[]>(ContractorError);
            return Pending ?? Task.FromResult<ContractorResponse[]>([new(1, WrongCompany ? B : id, "DEMO", "Kontrahent", "PL")]);
        }
        public Task Logout()
        {
            if (LogoutError) throw new HttpRequestException();
            LoggedOut = true;
            return Task.CompletedTask;
        }
        public void Dispose() => Disposed = true;
    }
}
