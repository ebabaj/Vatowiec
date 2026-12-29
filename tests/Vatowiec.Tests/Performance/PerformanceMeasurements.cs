using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests.Performance;

public sealed class PerformanceFactAttribute : FactAttribute
{
    public PerformanceFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VATOWIEC_PERFORMANCE")))
            Skip = "Pomiar wydajności uruchamia DatabaseTools: performance <nazwa> (docs/wydajnosc.md).";
    }
}

/// <summary>
/// Pomiar pracy z dokumentami całego roku (docs/wydajnosc.md): prawdziwe okno programu, prawdziwy klient API, prawdziwe API i SQL Server,
/// fikcyjne firmy z 1000, 10 000 i 50 000 dokumentów. Wynikiem są pliki w artifacts/performance: tabela czasów, najdłuższe zapytania i skróty
/// odpowiedzi serwera — dwa pomiary tych samych danych muszą mieć te same skróty, inaczej zmiana zepsuła wynik, a nie tylko go przyspieszyła.
/// </summary>
[Collection("LocalSql")]
[Trait("Category", "Performance")]
public sealed class PerformanceMeasurements
{
    private const int From = 202601, To = 202612, Repeats = 3;
    // Tyle czeka na odpowiedź sam program (VatowiecApiClient.Connect); dłuższy odczyt użytkownik widzi jako błąd.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    // Czynność dłuższa niż 3 s jest mierzona raz — powtarzanie nic nie wyjaśnia, a wydłuża pomiar.
    private const double Long = 3000;
    private static readonly int[] AllSizes = [1000, 10000, 50000];
    private static readonly int[] Sizes = int.TryParse(Environment.GetEnvironmentVariable("VATOWIEC_PERFORMANCE_SIZE"), out var only) ? [only] : AllSizes;
    private static Guid Company(int size) => Guid.Parse($"cccccccc-0000-4000-8000-{size:000000000000}");

    private sealed record Step(int Size, string Screen, string Name, double Shown, double Finished, double Stall, int Requests, double Kilobytes, int Queries, double QueryTime, double Allocated, bool Failed = false);
    private sealed record Memory(int Size, string Screen, double Megabytes);

    [PerformanceFact]
    public async Task WholeYearOfDocuments_IsMeasured()
    {
        var label = Environment.GetEnvironmentVariable("VATOWIEC_PERFORMANCE")!;
        var output = Environment.GetEnvironmentVariable("VATOWIEC_PERFORMANCE_OUTPUT")!;
        var system = Environment.GetEnvironmentVariable("ConnectionStrings__VatowiecSystemTest")!;
        Assert.Equal("Vatowiec_System_Test", new SqlConnectionStringBuilder(system).InitialCatalog);
        Directory.CreateDirectory(output);
        Environment.SetEnvironmentVariable("ConnectionStrings__VatowiecSystem", system);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });
        const string login = "fixture-performance";
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = login };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            Assert.Equal("Vatowiec_System_Test", db.Database.GetDbConnection().Database);
            foreach (var size in Sizes)
                db.CompanyAccesses.Add(new(user.Id, Company(size), CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments | CompanyPermission.ViewContractors));
            await db.SaveChangesAsync();
        }

        using var sql = new SqlCounter();
        var traffic = new Traffic();
        VatowiecApiClient Connect()
        {
            var http = app.CreateDefaultClient(new Uri("https://localhost"), new CookieContainerHandler(), new TrafficHandler(traffic));
            http.Timeout = Limit;
            return new(http);
        }

        // 1. Serwer: te same odczyty bez okna — czas i skrót odpowiedzi.
        // Części uruchamia się osobno (DatabaseTools: performance <nazwa> serwer | okno), nigdy jednocześnie — zakłóciłyby sobie pomiar.
        if (Environment.GetEnvironmentVariable("VATOWIEC_PERFORMANCE_PART") != "okno")
        {
            var server = new List<Step>(); var answers = new List<string>();
            using var api = Connect();
            await api.Login(login, password);
            foreach (var size in Sizes)
            {
                await Server(api, size, traffic, sql, server, answers);
                await File.WriteAllTextAsync(Path.Combine(output, label + "-serwer.md"), Table($"Serwer — pomiar „{label}”", server));
                await File.WriteAllLinesAsync(Path.Combine(output, label + "-odpowiedzi.txt"), answers);
                await File.WriteAllTextAsync(Path.Combine(output, label + "-sql.txt"), sql.Slowest());
            }
            // Izolacja firm: każda firma podaje własną liczbę dokumentów (i tylko ją).
            Assert.All(Sizes, size => Assert.Contains(answers, x => x.StartsWith($"{size}|Dokumenty: liczba dokumentów|{size}|", StringComparison.Ordinal)));
            return;
        }

        // 2. Okno programu.
        var steps = new List<Step>(); var memory = new List<Memory>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                        using var model = new MainViewModel(_ => Connect()) { UserName = login };
                        var window = new MainWindow(model) { Width = 1600, Height = 900 }; lifetime.MainWindow = window;
                        try
                        {
                            var meter = new Meter(traffic, sql);
                            window.Show(); await meter.Quiet();
                            await model.Login(password); await meter.Quiet();
                            // Pierwszy przebieg tylko rozgrzewa program (kompilacja, plany zapytań) i nie trafia do wyników.
                            await Window(model, Sizes[0], meter, [], []);
                            foreach (var size in Sizes)
                            {
                                await Window(model, size, meter, steps, memory);
                                await File.WriteAllTextAsync(Path.Combine(output, label + "-okno.md"), Table($"Okno — pomiar „{label}”", steps) + "\n| Dokumenty | Otwarty ekran | Pamięć MB |\n|---|---|---|\n"
                                    + string.Concat(memory.Select(x => FormattableString.Invariant($"| {x.Size} | {x.Screen} | {x.Megabytes:0.0} |\n"))));
                            }
                            finished.TrySetResult();
                        }
                        catch (Exception e) { finished.TrySetException(e); }
                        finally { window.Close(); lifetime.Shutdown(); }
                    })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { finished.TrySetException(e); }
        })
        { IsBackground = true, Name = "Pomiar okna programu" };
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromMinutes(40));
    }

    private static string Table(string title, List<Step> steps) => $"# {title}\n\nCzasy w ms, mediana z {Repeats} powtórzeń (czynność dłuższa niż 3 s — jeden raz). „Gotowe” — razem z licznikami miesięcy i szczegółami; „Przerwa” — najdłuższy czas bez reakcji okna.\n\n"
        + "| Dokumenty | Ekran | Czynność | Widać | Gotowe | Przerwa | API | KB | SQL | Czas SQL | Przydzielone MB |\n|---|---|---|---|---|---|---|---|---|---|---|\n"
        + string.Concat(steps.Select(x => FormattableString.Invariant($"| {x.Size} | {x.Screen} | {x.Name} | {(x.Failed ? "**błąd** " : "")}{x.Shown:0} | {x.Finished:0} | {x.Stall:0} | {x.Requests} | {x.Kilobytes:0} | {x.Queries} | {x.QueryTime:0} | {x.Allocated:0.0} |\n")));

    private static async Task Server(VatowiecApiClient api, int size, Traffic traffic, SqlCounter sql, List<Step> steps, List<string> answers)
    {
        var id = Company(size);
        var year = new TablePeriod(TablePeriods.Issue, From, To);
        var vat = new VatEntrySearchRequest(VatRegisterSides.Sale, null, new(TablePeriods.VatPeriod, From, To));
        var list = new DocumentSearchRequest(Period: year, Limit: 101);
        var deep = size * 8 / 10;
        // Wartość do porównania pomiarów to skrót całej treści odpowiedzi; „note” jest czytelną liczbą.
        async Task Read<T>(string screen, string name, Func<Task<T>> read, Func<T, object?>? note = null)
        {
            var times = new List<Step>(); string? hash = null; T last = default!;
            for (var i = 0; i <= Repeats; i++)
            {
                traffic.Reset(); sql.Reset(); var watch = Stopwatch.StartNew();
                var failed = false;
                try { last = await read(); } catch (Exception error) when (error is ApiException or TaskCanceledException) { failed = true; }
                var ms = watch.Elapsed.TotalMilliseconds;
                if (failed || ms > Long)
                {
                    times = [new(size, screen, name, ms, ms, 0, traffic.Count, traffic.Bytes / 1024.0, sql.Count, sql.Time, 0, failed)]; hash = failed ? null : traffic.LastHash;
                    break;
                }
                Assert.True(hash is null || hash == traffic.LastHash, $"{size} {screen} {name}: ta sama odpowiedź ma różną treść."); hash = traffic.LastHash;
                if (i > 0) times.Add(new(size, screen, name, ms, ms, 0, traffic.Count, traffic.Bytes / 1024.0, sql.Count, sql.Time, 0));
            }
            steps.Add(Median(times));
            answers.Add(hash is null ? $"{size}|{screen}: {name}|brak odpowiedzi w czasie|" : $"{size}|{screen}: {name}|{note?.Invoke(last)}|{hash}");
        }

        await Read("Dokumenty", "pierwsza porcja", () => api.SearchDocuments(id, list));
        await Read("Dokumenty", "dalsza porcja", () => api.SearchDocuments(id, list with { Offset = deep }));
        await Read("Dokumenty", "sortowanie po kontrahencie", () => api.SearchDocuments(id, list with { Sort = [new("CounterpartyName")] }));
        await Read("Dokumenty", "sortowanie po kwocie, dalsza porcja", () => api.SearchDocuments(id, list with { Sort = [new("TotalAmount", true)], Offset = deep }));
        await Read("Dokumenty", "sortowanie po kategorii VAT", () => api.SearchDocuments(id, list with { Sort = [new("VatCategory")] }));
        await Read("Dokumenty", "filtr po kontrahencie", () => api.SearchDocuments(id, list with { Filters = [new("CounterpartyName", ["Hurtownia Fikcyjna 7", "Sklep Fikcyjna 9"])] }));
        await Read("Dokumenty", "szukanie tekstu", () => api.SearchDocuments(id, list with { Text = "FS/14" }));
        await Read("Dokumenty", "tylko do uzupełnienia", () => api.SearchDocuments(id, list with { OnlyIncomplete = true }));
        await Read("Dokumenty", "liczba dokumentów", () => api.CountDocuments(id, list), x => x.Total);
        await Read("Dokumenty", "liczby przy miesiącach", () => api.DocumentMonths(id, new(TablePeriods.Issue, From, To)), x => $"{x.Sum(m => m.Total)}/{x.Sum(m => m.Incomplete)}");
        await Read("Dokumenty", "wartości filtra: kontrahent", () => api.DocumentColumnValues(id, new(list, "CounterpartyName")), x => x.Values.Length);
        await Read("Dokumenty", "wartości filtra: rejestr VAT", () => api.DocumentColumnValues(id, new(list, "VatRegister")), x => x.Values.Length);
        await Read("Dokumenty", "jeden dokument", () => api.Document(id, size / 2));
        await Read("KPiR", "cały rok", () => api.KpirMonth(id, From, To), x => string.Create(CultureInfo.InvariantCulture, $"{x.Entries.Length};{x.Month.TotalRevenue};{x.Month.TotalExpenses};{x.YearToDate.TotalRevenue};{x.YearToDate.TotalExpenses}"));
        await Read("KPiR", "ostatni miesiąc", () => api.KpirMonth(id, To, To), x => string.Create(CultureInfo.InvariantCulture, $"{x.Entries.Length};{x.Month.TotalRevenue};{x.Month.TotalExpenses};{x.YearToDate.TotalRevenue};{x.YearToDate.TotalExpenses}"));
        await Read("KPiR", "dokumenty do ujęcia", () => api.KpirPending(id, From, To), x => x.Length);
        await Read("KPiR", "liczby przy miesiącach", () => api.KpirPendingMonths(id, From, To), x => x.Sum(m => m.Incomplete));
        await Read("Rejestry VAT", "pierwsza porcja", () => api.SearchVatEntries(id, vat));
        await Read("Rejestry VAT", "dalsza porcja", () => api.SearchVatEntries(id, vat with { Offset = deep / 2 }));
        await Read("Rejestry VAT", "zakup, pierwsza porcja", () => api.SearchVatEntries(id, vat with { Register = VatRegisterSides.Purchase }));
        await Read("Rejestry VAT", "sortowanie po kontrahencie", () => api.SearchVatEntries(id, vat with { Sort = [new("CounterpartyName")] }));
        await Read("Rejestry VAT", "filtr po kontrahencie", () => api.SearchVatEntries(id, vat with { Filters = [new("CounterpartyName", ["Hurtownia Fikcyjna 7", "Sklep Fikcyjna 9"])] }));
        await Read("Rejestry VAT", "sumy sprzedaży", () => api.VatEntryTotals(id, vat), x => System.Text.Json.JsonSerializer.Serialize(x));
        await Read("Rejestry VAT", "sumy zakupu", () => api.VatEntryTotals(id, vat with { Register = VatRegisterSides.Purchase }), x => System.Text.Json.JsonSerializer.Serialize(x));
        await Read("Rejestry VAT", "dokumenty do ujęcia", () => api.VatPending(id, new(VatRegisterSides.Sale, From, To)), x => x.Length);
        await Read("Rejestry VAT", "liczby przy miesiącach", () => api.VatPendingMonths(id, new(VatRegisterSides.Sale, From, To)), x => x.Sum(m => m.Incomplete));
    }

    private static async Task Window(MainViewModel model, int size, Meter meter, List<Step> steps, List<Memory> memory)
    {
        async Task Measure(string screen, string name, Func<int, Task> action, Func<int, Task>? before = null, Func<bool>? done = null)
        {
            var times = new List<Step>();
            for (var i = 0; i < Repeats; i++)
            {
                if (before is not null) { await before(i); await meter.Quiet(); }
                var step = await meter.Run(size, screen, name, () => action(i));
                times.Add(done?.Invoke() == false ? step with { Failed = true } : step);
                if (step.Shown > Long || times[^1].Failed) { times = [times[^1]]; break; }
            }
            steps.Add(Median(times));
        }
        async Task Keep(string screen) { await meter.Quiet(); memory.Add(new(size, screen, Managed() - empty)); }

        if (model.IsCompanySelection) await model.OpenClickedCompany(model.Companies.Single(x => x.CompanyId == Company(size)));
        else await model.SwitchCompany(Company(size));
        await meter.Quiet();
        Assert.True(model.IsDashboard, model.Message);
        empty = Managed();

        // Dokumenty: okres wybrany raz zostaje okresem pracy, więc kolejne otwarcia od razu pokazują cały rok.
        await model.OpenDocuments(); await model.Documents!.Period.SetRange(From, To); await meter.Quiet();
        Task Leave() { model.CloseDocumentArea(); return Task.CompletedTask; }
        await Measure("Dokumenty", "otwarcie", _ => model.OpenDocuments(), _ => Leave(), () => model.Documents!.Rows.Count == MainViewModel.TableChunk);
        await Keep("Dokumenty");
        await Measure("Dokumenty", "zmiana zaznaczenia", i => { model.Documents!.Selected = model.Documents.Rows.ElementAtOrDefault(i * 3 + 1); return Task.CompletedTask; }, done: () => model.Documents!.Selected is not null);
        await Measure("Dokumenty", "kolejna porcja", _ => model.Documents!.LoadMore(), done: () => model.Documents!.Rows.Count > MainViewModel.TableChunk);
        await Measure("Dokumenty", "sortowanie", _ => model.ChangeSort("Documents", "CounterpartyName", false), i => i == 0 ? Task.CompletedTask : Unsort("Documents"), () => model.Documents!.Rows.Count == MainViewModel.TableChunk);
        await Unsort("Documents"); await meter.Quiet();
        await Measure("Dokumenty", "filtr", _ => model.ApplyFilter("Documents", "CounterpartyName", new("CounterpartyName", ["Hurtownia Fikcyjna 7"])), _ => model.ClearFilters("Documents"));
        await model.ClearFilters("Documents"); await meter.Quiet();
        await Leave(); await meter.Quiet();

        await model.OpenKpir(); await meter.Quiet();
        await Measure("KPiR", "otwarcie", _ => model.OpenKpir(), _ => Leave(), () => model.Kpir!.Rows.Length == size * 9 / 10);
        await Keep("KPiR");
        await Measure("KPiR", "zmiana zaznaczenia", i => { model.Kpir!.Current = model.Kpir.Rows.ElementAtOrDefault(i * 3 + 1); return Task.CompletedTask; }, done: () => model.Kpir!.Current is not null);
        await Measure("KPiR", "sortowanie", _ => model.ChangeSort("KpirEntries", "CounterpartyName", false), i => i == 0 ? Task.CompletedTask : Unsort("KpirEntries"));
        await Unsort("KpirEntries"); await meter.Quiet();
        await Measure("KPiR", "filtr", _ => model.ApplyFilter("KpirEntries", "CounterpartyName", new("CounterpartyName", ["Hurtownia Fikcyjna 7"])), _ => model.ClearFilters("KpirEntries"));
        await model.ClearFilters("KpirEntries"); await meter.Quiet();
        await Leave(); await meter.Quiet();

        await model.OpenVatRegisters(); await meter.Quiet();
        await Measure("Rejestry VAT", "otwarcie", _ => model.OpenVatRegisters(), _ => Leave(), () => model.VatRegisters!.Rows.Count == MainViewModel.TableChunk);
        await Keep("Rejestry VAT");
        var table = model.VatRegisters!.TableId;
        await Measure("Rejestry VAT", "zmiana zaznaczenia", i => { model.VatRegisters!.Current = model.VatRegisters.Rows.ElementAtOrDefault(i * 3 + 1); return Task.CompletedTask; }, done: () => model.VatRegisters!.Current is not null);
        await Measure("Rejestry VAT", "sortowanie", _ => model.ChangeSort(table, "CounterpartyName", false), i => i == 0 ? Task.CompletedTask : Unsort(table), () => model.VatRegisters!.Rows.Count == MainViewModel.TableChunk);
        await Unsort(table); await meter.Quiet();
        await Measure("Rejestry VAT", "filtr", _ => model.ApplyFilter(table, "CounterpartyName", new("CounterpartyName", ["Hurtownia Fikcyjna 7"])), _ => model.ClearFilters(table));
        await model.ClearFilters(table); await meter.Quiet();
        await Leave(); await meter.Quiet();

        // Kolejne kliknięcia tego samego nagłówka: rosnąco → malejąco → bez sortowania.
        async Task Unsort(string tableId) { for (var i = 0; i < 3 && model.SortOf(tableId).Length > 0; i++) { await model.ChangeSort(tableId, "CounterpartyName", false); await meter.Quiet(); } }
    }
    private static double empty;

    private static double Managed()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return GC.GetTotalMemory(true) / 1024.0 / 1024.0;
    }

    private static Step Median(List<Step> all) => all.OrderBy(x => x.Shown).ElementAt(all.Count / 2) with
    {
        Finished = Middle(all.Select(x => x.Finished)),
        Stall = Middle(all.Select(x => x.Stall)),
        QueryTime = Middle(all.Select(x => x.QueryTime)),
        Allocated = Middle(all.Select(x => x.Allocated))
    };
    private static double Middle(IEnumerable<double> values) { var all = values.Order().ToArray(); return all[all.Length / 2]; }

    // Mierzy na wątku okna: kiedy widać wynik czynności, kiedy ustają zapytania i ile najdłużej okno nie reagowało.
    private sealed class Meter(Traffic traffic, SqlCounter sql)
    {
        public async Task Quiet()
        {
            // Szczegóły wczytują się 300 ms po zmianie zaznaczenia — cisza musi trwać dłużej.
            var last = Stopwatch.StartNew(); var seen = traffic.Changes;
            while (last.ElapsedMilliseconds < 500)
            {
                await Task.Delay(20);
                if (traffic.Active > 0 || traffic.Changes != seen) { seen = traffic.Changes; last.Restart(); }
            }
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.SystemIdle);
        }

        public async Task<Step> Run(int size, string screen, string name, Func<Task> action)
        {
            await Quiet(); traffic.Reset(); sql.Reset();
            using var stop = new CancellationTokenSource(); double worst = 0;
            var watcher = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var sent = Stopwatch.GetTimestamp();
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                    worst = Math.Max(worst, Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
                    await Task.Delay(5);
                }
            });
            await Task.Delay(30); worst = 0;
            var memory = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
            await action();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var shown = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            await Quiet();
            var done = traffic.Last > start ? Stopwatch.GetElapsedTime(start, traffic.Last).TotalMilliseconds : shown;
            var allocated = (GC.GetAllocatedBytesForCurrentThread() - memory) / 1024.0 / 1024.0;
            stop.Cancel(); await watcher;
            return new(size, screen, name, shown, Math.Max(shown, done), worst, traffic.Count, traffic.Bytes / 1024.0, sql.Count, sql.Time, allocated);
        }
    }

    private sealed class Traffic
    {
        private long bytes, last; private int count, active, changes;
        public int Count => count; public long Bytes => Interlocked.Read(ref bytes); public int Active => Volatile.Read(ref active); public int Changes => Volatile.Read(ref changes);
        public long Last => Interlocked.Read(ref last);
        public string? LastHash { get; private set; }
        public void Reset() { count = 0; bytes = 0; last = 0; }
        public void Begin() { Interlocked.Increment(ref active); Interlocked.Increment(ref count); Interlocked.Increment(ref changes); }
        public void End(byte[]? body)
        {
            if (body is not null) { Interlocked.Add(ref bytes, body.Length); LastHash = Convert.ToHexString(SHA256.HashData(body))[..32]; }
            Interlocked.Exchange(ref last, Stopwatch.GetTimestamp()); Interlocked.Increment(ref changes); Interlocked.Decrement(ref active);
        }
    }

    private sealed class TrafficHandler(Traffic traffic) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            traffic.Begin(); byte[]? body = null;
            try
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
                body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                return response;
            }
            finally { traffic.End(body); }
        }
    }

    // Polecenia SQL wysłane przez EF Core w tym procesie — liczba, łączny czas i najdłuższe do obejrzenia planów.
    private sealed class SqlCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly List<IDisposable> subscriptions = [];
        private readonly Dictionary<string, (int Count, double Total, double Max, string Example)> all = [];
        private int count; private double time;
        public SqlCounter() => subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        public int Count { get { lock (all) return count; } }
        public double Time { get { lock (all) return time; } }
        public void Reset() { lock (all) { count = 0; time = 0; } }
        public void OnNext(DiagnosticListener value) { if (value.Name == "Microsoft.EntityFrameworkCore") subscriptions.Add(value.Subscribe(this)); }
        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Value is not CommandExecutedEventData data) return;
            lock (all)
            {
                count++; time += data.Duration.TotalMilliseconds;
                var text = data.Command.CommandText; var known = all.GetValueOrDefault(text); var ms = data.Duration.TotalMilliseconds;
                var example = ms >= known.Max ? data.Command.Connection?.Database + "\n" + string.Join("\n", data.Command.Parameters.Cast<SqlParameter>().Select(p => $"{p.ParameterName} {p.SqlDbType}({p.Size}) = {(p.Value?.ToString() is { Length: > 200 } long_ ? long_[..200] + $"… ({long_.Length} znaków)" : p.Value)}")) : known.Example;
                all[text] = (known.Count + 1, known.Total + ms, Math.Max(known.Max, ms), example);
            }
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public string Slowest()
        {
            lock (all) return string.Join("\n\n", all.OrderByDescending(x => x.Value.Max).Take(60).Select(x => FormattableString.Invariant($"==== najdłużej {x.Value.Max:0} ms, razem {x.Value.Total:0} ms, wykonań {x.Value.Count}\n{x.Value.Example}\n{x.Key}")));
        }
        public void Dispose() { foreach (var x in subscriptions) x.Dispose(); }
    }
}
