using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private int tab;
    private bool previewTabChosen;
    private DetailEditor? detailEditor;
    private DetailResponse? detailConflict;
    private string? warningHash;
    private string warningMessage = "";
    private BankAccountValidationResponse? bankValidation;
    public string BankValidationMessage => bankValidation?.Message ?? "Numer nie został jeszcze sprawdzony. Użyj przycisku „Sprawdź numer” lub zapisz formularz.";
    private Action? discardAction;
    private int parentOffset;
    private int childOffset;
    private Guid typeOperation = Guid.NewGuid();
    private Guid positionOperation = Guid.NewGuid();
    public int SelectedTab
    {
        get => tab;
        set
        {
            if (value == tab || busy) return;
            if (IsContractorReadOnly) previewTabChosen = true;
            void Switch() => _ = EnterTab(value);
            if (HasFinanceChanges || detailEditor?.IsDirty == true || nameHistory?.IsDirty == true || !string.IsNullOrEmpty(NewAddressTypeName)) RequestDiscard(Switch);
            else Switch();
        }
    }
    // Przejście na zakładkę karty z wczytaniem jej danych (zadanie kończy się po wczytaniu).
    private Task EnterTab(int value)
    {
        tab = value;
        OpenFinanceTab();
        ClearDetailDraft();
        NewAddressTypeName = "";
        NewContactPositionName = "";
        typeOperation = Guid.NewGuid();
        DetailRows = [];
        SelectedDetail = null;
        ResetDetailTable();
        nameHistory = tab == NameHistoryTab && HasSavedContractor && api is not null && profile is not null && editor is not null
            ? new ContractorNameHistoryViewModel(api, profile.CompanyId, editor.Id, CanModifyContractor, Run, Report, RefreshContractorAfterNameChange)
            : null;
        ChangedAll();
        if (tab == 5 && HasSavedContractor && finance is not null) return finance.LoadFinance();
        if (tab == 4 && HasSavedContractor) return LoadVerifications();
        if (tab is >= 1 and <= 3 && HasSavedContractor) return LoadDetails();
        return nameHistory?.Load() ?? Task.CompletedTask;
    }
    // ADR-060: „Dodaj adres / kontakt / rachunek” — w podglądzie najpierw przechodzi w edycję (na tej samej zakładce).
    public async Task AddDetail()
    {
        if (CanEditDetails) { NewDetail(); return; }
        if (!IsDetailTab || !CanStartContractorEdit) return;
        await StartContractorEdit(true);
        if (CanEditDetails && IsDetailTab) NewDetail();
    }
    // ADR-050: historia nazwy kontrahenta (ostatnia zakładka karty).
    public const int NameHistoryTab = 6;
    private ContractorNameHistoryViewModel? nameHistory;
    public ContractorNameHistoryViewModel? NameHistory => nameHistory;
    public bool IsNameHistoryTab => tab == NameHistoryTab;

    // Po zapisie wpisu historii zmienia się nazwa „na dziś” i wersja kontrahenta. Formularz danych
    // głównych bez zmian odświeżamy; z niezapisanymi zmianami zostawiamy — zapis pokaże konflikt.
    private async Task RefreshContractorAfterNameChange()
    {
        if (api is null || profile is null || editor is not { IsNew: false } current) return;
        if (current.IsDirty)
        {
            message = "Zapisano historię nazwy. Dane główne mają niezapisane zmiany — przy ich zapisie program pokaże konflikt wersji.";
            return;
        }
        var row = await api.Contractor(profile.CompanyId, current.Id);
        CheckContractorCompany(row);
        editor = new ContractorEditor(row);
        ObserveIdentifierEdits();
    }
    public bool IsMainTab => tab == 0;
    public bool IsAddressesTab => tab == 1;
    public bool IsContactsTab => tab == 2;
    public bool IsBankTab => tab == 3;
    public bool IsPostalDetail => tab is 1 or 2;
    public int DetailNameMaxLength => tab == 2 ? 256 : 100;
    public string DetailKind => tab switch { 1 => "addresses", 2 => "contacts", _ => "bank-accounts" };
    public bool HasSavedContractor => editor is { IsNew: false };
    public string CurrentContractor => editor is null ? "" : $"{(editor.Code is { Length: > 0 } code ? code + " — " : "")}{editor.Name} · {(editor.IsNew ? "nowa pozycja" : "Id " + editor.Id)}";
    // Nagłówek karty kontrahenta: nazwa i jedna linia najważniejszych faktów (kod/kartoteka, numery, kraj, status, Id).
    public string ContractorHeading => editor is null ? "" : editor.Name is { Length: > 0 } name ? name : "Nowy kontrahent";
    public string ContractorFacts
    {
        get
        {
            if (editor is null) return "";
            List<string> facts = [string.IsNullOrWhiteSpace(editor.Code) ? "Poza kartoteką (bez kodu)" : "Kod " + editor.Code.Trim().ToUpperInvariant()];
            if (editor.TaxId.Length > 0) facts.Add((editor.CountryCode == "PL" ? "NIP " : "Nr podatkowy ") + editor.TaxId);
            if (editor.VatEuId.Length > 0) facts.Add("VAT UE " + editor.VatEuId);
            facts.Add("Kraj " + editor.CountryCode);
            facts.Add(editor.IsActive ? "aktywny" : "nieaktywny");
            facts.Add(editor.IsNew ? "nowa pozycja" : "Id " + editor.Id);
            return string.Join("   ·   ", facts);
        }
    }
    public bool ShowSaveContractor => IsMainTab && CanModifyContractor;
    public bool HasChildContractors => ChildContractors.Length > 0;
    public DetailResponse[] DetailRows { get; private set; } = [];
    public DetailResponse? SelectedDetail { get; set; }
    public DetailEditor? DetailEditor => detailEditor;
    public bool IsDetailEditing => detailEditor is not null;
    public bool CanEditDetails => CanModifyContractor && HasSavedContractor;
    public bool CanSaveDetail => CanEditDetails && IsDetailEditing && !HasDetailConflict && !HasBankWarning;
    public bool HasDetailConflict => detailConflict is not null;
    public string DetailServerSummary => detailConflict is null ? "" : new DetailEditor(detailConflict).Summary();
    public string DetailLocalSummary => detailEditor?.Summary() ?? "";
    public bool HasBankWarning => warningHash is not null;
    public string BankWarning => warningMessage;
    public bool CanAcceptWarnings => selectedCompany?.Permissions.Contains("AcceptWarnings", StringComparer.Ordinal) == true;
    public bool DiscardPrompt => discardAction is not null;
    public bool CanUseForm => !busy && !DiscardPrompt && !IsColumnSettingsOpen && !IsPersonalUnavailable;
    public bool HasUnsavedChanges => HasPendingTableLayouts || passwordPolicyScreen?.IsDirty == true || users?.HasAdminChanges == true || HasFinanceChanges || currencies?.IsDirty == true || ServerCertificate?.IsDirty == true || ExchangeRateAdministration?.IsDirty == true || editor?.IsDirty == true || detailEditor?.IsDirty == true || nameHistory?.IsDirty == true || !string.IsNullOrEmpty(NewAddressTypeName) || HasDocumentChanges;
    public AddressTypeResponse[] AddressTypes { get; private set; } = [];
    // ADR-067: słownik stanowisk kontaktu (pusty wybór = bez stanowiska).
    public ContractorDictionaryItemResponse[] ContactPositions { get; private set; } = [];
    public ContractorDictionaryItemResponse[] ContactPositionChoices => [ContractorDictionaryItemResponse.None, .. ContactPositions.Where(x => x.IsActive || x.Id == detailEditor?.PositionId)];
    public ContractorDictionaryItemResponse? SelectedContactPosition
    {
        get => ContactPositionChoices.FirstOrDefault(x => x.Id == (detailEditor?.PositionId ?? 0));
        // Lista wyboru jest tworzona przy każdym odczycie: po ChangedAll ComboBox dostaje nową tablicę i zapisuje
        // zaznaczenie ponownie. Bez sprawdzenia zmiany setter wołał znów ChangedAll — nieskończona pętla przy starcie.
        set
        {
            if (detailEditor is null || value is null || value.Id == (detailEditor.PositionId ?? 0)) return;
            detailEditor.PositionId = value.Id == 0 ? null : value.Id;
            ChangedAll();
        }
    }
    public string NewContactPositionName { get; set; } = "";
    // ADR-067: słownik form działalności (karta kontrahenta).
    public ContractorDictionaryItemResponse[] LegalForms { get; private set; } = [];
    public ContractorDictionaryItemResponse[] LegalFormChoices => [ContractorDictionaryItemResponse.None, .. LegalForms.Where(x => x.IsActive || x.Id == editor?.LegalFormId)];
    public ContractorDictionaryItemResponse? SelectedLegalForm
    {
        get => LegalFormChoices.FirstOrDefault(x => x.Id == (editor?.LegalFormId ?? 0));
        // Jak przy stanowisku kontaktu: bez zmiany wartości nic nie odświeżamy (inaczej pętla ChangedAll ↔ ComboBox).
        set
        {
            if (editor is null || value is null || value.Id == (editor.LegalFormId ?? 0)) return;
            editor.LegalFormId = value.Id == 0 ? null : value.Id;
            ChangedAll();
        }
    }
    public string NewLegalFormName { get; set; } = "";
    private Guid legalFormOperation = Guid.NewGuid();
    public AddressTypeResponse? SelectedAddressType
    {
        get => AddressTypes.SingleOrDefault(x => x.Id == detailEditor?.AddressTypeId);
        set { if (detailEditor is not null && value is not null) detailEditor.AddressTypeId = value.Id; ChangedAll(); }
    }
    public string NewAddressTypeName { get; set; } = "";
    public string ParentSearch { get; set; } = "";
    public ContractorResponse[] ParentCandidates { get; private set; } = [];
    public ContractorResponse? SelectedParentCandidate { get; set; }
    public string ParentLabel { get; private set; } = "Brak powiązania nadrzędnego";
    public bool HasNextParents { get; private set; }
    public bool HasPreviousParents => parentOffset > 0;
    public ContractorResponse[] ChildContractors { get; private set; } = [];
    public ContractorResponse? SelectedChild { get; set; }
    public bool HasNextChildren { get; private set; }
    public bool HasPreviousChildren => childOffset > 0;

    public void RequestDiscard(Action action) { discardAction = action; ChangedAll(); }
    public void ConfirmDiscard() { var action = discardAction; discardAction = null; action?.Invoke(); ChangedAll(); }
    public void KeepEditing() { discardAction = null; ChangedAll(); }
    // ADR-060: wszystkie pozycje kontrahenta na wspólnej tabeli (MainViewModel.DetailTable.cs).
    public Task LoadDetails() => Run(LoadDetailRows);
    private async Task LoadFormContext()
    {
        ResetDetails();
        if (api is null || profile is null || editor is null) return;
        AddressTypes = await api.AddressTypes(profile.CompanyId);
        ContactPositions = await api.ContractorDictionary(profile.CompanyId, ContractorDictionaries.ContactPositions);
        LegalForms = await api.ContractorDictionary(profile.CompanyId, ContractorDictionaries.LegalForms);
        registryEnvironment = await api.RegistryEnvironments(profile.CompanyId);
        if (editor.ParentId.HasValue)
        {
            var parent = await api.Contractor(profile.CompanyId, editor.ParentId.Value);
            CheckContractorCompany(parent);
            ParentLabel = parent.ToString();
        }
        await LoadChildPage(0);
        await LoadPreviewExtras();
        // ADR-062: podgląd zaczyna od zakładki Adresy (dane główne są w podsumowaniu nad zakładkami), MF — na dziś.
        previewTabChosen = false;
        if (contractorReadOnly && editor is { IsNew: false }) { VerificationDate = DateTimeOffset.Now.Date; tab = PreviewFirstTab; await LoadDetailRows(); }
    }
    public Task SearchParents() => Run(() => LoadParents(0));
    public Task NextParents() => Run(() => LoadParents(parentOffset + 50));
    public Task PreviousParents() => Run(() => LoadParents(Math.Max(0, parentOffset - 50)));
    private async Task LoadParents(int offset)
    {
        if (api is null || profile is null || editor is null) return;
        var rows = await api.ParentCandidates(profile.CompanyId, ParentSearch.Trim(), editor.Id, offset);
        foreach (var row in rows) CheckContractorCompany(row);
        ParentCandidates = rows.Where(x => x.Id != editor.Id).Take(50).ToArray();
        HasNextParents = rows.Length > 50;
        parentOffset = offset;
    }
    public void ChooseParent()
    {
        if (busy || !CanModifyContractor || editor is null || SelectedParentCandidate is null) return;
        editor.ParentId = SelectedParentCandidate.Id;
        ParentLabel = SelectedParentCandidate.ToString();
        ParentCandidates = [];
        SelectedParentCandidate = null;
        ChangedAll();
    }
    public void ClearParent()
    {
        if (busy || !CanModifyContractor || editor is null) return;
        editor.ParentId = null;
        ParentLabel = "Brak powiązania nadrzędnego";
        ChangedAll();
    }
    public Task NextChildren() => Run(() => LoadChildPage(childOffset + 50));
    public Task PreviousChildren() => Run(() => LoadChildPage(Math.Max(0, childOffset - 50)));
    private async Task LoadChildPage(int offset)
    {
        if (api is null || profile is null || editor is not { IsNew: false }) return;
        var rows = await api.Children(profile.CompanyId, editor.Id, offset);
        foreach (var row in rows) CheckContractorCompany(row);
        ChildContractors = rows.Take(50).ToArray();
        HasNextChildren = rows.Length > 50;
        childOffset = offset;
    }
    public void OpenSelectedChild()
    {
        if (SelectedChild is null || busy) return;
        var child = SelectedChild;
        void Open() { selectedContractor = child; _ = ShowContractor(); }
        if (HasUnsavedChanges) RequestDiscard(Open); else Open();
    }
    public void NewDetail()
    {
        if (busy || !CanEditDetails) return;
        void Open() { ClearDetailDraft(); SetDetailEditor(new DetailEditor(DetailKind)); ChangedAll(); }
        if (detailEditor?.IsDirty == true) RequestDiscard(Open); else Open();
    }
    public Task EditDetail() => Run(async () =>
    {
        if (api is null || profile is null || editor is null || SelectedDetail is null) return;
        if (detailEditor?.IsDirty == true) { RequestDiscard(() => { ClearDetailDraft(); _ = EditDetail(); }); return; }
        var row = await api.Detail(profile.CompanyId, editor.Id, DetailKind, SelectedDetail.Id);
        CheckDetail(row);
        ClearDetailDraft();
        SetDetailEditor(new DetailEditor(row));
        bankValidation = row.BankValidation;
    });
    public Task ValidateBankAccount() => Run(async () =>
    {
        if (api is null || profile is null || editor is null || detailEditor is null || !IsBankTab) return;
        var draft = detailEditor;
        var number = draft.AccountNumber ?? "";
        if (string.IsNullOrWhiteSpace(number)) { message = "Wpisz numer rachunku."; return; }
        var result = await api.ValidateBankAccount(profile.CompanyId, editor.Id, number);
        if (!ReferenceEquals(draft, detailEditor) || draft.AccountNumber != number) return;
        draft.AccountNumber = result.NormalizedNumber;
        bankValidation = result;
        PrepareBankProposals(result);
    });
    public Task SaveDetail(bool acceptWarning = false) => Run(() => SaveDetailCore(acceptWarning));
    private async Task SaveDetailCore(bool acceptWarning)
    {
        if (api is null || profile is null || editor is null || detailEditor is null || !CanEditDetails || HasDetailConflict) return;
        detailEditor.SetErrors(detailEditor.Validate());
        if (detailEditor.HasErrors) { message = "Popraw pola zaznaczone w formularzu."; return; }
        var request = detailEditor.Request() with { AcceptWarning = acceptWarning, WarningHash = acceptWarning ? warningHash : null };
        try
        {
            var saved = await api.SaveDetail(profile.CompanyId, editor.Id, DetailKind, request, detailEditor.Id == 0);
            CheckDetail(saved);
            ClearDetailDraft();
            SelectedDetail = saved;
            await LoadDetailRows();
            message = "Zapisano pozycję i audyt zmian.";
        }
        catch (ApiException ex) when (ex.Code == "bank_warning" && ex.WarningHash is not null)
        { warningHash = ex.WarningHash; warningMessage = ex.Message; bankValidation = ex.BankValidation; }
        catch (ApiException ex) when (ex.Code == "detail_conflict" && ex.DetailCurrent is not null)
        {
            CheckDetail(ex.DetailCurrent);
            if (ex.DetailCurrent.Id != detailEditor.Id) throw new ApiException(502, "Niezgodna pozycja w odpowiedzi konfliktu.");
            detailConflict = ex.DetailCurrent;
            warningHash = null;
            message = "Konflikt: niczego nie nadpisano. Porównaj wersje.";
        }
        catch (ApiException ex) when (ex.Code == "validation_failed" && ex.Errors is not null)
        { detailEditor.SetErrors(ex.Errors); message = "Popraw zaznaczone pola."; }
    }
    public void CancelBankWarning() { warningHash = null; warningMessage = ""; ChangedAll(); }
    public void ResolveDetailConflict(bool keepLocal)
    {
        if (busy || detailConflict is null || detailEditor is null) return;
        if (keepLocal) detailEditor.RowVersion = detailConflict.RowVersion;
        else { SetDetailEditor(new DetailEditor(detailConflict)); bankValidation = detailConflict.BankValidation; }
        detailConflict = null;
        message = keepLocal ? "Sprawdź własne pola i ponownie zapisz, aby zastąpić porównaną wersję." : "Wczytano wersję serwera.";
        ChangedAll();
    }
    public void CancelDetail()
    {
        if (busy) return;
        if (detailEditor?.IsDirty == true) RequestDiscard(() => { ClearDetailDraft(); ChangedAll(); });
        else { ClearDetailDraft(); ChangedAll(); }
    }
    public Task AddAddressType() => Run(async () =>
    {
        if (api is null || profile is null || !CanEditDetails) return;
        if (string.IsNullOrWhiteSpace(NewAddressTypeName) || NewAddressTypeName.Trim().Length > 100)
            throw new ArgumentException("Wpisz nazwę rodzaju adresu, najwyżej 100 znaków.");
        var added = await api.AddAddressType(profile.CompanyId, new AddressTypeWriteRequest(typeOperation, NewAddressTypeName.Trim()));
        AddressTypes = await api.AddressTypes(profile.CompanyId);
        if (detailEditor is not null) detailEditor.AddressTypeId = added.Id;
        NewAddressTypeName = "";
        typeOperation = Guid.NewGuid();
        message = "Dodano rodzaj adresu.";
    });
    public Task AddContactPosition() => Run(async () =>
    {
        if (api is null || profile is null || !CanEditDetails) return;
        var name = NewContactPositionName.Trim();
        if (name.Length is 0 or > 100) throw new ArgumentException("Wpisz nazwę stanowiska, najwyżej 100 znaków.");
        var added = await api.AddContractorDictionaryItem(profile.CompanyId, ContractorDictionaries.ContactPositions, new(positionOperation, name));
        ContactPositions = await api.ContractorDictionary(profile.CompanyId, ContractorDictionaries.ContactPositions);
        if (detailEditor is not null) detailEditor.PositionId = added.Id;
        NewContactPositionName = "";
        positionOperation = Guid.NewGuid();
        message = "Dodano stanowisko do słownika.";
    });
    public Task AddLegalForm() => Run(async () =>
    {
        if (api is null || profile is null || !CanModifyContractor) return;
        var name = NewLegalFormName.Trim();
        if (name.Length is 0 or > 100) throw new ArgumentException("Wpisz nazwę formy działalności, najwyżej 100 znaków.");
        var added = await api.AddContractorDictionaryItem(profile.CompanyId, ContractorDictionaries.LegalForms, new(legalFormOperation, name));
        LegalForms = await api.ContractorDictionary(profile.CompanyId, ContractorDictionaries.LegalForms);
        if (editor is not null) editor.LegalFormId = added.Id;
        NewLegalFormName = "";
        legalFormOperation = Guid.NewGuid();
        message = "Dodano formę działalności do słownika.";
    });
    private void CheckDetail(DetailResponse row)
    {
        if (profile is null || editor is null || row.CompanyId != profile.CompanyId || row.ContractorId != editor.Id || row.Kind != DetailKind)
            throw new ApiException(502, "API zwróciło dane innego kontrahenta lub firmy. Odmowa wyświetlenia.");
    }
    private void SetDetailEditor(DetailEditor value)
    {
        if (detailEditor is not null) detailEditor.PropertyChanged -= DetailFieldChanged;
        detailEditor = value;
        detailEditor.PropertyChanged += DetailFieldChanged;
    }
    private void DetailFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DetailEditor.AccountNumber)) return;
        bankValidation = null;
        warningHash = null;
        warningMessage = "";
        ResetBankLookup();
        Changed(nameof(BankValidationMessage));
        Changed(nameof(HasBankWarning));
        Changed(nameof(CanSaveDetail));
    }
    private void ClearDetailDraft()
    {
        if (detailEditor is not null) detailEditor.PropertyChanged -= DetailFieldChanged;
        detailEditor = null; detailConflict = null; warningHash = null; warningMessage = ""; bankValidation = null;
        registryAddressDraft = false;
        ResetBankLookup();
    }
    private void ResetDetails()
    {
        finance = null;
        ResetVerifications();
        tab = 0;
        nameHistory = null;
        ClearDetailDraft();
        NewAddressTypeName = "";
        typeOperation = Guid.NewGuid();
        DetailRows = [];
        SelectedDetail = null;
        ResetDetailTable();
        AddressTypes = [];
        ParentCandidates = [];
        ChildContractors = [];
        ParentLabel = "Brak powiązania nadrzędnego";
        ParentSearch = "";
        SelectedParentCandidate = null;
        SelectedChild = null;
        discardAction = null;
        parentOffset = childOffset = 0;
        HasNextParents = HasNextChildren = false;
    }
}

public sealed class DetailEditor : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public DetailEditor(string kind) { Kind = kind; original = JsonSerializer.Serialize(Values()); }
    public DetailEditor(DetailResponse row)
    {
        Id = row.Id;
        Kind = row.Kind;
        RowVersion = row.RowVersion;
        foreach (var property in typeof(DetailValues).GetProperties()) GetType().GetProperty(property.Name)!.SetValue(this, property.GetValue(row.Data));
        storedPhone = row.Data.Phone;
        if (Kind == "contacts") Phone = PhoneNumberService.FormatForDisplay(storedPhone);
        original = JsonSerializer.Serialize(Values());
    }
    private readonly string original;
    private readonly string? storedPhone;
    public string Kind { get; }
    public int Id { get; }
    public Guid OperationId { get; } = Guid.NewGuid();
    public string? RowVersion { get; set; }
    public int AddressTypeId { get; set; } = 1;
    public string? Name { get; set; }
    public string? Street { get; set; }
    public string? BuildingNo { get; set; }
    public string? ApartmentNo { get; set; }
    public string? PostalCode { get; set; }
    public string? City { get; set; }
    public string? Region { get; set; }
    // ADR-050/052: data „obowiązuje od” adresu; ValidFromDate obsługuje kontrolkę kalendarza.
    public DateOnly? ValidFrom { get; set; }
    public DateTime? ValidFromDate
    {
        get => ValidFrom?.ToDateTime(TimeOnly.MinValue);
        set => ValidFrom = value is { } v ? DateOnly.FromDateTime(v.Date) : null;
    }
    public string? CountryCode { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    // ADR-067: stanowisko ze słownika, imię i data urodzenia kontaktu (BirthDateValue — kontrolka kalendarza).
    public int? PositionId { get; set; }
    public string? FirstName { get; set; }
    public DateOnly? BirthDate { get; set; }
    public DateTime? BirthDateValue
    {
        get => BirthDate?.ToDateTime(TimeOnly.MinValue);
        set => BirthDate = value is { } v ? DateOnly.FromDateTime(v.Date) : null;
    }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Notes { get; set; }
    private string? accountNumber;
    public string? AccountNumber
    {
        get => accountNumber;
        set { if (accountNumber == value) return; accountNumber = value; PropertyChanged?.Invoke(this, new(nameof(AccountNumber))); }
    }
    private string? bankName;
    public string? BankName
    {
        get => bankName;
        set { if (bankName == value) return; bankName = value; PropertyChanged?.Invoke(this, new(nameof(BankName))); }
    }
    private string? bic;
    public string? Bic
    {
        get => bic;
        set { if (bic == value) return; bic = value; PropertyChanged?.Invoke(this, new(nameof(Bic))); }
    }
    public string? CurrencyCode { get; set; }
    public string? AccountHolderName { get; set; }
    public Dictionary<string, string> Errors { get; private set; } = typeof(DetailValues).GetProperties().ToDictionary(x => x.Name, _ => "");
    public bool HasErrors => Errors.Values.Any(x => x.Length != 0);
    public void SetErrors(Dictionary<string, string[]> errors)
    {
        Errors = Errors.Keys.ToDictionary(key => key, key => errors.TryGetValue(key, out var messages) ? string.Join(" ", messages) : "");
        PropertyChanged?.Invoke(this, new(nameof(Errors)));
    }
    public bool IsDirty => original != JsonSerializer.Serialize(Values());
    public DetailValues Values()
    {
        var values = new DetailValues();
        foreach (var property in typeof(DetailValues).GetProperties()) property.SetValue(values, GetType().GetProperty(property.Name)!.GetValue(this));
        return values;
    }
    public Dictionary<string, string[]> Validate() => DetailValidation.Validate(Kind, Values(), Id == 0 ? null : new() { Phone = storedPhone });
    public DetailWriteRequest Request()
    {
        var data = Values();
        if (Kind == "contacts") data = data with
        {
            Phone = Id == 0
            ? PhoneNumberService.NormalizeForStorage(Phone) : PhoneNumberService.NormalizeForUpdate(Phone, storedPhone)
        };
        return new(Id, data, RowVersion, Id == 0 ? OperationId : null);
    }
    public string Summary() => $"Nazwa: {Name}\nAdres: {Street} {BuildingNo}/{ApartmentNo}, {PostalCode} {City}, {Region} {CountryCode}\nRodzaj: {AddressTypeId}; preferowany: {IsDefault}; aktywny: {IsActive}\nKontakt: {FirstName} {Name} · stanowisko {PositionId} · {Email} · {Phone}\nRachunek: {AccountNumber} · {BankName} · {Bic} · {CurrencyCode ?? "bez waluty"} · {AccountHolderName}\nUwagi: {Notes}";
}
