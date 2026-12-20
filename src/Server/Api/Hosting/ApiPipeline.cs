using Microsoft.Data.SqlClient;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Operations;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Hosting;

/// <summary>Rejestracja usług aplikacyjnych i wspólne elementy potoku żądań API.</summary>
internal static class ApiPipeline
{
    private const string PasswordPolicyPath = "/api/v1/installation/security/password-policy";

    /// <summary>Usługi aplikacyjne wywoływane przez endpointy (ADR-046).</summary>
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddSingleton<ServerErrorLog>(); // ADR-090
        services.AddSingleton<IIdentifierChecksum, PolishNipChecksum>();
        services.AddSingleton<IIdentifierChecksum, FinnishVatChecksum>();
        services.AddSingleton<IIdentifierChecksum, CroatianVatChecksum>();
        services.AddScoped<TaxIdentifierValidator>();
        services.AddScoped<IdentifierChecks>();
        services.AddScoped<ContractorFieldWriter>();
        services.AddScoped<Core.Infrastructure.Imports.LegacyNumberRules>(); // ADR-080
        services.AddScoped<CompanyOperationRequests>();
        services.AddScoped<CompanyBackupService>();
        services.AddScoped<Core.Infrastructure.ServerTls.ServerTlsService>();
        services.AddScoped<Core.Infrastructure.ExchangeRates.ExchangeRateAdministrationService>();
        services.AddSingleton<Core.Infrastructure.ServerTls.IServerCertificateSource, Core.Infrastructure.ServerTls.LocalMachineCertificateSource>();
        services.AddSingleton(sp => Core.Infrastructure.ServerTls.ServerTlsPaths.From(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<ServerCertificateProvider>();
        services.AddHostedService(sp => sp.GetRequiredService<ServerCertificateProvider>());
        Core.Infrastructure.Registries.RegistryRegistration.AddRegistryAdapters(services);
        // ADR-051: uzupełnianie adresów kontrahentów z importu JPK w tle.
        services.AddSingleton<VatRegisterGusQueue>();
        services.AddHostedService<VatRegisterGusWorker>();
        // ADR-053: integracja z FakturaXL.
        Core.Infrastructure.Integrations.FakturaXlRegistration.AddFakturaXl(services);
        services.AddSingleton<FakturaXlFetchQueue>();
        services.AddHostedService<FakturaXlFetchWorker>();
        // ADR-064: wizualizacja PDF faktur z KSeF (niezmieniony generator MF w osobnym procesie).
        services.AddOptions<Core.Infrastructure.Integrations.KsefPdfOptions>().BindConfiguration(Core.Infrastructure.Integrations.KsefPdfOptions.Section);
        services.AddSingleton<Core.Infrastructure.Integrations.IKsefPdfRenderer, Core.Infrastructure.Integrations.KsefPdfRenderer>();
        return services;
    }

    /// <summary>
    /// Nagłówki bez cache, wymóg HTTPS dla /api/v1 (poza zaufanym potokiem Personal) oraz zamiana
    /// znanych wyjątków na konkretne kody błędów zamiast surowych wyjątków SQL (AGENTS §6.7).
    /// </summary>
    public static WebApplication UseApiErrorHandling(this WebApplication app, Func<HttpContext, bool> isTrustedPipe)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api/v1"))
            {
                context.Response.Headers.CacheControl = "no-cache, no-store";
                context.Response.Headers.Pragma = "no-cache";
                if (!context.Request.IsHttps && !isTrustedPipe(context))
                {
                    await WriteError(context, 400, new { code = "https_required" });
                    return;
                }
            }

            try
            {
                await next(context);
            }
            catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge && !context.Response.HasStarted)
            {
                // Stabilizacja 2 (pkt 6.4): przekroczony limit treści żądania (domyślne 30 MB Kestrela) — czytelny komunikat
                // zamiast „API odrzuciło żądanie”. Limitu nie zwiększamy; klient ogranicza pliki do 20 MB (Base64 +33%).
                await WriteError(context, 413, new { code = "request_too_large", message = "Żądanie jest za duże — serwer przyjmuje najwyżej 30 MB danych naraz (plik do 20 MB). Nic nie zapisano." });
            }
            catch (BadHttpRequestException)
            {
                await WriteError(context, 400, new { code = "invalid_request" });
            }
            catch (CompanyResolutionException error)
            {
                await WriteError(context, error.Forbidden ? 403 : 503, new { code = error.Code });
            }
            catch (UserAdministrationException error)
            {
                await WriteError(context, error.Status, new { code = error.Code, message = error.Message });
            }
            catch (Exception exception) when (Sql(exception) is { } error && !context.Response.HasStarted)
            {
                // Tylko metadane diagnostyczne: nigdy treść SQL, parametry ani connection string.
                app.Logger.LogError("Database operation failed: SQL {SqlNumber}, route {Route}, correlation {CorrelationId}",
                    error.Number, context.Request.Path.Value, context.TraceIdentifier);
                var (status, body) = SqlFailure(context, error);
                await WriteError(context, status, body);
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException) when (!context.Response.HasStarted)
            {
                // Stabilizacja 2: konflikt wersji nieobsłużony przez endpoint — 409 zamiast błędu 500.
                await WriteError(context, 409, new { code = "concurrency_conflict", message = "Dane zmieniły się w tym czasie. Odśwież widok i ponów zmianę." });
            }
        });
        return app;
    }

    /// <summary>Sesja z obowiązkową zmianą hasła ma dostęp wyłącznie do endpointów zmiany hasła (ADR-033).</summary>
    public static WebApplication UsePasswordChangeGate(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Items.ContainsKey("Vatowiec:MustChangePassword") && context.Request.Path.Value is not
                ("/api/v1/auth/csrf" or "/api/v1/auth/me" or "/api/v1/auth/logout" or "/api/v1/auth/password"))
            {
                await WriteError(context, 403, new
                {
                    code = "user_password_change_required",
                    message = "Przed dalszą pracą ustaw własne hasło."
                });
                return;
            }
            await next(context);
        });
        return app;
    }

    // SqlException wprost albo opakowany przez EF (DbUpdateException) — bez względu na miejsce w endpointach.
    private static SqlException? Sql(Exception error) => error switch
    {
        SqlException sql => sql,
        Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: SqlException sql } and not Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => sql,
        _ => null
    };

    // Stabilizacja 2 (przegląd §6.1 A2): rodzaj awarii bazy rozpoznany po numerze. Blokada operacji (sp_getapplock,
    // THROW 51000/51002) — 409, nic nie zapisano (stabilizacja 3: ten sam numer z wyzwalacza niezmiennej historii
    // to nie blokada — SqlErrors rozróżnia je po komunikacie; taki błąd idzie dalej jako 503); zakleszczenie, przekroczony czas i niedostępność — 503 z prośbą
    // o sprawdzenie stanu przed ponowieniem (zapis z wieloma krokami mógł się częściowo wykonać albo zakończyć tuż
    // przed zerwaniem). Bez treści błędu SQL. Baza systemowa i polityka haseł — jak dotąd.
    internal static (int Status, object Body) SqlFailure(HttpContext context, SqlException error)
    {
        if (context.Request.Path.StartsWithSegments(PasswordPolicyPath)) return (503, PasswordPolicyFailure(error));
        var company = context.Request.Path.StartsWithSegments("/api/v1/companies");
        return error.Number switch
        {
            _ when SqlErrors.IsLockUnavailable(error) => (409, new { code = "operation_busy", message = (string?)"Tę operację wykonuje w tej chwili ktoś inny. Nic nie zapisano — spróbuj za chwilę." }),
            1205 => (503, new { code = "database_deadlock", message = (string?)"Operację przerwano z powodu jednoczesnej zmiany tych samych danych. Odśwież widok i sprawdź stan przed ponowieniem." }),
            -2 => (503, new { code = "database_timeout", message = (string?)"Baza danych nie odpowiedziała w oczekiwanym czasie. Wynik operacji nie jest pewny — odśwież widok i sprawdź stan przed ponowieniem." }),
            _ when company => (503, new { code = "company_database_unavailable", message = (string?)"Baza danych firmy jest chwilowo niedostępna albo odrzuciła operację. Odśwież widok i sprawdź stan przed ponowieniem." }),
            _ => (503, new { code = "system_unavailable", message = (string?)null })
        };
    }

    private static object PasswordPolicyFailure(SqlException error)
    {
        return error.Number == 208
            ? new
            {
                code = "password_policy_schema_missing",
                message = (string?)"Brak schematu polityki haseł w bazie systemowej instalacji. Administrator musi wykonać przygotowaną migrację System po sprawdzeniu backupu."
            }
            : new
            {
                code = "password_policy_unavailable",
                message = (string?)"Nie można odczytać lub zapisać polityki haseł w bazie systemowej instalacji. Nie potwierdzono operacji."
            };
    }

    private static Task WriteError(HttpContext context, int status, object body)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(body);
    }
}
