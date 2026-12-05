using System.Reflection;

namespace Vatowiec.SharedContracts;

// ADR-056: numer wersji programu = wydanie.poprawka.wersja bazy (Directory.Build.props).
// Data kompilacji to czas zapisu pliku zestawu — bez znacznika czasu w kodzie, żeby nie
// wymuszać ponownej kompilacji wszystkich projektów przy każdym budowaniu.
public sealed record ProductVersionInfo(string Version, int SchemaVersion, DateTime? BuiltAtUtc)
{
    public static ProductVersionInfo Of(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = informational?.Split('+')[0] ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        var parts = version.Split('.');
        var schema = parts.Length >= 3 && int.TryParse(parts[2], out var value) ? value : 0;
        DateTime? built = null;
        try { if (!string.IsNullOrEmpty(assembly.Location)) built = File.GetLastWriteTimeUtc(assembly.Location); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new(version, schema, built);
    }
}

public sealed record ServerAboutResponse(string ServerVersion, int SchemaVersion, DateTime? ServerBuiltAtUtc, string? SystemMigration);

public sealed record CompanyDatabaseVersionResponse(Guid CompanyId, string? CompanyMigration);
