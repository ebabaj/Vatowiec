using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Api.Security;

public static class ApiSecurity
{
    public const string SessionClaim = "vatowiec:session";
    public const string CsrfHeader = "X-CSRF-TOKEN";

    // ADR-054: odpowiedź każdego uwierzytelnionego żądania podaje aktualny termin sesji.
    public const string SessionExpiresHeader = "X-Vatowiec-Session-Expires";

    // ADR-068: żądania bierne (odpytywanie w tle) nie przedłużają sesji — bezczynny program musi wygasnąć po czasie.
    public static bool IsPassive(PathString path) => path.Equals(Endpoints.KsefLighthouseEndpoints.Path, StringComparison.OrdinalIgnoreCase) || Endpoints.KsefEndpoints.IsPending(path) ||
        Endpoints.KsefSubmissionEndpoints.IsState(path) || Endpoints.SmsEndpoints.IsState(path);

    public static void AddApiSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var lifetime = SessionLifetime.From(configuration);
        services.AddSingleton(lifetime);
        services.AddVatowiecIdentity();
        services.AddSingleton<CompanySchemaVerificationCache>();
        services.AddScoped<CompanyDatabaseResolver>();
        services.AddScoped<ICompanyDatabaseContextFactory, CompanyDatabaseContextFactory>();
        services.AddSingleton<DummyPassword>();
        services.AddScoped<UserAdministrationService>();
        services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, InstallationAdministratorHandler>();
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ApplicationScheme, options =>
        {
            options.Cookie.Name = "__Host-Vatowiec.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.SlidingExpiration = false;
            // Cookie żyje najwyżej do górnej granicy sesji; bezczynność sprawdza sesja w bazie (ADR-054).
            options.ExpireTimeSpan = lifetime.Max;
            options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
            options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
            options.Events.OnValidatePrincipal = ValidateSession;
        });
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<TimeProvider>((options, clock) => options.TimeProvider = clock);
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.AddPolicy(InstallationAdministration.Policy, policy => policy.RequireAuthenticatedUser().AddRequirements(new InstallationAdministratorRequirement()));
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = "__Host-Vatowiec.Csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = (int)HttpStatusCode.TooManyRequests;
            options.AddPolicy("registries", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
        });
    }

    private static async Task ValidateSession(CookieValidatePrincipalContext context)
    {
        try
        {
            var services = context.HttpContext.RequestServices;
            var user = await services.GetRequiredService<SignInManager<ApplicationUser>>().ValidateSecurityStampAsync(context.Principal);
            if (user is null || user.IsArchived || user.IsBlocked || !Guid.TryParse(context.Principal?.FindFirstValue(SessionClaim), out var sessionId) ||
                await services.GetRequiredService<UserManager<ApplicationUser>>().IsLockedOutAsync(user))
            {
                context.RejectPrincipal();
                return;
            }
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
            var system = services.GetRequiredService<SystemDbContext>();
            var ct = context.HttpContext.RequestAborted;
            var session = await system.UserSessions.AsNoTracking()
                .Where(x => x.Id == sessionId && x.UserId == user.Id && x.RevokedAtUtc == null && x.ExpiresAtUtc > now)
                .Select(x => new { x.CreatedAtUtc, x.ExpiresAtUtc }).SingleOrDefaultAsync(ct);
            if (session is null) { context.RejectPrincipal(); return; }
            // ADR-054: praca przesuwa termin bezczynności, najdalej do górnej granicy od zalogowania.
            // Zapis najwyżej raz na minutę na sesję, bez skracania terminu.
            var expiry = session.ExpiresAtUtc;
            var extended = services.GetRequiredService<SessionLifetime>().Extend(session.CreatedAtUtc, now);
            if (!IsPassive(context.HttpContext.Request.Path) && extended - expiry >= SessionLifetime.WriteStep &&
                await system.UserSessions.Where(x => x.Id == sessionId && x.RevokedAtUtc == null && x.ExpiresAtUtc < extended)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.ExpiresAtUtc, extended), ct) == 1)
                expiry = extended;
            context.HttpContext.Response.Headers[SessionExpiresHeader] = expiry.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            if (user.MustChangePassword || (await services.GetRequiredService<IPasswordPolicyProvider>().Read(ct))
                .IsExpired(user.PasswordChangedAtUtc, now)) context.HttpContext.Items["Vatowiec:MustChangePassword"] = true;
        }
        catch (Exception error) when (error is SqlException or InvalidOperationException)
        {
            context.RejectPrincipal(); // Brak katalogu lub weryfikacji nie daje sesji ani domyślnej firmy.
        }
    }
}

// ADR-054: sesja wygasa po bezczynności (Authentication:SessionMinutes, 1–120, domyślnie 30)
// i najpóźniej po górnej granicy od zalogowania (Authentication:SessionMaxHours, 1–24, domyślnie 12).
// ADR-054 §6: w instalacji na jednym komputerze (Authentication:EndsWithProgram) sesja trwa do „Wyloguj” albo zamknięcia programu —
// bez wylogowania po bezczynności; ProgramLimit jest tylko zabezpieczeniem, a sesje poprzedniego uruchomienia unieważnia start API.
public sealed record SessionLifetime(TimeSpan Idle, TimeSpan Max, bool EndsWithProgram = false)
{
    public static readonly TimeSpan WriteStep = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan ProgramLimit = TimeSpan.FromDays(30);

    public static SessionLifetime From(IConfiguration configuration)
    {
        if (configuration.GetValue("Authentication:EndsWithProgram", false)) return new(ProgramLimit, ProgramLimit, true);
        var max = TimeSpan.FromHours(Math.Clamp(configuration.GetValue("Authentication:SessionMaxHours", 12), 1, 24));
        var idle = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Authentication:SessionMinutes", 30), 1, 120));
        return new(idle < max ? idle : max, max);
    }

    public DateTimeOffset Extend(DateTimeOffset createdAtUtc, DateTimeOffset now)
    {
        var idle = now + Idle;
        var end = createdAtUtc + Max;
        return idle < end ? idle : end;
    }
}

public sealed class DummyPassword
{
    private readonly ApplicationUser user = new();
    private readonly PasswordHasher<ApplicationUser> hasher = new();
    private readonly string hash;
    public DummyPassword() => hash = hasher.HashPassword(user, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    public void Verify(string password) => hasher.VerifyHashedPassword(user, hash, password);
}
