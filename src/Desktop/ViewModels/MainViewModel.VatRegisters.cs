using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-069 §8: nawigacja do ekranu DOKUMENTY → Rejestry VAT (logika w VatRegistersViewModel). Tabela ekranu zależy
// od strony (sprzedaż / zakup mają różne pola K) — VatEntryTableId wskazuje bieżącą.
public sealed partial class MainViewModel
{
    private VatRegistersViewModel? vatRegisters;
    public VatRegistersViewModel? VatRegisters => vatRegisters;
    public bool IsVatRegistersScreen => IsWorkspace && vatRegisters != null;
    public string VatEntryTableId => vatRegisters?.TableId ?? VatEntryTable.SaleTableId;
    public TableViewResponse VatEntryTableView => View(VatEntryTableId);
    public TableColumn[] VatEntryColumns => Visible(VatEntryTableView);
    public TableSort[] VatEntrySort => SortOf(VatEntryTableId);
    public TableFilter[] VatEntryFilters => FiltersOf(VatEntryTableId);
    public TableViewResponse VatPendingTable => View(VatRegistersViewModel.PendingTableId);
    public TableColumn[] VatPendingColumns => Visible(VatPendingTable);
    public TableSort[] VatPendingSort => SortOf(VatRegistersViewModel.PendingTableId);
    public TableFilter[] VatPendingFilters => FiltersOf(VatRegistersViewModel.PendingTableId);
    public TableViewResponse VatBadDebtTable => View(VatRegistersViewModel.BadDebtTableId);
    public TableColumn[] VatBadDebtColumns => Visible(VatBadDebtTable);
    public TableSort[] VatBadDebtSort => SortOf(VatRegistersViewModel.BadDebtTableId);
    public TableFilter[] VatBadDebtFilters => FiltersOf(VatRegistersViewModel.BadDebtTableId);
    private static bool IsVatEntryTable(string tableId) => tableId is VatEntryTable.SaleTableId or VatEntryTable.PurchaseTableId;

    public Task OpenVatRegisters()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenVatRegisters(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        vatRegisters = new VatRegistersViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, VatRegisterPreference(), SaveVatRegisterChoice,
            SortOf, FiltersOf, refuseChange: RefuseBusyChange);
        vatRegisters.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(VatRegistersViewModel.TableId) or "")
                foreach (var name in new[] { nameof(VatEntryTableId), nameof(VatEntryTableView), nameof(VatEntryColumns), nameof(VatEntrySort), nameof(VatEntryFilters) })
                    Changed(name);
        };
        ChangedAll();
        return LoadVatRegisters();
    }

    private async Task LoadVatRegisters()
    {
        foreach (var id in new[] { VatEntryTable.SaleTableId, VatEntryTable.PurchaseTableId, VatRegistersViewModel.PendingTableId,
                     VatRegistersViewModel.BadDebtTableId }) await ReadTableView(id);
        ChangedAll();
        if (vatRegisters != null) await vatRegisters.Load();
    }

    // „Pokaż dokument” z wiersza ewidencji — formularz dokumentu na ekranie DOKUMENTY.
    // Stabilizacja 2 (przegląd §3.1 A18): odmowa (trwa operacja, niezapisane zmiany, brak prawa) — z komunikatem albo
    // pytaniem o porzucenie zmian, po którym dokument otwiera się jak zwykle; nie znika bez śladu.
    public async Task OpenDocumentFromVatRegisters(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromVatRegisters(documentId); }); return; }
        await OpenDocuments();
        if (documents != null) await documents.OpenId(documentId);
        else Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie.");
    }

    private string? VatRegisterPreference() => signedInLoginTarget is { } target ? loginPreferences.Find(target)?.VatRegisterChoice : null;

    private void SaveVatRegisterChoice(string choice)
    {
        if (signedInLoginTarget is not { } target || session == null || choice.Length > 128) return;
        try { SaveLoginProfile(ProfileFor(target) with { VatRegisterChoice = choice }); }
        catch (LocalLoginStorageException) { /* Wybór działa do końca sesji okna. */ }
    }
}
