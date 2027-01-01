using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;

namespace Vatowiec.Desktop.ViewModels;

// ADR-090 (uwaga właściciela 2026-12-20): zgłoszenie mówi po polsku, gdzie był użytkownik — droga w menu, ekran i zakładka.
// Wyłącznie nazwy z programu: nigdy tytuł otwartego rekordu, nazwa firmy, kontrahenta ani numer dokumentu.
public static class ReportPlaces
{
    public const string Document = "Document";
    public const string ContractorCard = "ContractorCard";
    private const string Installation = "KONTO → Ustawienia instalacji";

    // Nowy ekran dopisz tutaj — kompletność sprawdza BugReportPlaceTests.
    public static readonly IReadOnlyDictionary<string, string> Screens = new Dictionary<string, string>
    {
        ["Login"] = "Ekran logowania",
        ["CompanySelection"] = "Wybór firmy",
        [nameof(ActiveScreen.OwnPassword)] = "KONTO → Zmień własne hasło",
        [nameof(ActiveScreen.Dashboard)] = "Pulpit",
        [nameof(ActiveScreen.Contractors)] = "KARTOTEKI → Kontrahenci",
        ["Products"] = "KARTOTEKI → Towary i usługi",
        ["Documents"] = "DOKUMENTY → Dokumenty",
        ["Ksef"] = "DOKUMENTY → Faktury z KSeF",
        ["VatRegisters"] = "DOKUMENTY → Rejestry VAT",
        ["Kpir"] = "DOKUMENTY → Księga przychodów i rozchodów",
        ["Revenue"] = "DOKUMENTY → Ewidencja przychodów",
        ["Assets"] = "DOKUMENTY → Środki trwałe i wyposażenie",
        ["IncomeTax"] = "DOKUMENTY → Zaliczki na podatek dochodowy",
        ["LumpSum"] = "DOKUMENTY → Ryczałt",
        ["SocialContributions"] = "DOKUMENTY → Składki ZUS",
        ["Declarations"] = "RAPORTY → Deklaracje",
        ["JpkVat"] = "RAPORTY → Plik JPK_VAT",
        ["JpkLedger"] = "RAPORTY → Pliki JPK: księga, ryczałt, środki trwałe",
        ["EuSummary"] = "RAPORTY → VAT-UE",
        ["TaxReturn"] = "RAPORTY → Zeznania roczne",
        ["LedgerVat"] = "RAPORTY → Księga a VAT",
        ["VatYear"] = "RAPORTY → Zestawienie roczne VAT",
        ["TaxCalendar"] = "RAPORTY → Terminy podatkowe",
        ["VatImport"] = "IMPORTY → Import z JPK",
        ["FakturaXl"] = "IMPORTY → FakturaXL — pobieranie dokumentów",
        ["LegacyImport"] = "IMPORTY → Import ze starego VATowca",
        ["LegacyContractors"] = "IMPORTY → Kontrahenci ze starego VATowca",
        ["LegacyProducts"] = "IMPORTY → Towary i usługi ze starego VATowca",
        ["CurrencySettings"] = "SŁOWNIKI → Waluty",
        ["CurrencyRates"] = "SŁOWNIKI → Kursy walut",
        ["Dictionaries"] = "SŁOWNIKI → Słowniki dokumentów",
        [nameof(ActiveScreen.CompanySettings)] = "FIRMA → Ustawienia firmy",
        [nameof(ActiveScreen.CompanyBackups)] = "FIRMA → Kopie zapasowe",
        [nameof(ActiveScreen.InstallationSettings)] = Installation,
        [nameof(ActiveScreen.Users)] = Installation + " → Użytkownicy i prawa",
        [nameof(ActiveScreen.PasswordPolicy)] = Installation + " → Polityka haseł",
        [nameof(ActiveScreen.ServerCertificate)] = Installation + " → Certyfikat serwera",
        [nameof(ActiveScreen.ExchangeRates)] = Installation + " → Kursy NBP",
        [nameof(ActiveScreen.PrintTemplates)] = Installation + " → Wydruki",
        [nameof(ActiveScreen.TaxRules)] = Installation + " → Reguły podatkowe",
        [nameof(ActiveScreen.OwnFields)] = Installation + " → Pola własne",
        [nameof(ActiveScreen.JpkDefinitions)] = Installation + " → Pliki JPK",
        [nameof(ActiveScreen.CompanyOperations)] = Installation + " → Firmy",
        // Same części: droga do nich zależy od ekranu, z którego je otwarto.
        [Document] = "formularz dokumentu",
        [ContractorCard] = "karta kontrahenta"
    };

    /// <param name="origin">Ekran, z którego otwarto formularz dokumentu albo kartę kontrahenta.</param>
    /// <param name="part">Zakładka albo widok — nazwa ze stałej listy ekranu.</param>
    public static string? Describe(string key, string? origin = null, string? part = null)
    {
        if (!Screens.TryGetValue(key, out var place)) return null;
        if (origin is not null && Screens.TryGetValue(origin, out var from)) place = $"{from} → {place}";
        // Dopisek w nawiasie (np. „90. dzień”) pomijamy: wzór kontraktu nie dopuszcza cyfr ani nawiasów.
        return part?.Split(" (")[0] is { Length: > 0 } name ? $"{place}, zakładka „{name}”" : place;
    }
}

public sealed partial class MainViewModel
{
    // Zakładki formularzy zna tylko widok (TabControl); podaje nagłówek wybranej zakładki pod kluczem ekranu.
    private readonly Dictionary<string, string?> reportTabs = [];
    public void RememberReportTab(string key, string? header)
    {
        reportTabs[key] = header;
        if (key == ReportScreen) Trail.Place(ReportPlace);
    }

    // Klucz ekranu z kodu programu — bez nazwy firmy, kontrahenta ani dokumentu.
    private string ReportScreen => IsLogin ? "Login" : IsOwnPasswordChange ? nameof(ActiveScreen.OwnPassword) : IsCompanySelection ? "CompanySelection"
        : IsEditing ? ReportPlaces.ContractorCard : screen == ActiveScreen.DocumentArea && documents?.IsEditing == true ? ReportPlaces.Document : Current()?.Key ?? screen.ToString();

    private string? ReportPlace
    {
        get
        {
            var key = ReportScreen;
            return ReportPlaces.Describe(key, key is ReportPlaces.Document or ReportPlaces.ContractorCard ? Current()?.Key : null, ReportPart(key));
        }
    }

    private string? ReportPart(string key) => key switch
    {
        "VatRegisters" => vatRegisters?.View.Label,
        "Kpir" => kpir?.View.Label,
        "Revenue" => revenue?.View.Label,
        "Assets" => assets?.PartLabel,
        "IncomeTax" => incomeTax?.PartLabel,
        "LumpSum" => lumpSum?.PartLabel,
        "JpkLedger" => jpkLedger?.Tab,
        "EuSummary" => euSummary?.Tab,
        "TaxReturn" => taxReturn?.Tab,
        "LegacyImport" or "LegacyContractors" or "LegacyProducts" => legacyImport?.Tab,
        nameof(ActiveScreen.InstallationSettings) or nameof(ActiveScreen.CompanyOperations) => InstallationSectionItem.Title,
        nameof(ActiveScreen.CompanySettings) => CompanySectionItem.Title,
        nameof(ActiveScreen.TaxRules) => taxRules?.PartLabel,
        nameof(ActiveScreen.JpkDefinitions) => jpkDefinitions?.SelectedSection?.Label,
        "Documents" => documents?.PanelLabel,
        "TaxCalendar" => taxCalendar?.PanelLabel,
        ReportPlaces.Document when documents?.IsSimpleForm == true => "Prosty formularz",
        _ => reportTabs.GetValueOrDefault(key)
    };
}
