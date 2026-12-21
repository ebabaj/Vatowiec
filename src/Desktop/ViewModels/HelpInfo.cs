using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-056: POMOC → O programie i Licencje. Właściwa pomoc (instrukcja) powstanie później.
// Logo: znak firmy przed wartością (AboutLogo). Wiersz bez etykiety i bez logo to akapit na całą szerokość.
public sealed record AboutLine(string Label, string Value, string? Logo = null);

// Znaki towarowe w oknie O programie — wyłącznie informacyjnie, zob. licenses/THIRD-PARTY-NOTICES.md.
public static class AboutLogo
{
    public const string OpenAI = "OpenAI";
    public const string None = ""; // wiersz z wyrównaniem do logo, bez znaku
}

public sealed record LicenseEntry(string Name, string Text)
{
    public override string ToString() => Name;
}

public static class HelpInfo
{
    public const string Unavailable = "niedostępne";

    public static async Task<AboutLine[]> About(IVatowiecApiClient? api, Guid? companyId, string? companyName)
    {
        var client = ProductVersionInfo.Of(typeof(HelpInfo).Assembly);
        var lines = new List<AboutLine>
        {
            new("Program", "VATowiec"),
            new("Wersja programu", Describe(client.Version, client.BuiltAtUtc)),
        };
        ServerAboutResponse? server = null;
        if (api != null)
        {
            try { server = await api.About(); }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or NotSupportedException) { }
        }
        lines.Add(new("Wersja serwera", server == null ? Unavailable : Describe(server.ServerVersion, server.ServerBuiltAtUtc)));
        lines.Add(new("Wersja bazy", server == null ? client.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : server.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        lines.Add(new("Baza systemowa — ostatnia migracja", server?.SystemMigration ?? Unavailable));
        if (api != null && companyId is { } id)
        {
            string? migration = null;
            try { migration = (await api.CompanyAbout(id)).CompanyMigration; }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or NotSupportedException) { }
            lines.Add(new($"Baza firmy {companyName} — ostatnia migracja", migration ?? Unavailable));
        }
        return [.. lines];
    }

    // Autorzy i licencja w oknie O programie (tekst właściciela). Wiersz bez etykiety — akapit na całą szerokość.
    public static readonly AboutLine[] Credits =
    [
        new("Autor projektu", "Bartosz Bajkowski"),
        new("Inspiracja", "oryginalny VATowiec autorstwa Piotra"),
        new("Wsparcie programistyczne i projektowe", "OpenAI — ChatGPT i Codex", AboutLogo.OpenAI),
        new("", "Anthropic — Claude (Klaudiusz)", AboutLogo.None),
        new("", "Program rozwijany z wykorzystaniem narzędzi sztucznej inteligencji pod kierownictwem autora projektu."),
        new("Licencja", "MIT — Open Source (szczegóły: POMOC → Licencje)"),
    ];

    private static string Describe(string version, DateTime? builtAtUtc) =>
        builtAtUtc is { } built ? $"{version} (kompilacja {built.ToLocalTime():yyyy-MM-dd HH:mm})" : version;

    // Teksty licencji kopiowane przy budowaniu do katalogu licenses obok programu (ADR-091 §9: obok .exe, nie w lib\).
    public static LicenseEntry[] Licenses(string? baseDirectory = null)
    {
        var root = Path.Combine(baseDirectory ?? Services.ProgramDirectory.Path, "licenses");
        var entries = new List<LicenseEntry>();
        void Add(string name, string path)
        {
            if (File.Exists(path)) entries.Add(new(name, File.ReadAllText(path)));
        }
        Add("VATowiec — licencja MIT", Path.Combine(root, "VATowiec", "LICENSE.txt"));
        Add("Informacje o bibliotekach zewnętrznych", Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        if (Directory.Exists(root))
            foreach (var directory in Directory.GetDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(directory);
                if (name == "VATowiec") continue;
                foreach (var file in Directory.GetFiles(directory).Order(StringComparer.OrdinalIgnoreCase))
                    Add(EntryName(name, Path.GetFileNameWithoutExtension(file)), file);
            }
        entries.Add(new(".NET (Microsoft)", ".NET, ASP.NET Core i Entity Framework Core firmy Microsoft są udostępniane na licencji MIT.\n" +
            "Źródła i pełne teksty licencji: https://github.com/dotnet"));
        return [.. entries];
    }

    // Licencja biblioteki nosi nazwę katalogu; inne pliki tego katalogu (np. informacje o składnikach bibliotek
    // natywnych SkiaSharp) dostają opis, żeby pozycje na liście się nie powtarzały.
    private static string EntryName(string library, string file) =>
        file.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase) ? library
        : file.Contains("NOTICE", StringComparison.OrdinalIgnoreCase) ? $"{library} — informacje o składnikach"
        : $"{library} — {file}";
}
