using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Polecenie właściciela 2026-12-14: przy dodawaniu dokumentu program informuje, że dane własnej firmy (kontrahent 0)
// wyglądają na niepełne — przede wszystkim brak NIP. Tylko informacja, bez blokady zapisu. Po zapisaniu pierwszego
// dokumentu firma jest jego stroną i jej NIP jest już tożsamością kontrahenta (ADR-062) — nie da się go wpisać później.
public static class OwnCompanyData
{
    public const int ContractorId = 0;

    public static string[] Missing(DocumentPartyView? firm)
    {
        if (firm is null) return ["danych firmy w kartotece kontrahentów"];
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(firm.TaxId)) missing.Add("NIP");
        if (string.IsNullOrWhiteSpace(firm.Name)) missing.Add("nazwy");
        if (string.IsNullOrWhiteSpace(firm.Address)) missing.Add("adresu rejestrowego");
        return [.. missing];
    }

    public static string Notice(string[] missing) => missing.Length == 0 ? "" :
        $"Uwaga: dane Twojej firmy wyglądają na niepełne — brak {string.Join(", ", missing)}. " +
        "Uzupełnij je w kartotece kontrahentów (Twoja firma) przed zapisem dokumentu" +
        (missing.Contains("NIP") ? ": po zapisaniu pierwszego dokumentu NIP firmy nie da się już wpisać ani zmienić." : ".");
}
