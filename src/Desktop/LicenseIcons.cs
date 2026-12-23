namespace Vatowiec.Desktop;

// POMOC → Licencje: przypisanie ikon (geometrie w LicenseStyles.axaml) do pozycji listy.
// Wyłącznie wygląd — nazwy pozycji, ich kolejność i treść licencji pochodzą z HelpInfo.Licenses.
public static class LicenseIcons
{
    public const string Default = "LicenseIconDocument";

    private static readonly Dictionary<string, string> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VATowiec — licencja MIT"] = "LicenseIconScale",
        ["Informacje o bibliotekach zewnętrznych"] = "LicenseIconInfo",
        ["Avalonia"] = "LicenseIconLetterA",
        ["Figtree"] = "LicenseIconLetterF",
        ["IbanNet"] = "LicenseIconDatabase",
        ["libphonenumber-csharp"] = "LicenseIconPhone",
        ["MicroCom"] = "LicenseIconGear",
        ["Tmds.DBus"] = "LicenseIconLayers",
        ["SkiaSharp"] = "LicenseIconPalette",
        ["SkiaSharp — informacje o składnikach"] = "LicenseIconList",
        ["ANGLE"] = "LicenseIconAngle",
        [".NET (Microsoft)"] = "LicenseIconWindows",
    };

    // Klucz zasobu StreamGeometry; pozycja bez własnej ikony dostaje ikonę dokumentu.
    public static string ResourceKey(string? name) =>
        name != null && ByName.TryGetValue(name, out var key) ? key : Default;
}
