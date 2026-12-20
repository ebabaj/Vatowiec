using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vatowiec.Api.Hosting;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;
using Vatowiec.SharedContracts.Diagnostics;

namespace Vatowiec.Tests;

// ADR-090, krok 1: nagłówki korelacji i operacji oraz opis błędu serwera tylko dla użytkownika, którego żądanie się nie powiodło.
// Bez bazy: /about bez adresu bazy kończy się nieobsłużonym wyjątkiem.
public sealed class ApiDiagnosticsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string UserHeader = "X-Fixture-User";
    private static readonly Guid Operator = Guid.Parse("00000000-0000-4000-8000-00000000000a"), Other = Guid.Parse("00000000-0000-4000-8000-00000000000b");

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(!Guid.TryParse(Request.Headers[UserHeader], out var id)
            ? AuthenticateResult.NoResult()
            : AuthenticateResult.Success(new(new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, id.ToString()), new(ClaimTypes.Name, "operator")], Scheme.Name)), Scheme.Name)));
    }

    private WebApplicationFactory<Program> Application() => factory.WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Production");
        builder.ConfigureLogging(log => log.ClearProviders());
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:VatowiecSystem"] = null }));
        builder.ConfigureServices(services => services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("Fixture", null));
        builder.ConfigureServices(services => services.PostConfigure<AuthenticationOptions>(options =>
            (options.DefaultScheme, options.DefaultAuthenticateScheme, options.DefaultChallengeScheme) = ("Fixture", "Fixture", "Fixture")));
    });

    private static HttpClient Client(WebApplicationFactory<Program> application, Guid? user)
    {
        var client = application.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        if (user is { } id) client.DefaultRequestHeaders.Add(UserHeader, id.ToString());
        return client;
    }
    private static string? Header(HttpResponseMessage response, string name) => response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    [Fact]
    public async Task EveryApiResponse_HasCorrelationAndRoutePattern_VersionOnlyForSignedIn()
    {
        using var application = Application();
        using var anonymous = Client(application, null);
        using var status = await anonymous.GetAsync("/api/v1/status?nip=0000000019");
        Assert.NotEmpty(Header(status, ApiDiagnosticHeaders.CorrelationId)!);
        Assert.Equal("GET /api/v1/status", Header(status, ApiDiagnosticHeaders.Operation));
        Assert.Null(Header(status, ApiDiagnosticHeaders.ServerVersion));
        using var health = await anonymous.GetAsync("/health");
        Assert.Null(Header(health, ApiDiagnosticHeaders.CorrelationId));

        using var signedIn = Client(application, Operator);
        using var missing = await signedIn.GetAsync("/api/v1/diagnostics/errors/nieznany");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("GET /api/v1/diagnostics/errors/{correlationId}", Header(missing, ApiDiagnosticHeaders.Operation));
        Assert.Equal(ProductVersionInfo.Of(typeof(Program).Assembly).Version, ProductVersionInfo.FromHeader(Header(missing, ApiDiagnosticHeaders.ServerVersion))!.Version);
    }

    [Fact]
    public async Task ServerFailure_IsDescribedOnlyToItsUser_WithoutExceptionText()
    {
        using var application = Application();
        using var http = Client(application, Operator);
        using var api = new VatowiecApiClient(http);
        var error = await Assert.ThrowsAsync<ApiException>(() => api.About());
        Assert.Equal(500, error.StatusCode);
        Assert.Equal("GET /api/v1/about", error.Operation);
        Assert.NotNull(api.ServerVersion); // nagłówki przetrwały czyszczenie odpowiedzi przez obsługę wyjątków
        var details = await api.ServerError(error.CorrelationId!);
        Assert.Equal(error.CorrelationId, details.CorrelationId);
        Assert.Equal("GET /api/v1/about", details.Operation);
        Assert.Contains("System.InvalidOperationException", details.ExceptionTypes);
        Assert.Contains(details.Frames, x => x.File == "src/Server/Api/Endpoints/AboutEndpoints.cs" && x.Line > 0);

        using var raw = await http.GetAsync("/api/v1/diagnostics/errors/" + Uri.EscapeDataString(error.CorrelationId!));
        using var document = JsonDocument.Parse(await raw.Content.ReadAsStringAsync());
        Assert.Equal(["correlationId", "exceptionTypes", "frames", "occurredAtUtc", "operation", "sqlNumber"], document.RootElement.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal));

        using var other = Client(application, Other);
        using var anonymous = Client(application, null);
        var path = "/api/v1/diagnostics/errors/" + Uri.EscapeDataString(error.CorrelationId!);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }

    [Fact]
    public void ErrorLog_KeepsLimitedNumberOfErrors()
    {
        var log = new ServerErrorLog(TimeProvider.System);
        for (var i = 0; i <= ServerErrorLog.Capacity; i++) log.Add(Operator, "nr" + i, null, new InvalidOperationException("tekst 0000000019"));
        Assert.Null(log.Find(Operator, "nr0"));
        var last = log.Find(Operator, "nr" + ServerErrorLog.Capacity)!;
        Assert.DoesNotContain("0000000019", JsonSerializer.Serialize(last));
    }

    // Identyfikator z Kestrela (serwer testowy nadaje inny) i operacja każdej trasy API muszą pasować do kontraktu zgłoszeń.
    [Fact]
    public void RoutesOfWholeApi_FitReportContract()
    {
        using var application = Application();
        _ = application.Server;
        var endpoints = application.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Where(x => x.RoutePattern.RawText?.TrimStart('/').StartsWith("api/v1/", StringComparison.Ordinal) == true).ToArray();
        Assert.True(endpoints.Length > 100);
        foreach (var endpoint in endpoints)
            foreach (var method in endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods)
            {
                var operation = ApiDiagnostics.Operation(method, endpoint);
                var kept = BugReportContract.ToJson(new(Error: new(null, null, null, null, operation, "0HNABCDEFGH12:00000007", null, null, null)))["error"]!;
                Assert.True(operation == kept["operation"]?.GetValue<string>(), operation);
                Assert.NotNull(kept["correlationId"]);
            }
    }
}
