using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Pytanie o porzucenie niezapisanych zmian (wspólne dla okna) i to, co z karty kontrahenta należy do okna: układ
// tabeli pozycji (ADR-057, widoki tabel okna) i otwarcie podmiotu grupy z listy dzieci. Sama karta —
// ContractorCardViewModel (Stabilizacja 3, §12 krok 10).
public sealed partial class MainViewModel
{
    private Action? discardAction;
    public bool DiscardPrompt => discardAction is not null;
    public bool CanUseForm => !busy && !DiscardPrompt && !IsPersonalUnavailable;
    public bool HasUnsavedChanges => HasPendingTableLayouts || passwordPolicyScreen?.IsDirty == true || users?.HasAdminChanges == true || currencies?.IsDirty == true || ServerCertificate?.IsDirty == true || ExchangeRateAdministration?.IsDirty == true || printTemplates?.IsDirty == true || card?.HasCardChanges == true || HasDocumentChanges;

    public void RequestDiscard(Action action) { discardAction = action; ChangedAll(); }
    public void ConfirmDiscard() { var action = discardAction; discardAction = null; action?.Invoke(); ChangedAll(); }
    public void KeepEditing() { discardAction = null; ChangedAll(); }

    // ADR-060: tabela pozycji karty (adresy, kontakty, rachunki) — układ kolumn, sortowanie i autofiltr z widoków okna.
    public string DetailTableId => TableCatalog.ContractorDetails(card?.DetailKind ?? "bank-accounts").Id;
    public TableViewResponse DetailTable => View(DetailTableId);
    public TableColumn[] DetailColumns => Visible(DetailTable);
    public TableSort[] DetailSort => SortOf(DetailTableId);
    public TableFilter[] DetailFilters => FiltersOf(DetailTableId);

    // ADR-092 §11.9: tabela historii nazwy i historii zmian na karcie.
    public string CardHistoryTableId => card?.HistoryTableId ?? TableCatalog.ContractorNames.Id;
    public TableViewResponse CardHistoryTable => View(CardHistoryTableId);
    public TableColumn[] CardHistoryColumns => Visible(CardHistoryTable);
    public TableSort[] CardHistorySort => SortOf(CardHistoryTableId);
    public TableFilter[] CardHistoryFilters => FiltersOf(CardHistoryTableId);

    public void OpenSelectedChild()
    {
        if (card?.SelectedChild is not { } child || busy) return;
        void Open() { selectedContractor = child; _ = ShowContractor(); }
        if (HasUnsavedChanges) RequestDiscard(Open); else Open();
    }
}
