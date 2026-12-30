using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Api.Security;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-105: ustawienia SMS-ów instalacji i firmy oraz zlecanie wiadomości z terminów podatkowych. API nie łączy się z SMS-fly — robi to usługa Operations;
// klucz API szyfruje jej kluczem publicznym i nigdy go nie odczytuje.
public static class SmsEndpoints
{
    private const string InstallationPath = "/api/v1/installation/integrations/sms";
    public const int KeyLength = 32;

    // Odpytywane w tle, więc nie przedłużają sesji (ADR-054).
    public static bool IsState(PathString path) => path.Equals(InstallationPath + "/state", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/v1/companies", StringComparison.OrdinalIgnoreCase, out var rest) &&
        rest.Value?.Split('/') is ["", var company, var area, var name, var state] && Guid.TryParse(company, out _) && area.Equals("tax-calendar", StringComparison.OrdinalIgnoreCase) &&
        name.Equals("sms", StringComparison.OrdinalIgnoreCase) && state.Equals("state", StringComparison.OrdinalIgnoreCase);

    // --- Instalacja ---

    public static void MapSmsInstallation(this WebApplication app)
    {
        var group = app.MapGroup(InstallationPath).RequireAuthorization(InstallationAdministration.Policy);
        group.MapGet("", async (SystemDbContext system, CancellationToken ct) => Results.Ok(await Installation(system, ct)));
        group.MapGet("/state", async (SystemDbContext system, CancellationToken ct) => Results.Ok(await Gateway(system, ct)));
        group.MapPut("", SaveInstallation);
        group.MapDelete("", DeleteKey);
        group.MapPost("/check", Check);
    }

    private static async Task<SmsInstallationResponse> Installation(SystemDbContext system, CancellationToken ct)
    {
        var row = await system.SmsConfigurations.AsNoTracking().SingleAsync(ct);
        return new(row.ProtectedApiKey is not null, row.ProtectedApiKey is null ? null : row.KeySavedAtUtc, row.SenderName, await KsefTokenSeal.CurrentKey(system, ct) is not null,
            await Gateway(system, ct), Convert.ToBase64String(row.RowVersion));
    }

    private static async Task<SmsGatewayStatus> Gateway(SystemDbContext system, CancellationToken ct)
    {
        var x = await system.SmsGatewayStates.AsNoTracking().SingleAsync(ct);
        return new(x.RequestedAtUtc is { } wanted && (x.CheckedAtUtc is not { } done || wanted > done), x.CheckedAtUtc, x.Problem, x.Balance,
            x.SenderNames?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [], x.PartPrice);
    }

    private static async Task<IResult> SaveInstallation(SaveSmsInstallationRequest value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return CsrfInvalid();
        var (key, sender, ct) = (Blank(value.ApiKey), Blank(value.SenderName), http.RequestAborted);
        if (key is not null && (key.Length != KeyLength || !key.All(char.IsAsciiLetterOrDigit)))
            return Error(400, "sms_key_invalid", $"Klucz API SMS-fly ma {KeyLength} znaki: litery i cyfry. Skopiuj go z ustawień konta SMS-fly.");
        if (sender is not null && !SmsSender.IsValid(sender)) return Error(400, "sms_sender_invalid", SmsSender.Rule);
        byte[]? sealedKey = null;
        if (key is not null)
        {
            if (await KsefTokenSeal.CurrentKey(system, ct) is not { } service)
                return Error(503, "sms_service_not_ready", "Usługa VATowiec Operations nie przygotowała jeszcze klucza do zabezpieczenia danych. Uruchom usługę i spróbuj za chwilę.");
            var plain = Encoding.UTF8.GetBytes(key);
            try { sealedKey = KsefTokenSeal.SealLarge(service, plain); }
            catch (CryptographicException) { return Error(503, "key_protection_unavailable", "Nie można zabezpieczyć klucza. Sprawdź usługę VATowiec Operations."); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        return await ChangeInstallation(value.RowVersion, http, system, clock, row =>
        {
            if (sealedKey is not null) (row.ProtectedApiKey, row.KeySavedAtUtc) = (sealedKey, clock.GetUtcNow());
            row.SenderName = sender;
        }, sealedKey is not null ? "Replaced" : "Unchanged");
    }

    private static async Task<IResult> DeleteKey([FromBody] DeleteSmsKeyRequest value, HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return CsrfInvalid();
        if (value is not { Confirm: true }) return Error(400, "confirmation_required", "Potwierdź usunięcie klucza SMS-fly.");
        // KeySavedAtUtc zostaje: usługa musi jeszcze zakończyć wiadomości, które czekały na wysłanie.
        return await ChangeInstallation(value.RowVersion, http, system, clock, row => row.ProtectedApiKey = null, "Cleared");
    }

    private static async Task<IResult> ChangeInstallation(string? version, HttpContext http, SystemDbContext system, TimeProvider clock, Action<SmsConfiguration> change, string keyAction)
    {
        var ct = http.RequestAborted;
        if (await http.AuditActor(system) is not { } actor) return NoAuditActor();
        await using var transaction = await system.Database.BeginTransactionAsync(ct);
        await SqlAppLock.AcquireOperation(system.Database, "SmsConfiguration", "Configuration lock unavailable", 10000, ct);
        var row = await system.SmsConfigurations.SingleAsync(ct);
        if (version != Convert.ToBase64String(row.RowVersion)) return Error(409, "configuration_stale", "Ustawienia SMS zmieniły się. Odśwież stan przed ponownym zapisem.");
        // Historia mówi, że klucz zmieniono, ale nigdy nie zawiera jego treści ani szyfrogramu.
        string Snapshot(string? action) => JsonSerializer.Serialize(new { Category = "Sms", KeyConfigured = row.ProtectedApiKey is not null, row.SenderName, KeyAction = action });
        var before = Snapshot(null);
        change(row);
        system.RegistryConfigurationChanges.Add(new("SMS", actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), before, Snapshot(keyAction)));
        await system.SaveChangesAsync(ct);
        if (keyAction == "Cleared")
            await system.SmsGatewayStates.ExecuteUpdateAsync(u => u.SetProperty(x => x.RequestedAtUtc, (DateTimeOffset?)null).SetProperty(x => x.CheckedAtUtc, (DateTimeOffset?)null).SetProperty(x => x.Problem, (string?)null)
                .SetProperty(x => x.Balance, (decimal?)null).SetProperty(x => x.SenderNames, (string?)null).SetProperty(x => x.PartPrice, (decimal?)null), ct);
        else if (row.ProtectedApiKey is not null) await RequestCheck(system, clock, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(await Installation(system, ct));
    }

    private static Task RequestCheck(SystemDbContext system, TimeProvider clock, CancellationToken ct) =>
        system.SmsGatewayStates.ExecuteUpdateAsync(u => u.SetProperty(x => x.RequestedAtUtc, clock.GetUtcNow()), ct);

    private static async Task<IResult> Check(HttpContext http, SystemDbContext system, IAntiforgery csrf, TimeProvider clock)
    {
        if (!await csrf.IsValidRequest(http)) return CsrfInvalid();
        var ct = http.RequestAborted;
        if (!await system.SmsConfigurations.AnyAsync(x => x.ProtectedApiKey != null, ct)) return Error(409, "sms_key_missing", "Najpierw zapisz klucz API SMS-fly.");
        await RequestCheck(system, clock, ct);
        return Results.Ok(await Gateway(system, ct));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // --- Firma ---

    private const CompanyPermission Settings = CompanyPermission.ViewProfile | CompanyPermission.ManageCompanyIntegrations;

    public static void MapCompanySms(this RouteGroupBuilder companies)
    {
        var group = companies.MapGroup("/{companyId:guid}/integrations/sms").AddEndpointFilter(CompanyEndpoints.ValidateCompanySource);
        group.MapGet("/", ReadCompany);
        group.MapPut("/", SaveCompany);
        group.MapPost("/template-test", TestTemplate);
    }

    private static async Task<SmsCompanyResponse> Company(Guid companyId, CompanyDbContext db, SystemDbContext system, CancellationToken ct)
    {
        var settings = await new SmsSettingsStore(db).Read(ct);
        var installation = await system.SmsConfigurations.AsNoTracking().Select(x => new { HasKey = x.ProtectedApiKey != null, x.SenderName }).SingleAsync(ct);
        return new(companyId, settings.IsEnabled, settings.SenderName, installation.HasKey, installation.SenderName, settings.RowVersion)
        {
            DateFormat = settings.DateFormat,
            Items = settings.Items,
            Templates = settings.Templates,
            DaysBefore = settings.DaysBefore,
            SendTime = settings.SendTime
        };
    }

    private static Task<string> CompanyName(Guid companyId, SystemDbContext system, CancellationToken ct) => system.Companies.AsNoTracking().Where(x => x.Id == companyId).Select(x => x.Name).SingleAsync(ct);

    // Podgląd szablonu na wymyślonych kwotach — także niezapisanego. Niczego nie zmienia i nie wysyła.
    private static async Task<IResult> TestTemplate(Guid companyId, SmsTemplateTestRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        var ct = http.RequestAborted;
        await using var access = await s.Resolver.Resolve(http.UserId(), companyId, Settings, s.Env.IsDevelopment(), ct);
        if (!await s.Csrf.IsValidRequest(http)) return CsrfInvalid();
        var items = value?.Items ?? SmsItems.BuiltIn;
        if (items.Length > SmsItems.MaxOwn + SmsItems.BuiltIn.Length || items.Any(x => x is null)) return Error(400, "sms_settings_invalid", "Niepoprawna lista zmiennych.");
        if (items.Select(SmsItems.Problem).FirstOrDefault(x => x is not null) is { } problem) return Results.Ok(new SmsTemplateTest(null, problem));
        var result = await SmsTemplateEngine.Test(value?.Content, await CompanyName(companyId, s.System, ct), items, value?.DateFormat);
        return Results.Ok(new SmsTemplateTest(result.Text, result.Problem));
    }

    private static async Task<IResult> ReadCompany(Guid companyId, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await s.Resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewProfile, s.Env.IsDevelopment(), http.RequestAborted);
        return Results.Ok(await Company(companyId, access.Context, s.System, http.RequestAborted));
    }

    private static async Task<IResult> SaveCompany(Guid companyId, SaveSmsCompanyRequest value, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        var ct = http.RequestAborted;
        await using var access = await s.Resolver.Resolve(http.UserId(), companyId, Settings, s.Env.IsDevelopment(), ct);
        if (!await s.Csrf.IsValidRequest(http)) return CsrfInvalid();
        var sender = Blank(value.SenderName);
        if (sender is not null && !SmsSender.IsValid(sender)) return Error(400, "sms_sender_invalid", SmsSender.Rule);
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        if (value.Items?.Any(x => x is null) == true || value.Templates?.Any(x => x is null) == true) return Error(400, "sms_settings_invalid", "Niepoprawna lista szablonów albo zmiennych.");
        return await IncomeTaxEndpoints.Respond(async () =>
        {
            await new SmsSettingsStore(access.Context).Save(value, sender, await CompanyName(companyId, s.System, ct), new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), s.Clock.GetUtcNow(), ct);
            return Results.Ok(await Company(companyId, access.Context, s.System, ct));
        });
    }

    // --- Terminy podatkowe ---

    public static void MapTaxSms(this RouteGroupBuilder calendar)
    {
        calendar.MapPost("/sms/preview", (Guid companyId, TaxSmsPreviewRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s, IBankAccountValidator accounts) =>
            Send(companyId, http, s, accounts, async (service, _, ct) => await service.Preview(value, ct)));
        calendar.MapPost("/sms", (Guid companyId, TaxSmsRequest? value, HttpContext http, [AsParameters] IncomeTaxRequestServices s, IBankAccountValidator accounts) =>
            Send(companyId, http, s, accounts, async (service, actor, ct) => await service.Create(value, actor, ct)));
        calendar.MapPost("/sms/{id:int}/cancel", (Guid companyId, int id, HttpContext http, [AsParameters] IncomeTaxRequestServices s, IBankAccountValidator accounts) =>
            Send(companyId, http, s, accounts, async (service, actor, ct) => await service.Cancel(id, actor, ct)));
        calendar.MapGet("/sms/state", State); // ?ids=1,2 (identyfikatory wiadomości)
    }

    private static async Task<IResult> Send(Guid companyId, HttpContext http, IncomeTaxRequestServices s, IBankAccountValidator accounts,
        Func<TaxNotificationService, VatEntryActor, CancellationToken, Task<object>> action)
    {
        var ct = http.RequestAborted;
        await using var access = await s.Resolver.Resolve(http.UserId(), companyId, CompanyPermission.ViewDocuments | CompanyPermission.SendSms, s.Env.IsDevelopment(), ct);
        if (!await s.Csrf.IsValidRequest(http)) return CsrfInvalid();
        if (await http.AuditActor(s.System) is not { } actor) return NoAuditActor();
        return await IncomeTaxEndpoints.Respond(async () => Results.Ok(await action(new(access.Context, s.System, await TaxCalendarEndpoints.Service(access.Context, s, accounts, ct), s.Clock),
            new(actor.Id, actor.Issuer, actor.Name, actor.CorrelationId), ct)));
    }

    private static async Task<IResult> State(Guid companyId, string? ids, HttpContext http, [AsParameters] IncomeTaxRequestServices s)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, s.Resolver, s.Env, false);
        var parts = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var wanted = parts.Select(x => int.TryParse(x, out var id) ? id : 0).Where(x => x > 0).Distinct().ToArray();
        if (wanted.Length == 0 || wanted.Length != parts.Length || wanted.Length > TaxSmsRequest.MaxMessages) return Error(400, "tax_sms_invalid", "Podaj wiadomości.");
        return Results.Ok(await TaxNotificationService.States(access.Context, wanted, s.Clock.GetUtcNow(), http.RequestAborted));
    }
}
