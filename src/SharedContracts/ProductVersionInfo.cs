using System.Reflection;

namespace Vatowiec.SharedContracts;

// ADR-056: numer wersji programu = wydanie.poprawka.wersja bazy (Directory.Build.props).
// Data kompilacji to czas zapisu pliku zestawu — bez znacznika czasu w kodzie, żeby nie
// wymuszać ponownej kompilacji wszystkich projektów przy każdym budowaniu.
// ADR-090: commit i rodzaj kompilacji. Kompilacja developerska i wydanie ze zmianami poza repozytorium mogą nie
// odpowiadać podanemu commitowi, dlatego rodzaj jest osobną informacją.
public sealed record ProductVersionInfo(string Version, int SchemaVersion, DateTime? BuiltAtUtc, string? SourceCommit = null,
    string Build = ProductVersionInfo.Development)
{
    public const string Release = "release";
    public const string ReleaseModified = "release-modified";
    public const string Development = "development";

    public static ProductVersionInfo Of(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var parts = informational?.Split('+', 2);
        var version = parts?[0] ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        DateTime? built = null;
        try { if (!string.IsNullOrEmpty(assembly.Location)) built = File.GetLastWriteTimeUtc(assembly.Location); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var build = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "VatowiecBuildKind")?.Value;
        return new(version, Schema(version), built, Commit(parts is { Length: 2 } ? parts[1] : null), Kind(build));
    }

    // Wersja serwera w nagłówku odpowiedzi API (ADR-090): „wersja commit rodzaj”, bez commita „-”.
    public string ToHeader() => $"{Version} {SourceCommit ?? "-"} {Build}";

    public static ProductVersionInfo? FromHeader(string? value) =>
        value?.Split(' ') is { Length: 3 } parts && parts[0].Length is > 0 and <= 32 ? new(parts[0], Schema(parts[0]), null, Commit(parts[1]), Kind(parts[2])) : null;

    private static int Schema(string version) => version.Split('.') is { Length: >= 3 } parts && int.TryParse(parts[2], out var value) ? value : 0;
    private static string? Commit(string? value) => value is { Length: 40 } && value.All(char.IsAsciiHexDigitLower) ? value : null;
    private static string Kind(string? value) => value is Release or ReleaseModified ? value : Development;
}

public sealed record ServerAboutResponse(string ServerVersion, int SchemaVersion, DateTime? ServerBuiltAtUtc, string? SystemMigration,
    string? SourceCommit = null, string? Build = null);

public sealed record CompanyDatabaseVersionResponse(Guid CompanyId, string? CompanyMigration);
