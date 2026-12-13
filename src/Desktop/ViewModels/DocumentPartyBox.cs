using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-061: okienko strony na dokumencie („Sprzedawca”, „Nabywca”) — podstawowe dane kontrahenta
// z kartoteki na dzień wystawienia (nazwa, numery, adres rejestrowy) i to, czy jest w kartotece.
public sealed class DocumentPartyBox(string title) : EditorRow
{
    private int? contractorId;
    private string? label;
    private DocumentPartyView? view;

    public string Title { get; } = title;
    public int? ContractorId => contractorId;
    public bool HasContractor => contractorId is not null;
    public bool IsOwnCompany => contractorId == 0;
    public string Name => contractorId is null ? "nie wskazano — wybierz kontrahenta na zakładce Strony"
        : view?.Name ?? label ?? $"Kontrahent nr {contractorId}";
    public string Identifiers
    {
        get
        {
            if (view is null) return "";
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(view.TaxId)) parts.Add((view.CountryCode is null or "PL" ? "NIP " : $"Nr podatkowy ({view.CountryCode}) ") + view.TaxId);
            if (!string.IsNullOrWhiteSpace(view.VatEuId)) parts.Add("VAT UE " + view.VatEuId);
            return parts.Count == 0 ? "bez NIP i numeru VAT UE" : string.Join(" · ", parts);
        }
    }
    public string Address => view is null ? "" : view.Address ?? "brak adresu rejestrowego w kartotece";
    public bool HasCorrespondence => !string.IsNullOrWhiteSpace(view?.CorrespondenceAddress);
    public string Correspondence => view?.CorrespondenceAddress is { Length: > 0 } k ? $"do korespondencji: {k}" : "";
    public string RegisterState => contractorId is null || view is null ? "" : contractorId == 0 ? "Twoja firma"
        : view.Code is { Length: > 0 } code ? $"W kartotece: {code}" : "Poza kartoteką (bez kodu)";
    public bool IsOutside => contractorId is > 0 && view is not null && string.IsNullOrWhiteSpace(view.Code);

    // Makieta formularza (2026-12-13): w okienku sprzedawcy rachunek do zapłaty (wybrany albo domyślny z kartoteki).
    private string? accountText;
    public string? AccountText { get => accountText; set { Set(ref accountText, value); Notify(nameof(HasAccountText)); } }
    public bool HasAccountText => !string.IsNullOrEmpty(accountText);

    internal void Show(int? id, string? choiceLabel, DocumentPartyView? data)
    {
        contractorId = id; label = choiceLabel; view = data;
        Notify(string.Empty);
    }
}
