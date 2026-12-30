using System.Text.Json.Serialization;
using Vatowiec.Api.Endpoints;
using Vatowiec.Api.Hosting;
using Vatowiec.Api.Security;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

PersonalWorker? personalWorker = null;
if (args is ["--personal-worker", _, _])
{
    if (!OperatingSystem.IsWindows()) return;
    personalWorker = await PersonalWorker.Prepare(args);
    if (personalWorker == null) return;
}
await using var personalLifetime = personalWorker;
var builder = personalWorker == null ? WebApplication.CreateBuilder(args) :
    WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = PersonalDatabaseTarget.Edition });
if (personalWorker != null)
{
    if (!OperatingSystem.IsWindows()) return;
    personalWorker.Configure(builder);
}
else if (builder.Environment.IsEnvironment(PersonalDatabaseTarget.Edition))
    throw new InvalidOperationException("Personal wymaga uruchomienia przez lokalny klient VATowiec.");
if (builder.Environment.IsEnvironment(PersonalPrototypeDatabase.Edition))
    PersonalPrototypeConfiguration.Configure(builder);

// Ustawienia tej instalacji poza repozytorium (np. AllowedHosts) — tylko Network; Personal ma własną konfigurację.
if (personalWorker == null && !builder.Environment.IsEnvironment(PersonalPrototypeDatabase.Edition))
    LocalSettings.Add(builder.Configuration, builder.Environment.ContentRootFileProvider);
if (personalWorker == null) ServerTlsHosting.ConfigureManagedEndpoints(builder);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);
builder.Services.AddApiSecurity(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration,
    builder.Environment.IsDevelopment());
builder.Services.AddApplicationServices();

var app = builder.Build();

app.UseApiDiagnosticHeaders(); // ADR-090: przed obsługą wyjątków, która czyści nagłówki
app.UseExceptionHandler();
app.UseApiErrorHandling(context => personalWorker?.IsTrustedPipe(context) == true);
app.UseServerErrorLog(); // ADR-090: wewnątrz zamiany wyjątków na kody błędów
if (personalWorker == null) app.UseHttpsRedirection();
app.UseAuthentication();
app.UsePasswordChangeGate();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapHealthChecks("/health").AllowAnonymous();
app.MapGet("/api/v1/status", () => new ApiStatusResponse("Vatowiec", "M0-skeleton"))
    .WithName("GetApiStatus").AllowAnonymous();

app.MapAuthentication();
app.MapUserAdministration();
app.MapGusConfiguration();
app.MapRegistryConfiguration();
app.MapSmsInstallation(); // ADR-105
app.MapPrintTemplates(); // ADR-083
app.MapTaxRules(); // ADR-086
app.MapJpkDefinitions(); // ADR-089
app.MapCompanies();
app.MapTaxOffices();
app.MapKsefLighthouse(); // ADR-068
app.MapAbout();
app.MapServerErrors(); // ADR-090
app.MapCompanyOperations();
app.MapBackupPolicy();
app.MapTableViews();
app.MapExchangeRateAdministration();
if (personalWorker == null) app.MapServerTls();

if (personalWorker != null && OperatingSystem.IsWindows()) personalWorker.Attach(app);
await app.RunAsync();

// Punkt wejścia udostępniony hostowi testowemu bez uruchamiania zewnętrznego procesu.
public partial class Program;
