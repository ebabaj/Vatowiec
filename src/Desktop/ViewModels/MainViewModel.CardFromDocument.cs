namespace Vatowiec.Desktop.ViewModels;

// ADR-061: karta kontrahenta otwierana z dokumentu („Karta kontrahenta”, „Zapisz w kartotece…”).
// Ekran dokumentu zostaje w pamięci (ten sam dokument, zakładka i niezapisane zmiany); zamknięcie karty
// wraca do dokumentu i odświeża listy wyboru kontrahentów oraz okienka stron.
public sealed partial class MainViewModel
{
    private bool cardFromDocument, codeRequired;
    public bool IsCardFromDocument => IsEditing && cardFromDocument;
    // Kod jest niezbędny, gdy kartę otwarto poleceniem „Zapisz w kartotece…” dla kontrahenta bez kodu.
    public bool IsCodeRequired => IsEditing && codeRequired && !IsContractorReadOnly;
    public string CodeRequiredNotice =>
        "Kontrahent z dokumentu nie jest jeszcze w kartotece. Wpisz kod (nazwę skróconą) — bez kodu nie da się go zapisać w kartotece. " +
        "Po zapisie Esc wraca do dokumentu.";

    public Task OpenContractorFromDocument(int contractorId, bool saveToRegister) => Run(async () =>
    {
        if (!CanViewContractors || api is null || profile is null || documents is null) return;
        if (saveToRegister && !CanEditContractors) { message = "Zapis w kartotece wymaga prawa edycji kontrahentów."; return; }
        if (saveToRegister && contractorId == 0) { message = "Twoja firma (kontrahent 0) nie wymaga kodu w kartotece."; return; }
        var row = await api.Contractor(profile.CompanyId, contractorId);
        CheckContractorCompany(row);
        CancelContractorLoading();
        cardFromDocument = true;
        codeRequired = saveToRegister && string.IsNullOrWhiteSpace(row.Code);
        contractorReadOnly = !saveToRegister;
        selectedContractor = row;
        editor = new ContractorEditor(row);
        ObserveIdentifierEdits();
        conflictCurrent = null;
        await LoadFormContext();
        message = codeRequired ? "Wpisz kod kontrahenta i zapisz (Ctrl+S)." :
            saveToRegister ? $"Kontrahent jest już w kartotece z kodem {row.Code}." : "";
    });

    // Zapis karty otwartej „Zapisz w kartotece…” wymaga kodu — inaczej kontrahent nie trafi do kartoteki.
    private bool MissingRequiredCode()
    {
        if (!codeRequired || editor is null || !string.IsNullOrWhiteSpace(editor.Code)) return false;
        editor.SetErrors(new() { ["Code"] = ["Kod jest niezbędny, żeby zapisać kontrahenta w kartotece."] });
        message = "Wpisz kod — bez niego kontrahent nie zostanie zapisany w kartotece.";
        return true;
    }

    // Niezapisane zmiany samej karty (dokument pod spodem ma własną ochronę przy zamknięciu).
    private bool HasCardChanges => editor?.IsDirty == true || detailEditor?.IsDirty == true || nameHistory?.IsDirty == true ||
        HasFinanceChanges || !string.IsNullOrEmpty(NewAddressTypeName);

    private void ReturnToDocument()
    {
        cardFromDocument = false; codeRequired = false;
        editor = null; conflictCurrent = null; ResetDetails(); contractorReadOnly = false;
        message = "Wrócono do dokumentu.";
        ChangedAll();
        if (documents is { } screen) _ = screen.ContractorCardClosed();
    }
}
