using System.Diagnostics;
using System.Text.Json;
using Vatowiec.Core.Application;
using Vatowiec.DatabaseTools;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Tests;

// Drugi przegląd kodu (2026-12-24, zmiana 98c977d): przykłady z raportu bez bazy danych. Dane fikcyjne.
public sealed class Review98c977dTests
{
    // R08: zgodna stopka nie zakrywa innej kwoty nagłówka; przy korekcie nagłówek może mieć kwotę po zmianie, a stopka różnicę.
    [Fact]
    public void R08_FooterDoesNotHideOtherTotal()
    {
        var day = new DateOnly(2099, 1, 5);
        string? Difference(decimal? total, decimal? footer, bool correction) => SameInvoice.Difference(day, total, footer, "PLN", day, 123m, "PLN", correction);
        Assert.Contains("246,00", Difference(246m, 123m, false));
        Assert.Null(Difference(246m, 123m, true));
        Assert.Null(Difference(123m, 246m, false));
        Assert.Null(Difference(null, 123m, false));
        Assert.Contains("246,00", Difference(null, 246m, false));
        Assert.Contains("246,00", Difference(246m, 200m, true));
        Assert.Null(Difference(null, null, false));
    }

    // R23: działanie trwające dłużej niż minutę nie zostawia nowego wyboru nad starymi wierszami.
    [Fact]
    public async Task R23_ReadWaitsForLongOperation()
    {
        var (busy, period, shown, steps) = (false, 1, 0, 0);
        var latest = new LatestRead(async action => { if (!busy) await action(); }, () => period, () => { shown = period; return Task.CompletedTask; }, () => false,
            step => { if (++steps == 1500) busy = false; return Task.CompletedTask; });
        await latest.Run();
        Assert.Equal(1, shown);
        (busy, period) = (true, 2);
        await latest.Run();
        Assert.Equal((2, 1500), (shown, steps));
    }

    [Fact]
    public async Task R23_AbandonedScreenStopsWaiting()
    {
        var (closed, reads, steps) = (false, 0, 0);
        var latest = new LatestRead(_ => Task.CompletedTask, () => 1, () => { reads++; return Task.CompletedTask; }, () => closed,
            step => { if (++steps == 3) closed = true; return Task.CompletedTask; });
        await latest.Run();
        Assert.Equal((0, 3), (reads, steps));
    }

    // Atrapa serwera SQL: awaria w wybranym kroku.
    private sealed class FakeServer(string? failure = null)
    {
        public Dictionary<string, bool> Databases { get; } = new(StringComparer.Ordinal); // nazwa → znacznik bazy testowej
        public List<string> Reports { get; } = [];

        private void Step(string step) { if (step == failure) throw new InvalidOperationException("Awaria: " + step); }

        public TestDatabaseSet Set() => new(["S", "A", "B"],
            x => Task.FromResult(Databases.ContainsKey(x)),
            x => Task.FromResult(Databases[x]),
            x => { Step("create " + x); Databases.Add(x, false); return Task.CompletedTask; },
            x => { Step("mark " + x); Databases[x] = true; return Task.CompletedTask; },
            x => { Step("drop " + x); Databases.Remove(x); return Task.CompletedTask; },
            Reports.Add);
    }

    // R32: przygotowanie przerwane po dowolnym kroku nie zostawia baz tego przebiegu.
    [Theory]
    [InlineData("create S")]
    [InlineData("mark S")]
    [InlineData("create A")]
    [InlineData("mark A")]
    [InlineData("create B")]
    [InlineData("mark B")]
    public async Task R32_InterruptedPreparationLeavesNoDatabases(string failure)
    {
        var server = new FakeServer(failure);
        var set = server.Set();
        await Assert.ThrowsAsync<InvalidOperationException>(set.Prepare);
        Assert.Empty(await set.Cleanup());
        Assert.Empty(server.Databases);
    }

    [Fact]
    public async Task R32_ForeignDatabaseIsNeverTouched()
    {
        // Obca baza zatrzymuje przebieg przed pierwszą zmianą i zostaje; pozostałość wcześniejszego przebiegu (ze znacznikiem) znika.
        var server = new FakeServer();
        (server.Databases["S"], server.Databases["B"]) = (true, false);
        var set = server.Set();
        await Assert.ThrowsAsync<InvalidOperationException>(set.Prepare);
        Assert.Equal(["B", "S"], server.Databases.Keys.Order());
        Assert.Equal(["B"], await set.Cleanup());
        Assert.Equal(["B"], server.Databases.Keys);
        Assert.Contains("B", Assert.Single(server.Reports));

        // Nieusunięta baza jest zgłaszana, a pozostałe i tak znikają.
        server = new FakeServer("drop A");
        set = server.Set();
        await set.Prepare();
        Assert.Equal(["A"], await set.Cleanup());
        Assert.Equal(["A"], server.Databases.Keys);
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "../.."));

    // R02: „brak podatności” tylko po pełnym raporcie.
    [Fact]
    public async Task R02_IncompleteScanIsAnError()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("vatowiec-scan-").FullName;
        try
        {
            var solution = Path.Combine(folder, "Test.slnx");
            await File.WriteAllTextAsync(solution, """<Solution><Folder Name="/a/"><Project Path="a/A.csproj" /></Folder><Project Path="b/B.csproj" /></Solution>""");
            object Project(string name, params object[] packages) => new { path = Path.Combine(folder, name).Replace('\\', '/'), frameworks = new[] { new { framework = "net10.0", transitivePackages = packages } } };
            async Task<(int Code, string Text)> Scan(object report)
            {
                var file = Path.Combine(folder, "report.json");
                await File.WriteAllTextAsync(file, report as string ?? JsonSerializer.Serialize(report));
                var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Root(), "tools/ci/Test-VulnerablePackages.ps1"), "-Solution", solution, "-ReportPath", file })
                    start.ArgumentList.Add(argument);
                using var process = Process.Start(start)!;
                var text = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                return (process.ExitCode, text);
            }
            var sources = new[] { "https://example.invalid/index.json" };
            var both = new[] { Project("a/A.csproj"), Project("b/B.csproj") };
            Assert.Equal(0, (await Scan(new { version = 1, sources, projects = both })).Code);

            Assert.Equal(1, (await Scan("")).Code);
            Assert.Equal(1, (await Scan("error: brak sieci")).Code);
            Assert.Equal(1, (await Scan(new { version = 1, projects = both })).Code);
            Assert.Equal(1, (await Scan(new { version = 1, sources, problems = new[] { new { level = "error", text = "Fikcyjny błąd źródła" } }, projects = both })).Code);
            var partial = await Scan(new { version = 1, sources, projects = both[..1] });
            Assert.Equal(1, partial.Code); Assert.Contains("B.csproj", partial.Text);
            var vulnerable = await Scan(new { version = 1, sources, projects = new[] { both[0], Project("b/B.csproj", new { id = "Fikcyjny.Pakiet", resolvedVersion = "1.0.0", vulnerabilities = new[] { new { severity = "High" } } }) } });
            Assert.Equal(1, vulnerable.Code); Assert.Contains("Fikcyjny.Pakiet 1.0.0", vulnerable.Text);
        }
        finally { Directory.Delete(folder, true); }
    }
}
