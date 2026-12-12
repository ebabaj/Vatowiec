using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;

namespace Vatowiec.Api.Hosting;

// Stabilizacja 3 (przegląd §7.1): ustawienia konkretnej instalacji — np. AllowedHosts z nazwą serwera firmy — trzymamy
// w nieśledzonym appsettings.Local.json obok appsettings.json (.gitignore), nie w repozytorium. Plik jest opcjonalny,
// ma pierwszeństwo przed appsettings.json i appsettings.{środowisko}.json, ale nie przed user-secrets, zmiennymi
// środowiska i argumentami (wstawiany zaraz za ostatnim plikiem appsettings*.json).
internal static class LocalSettings
{
    public const string FileName = "appsettings.Local.json";

    public static void Add(IConfigurationBuilder configuration, IFileProvider contentRoot)
    {
        var sources = configuration.Sources;
        var index = -1;
        for (var i = 0; i < sources.Count; i++)
            if (sources[i] is JsonConfigurationSource { Path: { } path } && path.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase))
                index = i;
        sources.Insert(index + 1, new JsonConfigurationSource
        {
            Path = FileName,
            Optional = true,
            ReloadOnChange = false,
            FileProvider = contentRoot
        });
    }
}
