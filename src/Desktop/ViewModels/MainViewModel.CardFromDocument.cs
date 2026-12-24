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
        contractorForDocument = false;
        selectedContractor = row;
        await card.Open(row, !saveToRegister);
        message = codeRequired ? "Wpisz kod kontrahenta i zapisz (Ctrl+S)." :
            saveToRegister ? $"Kontrahent jest już w kartotece z kodem {row.Code}." : "";
    });

    // ADR-092 §11.18: kontrahent, którego nie ma jeszcze w bazie — nowa karta w miejscu dokumentu. Zapisany trafia do dokumentu po powrocie.
    private bool contractorForDocument;
    public void NewContractorFromDocument(string text)
    {
        if (busy || !CanEditContractors || IsEditing || api is null || profile is null || documents is null) return;
        CancelContractorLoading();
        card = NewCard(true);
        contractorForDocument = true;
        // Sam numer (z odstępami, myślnikami i prefiksem kraju) to NIP albo VAT UE, wszystko inne — nazwa.
        var number = text.Count(char.IsAsciiDigit) >= 8 && text.Count(char.IsLetter) <= 3 ? ParseNewContractorNumber(text) : null;
        card.OpenNew(e =>
        {
            if (number is var (country, taxId, vatEuId)) { e.CountryCode = country; e.TaxId = taxId ?? ""; e.VatEuId = vatEuId ?? ""; }
            else e.Name = text;
        });
        message = "Uzupełnij dane kontrahenta (polskiego po NIP uzupełni „Sprawdź w GUS”) i zapisz. Esc wraca do dokumentu.";
        ChangedAll();
    }

    private void ReturnToDocument()
    {
        if (contractorForDocument && card?.Editor is { IsNew: false } created) documents?.ContractorCreated(created.Id, created.Name);
        contractorForDocument = false;
        CloseCard();
        message = "Wrócono do dokumentu.";
        ChangedAll();
        if (documents is { } screen) _ = screen.ContractorCardClosed();
    }
}
