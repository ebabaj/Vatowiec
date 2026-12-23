using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §3.1: menu po lewej — pinezka zapamiętana lokalnie (adres API i login, jak powiększenie) i ekran wyróżniony w menu.
public sealed partial class MainViewModel
{
    private bool menuPinned = true;
    public bool IsMenuPinned
    {
        get => menuPinned;
        set
        {
            if (value == menuPinned) return;
            menuPinned = value; Changed();
            if (signedInLoginTarget is { } target && session != null)
                try { SaveLoginProfile(ProfileFor(target) with { MenuPinned = value }); }
                catch (LocalLoginStorageException) { /* Pinezka działa do końca sesji okna. */ }
        }
    }

    private void ApplyMenuPreference(LoginTarget target)
    {
        menuPinned = loginPreferences.Find(target)?.MenuPinned ?? true;
        Changed(nameof(IsMenuPinned));
    }

    // Formularz dokumentu i karta kontrahenta należą do ekranu, z którego je otwarto; ekrany „Ustawień instalacji” mają jedną pozycję w menu.
    public string? MenuScreen => session == null ? null : ReportScreen switch
    {
        ReportPlaces.Document or ReportPlaces.ContractorCard => Current()?.Key,
        "Dictionaries" when DocumentDictionaries?.Definition?.Name is "Products" or "ProductGroups" => "Products",
        _ when IsInstallationArea && !IsOwnPasswordChange => nameof(ActiveScreen.InstallationSettings),
        var key => key
    };
}
