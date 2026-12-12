namespace Vatowiec.Desktop.ViewModels;

// ADR-061: karta kontrahenta otwierana z dokumentu („Karta kontrahenta”, „Zapisz w kartotece…”).
// Ekran dokumentu zostaje w pamięci (ten sam dokument, zakładka i niezapisane zmiany); zamknięcie karty
// wraca do dokumentu i odświeża listy wyboru kontrahentów oraz okienka stron. Kod wymagany przy „Zapisz
// w kartotece…” i niezapisane zmiany samej karty — ContractorCardViewModel.
public sealed partial class MainViewModel
{
    public bool IsCardFromDocument => card?.IsCardFromDocument == true;

    public Task OpenContractorFromDocument(int contractorId, bool saveToRegister) => Run(async () =>
    {
        if (!CanViewContractors || api is null || profile is null || documents is null) return;
        if (saveToRegister && !CanEditContractors) { message = "Zapis w kartotece wymaga prawa edycji kontrahentów."; return; }
        if (saveToRegister && contractorId == 0) { message = "Twoja firma (kontrahent 0) nie wymaga kodu w kartotece."; return; }
        var row = await api.Contractor(profile.CompanyId, contractorId);
        CheckContractorCompany(row);
        CancelContractorLoading();
        var codeRequired = saveToRegister && string.IsNullOrWhiteSpace(row.Code);
        card = NewCard(true, codeRequired);
        selectedContractor = row;
        await card.Open(row, !saveToRegister);
        message = codeRequired ? "Wpisz kod kontrahenta i zapisz (Ctrl+S)." :
            saveToRegister ? $"Kontrahent jest już w kartotece z kodem {row.Code}." : "";
    });

    private void ReturnToDocument()
    {
        CloseCard();
        message = "Wrócono do dokumentu.";
        ChangedAll();
        if (documents is { } screen) _ = screen.ContractorCardClosed();
    }
}
