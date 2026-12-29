using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;

namespace Vatowiec.DatabaseTools;

// Pomiar wydajności na fikcyjnych firmach (docs/wydajnosc.md): 1000, 10 000 i 50 000 dokumentów jednego roku. Firmy zostają między
// pomiarami, żeby wyniki „przed” i „po” powstały na tych samych danych; usuwa je cleanup-performance. Nie dotyka baz developerskich.
internal static partial class LocalDatabases
{
    private static readonly int[] PerformanceSizes = [1000, 10000, 50000];
    private static readonly string[] PerformanceNames = [.. PerformanceSizes.Select(PerformanceDatabase)];
    private static string PerformanceDatabase(int size) => $"Vatowiec_Wydajnosc_{size}";
    private static Guid PerformanceCompany(int size) => Guid.Parse($"cccccccc-0000-4000-8000-{size:000000000000}");
    private static string PerformanceName(int size) => $"Firma pomiarowa {size} — dane fikcyjne";

    public static async Task PreparePerformance()
    {
        foreach (var size in PerformanceSizes)
        {
            var database = PerformanceDatabase(size);
            var isNew = !await Exists(database);
            await CreateOrCheck(database);
            await using var company = CompanyContext(database, PerformanceCompany(size));
            company.Database.SetCommandTimeout(600);
            await company.Database.MigrateAsync();
            if (!isNew && await company.Documents.CountAsync() == size) { Console.WriteLine($"{database}: {size} dokumentów już jest."); continue; }
            if (await company.Documents.AnyAsync()) throw new InvalidOperationException($"{database} ma inną liczbę dokumentów — wykonaj cleanup-performance.");
            var watch = Stopwatch.StartNew();
            if (!await company.CompanyProfiles.IgnoreQueryFilters().AnyAsync())
            {
                company.CompanyProfiles.Add(new CompanyProfile(PerformanceCompany(size), PerformanceName(size)));
                await company.SaveChangesAsync();
            }
            await company.Database.ExecuteSqlRawAsync(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PerformanceSeed.sql")), new SqlParameter("@n", size));
            Console.WriteLine($"{database}: {size} dokumentów w {watch.Elapsed.TotalSeconds:0.0} s.");
        }
    }

    // Katalog firm pomiarowych jest w tymczasowej bazie System_Test, więc konta i firmy z Vatowiec_System nie są ruszane.
    public static async Task MeasurePerformance(string label, string part)
    {
        if (label.Length == 0 || !label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new InvalidOperationException("Nazwa pomiaru: litery, cyfry, „-” albo „_” (np. przed, po).");
        // „serwer:50000” — tylko jedna firma, do sprawdzania pojedynczej poprawki.
        var (piece, only) = part.Split(':') is [var a, var b] ? (a, b) : (part, "");
        if (piece is not ("serwer" or "okno") || only.Length > 0 && !PerformanceSizes.Any(x => x.ToString() == only))
            throw new InvalidOperationException("Część pomiaru: serwer albo okno, a dla jednej firmy np. serwer:50000.");
        await PreparePerformance();
        try
        {
            await TestSet.Prepare();
            await using (var system = SystemContext(TestDatabases[0]))
            {
                await system.Database.MigrateAsync();
                foreach (var size in PerformanceSizes)
                {
                    system.Companies.Add(new Company(PerformanceCompany(size), PerformanceName(size)));
                    system.CompanyDatabases.Add(new CompanyDatabaseRegistration(PerformanceCompany(size), Server, PerformanceDatabase(size), "LocalWindows"));
                }
                await system.SaveChangesAsync();
            }
            var root = RepositoryRoot();
            var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false };
            foreach (var argument in new[] { "test", "tests/Vatowiec.Tests", "-c", "Debug", "--no-build", "--nologo", "--filter", "Category=Performance", "--logger", "console;verbosity=normal" })
                start.ArgumentList.Add(argument);
            start.Environment["DOTNET_ENVIRONMENT"] = "Development";
            start.Environment["VATOWIEC_PERFORMANCE"] = label;
            start.Environment["VATOWIEC_PERFORMANCE_PART"] = piece;
            start.Environment["VATOWIEC_PERFORMANCE_SIZE"] = only;
            start.Environment["VATOWIEC_PERFORMANCE_OUTPUT"] = Path.Combine(root, "artifacts", "performance");
            start.Environment["ConnectionStrings__VatowiecSystemTest"] = Connection(TestDatabases[0]);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Nie uruchomiono pomiaru.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException("Pomiar nie zakończył się prawidłowo.");
        }
        finally { await CleanupTests(); }
    }

    public static async Task CleanupPerformance()
    {
        foreach (var database in PerformanceNames)
        {
            if (!await Exists(database)) continue;
            await CheckOwnership(database);
            await DropTestDatabase(database);
            Console.WriteLine($"Usunięto: {database}.");
        }
    }

    private static string RepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Vatowiec.slnx"))) root = root.Parent;
        return root?.FullName ?? throw new InvalidOperationException("Nie znaleziono Vatowiec.slnx.");
    }
}
