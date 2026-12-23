using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed partial class ContractorCardViewModel
{
    private IdentifierPreview? identifierPreview;
    private RegistryEnvironmentResponse registryEnvironment = new("Test", "Test", "Test");
    private int verificationOffset;
    private string? pendingVerificationPayload;
    private Guid pendingVerificationId = Guid.NewGuid();
    private VerificationResponse? selectedVerification;
    private string? assessedCountry;
    private bool AssessmentCurrent => identifierPreview is not null && editor is not null && assessedCountry == editor.CountryCode &&
        identifierPreview.Checks.All(x => (x.Normalized ?? "") == (x.Field switch
        {
            "TaxId" => editor.TaxId,
            "VatEuId" => editor.VatEuId,
            "KsefIdWew" => editor.KsefIdWew,
            "Regon" => editor.Regon,
            "Krs" => editor.Krs,
            "Bdo" => editor.Bdo,
            "Pesel" => editor.Pesel,
            _ => ""
        }));
    // Wynik kontroli pokazujemy tylko po jej uruchomieniu; bez kontroli pole jest puste (czytelna karta).
    private string Assessment(string field) => identifierPreview is null ? "" : AssessmentCurrent
        ? identifierPreview.Checks.FirstOrDefault(x => x.Field == field)?.Message ?? ""
        : "Zmieniono po kontroli — sprawdź ponownie.";
    private void ObserveIdentifierEdits()
    {
        identifierPreview = null;
        if (editor is not null) editor.PropertyChanged += (_, _) => host.ChangedAll();
    }
    public string TaxIdAssessment => Assessment("TaxId");
    public string VatEuIdAssessment => Assessment("VatEuId");
    public string KsefIdWewAssessment => Assessment("KsefIdWew");
    public string RegonAssessment => Assessment("Regon");
    public string KrsAssessment => Assessment("Krs");
    public string BdoAssessment => Assessment("Bdo");
    public string PeselAssessment => Assessment("Pesel");
    public string IdentifierSummary => identifierPreview?.ToString() ?? "";
    public bool HasIdentifierWarning => identifierPreview?.NeedsWarning == true;
    public string RegistryEnvironmentLabel => "Oficjalne MF/GUS/VIES: " + (registryEnvironment.Mf == "Production" && registryEnvironment.Gus == "Production" && registryEnvironment.Vies == "Production"
        ? "ŚRODOWISKO PRODUKCYJNE. " : "ŚRODOWISKO TESTOWE / MOCK — bez potwierdzenia produkcyjnego. ") + registryEnvironment.Label;
    public bool IsVerificationsTab => tab == VerificationsTab;
    public bool IsDetailTab => tab is AddressesTab or ContactsTab or BankTab;
    public bool CanVerify => HasSavedContractor && access.HasPermission("VerifyRegistries");
    public DateTimeOffset? VerificationDate { get => memory.VerificationDate; set => memory.VerificationDate = value; }
    public VerificationResponse[] VerificationRows { get; private set; } = [];
    public bool HasPreviousVerifications => verificationOffset > 0;
    public bool HasNextVerifications { get; private set; }
    public string VerificationPage => $"Strona {verificationOffset / 50 + 1} · {VerificationRows.Length} sprawdzeń";
    public VerificationResponse? SelectedVerification
    {
        get => selectedVerification;
        set
        {
            if (busy) return; // Zmiana ItemsSource nie może przywrócić poprzedniego wyniku.
            selectedVerification = value;
            selectedGusCandidate = value is null ? null : NameSimilarity.Suggested(value.Data);
            ClearRegistryChoices();
            host.ChangedAll();
        }
    }

    // ADR-051: GUS zwrócił kilka podmiotów — lista ze zgodnością nazw; wskazanie programu jest
    // zaznaczone, ale użytkownik może wybrać inny podmiot przed przeniesieniem do szkicu.
    private RegistryCandidate? selectedGusCandidate;
    public RegistryCandidate[] GusCandidates => selectedVerification?.Data.Candidates ?? [];
    public bool HasGusCandidates => GusCandidates.Length > 0;
    public RegistryCandidate? SelectedGusCandidate
    {
        get => selectedGusCandidate;
        set { if (busy) return; selectedGusCandidate = value; host.ChangedAll(); }
    }
    private RegistryData? GusSource => selectedVerification is null ? null
        : HasGusCandidates ? selectedGusCandidate?.Data() : selectedVerification.Data;
    // ADR-059: wynik sprawdzenia jako pary etykieta—wartość (puste pominięte); wartości da się zaznaczyć i skopiować.
    public bool HasSelectedVerification => selectedVerification is not null;
    public LabeledValue[] VerificationFields => selectedVerification is not { } x ? [] : new LabeledValue[]
    {
        new("Źródło", $"{(x.Source == "DataPort" ? "DataPort (dane GUS, pośrednik)" : x.Source)} · {x.Operation}"),
        new("Środowisko", x.Environment == "Production" ? x.Executed ? "produkcja — rzeczywista usługa" : "produkcja — zapytania nie wykonano" : $"{x.Environment} — nie stanowi potwierdzenia produkcyjnego"),
        new("Wynik", $"{x.Outcome} · {x.ServiceStatus}"),
        new("Komunikat", x.Message),
        new("Błąd", x.ErrorCode ?? ""),
        new("NIP", x.TaxId ?? ""),
        new("VAT UE", x.VatEuId ?? ""),
        new("Rachunek", x.AccountNumber ?? ""),
        new("Stan na", x.StateDate?.ToString("yyyy-MM-dd") ?? ""),
        new("Nazwa", x.Data.Name ?? ""),
        new("Adres", string.Join(" ", new[] { x.Data.Address, x.Data.Street, x.Data.BuildingNo, x.Data.ApartmentNo, x.Data.PostalCode, x.Data.City }.Where(v => !string.IsNullOrWhiteSpace(v)))),
        new("REGON", x.Data.Regon ?? ""),
        new("Status VAT", x.Data.VatStatus ?? ""),
        new("Zakończenie działalności", x.Data.ActivityEndDate?.ToString("yyyy-MM-dd") ?? ""),
        new("Referencja urzędu", x.OfficeReference ?? ""),
        new("Zapytanie", $"{x.StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}"),
        new("Wersje", $"{x.AdapterVersion} · {x.RuleVersion}")
    }.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToArray();
    public string VerificationSummary => selectedVerification is not { } x ? "Wybierz zdarzenie historii." :
        $"{x.Environment} — {(x.Environment == "Production" ? x.Executed ? "rzeczywista usługa" : "docelowa rzeczywista usługa; zapytanie niewykonane" : "NIE stanowi potwierdzenia produkcyjnego")}\n" +
        $"{(x.Source == "DataPort" ? "DataPort (dane GUS), pośrednik/cache" : x.Source)}/{x.Operation} · {(x.Executed ? "wykonano zapytanie" : "nie wykonano zapytania do usługi")}\n" +
        $"NIP: {x.TaxId} · VAT UE: {x.VatEuId}\nRachunek: {x.AccountNumber}\nStan na: {x.StateDate:yyyy-MM-dd}\n" +
        $"Zapytanie UTC: {x.StartedAtUtc:u} — {x.CompletedAtUtc:u}\nWynik: {x.Outcome} · Usługa: {x.ServiceStatus}\n{x.Message}\nBłąd: {x.ErrorCode}\nReferencja urzędu: {x.OfficeReference ?? "nie zwrócono"}\n" +
        $"Nazwa: {x.Data.Name}\nAdres: {x.Data.Address} {x.Data.Street} {x.Data.BuildingNo} {x.Data.ApartmentNo} {x.Data.PostalCode} {x.Data.City}\nREGON (podgląd): {x.Data.Regon}\nData zakończenia działalności (podgląd): {x.Data.ActivityEndDate:yyyy-MM-dd}\nWersja adaptera: {x.AdapterVersion}\nReguły wejścia: {x.RuleVersion}";
    public bool CanImportGus => CanModifyContractor && (selectedVerification is { Source: "GUS" or "DataPort", ServiceStatus: "Completed", Outcome: "Information" }
        || (selectedVerification is { Source: "GUS" } && HasGusCandidates && selectedGusCandidate is not null));
    public bool UseGusName { get; set; }
    public bool UseGusRegon { get; set; }
    public bool UseGusStreet { get; set; }
    public bool UseGusBuilding { get; set; }
    public bool UseGusApartment { get; set; }
    public bool UseGusPostalCode { get; set; }
    public bool UseGusCity { get; set; }
    public bool UseGusCountry { get; set; }
    public string GusComparison => $"Obecna nazwa: {editor?.Name}\nNazwa ze źródła: {GusSource?.Name}\n" +
        (GusSource is { } source && HasGusCandidates ? $"Adres wybranego podmiotu: {source.Street} {source.BuildingNo} {source.ApartmentNo} {source.PostalCode} {source.City}\n" : "") +
        "Adresy istniejące pozostaną bez zmian. Wybrane pola pobranego adresu trafią do nowego, niezapisanego szkicu adresu.";
    public Task CheckIdentifiers() => host.Run(async () =>
    {
        if (editor is null || !CanModifyContractor) return;
        var errors = ContractorValidation.Validate(editor.Request()); editor.SetErrors(errors);
        if (errors.Count != 0) throw new ArgumentException("Uzupełnij wymagane pola formularza.");
        identifierPreview = await api.ValidateIdentifiers(companyId, editor.Request());
        ApplyIdentifierPreview(identifierPreview); host.Report("Pokazano znormalizowane wartości i zakres kontroli. Nie wykonano zapytania do rejestru.");
    });
    internal void ShowIdentifierPreview(IdentifierPreview preview) { identifierPreview = preview; ApplyIdentifierPreview(preview); }
    internal bool ApplyIdentifierPreview(IdentifierPreview preview)
    {
        if (editor is null) return false;
        assessedCountry = editor.CountryCode;
        var changed = false;
        foreach (var check in preview.Checks)
        {
            var normalized = check.Normalized ?? "";
            if (check.Field == "TaxId") { changed |= editor.TaxId != normalized; editor.TaxId = normalized; }
            if (check.Field == "VatEuId") { changed |= editor.VatEuId != normalized; editor.VatEuId = normalized; }
            if (check.Field == "KsefIdWew") { changed |= editor.KsefIdWew != normalized; editor.KsefIdWew = normalized; }
            if (check.Field == "Regon") { changed |= editor.Regon != normalized; editor.Regon = normalized; }
            if (check.Field == "Krs") { changed |= editor.Krs != normalized; editor.Krs = normalized; }
            if (check.Field == "Bdo") { changed |= editor.Bdo != normalized; editor.Bdo = normalized; }
            if (check.Field == "Pesel" && CanManagePesel) { changed |= editor.Pesel != normalized; editor.Pesel = normalized; }
        }
        return changed;
    }
    public Task LoadVerifications() => host.Run(() => LoadVerificationPage(0));
    public Task NextVerifications() => host.Run(() => LoadVerificationPage(verificationOffset + 50));
    public Task PreviousVerifications() => host.Run(() => LoadVerificationPage(Math.Max(0, verificationOffset - 50)));
    private async Task LoadVerificationPage(int offset)
    {
        if (!HasSavedContractor) return;
        registryEnvironment = await api.RegistryEnvironments(companyId);
        var rows = await api.Verifications(companyId, editor!.Id, offset);
        foreach (var row in rows) CheckVerification(row);
        VerificationRows = rows.Take(50).ToArray(); HasNextVerifications = rows.Length > 50; verificationOffset = offset;
        if (offset == 0) ShowRegistries(rows);
        selectedVerification = VerificationRows.SingleOrDefault(x => x.Id == selectedVerification?.Id);
        Changed(nameof(VerificationRows));
        Changed(nameof(SelectedVerification));
    }
    private void CheckVerification(VerificationResponse row)
    {
        if (editor is null || row.CompanyId != companyId || row.ContractorId != editor.Id)
            throw new ApiException(502, "Odpowiedź historii dotyczy innej firmy lub kontrahenta.");
    }
    public Task VerifyRegistry(string operation) => host.Run(() => VerifyRegistryCore(operation));
    // ADR-059: sprawdzić można zawsze — w podglądzie i w edycji, także niezapisane numery z formularza (serwer zapisuje
    // w historii faktycznie sprawdzone numery). W edycji dane z rejestru od razu trafiają do szkicu; zapis — decyzja użytkownika.
    internal async Task VerifyRegistryCore(string operation)
    {
        if (!CanVerify || editor is null) return;
        var bank = operation == "MfAccount" ? SelectedDetail : null;
        if (operation == "MfAccount" && bank?.Kind != "bank-accounts") throw new ArgumentException("Zaznacz zapisany rachunek do sprawdzenia.");
        if (operation == "MfAccount" && detailEditor?.IsDirty == true) throw new ArgumentException("Najpierw zapisz lub porzuć zmiany rachunku — wykaz MF sprawdza zapisany rachunek.");
        if (operation.StartsWith("Mf", StringComparison.Ordinal) && VerificationDate is null) throw new ArgumentException("Wybierz datę stanu rejestru.");
        var draft = CanModifyContractor;
        var value = new VerificationRequest(Guid.Empty, operation, editor.RowVersion!, bank?.Id, bank?.RowVersion,
            operation.StartsWith("Mf", StringComparison.Ordinal) ? DateOnly.FromDateTime(VerificationDate!.Value.Date) : null,
            TaxId: draft ? editor.TaxId : null, VatEuId: draft ? editor.VatEuId : null, CountryCode: draft ? editor.CountryCode : null);
        var payload = JsonSerializer.Serialize(value);
        if (pendingVerificationPayload != payload) { pendingVerificationId = Guid.NewGuid(); pendingVerificationPayload = payload; }
        var result = await api.Verify(companyId, editor.Id, value with { OperationId = pendingVerificationId });
        CheckVerification(result); pendingVerificationPayload = null;
        await LoadVerificationPage(0);
        selectedVerification = VerificationRows.SingleOrDefault(x => x.Id == result.Id) ?? result;
        selectedGusCandidate = NameSimilarity.Suggested(selectedVerification.Data);
        ClearRegistryChoices();
        var source = result.Source == "DataPort" ? "DataPort (GUS)" : result.Source;
        if (draft && result.ServiceStatus == "Completed" && !HasGusCandidates)
        {
            // Edycja: wszystko, co zwrócił rejestr, od razu do szkicu; użytkownik widzi zmiany w formularzu i decyduje o zapisie.
            var filled = await FillFromRegistry(result.Data);
            host.Report(filled.Count == 0 ? $"{source}: {result.Message} Dane z rejestru zgodne z kartą."
                : $"Uzupełniono z {source}: {string.Join(", ", filled)}. Niczego nie zapisano — sprawdź i zapisz (Ctrl+S).");
            if (tab is not (MainTab or AddressesTab)) tab = MainTab;
        }
        else
        {
            // Podgląd, błąd usługi albo kilka podmiotów do wyboru — wynik na zakładce Weryfikacje.
            tab = VerificationsTab;
            host.Report(HasGusCandidates ? $"{source} zwrócił kilka podmiotów — wybierz właściwy i przenieś dane do szkicu." : $"{source}: {result.Message}");
        }
        host.ChangedAll();
    }
    // Adres z rejestru czeka jako szkic nowego adresu; zapisuje się razem z danymi głównymi (Zapisz).
    private bool registryAddressDraft;
    internal bool HasRegistryAddressDraft => registryAddressDraft;
    public string RegistryAddressNote => registryAddressDraft && detailEditor is { Kind: "addresses" } a
        ? string.Join(" ", new[] { a.Street, a.BuildingNo, a.ApartmentNo is { Length: > 0 } ap ? "/ " + ap : null, a.PostalCode, a.City, a.CountryCode }.Where(x => !string.IsNullOrWhiteSpace(x)))
        : "";
    public bool HasRegistryAddressNote => RegistryAddressNote.Length > 0;
    public void DiscardRegistryAddress()
    {
        if (busy || !registryAddressDraft) return;
        registryAddressDraft = false; ClearDetailDraft(); host.Report("Odrzucono adres z rejestru."); host.ChangedAll();
    }
    private async Task<List<string>> FillFromRegistry(RegistryData data)
    {
        List<string> filled = [];
        if (editor is null) return filled;
        static bool Has(string? x) => !string.IsNullOrWhiteSpace(x) && x.Trim() is not ("---" or "-");
        static string Same(string? x) => string.Join(" ", (x ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        if (Has(data.Name) && Same(data.Name) != Same(editor.Name)) { editor.SetImportedName(data.Name!.Trim()); filled.Add("nazwa"); }
        if (Has(data.Regon) && Same(data.Regon) != Same(editor.Regon)) { editor.Regon = data.Regon!.Trim(); filled.Add("REGON"); }
        if (!(Has(data.Street) || Has(data.City) || Has(data.PostalCode)) || detailEditor?.IsDirty == true && !registryAddressDraft) return filled;
        // Adres: nowy szkic tylko, gdy kontrahent nie ma już takiego aktywnego adresu (istniejące adresy bez zmian — ADR-050).
        var existing = editor.IsNew ? [] : await api.Details(companyId, editor.Id, "addresses", 0, 100);
        string Key(string? street, string? building, string? apartment, string? postal, string? city) => Same($"{street}|{building}|{apartment}|{postal}|{city}");
        var key = Key(data.Street, data.BuildingNo, data.ApartmentNo, data.PostalCode, data.City);
        if (existing.Any(x => x.Data.IsActive && Key(x.Data.Street, x.Data.BuildingNo, x.Data.ApartmentNo, x.Data.PostalCode, x.Data.City) == key)) return filled;
        ClearDetailDraft();
        SetDetailEditor(new DetailEditor("addresses")
        {
            AddressTypeId = AddressTypes.FirstOrDefault(x => x.Name.StartsWith("Adres rejestrowy", StringComparison.OrdinalIgnoreCase))?.Id ?? 1,
            Street = data.Street,
            BuildingNo = data.BuildingNo,
            ApartmentNo = data.ApartmentNo,
            PostalCode = data.PostalCode,
            City = data.City,
            CountryCode = data.CountryCode,
            IsDefault = !existing.Any(x => x.Data.IsActive && x.Data.IsDefault && x.Data.AddressTypeId == 1)
        });
        registryAddressDraft = true; filled.Add("adres (nowy adres zapisze się razem z danymi)");
        return filled;
    }
    private void ClearRegistryChoices() => UseGusName = UseGusRegon = UseGusStreet = UseGusBuilding = UseGusApartment = UseGusPostalCode = UseGusCity = UseGusCountry = false;
    public void ApplyGusSelection()
    {
        if (!busy) ApplyGusSelectionCore();
    }
    private void ApplyGusSelectionCore()
    {
        if (!CanImportGus || editor is null || GusSource is not { } data) return;
        if (UseGusName && data.Name is not null) editor.SetImportedName(data.Name);
        if (UseGusRegon && !string.IsNullOrWhiteSpace(data.Regon)) editor.Regon = data.Regon.Trim();
        if (UseGusStreet || UseGusBuilding || UseGusApartment || UseGusPostalCode || UseGusCity || UseGusCountry)
        {
            ClearDetailDraft();
            SetDetailEditor(new DetailEditor("addresses")
            {
                Street = UseGusStreet ? data.Street : null,
                BuildingNo = UseGusBuilding ? data.BuildingNo : null,
                ApartmentNo = UseGusApartment ? data.ApartmentNo : null,
                PostalCode = UseGusPostalCode ? data.PostalCode : null,
                City = UseGusCity ? data.City : null,
                CountryCode = UseGusCountry ? data.CountryCode : null
            });
            registryAddressDraft = true;
        }
        tab = MainTab;
        host.Report("Przeniesiono wybrane wartości do szkicu (dane główne; adres zapisze się razem z nimi). Niczego jeszcze nie zapisano — sprawdź i zapisz (Ctrl+S).");
        host.ChangedAll();
    }
    private void ResetVerifications()
    {
        identifierPreview = null; VerificationRows = []; selectedVerification = null; selectedGusCandidate = null; verificationOffset = 0;
        HasNextVerifications = false; pendingVerificationPayload = null; pendingVerificationId = Guid.NewGuid();
        ClearRegistryChoices(); registryAddressDraft = false;
        registryEnvironment = new("Test", "Test", "Test");
    }
}
