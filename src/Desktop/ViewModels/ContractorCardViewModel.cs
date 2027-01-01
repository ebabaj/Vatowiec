using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Okno: prawa, infrastruktura tabeli pozycji (ADR-057) i działania należące do kartoteki (przejście z podglądu do
// edycji, zapamiętanie zapisanego kontrahenta na liście, odświeżenie panelu operacji, koniec sesji po 401).
public sealed record ContractorCardAccess(
    Func<bool> CanEditContractors,
    Func<string, bool> HasPermission,
    TableAccess DetailTable,
    TableAccess HistoryTable,
    Func<string, Task> EnsureTableView,
    Func<bool, Task> StartEdit,
    Action<ContractorResponse> Saved,
    Action OwnSaved,
    Action OperationsChanged,
    Action ResetSession,
    Action ClearDiscardPrompt);

// Wartości, które okno pamiętało między kolejnymi kartami w tej samej firmie przed wydzieleniem (Stabilizacja 3,
// §12 krok 10) — zachowane bez zmian: data stanu wykazu MF, wpisane i niezapisane nazwy nowej formy i stanowiska,
// klucze idempotencji ich dodania i ostatnio wczytane słowniki form działalności i stanowisk (formularz nowego
// kontrahenta ich nie wczytuje). Zmiana firmy zaczyna od nowa.
public sealed class ContractorCardMemory
{
    public DateTimeOffset? VerificationDate { get; set; } = DateTimeOffset.Now.Date;
    public string NewLegalFormName { get; set; } = "";
    public string NewContactPositionName { get; set; } = "";
    public Guid PositionOperation { get; set; } = Guid.NewGuid();
    public Guid LegalFormOperation { get; set; } = Guid.NewGuid();
    public ContractorDictionaryItemResponse[] LegalForms { get; set; } = [];
    public ContractorDictionaryItemResponse[] ContactPositions { get; set; } = [];
    // ADR-084: słownik urzędów skarbowych (kontakt „Właściciel”) — wczytany przy pierwszej zakładce Kontakty.
    public TaxOfficeResponse[] TaxOffices { get; set; } = [];
}

// ADR-018–ADR-062: karta kontrahenta — szkic danych głównych z kontrolą numerów i konfliktem wersji, zakładki pozycji
// (adresy, kontakty, rachunki na wspólnej tabeli), weryfikacje w rejestrach, finanse (ContractorFinanceViewModel)
// i historia nazwy (ContractorNameHistoryViewModel), podgląd i propozycje banku. Stabilizacja 3 (§12 krok 10):
// wydzielona z MainViewModel. Model żyje od otwarcia karty do jej zamknięcia (także przejście z podglądu do edycji
// i otwarcie podmiotu grupy dzieją się w tym samym modelu, jak dotąd w oknie). Lista kontrahentów, otwieranie
// i zamykanie karty, karta z dokumentu i „Nowy” od NIP zostają w MainViewModel.
public sealed partial class ContractorCardViewModel : INotifyPropertyChanged
{
    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly ScreenHost host;
    private readonly ContractorCardMemory memory;
    private readonly ContractorCardAccess access;

    public ContractorCardViewModel(IVatowiecApiClient api, Guid companyId, ScreenHost host, ContractorCardMemory memory,
        ContractorCardAccess access, bool fromDocument = false, bool codeRequired = false)
    {
        this.api = api; this.companyId = companyId; this.host = host; this.memory = memory; this.access = access;
        FromDocument = fromDocument; this.codeRequired = codeRequired;
        own = new(api, companyId, OwnFieldPlaces.Contractor);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private ContractorEditor? editor;
    private ContractorResponse? conflictCurrent;
    private string conflictParentLabel = "Brak powiązania nadrzędnego";
    private bool contractorReadOnly;
    private bool busy => host.IsBusy();

    // ADR-061: karta otwarta z dokumentu; „Zapisz w kartotece…” wymaga kodu.
    internal bool FromDocument { get; }
    private bool codeRequired;
    public bool IsCardFromDocument => FromDocument;
    public bool IsCodeRequired => codeRequired && !IsContractorReadOnly;
    public string CodeRequiredNotice =>
        "Kontrahent z dokumentu nie jest jeszcze w kartotece. Wpisz kod (nazwę skróconą) — bez kodu nie da się go zapisać w kartotece. " +
        "Po zapisie Esc wraca do dokumentu.";

    public bool IsContractorReadOnly => contractorReadOnly;
    private bool CanEditContractors => access.CanEditContractors();
    public bool CanManagePesel => access.HasPermission("ManageContractorPesel");
    public bool CanModifyContractor => CanEditContractors && !contractorReadOnly;
    // ADR-062: NIP, IDWew i (poza Polską) numer VAT UE kontrahenta z dokumentami są jego tożsamością — bez zmiany.
    private bool IdentityLocked(string field) => editor is { IsNew: false, HasDocuments: true } e && ContractorIdentity.IsIdentityField(field, e.CountryCode);
    public bool CanModifyTaxId => CanModifyContractor && !IdentityLocked("TaxId");
    public bool CanModifyVatEuId => CanModifyContractor && !IdentityLocked("VatEuId");
    public bool CanModifyKsefIdWew => CanModifyContractor && !IdentityLocked("KsefIdWew");
    public string IdentityLockNotice => CanModifyContractor && editor is { IsNew: false, HasDocuments: true } e
        ? ContractorIdentity.LockedMessage(new[] { "TaxId", "VatEuId", "KsefIdWew" }.Where(f => ContractorIdentity.IsIdentityField(f, e.CountryCode)))
        : "";
    public bool CanStartContractorEdit => IsContractorReadOnly && CanEditContractors;
    public bool CanSaveContractor => IsMainTab && !HasConflict && CanModifyContractor;
    public bool HasConflict => conflictCurrent is not null;
    public ContractorEditor? Editor => editor;
    public string EditorTitle => editor?.IsNew == true ? "Nowy kontrahent" : IsContractorReadOnly ? "Podgląd kontrahenta" : "Edycja kontrahenta";
    public string ServerVersionSummary => conflictCurrent is null ? "" : Summary(conflictCurrent, conflictParentLabel);
    public string LocalVersionSummary => editor is null ? "" : $"Kod: {editor.Code}\nNazwa: {editor.Name}\nTaxId: {editor.TaxId}\nVatEuId: {editor.VatEuId}\nKsefIdWew: {editor.KsefIdWew}\nREGON: {editor.Regon}\nKRS: {editor.Krs}\nBDO: {editor.Bdo}\nPESEL: dane chronione — porównaj w formularzu po wczytaniu wersji\nNadrzędny: {ParentLabel}\nKraj: {editor.CountryCode}\nStatus: {(editor.IsActive ? "Aktywny" : "Nieaktywny")}";

    // Nowy kontrahent wpisywany ręcznie (MainViewModel: „Bez NIP” albo numer z ostrzeżeniem).
    internal void OpenNew(Action<ContractorEditor>? fill)
    {
        contractorReadOnly = false;
        editor = new ContractorEditor();
        fill?.Invoke(editor);
        ObserveIdentifierEdits();
        conflictCurrent = null;
    }

    // Otwarcie (albo ponowne — przejście z podglądu do edycji) zapisanego kontrahenta wczytanego przez okno.
    internal async Task Open(ContractorResponse row, bool readOnly)
    {
        CheckContractorCompany(row);
        contractorReadOnly = readOnly;
        editor = new ContractorEditor(row);
        ObserveIdentifierEdits();
        conflictCurrent = null;
        await LoadFormContext();
    }

    public Task SaveContractor() => SaveContractorWithWarning(false);
    public Task AcceptIdentifierWarning() => SaveContractorWithWarning(true);
    private Task SaveContractorWithWarning(bool accept) => host.Run(async () =>
    {
        if (!CanSaveContractor || editor is null) return;
        if (MissingRequiredCode()) return;
        var ownChanges = OwnValueInput.Changes(OwnInputs);
        // Same pola własne nie wymagają ponownej kontroli numerów ani nowej wersji kontrahenta.
        if (ownChanges.Length > 0 && editor is { IsNew: false, IsDirty: false } && !registryAddressDraft)
        {
            await SaveOwn(editor.Id, ownChanges);
            access.OwnSaved();
            host.Report("Zapisano pola własne kontrahenta.");
            return;
        }
        var value = editor.Request();
        var errors = ContractorValidation.Validate(value);
        editor.SetErrors(errors);
        if (errors.Count != 0) throw new ArgumentException(string.Join(Environment.NewLine, errors.Values.SelectMany(x => x)));
        try
        {
            var previousHash = identifierPreview?.WarningHash;
            identifierPreview = await api.ValidateIdentifiers(companyId, value);
            var changed = ApplyIdentifierPreview(identifierPreview);
            if (identifierPreview.NeedsWarning && (!accept || previousHash != identifierPreview.WarningHash))
            {
                host.Report("Sprawdź ostrzeżenia przy identyfikatorach. Świadomy zapis wymaga osobnego potwierdzenia.");
                return;
            }
            if (changed && !accept) { host.Report("Pokazano znormalizowane identyfikatory. Sprawdź postać i ponownie wybierz Zapisz."); return; }
            value = editor.Request() with { AcceptWarning = accept, WarningHash = accept ? previousHash : null };
            var wasNew = editor.IsNew;
            var saved = await api.SaveContractor(companyId, value, wasNew);
            CheckContractorCompany(saved);
            // ADR-059: karta zostaje otwarta z zapisanymi danymi (można dalej sprawdzać, dodawać adresy); Esc zamyka.
            editor = new ContractorEditor(saved);
            ObserveIdentifierEdits();
            conflictCurrent = null;
            access.Saved(saved);
            await SaveOwn(saved.Id, ownChanges);
            if (wasNew) await LoadFormContext();
            var done = string.IsNullOrEmpty(saved.Code) ? "Zapisano kontrahenta bez kodu — jest w bazie, ale nie w kartotece. Nadaj kod, aby był w kartotece." : "Zapisano kontrahenta i historię zmiany.";
            if (FromDocument && !string.IsNullOrEmpty(saved.Code)) { codeRequired = false; done = $"Zapisano kontrahenta w kartotece z kodem {saved.Code}. Esc wraca do dokumentu."; }
            host.Report(done);
            if (registryAddressDraft && detailEditor is { Kind: "addresses" })
            {
                tab = AddressesTab; await SaveDetailCore(false);
                if (detailEditor is null) { tab = MainTab; host.Report(done + " Zapisano też adres z rejestru."); }
            }
        }
        catch (ApiException ex) when (ex.Code == "contractor_conflict" && ex.Current is not null)
        {
            CheckContractorCompany(ex.Current);
            if (ex.Current.Id != value.Id) throw new ApiException(502, "Niezgodny identyfikator odpowiedzi API.");
            conflictCurrent = ex.Current;
            conflictParentLabel = "Brak powiązania nadrzędnego";
            if (ex.Current.ParentId.HasValue)
            {
                var parent = await api.Contractor(companyId, ex.Current.ParentId.Value);
                CheckContractorCompany(parent);
                conflictParentLabel = parent.ToString();
            }
            host.Report("Konflikt: niczego nie nadpisano. Porównaj wersje poniżej.");
        }
        catch (ApiException ex) when (ex.Code is "hierarchy_cycle" or "invalid_parent")
        {
            editor?.SetErrors(new() { ["ParentId"] = [ex.Message] });
            host.Report(ex.Message);
        }
        catch (ApiException ex) when (ex.Code is "validation_failed" or ContractorIdentity.LockedCode && ex.Errors is not null)
        {
            editor?.SetErrors(ex.Errors);
            host.Report(ex.Message);
        }
        catch (ApiException ex) when (ex.Code == "identifiers_warning" && editor is not null)
        {
            identifierPreview = await api.ValidateIdentifiers(companyId, editor.Request());
            ApplyIdentifierPreview(identifierPreview);
            host.Report("Ostrzeżenia lub duplikaty zmieniły się. Przejrzyj je przed potwierdzeniem.");
        }
    });

    // Zapis karty otwartej „Zapisz w kartotece…” wymaga kodu — inaczej kontrahent nie trafi do kartoteki.
    private bool MissingRequiredCode()
    {
        if (!codeRequired || editor is null || !string.IsNullOrWhiteSpace(editor.Code)) return false;
        editor.SetErrors(new() { ["Code"] = ["Kod jest niezbędny, żeby zapisać kontrahenta w kartotece."] });
        host.Report("Wpisz kod — bez niego kontrahent nie zostanie zapisany w kartotece.");
        return true;
    }

    public void ResolveConflict(bool keepLocal)
    {
        if (busy || editor is null || conflictCurrent is null) return;
        if (keepLocal) editor.RowVersion = conflictCurrent.RowVersion;
        else { editor = new ContractorEditor(conflictCurrent); ObserveIdentifierEdits(); ParentLabel = conflictParentLabel; }
        conflictCurrent = null;
        host.Report(keepLocal ? "Zachowano Twoje pola. Sprawdź je i ponownie kliknij Zapisz, aby zastąpić porównaną wersję."
            : "Wczytano wersję z serwera. Twoje poprzednie zmiany zostały odrzucone.");
        host.ChangedAll();
    }

    // Niezapisane zmiany karty (bez układów tabel i innych ekranów okna).
    public bool HasCardChanges => editor?.IsDirty == true || detailEditor?.IsDirty == true || nameHistory?.IsDirty == true || numberRepair?.IsDirty == true || OwnInputs.Any(x => x.IsChanged) ||
        finance?.HasFinanceChanges == true || !string.IsNullOrEmpty(NewAddressTypeName);

    private void CheckContractorCompany(ContractorResponse row)
    {
        if (row.CompanyId != companyId)
            throw new ApiException(502, "API zwróciło dane innej firmy. Odmowa wyświetlenia danych.");
    }
    private static string Summary(ContractorResponse row, string parentLabel) => $"Kod: {row.Code}\nNazwa: {row.Name}\nTaxId: {row.TaxId}\nVatEuId: {row.VatEuId}\nKsefIdWew: {row.KsefIdWew}\nREGON: {row.Regon}\nKRS: {row.Krs}\nBDO: {row.Bdo}\nPESEL: dane chronione — porównaj w formularzu po wczytaniu wersji\nNadrzędny: {parentLabel}\nKraj: {row.CountryCode}\nStatus: {row.ActivityLabel}";

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    internal void Refresh() { Changed(string.Empty); finance?.Refresh(); }
}
