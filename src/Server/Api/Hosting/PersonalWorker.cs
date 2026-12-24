using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Personal;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Api.Hosting;

// There is intentionally no HTTP bootstrap route. Only the spawning desktop inherits both handles.
public sealed class PersonalWorker : IDisposable, IAsyncDisposable
{
    private readonly AnonymousPipeClientStream input;
    private readonly AnonymousPipeClientStream output;
    private readonly StreamReader reader;
    private readonly StreamWriter writer;
    private PersonalInstallation? installation;
    private PersonalApiConnection? endpoint;
    private PersonalPipeTransport? transport;
    private PersonalOperations? operations; // ADR-091: kopie, firmy, KSeF, NBP i wysyłka JPK jak w instalacji sieciowej
    private bool stopped;
    public bool IsTrustedPipe(HttpContext context) => transport?.IsTrusted(context) == true;
    private PersonalWorker(string readHandle, string writeHandle)
    {
        input = new(PipeDirection.In, readHandle); output = new(PipeDirection.Out, writeHandle);
        // Do not let SqlLocalDB (or any later child) inherit the desktop lifetime channel.
        if (!SetHandleInformation(input.SafePipeHandle.DangerousGetHandle(), 1, 0) ||
            !SetHandleInformation(output.SafePipeHandle.DangerousGetHandle(), 1, 0)) throw new IOException("Nie przygotowano prywatnego kanału Personal.");
        reader = new(input); writer = new(output) { AutoFlush = true };
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);
    [SupportedOSPlatform("windows")]
    public static async Task<PersonalWorker?> Prepare(string[] args)
    {
        var worker = new PersonalWorker(args[1], args[2]);
        try
        {
            var root = JsonSerializer.Deserialize<string>(await worker.reader.ReadLineAsync() ?? throw new IOException());
            worker.installation = new PersonalInstallation(root ?? throw new IOException());
            while (await worker.reader.ReadLineAsync() is { } line)
            {
                var request = JsonSerializer.Deserialize<PersonalSetupCommand>(line) ?? throw new IOException(); line = "";
                try
                {
                    if (request.Operation == "status") await worker.Write(await worker.installation.Status());
                    else if (request.Operation == "initialize")
                    {
                        await worker.installation.Initialize(request, worker.Write);
                        await worker.Write(await worker.installation.Status());
                    }
                    else if (request.Operation == "serve")
                    {
                        await worker.installation.Update(worker.Write); // ADR-091: kopia i brakujące migracje po nowszej wersji programu
                        await worker.installation.VerifyComplete(); return worker;
                    }
                    else await worker.Write(new(false, "Nieznana operacja kreatora.", "error"));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    await worker.Write(new(false, SafeError(ex), "error"));
                }
                finally { request.Password = null; }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { try { await worker.Write(new(false, SafeError(ex), "error")); } catch (IOException) { } }
        await worker.DisposeAsync(); return null;
    }
    private static string SafeError(Exception error) => error switch
    {
        PersonalSetupException => error.Message,
        Microsoft.Data.SqlClient.SqlException => "Nie udało się otworzyć albo przygotować bazy danych. Zachowano dotychczasowe dane. Uruchom program ponownie; jeśli błąd powraca, zgłoś go autorowi.",
        UnauthorizedAccessException => "Brak dostępu do katalogu danych VATowca. Sprawdź uprawnienia konta Windows i wolne miejsce na dysku.",
        _ => "Nie ukończono przygotowania programu. Zachowano zapisane etapy. Uruchom program ponownie, aby wznowić."
    };
    [SupportedOSPlatform("windows")]
    public void Configure(WebApplicationBuilder builder)
    {
        // Ignore Network Kestrel/connection overrides, including inherited environment variables.
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(installation!.Configuration());
        endpoint = new(installation.State.InstallationId, "Vatowiec.Personal." + Guid.NewGuid().ToString("N"), Environment.ProcessId);
        transport = new(endpoint); transport.Configure(builder);
        builder.Services.AddDataProtection().SetApplicationName("VATowiec.Personal." + installation.State.InstallationId)
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(installation.Root, "Keys", "Sessions"))).ProtectKeysWithDpapi(false);
        builder.Services.PostConfigure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
            Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme, o =>
            { o.Cookie.Name = "Vatowiec.Personal.Session"; o.Cookie.SecurePolicy = CookieSecurePolicy.None; });
        builder.Services.PostConfigure<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>(o =>
            { o.Cookie.Name = "Vatowiec.Personal.Csrf"; o.Cookie.SecurePolicy = CookieSecurePolicy.None; });
    }
    public void Attach(WebApplication app)
    {
        if (OperatingSystem.IsWindows())
            operations = new(installation!.OperationsConfiguration(), app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<PersonalOperations>());
        app.Lifetime.ApplicationStopping.Register(() => operations?.RequestStop());
        app.Lifetime.ApplicationStarted.Register(() => _ = Started(app));
    }
    private async Task Started(WebApplication app)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            await EndPreviousSessions(app);
            await Write(new(true, "Program jest gotowy.", "ready", Complete: true, ApiAddress: endpoint!.Identity, Connection: endpoint));
            operations?.Start();
            // A close command or EOF from a closed/crashed desktop stops only this host, gracefully.
            await reader.ReadLineAsync();
        }
        catch (IOException) { }
        finally { app.Lifetime.StopApplication(); }
    }
    // ADR-054 §6: sesja kończy się z programem, więc sesje poprzedniego uruchomienia (także po awarii) nie mogą już posłużyć.
    private static async Task EndPreviousSessions(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        try
        {
            await scope.ServiceProvider.GetRequiredService<SystemDbContext>().UserSessions.Where(x => x.RevokedAtUtc == null && x.ExpiresAtUtc > now)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAtUtc, now));
        }
        // Bez bazy nikt się nie zaloguje; stare sesje i tak wygasną (ProgramLimit).
        catch (Microsoft.Data.SqlClient.SqlException) { }
    }
    private Task Write(PersonalSetupStatus status) => writer.WriteLineAsync(JsonSerializer.Serialize(status));
    public async Task StopLocalDb()
    {
        if (!OperatingSystem.IsWindows() || installation == null || stopped) return;
        stopped = true;
        if (operations != null) await operations.DisposeAsync(); // Przed zatrzymaniem LocalDB: kończy własne połączenia i operacje.
        try { await installation.StopLocalDb(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Environment.ExitCode = 2;
            // Metadata only, no SQL details, secrets or settings. The desktop receives a shutdown warning.
            try { await Write(new(false, "Program zakończył pracę, ale baza danych nie potwierdziła zatrzymania. Dane zachowano.", "shutdown")); }
            catch (IOException) { }
        }
    }
    public async ValueTask DisposeAsync() { await StopLocalDb(); Dispose(); }
    public void Dispose()
    {
        writer.Dispose(); reader.Dispose(); output.Dispose(); input.Dispose();
        if (OperatingSystem.IsWindows()) installation?.Dispose();
    }
}
