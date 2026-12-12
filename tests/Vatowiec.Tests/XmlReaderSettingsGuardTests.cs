using System.Text.RegularExpressions;

namespace Vatowiec.Tests;

// Stabilizacja 3 (§3.4, §13.5): ustawienia czytnika XML zostają przy każdym parserze (różne opcje), więc wymóg
// bezpieczeństwa z AGENTS.md — czytnik zawsze z DtdProcessing.Prohibit i bez XmlResolver — pilnuje ten test na
// źródłach: nowy parser bez tych ustawień nie przejdzie, a wspólna fabryka nie ukrywa różnic między parserami.
public sealed partial class XmlReaderSettingsGuardTests
{
    [Fact]
    public void EveryXmlReaderSettingsInSource_ProhibitsDtdAndHasNoResolver()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent!;
        var files = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(x => !x.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !x.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        var found = 0;
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            // Ustawienia tworzone inaczej niż inicjatorem (np. przypisaniami po konstruktorze) — test ich nie sprawdzi, więc są odrzucane.
            Assert.True(Regex.Count(text, @"new XmlReaderSettings\b") == Settings().Count(text), Path.GetRelativePath(root.FullName, file));
            foreach (Match match in Settings().Matches(text))
            {
                found++;
                var where = $"{Path.GetRelativePath(root.FullName, file)}: {match.Value}";
                Assert.True(match.Value.Contains("DtdProcessing = DtdProcessing.Prohibit", StringComparison.Ordinal), where);
                Assert.True(match.Value.Contains("XmlResolver = null", StringComparison.Ordinal), where);
            }
        }
        Assert.True(found >= 10, $"Znaleziono tylko {found} ustawień czytnika XML — zmieniony zapis w kodzie, popraw wzorzec testu.");
    }

    [GeneratedRegex(@"new XmlReaderSettings\s*\{[^}]*\}")]
    private static partial Regex Settings();
}
