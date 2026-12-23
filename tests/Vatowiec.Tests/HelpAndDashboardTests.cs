using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using Xunit;

namespace Vatowiec.Tests;

// ADR-056: tytuł okna, pulpit po otwarciu firmy, numer wersji i POMOC → Licencje.
public sealed partial class DesktopTests
{
    [Fact]
    public async Task OpeningCompany_ShowsDashboard_TitleHasCompanyName_ContractorsOnlyFromMenu()
    {
        var api = new FakeApi();
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        Assert.Equal("VATowiec", model.WindowTitle);
        await model.Login("temporary");
        Assert.Equal("VATowiec", model.WindowTitle);
        var company = model.Companies[0];
        model.SelectedCompany = company;
        await model.OpenCompany();

        Assert.True(model.IsDashboard);
        Assert.False(model.IsBrowsingWorkspace);
        Assert.Equal(0, api.ContractorCalls);
        Assert.Equal("VATowiec — " + company.Name, model.WindowTitle);
        Assert.Equal(company.Name, model.DashboardCompany);

        await model.NavigateContractors();
        Assert.True(model.IsBrowsingWorkspace);
        Assert.False(model.IsDashboard);
        Assert.Equal(1, api.ContractorCalls);

        await model.ChangeCompany();
        Assert.Equal("VATowiec", model.WindowTitle);
        Assert.False(model.IsDashboard);
    }

    [Fact]
    public void ProductVersion_UsesReleaseFixAndSchemaNumber()
    {
        var version = ProductVersionInfo.Of(typeof(MainViewModel).Assembly);
        var parts = version.Version.Split('.');
        Assert.Equal(3, parts.Length);
        Assert.Equal(int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture), version.SchemaVersion);
        Assert.Equal(version.Version, ProductVersionInfo.Of(typeof(ProductVersionInfo).Assembly).Version);
    }

    [Fact]
    public void Licenses_ListVatowiecFirst_ThenNoticesAndLibraryLicenses()
    {
        var root = Path.Combine(Path.GetTempPath(), "vatowiec-licenses-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "licenses", "VATowiec"));
            Directory.CreateDirectory(Path.Combine(root, "licenses", "Biblioteka"));
            File.WriteAllText(Path.Combine(root, "licenses", "VATowiec", "LICENSE.txt"), "MIT VATowiec");
            File.WriteAllText(Path.Combine(root, "licenses", "THIRD-PARTY-NOTICES.md"), "# Biblioteka");
            File.WriteAllText(Path.Combine(root, "licenses", "Biblioteka", "LICENSE.txt"), "Apache");

            var entries = HelpInfo.Licenses(root);
            Assert.Equal("MIT VATowiec", entries[0].Text);
            Assert.Equal("# Biblioteka", entries[1].Text);
            Assert.Contains(entries, x => x.Name == "Biblioteka" && x.Text == "Apache");
            Assert.DoesNotContain(entries.Skip(1), x => x.Text == "MIT VATowiec");
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void LicenseIcons_EveryShippedEntryHasOwnIcon_UnknownGetsDocument()
    {
        var root = Path.Combine(Path.GetTempPath(), "vatowiec-licenses-" + Guid.NewGuid().ToString("N"));
        try
        {
            string[] libraries = ["ANGLE", "Avalonia", "Figtree", "IbanNet", "libphonenumber-csharp", "MicroCom", "SkiaSharp", "Tmds.DBus"];
            Directory.CreateDirectory(Path.Combine(root, "licenses", "VATowiec"));
            File.WriteAllText(Path.Combine(root, "licenses", "VATowiec", "LICENSE.txt"), "MIT");
            File.WriteAllText(Path.Combine(root, "licenses", "THIRD-PARTY-NOTICES.md"), "#");
            foreach (var library in libraries)
            {
                Directory.CreateDirectory(Path.Combine(root, "licenses", library));
                File.WriteAllText(Path.Combine(root, "licenses", library, "LICENSE.txt"), library);
            }
            // SkiaSharp ma dwa pliki: licencję i informacje o składnikach bibliotek natywnych.
            File.WriteAllText(Path.Combine(root, "licenses", "SkiaSharp", "THIRD-PARTY-NOTICES.txt"), "Skia");

            var entries = HelpInfo.Licenses(root);
            Assert.Equal(entries.Length, entries.Select(x => x.Name).Distinct().Count());
            Assert.Contains(entries, x => x.Name == "SkiaSharp — informacje o składnikach" && x.Text == "Skia");
            Assert.Contains(entries, x => x.Name == "SkiaSharp" && x.Text == "SkiaSharp");
            var keys = entries.Select(x => Vatowiec.Desktop.LicenseIcons.ResourceKey(x.Name)).ToArray();
            Assert.Equal(12, keys.Length);
            Assert.DoesNotContain(Vatowiec.Desktop.LicenseIcons.Default, keys);
            Assert.Equal(keys.Length, keys.Distinct().Count());
            Assert.Equal(Vatowiec.Desktop.LicenseIcons.Default, Vatowiec.Desktop.LicenseIcons.ResourceKey("Nowa biblioteka"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task About_WithoutServer_ShowsClientVersionAndUnavailableServer()
    {
        var lines = await HelpInfo.About(null, null, null);
        Assert.Contains(lines, x => x.Label == "Wersja programu" && x.Value.StartsWith(ProductVersionInfo.Of(typeof(HelpInfo).Assembly).Version, StringComparison.Ordinal));
        Assert.Contains(lines, x => x.Label == "Wersja serwera" && x.Value == HelpInfo.Unavailable);
        // Licencja jest raz — w sekcji autorów.
        Assert.DoesNotContain(lines, x => x.Label == "Licencja");
        Assert.Contains(HelpInfo.Credits, x => x.Label == "Autor projektu" && x.Value == "Bartosz Bajkowski");
        Assert.Single(HelpInfo.Credits, x => x.Label == "Licencja" && x.Value.StartsWith("MIT — Open Source", StringComparison.Ordinal));
        Assert.Contains(HelpInfo.Credits, x => x.Logo == AboutLogo.OpenAI && x.Value.StartsWith("OpenAI", StringComparison.Ordinal));
        // Anthropic tylko tekstem — bez zgody na znak (THIRD-PARTY-NOTICES.md).
        Assert.Contains(HelpInfo.Credits, x => x.Logo == AboutLogo.None && x.Value.StartsWith("Anthropic", StringComparison.Ordinal));
    }
}
