using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record CardFact(string Label, string Value);
public sealed record CardFactGroup(string Title, CardFact[] Facts);

// ADR-061/062 (uwagi właściciela 2026-12-05): podgląd karty zwarty — pod nazwą zawsze trzy wiersze: Dane (kod,
// kraj, status), Numery (NIP, VAT UE, REGON; pozostałe tylko wypełnione) i Adres (tylko rejestrowy). Pod nimi
// zakładki Adresy, Kontakty, Rachunki, Weryfikacje, Finansowe, Historia nazwy — bez zakładki „Dane główne”.
// Formularz z polami jest tylko w edycji. Sprawdzenie w wykazie MF z podglądu — na dziś.
public sealed partial class ContractorCardViewModel
{
    // Pierwsza zakładka podglądu (zakładka 0 „Dane główne” jest tylko w edycji).
    public const int PreviewFirstTab = 1;
    private string? previewAddress;

    public bool IsContractorPreview => IsContractorReadOnly;
    public bool IsContractorForm => IsMainTab && !IsContractorReadOnly;
    public bool ShowContractorFacts => !IsContractorReadOnly;
    public bool IsMainTabAvailable => !IsContractorReadOnly;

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
            Add(main, "Kod", string.IsNullOrWhiteSpace(editor.Code) ? "poza kartoteką" : editor.Code);
            Add(main, "Kraj", editor.CountryCode, true);
            Add(main, "Status", editor.IsActive ? "aktywny" : "nieaktywny");
            Add(main, "Forma działalności", LegalForms.FirstOrDefault(x => x.Id == editor.LegalFormId)?.Name);
            if (editor.IsRelatedParty) Add(main, "Podmiot powiązany", "TAK (TP)");
            var numbers = new List<CardFact>();
            Add(numbers, editor.CountryCode == "PL" ? "NIP" : "Nr podatkowy", editor.TaxId, true);
            Add(numbers, "VAT UE", editor.VatEuId, true);
            Add(numbers, "REGON", editor.Regon, true);
            Add(numbers, "KRS", editor.Krs);
            Add(numbers, "BDO", editor.Bdo);
            Add(numbers, "IDWew", editor.KsefIdWew);
            if (CanManagePesel) Add(numbers, "PESEL", editor.Pesel);
            var address = new List<CardFact>();
            Add(address, "Rejestrowy", previewAddress, true);
            CardFactGroup[] own = OwnFacts is { Length: > 0 } facts ? [new("Pola własne", facts)] : [];
            return [new("Dane", [.. main]), new("Numery", [.. numbers]), new("Adres", [.. address]), .. own];
        }
    }

    // Adres rejestrowy obowiązujący dziś — tylko do podglądu; brak odpowiedzi nie blokuje karty.
    private async Task LoadPreviewExtras()
    {
        previewAddress = null;
        if (editor is not { IsNew: false } current) return;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var addresses = await api.Details(companyId, current.Id, "addresses", 0, 100);
            previewAddress = addresses.Select(x => x.Data)
                .Where(x => x.AddressTypeId == 1 && x.IsActive && (x.ValidFrom is null || x.ValidFrom <= today))
                .OrderByDescending(x => x.ValidFrom ?? DateOnly.MinValue).ThenByDescending(x => x.IsDefault)
                .Select(AddressText).FirstOrDefault();
        }
        // Stabilizacja 2 (przegląd §3.1 A17): odmowa lub awaria nie może wyglądać jak „brak adresu”.
        catch (ApiException ex) { host.Report("Nie wczytano adresu rejestrowego do podglądu karty: " + ex.Message); }
        catch (HttpRequestException) { host.Report("Nie wczytano adresu rejestrowego do podglądu karty: brak połączenia z serwerem."); }
        catch (NotSupportedException) { }
    }

    private static string AddressText(DetailValues a)
    {
        var number = string.Join("/", new[] { a.BuildingNo, a.ApartmentNo }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var street = string.Join(" ", new[] { a.Street, number }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var city = string.Join(" ", new[] { a.PostalCode, a.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return string.Join(", ", new[] { street, city, a.CountryCode == "PL" ? null : a.CountryCode }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }
}
