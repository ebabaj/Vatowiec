using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-058: „Nowy” zaczyna się od NIP (albo numeru VAT UE). Program szuka go wśród wszystkich kontrahentów
// bazy firmy (także spoza kartoteki). Znaleziony — otwiera go i sprawdza w rejestrze (GUS dla NIP, VIES dla
// numeru VAT UE), zmiany przenosi użytkownik. Nieznany — zakłada kontrahenta spoza kartoteki (bez kodu, jak
// import) i od razu pobiera dane z rejestru do szkicu. Do kartoteki trafia po nadaniu kodu i zapisie.
public sealed partial class MainViewModel
{
    private bool newContractorStart;
    private string newContractorNumber = "";
    public bool IsNewContractorStart => newContractorStart && CanEditContractors && !IsEditing;
    public string NewContractorNumber { get => newContractorNumber; set { newContractorNumber = value; Changed(); } }

    public void CancelNewContractor()
    {
        if (busy) return;
        newContractorStart = false; NewContractorNumber = ""; ChangedAll();
    }

    // Numer z pola „NIP lub numer VAT UE”: polski NIP (z prefiksem PL albo bez) albo numer VAT UE innego kraju.
    public static (string Country, string? TaxId, string? VatEuId)? ParseNewContractorNumber(string? text)
    {
        var value = new string((text ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '.')).ToArray()).ToUpperInvariant();
        if (value.Length >= 4 && char.IsAsciiLetter(value[0]) && char.IsAsciiLetter(value[1]))
        {
            var prefix = value[..2]; var rest = value[2..];
            if (prefix == "PL") return rest.Length == 10 && rest.All(char.IsAsciiDigit) ? ("PL", rest, null) : null;
            if (!rest.All(char.IsAsciiLetterOrDigit)) return null;
            // Grecja używa w VAT UE prefiksu EL, Irlandia Północna — XI.
            return (prefix switch { "EL" => "GR", "XI" => "GB", _ => prefix }, null, value);
        }
        return value.Length == 10 && value.All(char.IsAsciiDigit) ? ("PL", value, null) : null;
    }

    public Task StartNewContractor() => Run(async () =>
    {
        if (!IsNewContractorStart || api is null || profile is null) return;
        if (ParseNewContractorNumber(NewContractorNumber) is not var (country, taxId, vatEuId))
            throw new ArgumentException("Wpisz NIP (10 cyfr) albo numer VAT UE z prefiksem kraju, np. DE123456789. Bez NIP użyj „Bez NIP — wpisz ręcznie”.");
        var number = vatEuId ?? taxId!;
        var companyId = profile.CompanyId;
        var found = await FindByNumber(companyId, taxId, vatEuId);
        if (profile?.CompanyId != companyId) return;
        var operation = vatEuId is null ? "Gus" : "Vies";
        if (found.Length > 0)
        {
            // Znany w bazie: otwieramy (z kodem — kartoteka, bez kodu — rekord spoza kartoteki) i sprawdzamy rejestr.
            var row = found.OrderBy(x => x.Code is null).ThenBy(x => x.Id).First();
            newContractorStart = false;
            selectedContractor = row;
            await OpenContractorCore(false);
            var known = (row.Code is null ? $"Kontrahent {number} jest już w bazie (poza kartoteką — nadaj kod, aby był w kartotece)." :
                $"Kontrahent {number} jest już w kartotece ({row.Code}).") + (found.Length > 1 ? $" Ten numer ma {found.Length} kontrahentów — otwarto pierwszego." : "");
            message = await CheckRegistry(operation, applyAll: false) is { } checkedMessage ? known + " " + checkedMessage : known;
            return;
        }
        var request = new ContractorWriteRequest(0, null, $"Kontrahent {number}", country, true, OperationId: Guid.NewGuid(),
            TaxId: taxId, VatEuId: vatEuId);
        var preview = await api.ValidateIdentifiers(companyId, request);
        if (preview.NeedsWarning)
        {
            // Błędny numer albo duplikat — ręczny formularz z numerem i ostrzeżeniem; decyduje użytkownik.
            OpenNewContractorForm(e => { e.CountryCode = country; e.TaxId = taxId ?? ""; e.VatEuId = vatEuId ?? ""; });
            identifierPreview = preview; ApplyIdentifierPreview(preview);
            message = "Numer wymaga sprawdzenia — zobacz ostrzeżenia przy identyfikatorach. Uzupełnij dane i zapisz świadomie.";
            return;
        }
        var saved = await api.SaveContractor(companyId, request, true);
        CheckContractorCompany(saved);
        newContractorStart = false;
        selectedContractor = saved;
        await OpenContractorCore(false);
        var created = $"Założono kontrahenta {number} spoza kartoteki (bez kodu).";
        message = created + " " + (await CheckRegistry(operation, applyAll: true) ?? "Uzupełnij nazwę i adres ręcznie.") +
            " Nadaj kod i zapisz, aby był w kartotece.";
    });

    private async Task<ContractorResponse[]> FindByNumber(Guid companyId, string? taxId, string? vatEuId)
    {
        async Task<ContractorResponse[]> By(string column, string value) => await api!.SearchContractors(companyId,
            new(VisibleColumns: ["Code", "Name", column], Filters: [new(column, [value])], Limit: 20, IncludeOutside: true), CancellationToken.None);
        var rows = vatEuId is null ? await By("TaxId", taxId!) : [];
        if (rows.Length == 0) rows = await By("VatEuId", vatEuId ?? "PL" + taxId);
        if (rows.Any(x => x.CompanyId != companyId)) throw new ApiException(502, "API zwróciło dane innej firmy. Odmowa wyświetlenia danych.");
        return rows;
    }

    // Sprawdzenie w rejestrze otwartego (zapisanego) kontrahenta. applyAll — rekord dopiero założony:
    // jednoznaczne dane rejestru trafiają od razu do szkicu (nazwa, adres); inaczej wybiera użytkownik.
    private async Task<string?> CheckRegistry(string operation, bool applyAll)
    {
        if (!CanVerify) return "Bez prawa do sprawdzania w rejestrach — uzupełnij dane ręcznie.";
        try { await VerifyRegistryCore(operation); }
        catch (ApiException ex) { return $"Nie sprawdzono w {(operation == "Gus" ? "GUS" : "VIES")}: {ex.Message}"; }
        var source = operation == "Gus" ? "GUS" : "VIES";
        if (selectedVerification is not { } result) return null;
        if (!applyAll) return $"Sprawdzono w {source} — porównaj dane i wybierz zmiany do przeniesienia.";
        if (CanImportGus && !HasGusCandidates)
        {
            UseGusName = UseGusStreet = UseGusBuilding = UseGusApartment = UseGusPostalCode = UseGusCity = UseGusCountry = true;
            ApplyGusSelectionCore();
            // REGON z rejestru — tylko do pustego pola szkicu.
            if (GusSource?.Regon is { Length: > 0 } regon && editor is { Regon: "" }) editor.Regon = regon;
            return $"Pobrano dane z {source} do szkicu (nazwa, adres, REGON) — sprawdź i zapisz.";
        }
        if (operation == "Vies" && result.Data.Name is { Length: > 0 } name && result.ServiceStatus == "Completed")
        {
            editor?.SetImportedName(name); tab = 0;
            return "Pobrano nazwę z VIES do szkicu — sprawdź i zapisz.";
        }
        return HasGusCandidates ? $"{source} zwrócił kilka podmiotów — wybierz właściwy na zakładce Weryfikacje." : $"{source}: {result.Message}";
    }
}
