using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Note — szare uzupełnienie po wartości, np. „(rejestrowy, obowiązuje od 01.03.2024)”; Label pusty, gdy wystarczy nazwa wiersza.
public sealed record CardFact(string Label, string Value, string? Note = null);
public sealed record CardFactGroup(string Title, CardFact[] Facts);

// ADR-092 §11.9 (makieta właściciela 2026-12-12): podgląd karty zwarty — nazwa z plakietką kodu, pod nią zawsze trzy wiersze: Dane (forma,
// kraj), Numery (NIP; pozostałe tylko wypełnione) i Adres rejestrowy, dalej panel ostatnich wyników z rejestrów i zakładki.
// Formularz z polami jest tylko w edycji. Sprawdzenie w wykazie MF z podglądu — na dziś.
public sealed partial class ContractorCardViewModel
{
    // Pierwsza zakładka podglądu (zakładka 0 „Dane główne” jest tylko w edycji).
    public const int PreviewFirstTab = AddressesTab;
    private DetailValues? registryAddress;

    public bool IsContractorPreview => IsContractorReadOnly;
    public bool IsContractorForm => IsMainTab && !IsContractorReadOnly;
    public bool ShowContractorFacts => !IsContractorReadOnly;
    public bool IsMainTabAvailable => !IsContractorReadOnly;

    // Plakietka przy nazwie: kod z kartoteki albo „poza kartoteką”.
    public bool HasCardCode => !string.IsNullOrWhiteSpace(editor?.Code);
    public string CardCode => HasCardCode ? editor!.Code.Trim() : "poza kartoteką";

    // Ostatnie wyniki z rejestrów; panel jest tylko w podglądzie i tylko wtedy, gdy coś sprawdzono.
    private VerificationResponse[] registryHistory = [];
    public RegistryPanel? Registries => IsContractorPreview && editor is { IsNew: false } e
        ? RegistryPanel.Create(registryHistory, new(e.TaxId, e.VatEuId, e.Name, registryAddress)) : null;
    public bool HasRegistries => Registries is not null;
    private void ShowRegistries(VerificationResponse[] rows)
    {
        registryHistory = rows;
        Changed(nameof(Registries)); Changed(nameof(HasRegistries));
    }

    private static string TaxIdText(string number, string country) => country == "PL" && number.Length == 10 && number.All(char.IsAsciiDigit)
        ? $"{number[..3]}-{number[3..6]}-{number[6..8]}-{number[8..]}" : number;

    public CardFactGroup[] ContractorPreview
    {
        get
        {
            if (editor is null) return [];
            static void Add(List<CardFact> list, string label, string? value, bool always = false)
            {
                if (always || !string.IsNullOrWhiteSpace(value)) list.Add(new(label, string.IsNullOrWhiteSpace(value) ? "—" : value.Trim()));
            }
            var main = new List<CardFact>();
            Add(main, "Forma", LegalForms.FirstOrDefault(x => x.Id == editor.LegalFormId)?.Name);
            Add(main, "Kraj", editor.CountryCode, true);
            if (!editor.IsActive) Add(main, "Status", "nieaktywny");
            if (editor.IsRelatedParty) Add(main, "Podmiot powiązany", "TAK (TP)");
            if (editor.VatByReceipt) Add(main, "Odliczenie VAT", "według daty otrzymania faktury");
            var numbers = new List<CardFact>();
            Add(numbers, editor.CountryCode == "PL" ? "NIP" : "Nr podatkowy", TaxIdText(editor.TaxId, editor.CountryCode), true);
            Add(numbers, "VAT UE", editor.VatEuId);
            Add(numbers, "REGON", editor.Regon);
            Add(numbers, "KRS", editor.Krs);
            Add(numbers, "BDO", editor.Bdo);
            Add(numbers, "IDWew", editor.KsefIdWew);
            if (CanManagePesel) Add(numbers, "PESEL", editor.Pesel);
            CardFact address = registryAddress is { } a && AddressText(a) is { Length: > 0 } text
                ? new("", text, a.ValidFrom is { } from ? $"(rejestrowy, obowiązuje od {from:dd.MM.yyyy})" : "(rejestrowy)") : new("", "—", "(brak adresu rejestrowego)");
            CardFactGroup[] own = OwnFacts is { Length: > 0 } facts ? [new("Pola własne", facts)] : [];
            return [new("Dane", [.. main]), new("Numery", [.. numbers]), new("Adres", [address]), .. own];
        }
    }

    // Adres rejestrowy obowiązujący dziś — tylko do podglądu; brak odpowiedzi nie blokuje karty.
    private async Task LoadPreviewExtras()
    {
        registryAddress = null; registryHistory = [];
        if (editor is not { IsNew: false } current) return;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var addresses = await api.Details(companyId, current.Id, "addresses", 0, 100);
            registryAddress = addresses.Select(x => x.Data)
                .Where(x => x.AddressTypeId == 1 && x.IsActive && (x.ValidFrom is null || x.ValidFrom <= today))
                .OrderByDescending(x => x.ValidFrom ?? DateOnly.MinValue).ThenByDescending(x => x.IsDefault)
                .FirstOrDefault();
        }
        // Stabilizacja 2 (przegląd §3.1 A17): odmowa lub awaria nie może wyglądać jak „brak adresu”.
        catch (ApiException ex) { host.Report("Nie wczytano adresu rejestrowego do podglądu karty: " + ex.Message); }
        catch (HttpRequestException) { host.Report("Nie wczytano adresu rejestrowego do podglądu karty: brak połączenia z serwerem."); }
        catch (NotSupportedException) { }
        if (!IsContractorPreview) return;
        // Panel jest tylko skrótem historii weryfikacji — jego brak nie wstrzymuje karty.
        try
        {
            var rows = await api.Verifications(companyId, current.Id);
            foreach (var row in rows) CheckVerification(row);
            if (editor?.Id == current.Id) ShowRegistries(rows);
        }
        catch (ApiException ex) { host.Report("Nie wczytano ostatnich wyników z rejestrów: " + ex.Message); }
        catch (HttpRequestException) { host.Report("Nie wczytano ostatnich wyników z rejestrów: brak połączenia z serwerem."); }
        catch (NotSupportedException) { }
    }

    internal static string AddressText(DetailValues a)
    {
        var number = string.Join("/", new[] { a.BuildingNo, a.ApartmentNo }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var street = string.Join(" ", new[] { a.Street, number }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var city = string.Join(" ", new[] { a.PostalCode, a.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return string.Join(", ", new[] { street, city, a.CountryCode == "PL" ? null : a.CountryCode }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }
}
