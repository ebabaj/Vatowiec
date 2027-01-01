using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Zakładki karty, pozycje (adresy, kontakty, rachunki), słowniki karty i grupa (nadrzędny, podmioty grupy).
public sealed partial class ContractorCardViewModel
{
    // Kolejność zakładek karty (SelectedIndex w oknie).
    public const int MainTab = 0, AddressesTab = 1, ContactsTab = 2, BankTab = 3, NameHistoryTab = 4, FinanceTab = 5, VerificationsTab = 6, ChangesTab = 7, NumberRepairTab = 8;
    private int tab;
    private bool previewTabChosen;
    private DetailEditor? detailEditor;
    private DetailResponse? detailConflict;
    private string? warningHash;
    private string warningMessage = "";
    private BankAccountValidationResponse? bankValidation;
    public string BankValidationMessage => bankValidation?.Message ?? "Numer nie został jeszcze sprawdzony. Użyj przycisku „Sprawdź numer” lub zapisz formularz.";
    private int parentOffset;
    private int childOffset;
    private Guid typeOperation = Guid.NewGuid();
    internal int Tab => tab;
    internal bool PreviewTabChosen => previewTabChosen;
    public int SelectedTab
    {
        get => tab;
        set
        {
            if (value == tab || busy) return;
            if (IsContractorReadOnly) previewTabChosen = true;
            void Switch() => _ = EnterTab(value);
            if (finance?.HasFinanceChanges == true || detailEditor?.IsDirty == true || nameHistory?.IsDirty == true || numberRepair?.IsDirty == true || !string.IsNullOrEmpty(NewAddressTypeName)) host.RequestDiscard(Switch);
            else Switch();
        }
    }
    // Przejście na zakładkę karty z wczytaniem jej danych (zadanie kończy się po wczytaniu).
    internal Task EnterTab(int value)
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
        ResetHistory();
        nameHistory = tab == NameHistoryTab && HasSavedContractor && editor is not null
            ? new ContractorNameHistoryViewModel(api, companyId, editor.Id, CanModifyContractor, host.Run, host.Report, RefreshContractorAfterNameChange, () => ArrangeHistory())
            : null;
        numberRepair = tab == NumberRepairTab && CanRepairNumber && editor is not null
            ? new ContractorNumberRepairViewModel(api, companyId, editor.Id, editor.RowVersion!, host, NumberRepaired) : null;
        host.ChangedAll();
        if (!HasSavedContractor) return Task.CompletedTask;
        return tab switch
        {
            NumberRepairTab when numberRepair is not null => numberRepair.Load(),
            AddressesTab or ContactsTab or BankTab => LoadDetails(),
            NameHistoryTab when nameHistory is not null => LoadNames(nameHistory),
            FinanceTab when finance is not null => finance.LoadFinance(),
            VerificationsTab => LoadVerifications(),
            ChangesTab => LoadChanges(),
            _ => Task.CompletedTask
        };
    }
    // ADR-060: „Dodaj adres / kontakt / rachunek” — w podglądzie najpierw przechodzi w edycję (na tej samej zakładce).
    public async Task AddDetail()
    {
        if (CanEditDetails) { NewDetail(); return; }
        if (!IsDetailTab || !CanStartContractorEdit) return;
        await access.StartEdit(true);
        if (CanEditDetails && IsDetailTab) NewDetail();
    }
    // ADR-050: historia nazwy kontrahenta.
    private ContractorNameHistoryViewModel? nameHistory;
    public ContractorNameHistoryViewModel? NameHistory => nameHistory;
    public bool IsNameHistoryTab => tab == NameHistoryTab;

    // ADR-112: naprawa numeru kontrahenta z dokumentami — zakładka widoczna tylko po „Napraw numer…”.
    private ContractorNumberRepairViewModel? numberRepair;
    public ContractorNumberRepairViewModel? NumberRepair => numberRepair;
    public bool IsNumberRepairTab => tab == NumberRepairTab;
    public bool CanRepairNumber => CanEditContractors && editor is { IsNew: false, HasDocuments: true, Id: not 0 };
    private async Task NumberRepaired(ContractorNumberRepairResult result)
    {
        if (editor is not { IsNew: false } current) return;
        numberRepair = null;
        var row = await api.Contractor(companyId, current.Id);
        CheckContractorCompany(row);
        // Niezapisane zmiany danych głównych zostają w formularzu; ich zapis pokaże konflikt wersji.
        if (!current.IsDirty) { editor = new ContractorEditor(row); ObserveIdentifierEdits(); }
        access.Saved(row);
        tab = contractorReadOnly ? AddressesTab : MainTab;
        host.ChangedAll();
        host.Report($"Poprawiono numer kontrahenta. Dokumenty z nowym numerem: {result.Changed}, z dawnym: {result.Kept}, poprawione wpisy księgi: {result.LedgerEntries}."
            + (current.IsDirty ? " Dane główne mają niezapisane zmiany — przy ich zapisie program pokaże konflikt wersji." : ""));
        if (IsDetailTab) await LoadDetailRows();
    }

    // ADR-031: zakładka „Finanse” — model powstaje przy wejściu na nią i znika przy zmianie zakładki (§12 krok 9).
    private ContractorFinanceViewModel? finance;
    public ContractorFinanceViewModel? Finance => finance;
    public bool IsFinanceTab => tab == FinanceTab;
    private void OpenFinanceTab() =>
        finance = tab == FinanceTab
            ? new ContractorFinanceViewModel(api, companyId, host, () => IsFinanceTab, () => CanEditDetails,
                () => editor is { IsNew: false } saved ? saved.Id : null)
            : null;

    // Po zapisie wpisu historii zmienia się nazwa „na dziś” i wersja kontrahenta. Formularz danych
    // głównych bez zmian odświeżamy; z niezapisanymi zmianami zostawiamy — zapis pokaże konflikt.
    private async Task RefreshContractorAfterNameChange()
    {
        if (editor is not { IsNew: false } current) return;
        if (current.IsDirty)
        {
            host.Report("Zapisano historię nazwy. Dane główne mają niezapisane zmiany — przy ich zapisie program pokaże konflikt wersji.");
            return;
        }
        var row = await api.Contractor(companyId, current.Id);
        CheckContractorCompany(row);
        editor = new ContractorEditor(row);
        ObserveIdentifierEdits();
    }
    public bool IsMainTab => tab == MainTab;
    public bool IsAddressesTab => tab == AddressesTab;
    public bool IsContactsTab => tab == ContactsTab;
    public bool IsBankTab => tab == BankTab;
    public bool IsPostalDetail => tab is AddressesTab or ContactsTab;
    public int DetailNameMaxLength => tab == ContactsTab ? 256 : 100;
    public string DetailKind => tab switch { AddressesTab => "addresses", ContactsTab => "contacts", _ => "bank-accounts" };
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
    public bool CanAcceptWarnings => access.HasPermission("AcceptWarnings");
    public AddressTypeResponse[] AddressTypes { get; private set; } = [];
    // ADR-067: słownik stanowisk kontaktu (pusty wybór = bez stanowiska).
    public ContractorDictionaryItemResponse[] ContactPositions { get => memory.ContactPositions; private set => memory.ContactPositions = value; }
    // ItemsSource i SelectedItem muszą wskazywać tę samą, stałą tablicę (jak w zakładce Finanse). Lista tworzona przy
    // każdym odczycie podmieniała ComboBox źródło w trakcie wyboru; ComboBox odpisywał wtedy poprzednie „(brak)”
    // i stanowiska (np. „Dla JPK”) nie dało się wybrać (uwaga właściciela 2026-12-13).
    private readonly StableChoices positionChoices = new();
    public ContractorDictionaryItemResponse[] ContactPositionChoices => positionChoices.For(ContactPositions, detailEditor?.PositionId);
    public ContractorDictionaryItemResponse? SelectedContactPosition
    {
        get => ContactPositionChoices.FirstOrDefault(x => x.Id == (detailEditor?.PositionId ?? 0));
        // Bez zmiany wartości nic nie odświeżamy — inaczej pętla ChangedAll ↔ ComboBox przy starcie.
        set
        {
            if (detailEditor is null || value is null || value.Id == (detailEditor.PositionId ?? 0)) return;
            detailEditor.PositionId = value.Id == 0 ? null : value.Id;
            host.ChangedAll();
        }
    }
    public string NewContactPositionName { get => memory.NewContactPositionName; set => memory.NewContactPositionName = value; }
    // ADR-067: słownik form działalności (karta kontrahenta).
    public ContractorDictionaryItemResponse[] LegalForms { get => memory.LegalForms; private set => memory.LegalForms = value; }
    private readonly StableChoices legalFormChoices = new();
    public ContractorDictionaryItemResponse[] LegalFormChoices => legalFormChoices.For(LegalForms, editor?.LegalFormId);
    public ContractorDictionaryItemResponse? SelectedLegalForm
    {
        get => LegalFormChoices.FirstOrDefault(x => x.Id == (editor?.LegalFormId ?? 0));
        // Jak przy stanowisku kontaktu: bez zmiany wartości nic nie odświeżamy (inaczej pętla ChangedAll ↔ ComboBox).
        set
        {
            if (editor is null || value is null || value.Id == (editor.LegalFormId ?? 0)) return;
            editor.LegalFormId = value.Id == 0 ? null : value.Id;
            host.ChangedAll();
        }
    }
    public string NewLegalFormName { get => memory.NewLegalFormName; set => memory.NewLegalFormName = value; }
    public AddressTypeResponse? SelectedAddressType
    {
        get => AddressTypes.SingleOrDefault(x => x.Id == detailEditor?.AddressTypeId);
        set { if (detailEditor is not null && value is not null) detailEditor.AddressTypeId = value.Id; host.ChangedAll(); }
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

    // ADR-060: wszystkie pozycje kontrahenta na wspólnej tabeli (ContractorCardViewModel.DetailTable.cs).
    public Task LoadDetails() => host.Run(LoadDetailRows);
    private async Task LoadFormContext()
    {
        ResetDetails();
        if (editor is null) return;
        AddressTypes = await api.AddressTypes(companyId);
        ContactPositions = await api.ContractorDictionary(companyId, ContractorDictionaries.ContactPositions);
        LegalForms = await api.ContractorDictionary(companyId, ContractorDictionaries.LegalForms);
        registryEnvironment = await api.RegistryEnvironments(companyId);
        if (editor.ParentId.HasValue)
        {
            var parent = await api.Contractor(companyId, editor.ParentId.Value);
            CheckContractorCompany(parent);
            ParentLabel = parent.ToString();
        }
        await LoadChildPage(0);
        await LoadPreviewExtras();
        await LoadOwn();
        // ADR-062: podgląd zaczyna od zakładki Adresy (dane główne są w podsumowaniu nad zakładkami), MF — na dziś.
        previewTabChosen = false;
        if (contractorReadOnly && editor is { IsNew: false }) { VerificationDate = DateTimeOffset.Now.Date; tab = PreviewFirstTab; await LoadDetailRows(); }
    }
    public Task SearchParents() => host.Run(() => LoadParents(0));
    public Task NextParents() => host.Run(() => LoadParents(parentOffset + 50));
    public Task PreviousParents() => host.Run(() => LoadParents(Math.Max(0, parentOffset - 50)));
    private async Task LoadParents(int offset)
    {
        if (editor is null) return;
        var rows = await api.ParentCandidates(companyId, ParentSearch.Trim(), editor.Id, offset);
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
        host.ChangedAll();
    }
    public void ClearParent()
    {
        if (busy || !CanModifyContractor || editor is null) return;
        editor.ParentId = null;
        ParentLabel = "Brak powiązania nadrzędnego";
        host.ChangedAll();
    }
    public Task NextChildren() => host.Run(() => LoadChildPage(childOffset + 50));
    public Task PreviousChildren() => host.Run(() => LoadChildPage(Math.Max(0, childOffset - 50)));
    private async Task LoadChildPage(int offset)
    {
        if (editor is not { IsNew: false }) return;
        var rows = await api.Children(companyId, editor.Id, offset);
        foreach (var row in rows) CheckContractorCompany(row);
        ChildContractors = rows.Take(50).ToArray();
        HasNextChildren = rows.Length > 50;
        childOffset = offset;
    }
    public void NewDetail()
    {
        if (busy || !CanEditDetails) return;
        void Open() { ClearDetailDraft(); SetDetailEditor(new DetailEditor(DetailKind)); host.ChangedAll(); }
        if (detailEditor?.IsDirty == true) host.RequestDiscard(Open); else Open();
    }
    public Task EditDetail() => host.Run(async () =>
    {
        if (editor is null || SelectedDetail is null) return;
        if (detailEditor?.IsDirty == true) { host.RequestDiscard(() => { ClearDetailDraft(); _ = EditDetail(); }); return; }
        var row = await api.Detail(companyId, editor.Id, DetailKind, SelectedDetail.Id);
        CheckDetail(row);
        ClearDetailDraft();
        SetDetailEditor(new DetailEditor(row));
        bankValidation = row.BankValidation;
    });
    public Task ValidateBankAccount() => host.Run(async () =>
    {
        if (editor is null || detailEditor is null || !IsBankTab) return;
        var draft = detailEditor;
        var number = draft.AccountNumber ?? "";
        if (string.IsNullOrWhiteSpace(number)) { host.Report("Wpisz numer rachunku."); return; }
        var result = await api.ValidateBankAccount(companyId, editor.Id, number);
        if (!ReferenceEquals(draft, detailEditor) || draft.AccountNumber != number) return;
        draft.AccountNumber = result.NormalizedNumber;
        bankValidation = result;
        PrepareBankProposals(result);
    });
    public Task SaveDetail(bool acceptWarning = false) => host.Run(() => SaveDetailCore(acceptWarning));
    private async Task SaveDetailCore(bool acceptWarning)
    {
        if (editor is null || detailEditor is null || !CanEditDetails || HasDetailConflict) return;
        detailEditor.SetErrors(detailEditor.Validate());
        if (detailEditor.HasErrors) { host.Report("Popraw pola zaznaczone w formularzu."); return; }
        var request = detailEditor.Request() with { AcceptWarning = acceptWarning, WarningHash = acceptWarning ? warningHash : null };
        try
        {
            var saved = await api.SaveDetail(companyId, editor.Id, DetailKind, request, detailEditor.Id == 0);
            CheckDetail(saved);
            ClearDetailDraft();
            SelectedDetail = saved;
            await LoadDetailRows();
            host.Report("Zapisano pozycję i audyt zmian.");
        }
        catch (ApiException ex) when (ex.Code == "bank_warning" && ex.WarningHash is not null)
        { warningHash = ex.WarningHash; warningMessage = ex.Message; bankValidation = ex.BankValidation; }
        catch (ApiException ex) when (ex.Code == "detail_conflict" && ex.DetailCurrent is not null)
        {
            CheckDetail(ex.DetailCurrent);
            if (ex.DetailCurrent.Id != detailEditor.Id) throw new ApiException(502, "Niezgodna pozycja w odpowiedzi konfliktu.");
            detailConflict = ex.DetailCurrent;
            warningHash = null;
            host.Report("Konflikt: niczego nie nadpisano. Porównaj wersje.");
        }
        catch (ApiException ex) when (ex.Code == "validation_failed" && ex.Errors is not null)
        { detailEditor.SetErrors(ex.Errors); host.Report("Popraw zaznaczone pola."); }
    }
    public void CancelBankWarning() { warningHash = null; warningMessage = ""; host.ChangedAll(); }
    public void ResolveDetailConflict(bool keepLocal)
    {
        if (busy || detailConflict is null || detailEditor is null) return;
        if (keepLocal) detailEditor.RowVersion = detailConflict.RowVersion;
        else { SetDetailEditor(new DetailEditor(detailConflict)); bankValidation = detailConflict.BankValidation; }
        detailConflict = null;
        host.Report(keepLocal ? "Sprawdź własne pola i ponownie zapisz, aby zastąpić porównaną wersję." : "Wczytano wersję serwera.");
        host.ChangedAll();
    }
    public void CancelDetail()
    {
        if (busy) return;
        if (detailEditor?.IsDirty == true) host.RequestDiscard(() => { ClearDetailDraft(); host.ChangedAll(); });
        else { ClearDetailDraft(); host.ChangedAll(); }
    }
    public Task AddAddressType() => host.Run(async () =>
    {
        if (!CanEditDetails) return;
        if (string.IsNullOrWhiteSpace(NewAddressTypeName) || NewAddressTypeName.Trim().Length > 100)
            throw new ArgumentException("Wpisz nazwę rodzaju adresu, najwyżej 100 znaków.");
        var added = await api.AddAddressType(companyId, new AddressTypeWriteRequest(typeOperation, NewAddressTypeName.Trim()));
        AddressTypes = await api.AddressTypes(companyId);
        if (detailEditor is not null) detailEditor.AddressTypeId = added.Id;
        NewAddressTypeName = "";
        typeOperation = Guid.NewGuid();
        host.Report("Dodano rodzaj adresu.");
    });
    public Task AddContactPosition() => host.Run(async () =>
    {
        if (!CanEditDetails) return;
        var name = NewContactPositionName.Trim();
        if (name.Length is 0 or > 100) throw new ArgumentException("Wpisz nazwę stanowiska, najwyżej 100 znaków.");
        var added = await api.AddContractorDictionaryItem(companyId, ContractorDictionaries.ContactPositions, new(memory.PositionOperation, name));
        ContactPositions = await api.ContractorDictionary(companyId, ContractorDictionaries.ContactPositions);
        if (detailEditor is not null) detailEditor.PositionId = added.Id;
        NewContactPositionName = "";
        memory.PositionOperation = Guid.NewGuid();
        host.Report("Dodano stanowisko do słownika.");
    });
    public Task AddLegalForm() => host.Run(async () =>
    {
        if (!CanModifyContractor) return;
        var name = NewLegalFormName.Trim();
        if (name.Length is 0 or > 100) throw new ArgumentException("Wpisz nazwę formy działalności, najwyżej 100 znaków.");
        var added = await api.AddContractorDictionaryItem(companyId, ContractorDictionaries.LegalForms, new(memory.LegalFormOperation, name));
        LegalForms = await api.ContractorDictionary(companyId, ContractorDictionaries.LegalForms);
        if (editor is not null) editor.LegalFormId = added.Id;
        NewLegalFormName = "";
        memory.LegalFormOperation = Guid.NewGuid();
        host.Report("Dodano formę działalności do słownika.");
    });
    private void CheckDetail(DetailResponse row)
    {
        if (editor is null || row.CompanyId != companyId || row.ContractorId != editor.Id || row.Kind != DetailKind)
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
        ownerTaxOfficeSearch = "";
        ResetBankLookup();
    }
    // Stan karty po (ponownym) otwarciu kontrahenta — jak dawne ResetDetails w oknie.
    private void ResetDetails()
    {
        finance = null;
        ResetVerifications();
        tab = MainTab;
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
        access.ClearDiscardPrompt();
        parentOffset = childOffset = 0;
        HasNextParents = HasNextChildren = false;
    }
}

// Lista wyboru słownika karty: „(brak)”, pozycje aktywne i wybrana nieaktywna. Ta sama tablica, dopóki nie zmieni się
// słownik ani to, czy wybrana pozycja jest nieaktywna — ComboBox nie dostaje nowego źródła przy każdym odświeżeniu.
internal sealed class StableChoices
{
    private ContractorDictionaryItemResponse[]? source;
    private int? inactiveId;
    private ContractorDictionaryItemResponse[] choices = [ContractorDictionaryItemResponse.None];

    public ContractorDictionaryItemResponse[] For(ContractorDictionaryItemResponse[] items, int? selectedId)
    {
        var inactive = items.Any(x => !x.IsActive && x.Id == selectedId) ? selectedId : null;
        if (ReferenceEquals(items, source) && inactive == inactiveId) return choices;
        source = items;
        inactiveId = inactive;
        choices = [ContractorDictionaryItemResponse.None, .. items.Where(x => x.IsActive || x.Id == inactive)];
        return choices;
    }
}
