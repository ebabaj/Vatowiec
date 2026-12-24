using System.Text.RegularExpressions;

namespace Vatowiec.Tests;

// Kwoty w komunikatach serwera mają polski zapis (55,75) niezależnie od języka Windows: liczba z miejscami po przecinku
// w tekście musi mieć w tym samym wierszu jawną kulturę — string.Create(Polish, $"…") albo Invariant dla danych technicznych.
public sealed partial class PolishAmountsGuardTests
{
    [Fact]
    public void EveryDecimalFormatInServerText_HasExplicitCulture()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent!;
        var found = 0;
        foreach (var file in new[] { "Modules", "Server", "SharedContracts" }
            .SelectMany(x => Directory.EnumerateFiles(Path.Combine(root.FullName, "src", x), "*.cs", SearchOption.AllDirectories))
            .Where(x => !x.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !x.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                if (!Format().IsMatch(line)) continue;
                found++;
                Assert.True(line.Contains("string.Create(", StringComparison.Ordinal) || line.Contains("Invariant", StringComparison.Ordinal),
                    $"{Path.GetRelativePath(root.FullName, file)}:{number} — kwota bez jawnej kultury: {line.Trim()}");
            }
        }
        Assert.True(found >= 10, $"Znaleziono tylko {found} formatów kwot — zmieniony zapis w kodzie, popraw wzorzec testu.");
    }

    [GeneratedRegex(@"\{[^{}""]*:(N[1-9]|F[1-9]|(#,##)?0\.[0#]+)\}|\.ToString\(""(N[1-9]|F[1-9]|(#,##)?0\.[0#]+)""\)")]
    private static partial Regex Format();
}
