using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-056: POMOC → O programie i Licencje. Właściwa pomoc (instrukcja) powstanie później.
public sealed record AboutLine(string Label, string Value);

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
        lines.Add(new("Licencja", "MIT — szczegóły: POMOC → Licencje"));
        return [.. lines];
    }

    private static string Describe(string version, DateTime? builtAtUtc) =>
        builtAtUtc is { } built ? $"{version} (kompilacja {built.ToLocalTime():yyyy-MM-dd HH:mm})" : version;

    // Teksty licencji kopiowane przy budowaniu do katalogu licenses obok programu.
    public static LicenseEntry[] Licenses(string? baseDirectory = null)
    {
        var root = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, "licenses");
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
                    Add(name, file);
            }
        entries.Add(new(".NET (Microsoft)", ".NET, ASP.NET Core i Entity Framework Core firmy Microsoft są udostępniane na licencji MIT.\n" +
            "Źródła i pełne teksty licencji: https://github.com/dotnet"));
        return [.. entries];
    }
}
