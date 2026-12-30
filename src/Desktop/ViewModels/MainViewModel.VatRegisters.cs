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

    public Task OpenVatRegisters() => OpenVatRegisters(null);
    // side — cała sprzedaż albo cały zakup zamiast zapamiętanego wyboru rejestru (przejście z listy dokumentów). onlyJpk — tylko wiersze do JPK_V7
    // (przejście z zestawienia rocznego, które sumuje te same wiersze).
    private Task OpenVatRegisters(string? side, bool onlyJpk = false)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenVatRegisters(side, onlyJpk); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        vatRegisters = new VatRegistersViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, side ?? VatRegisterPreference(), SaveVatRegisterChoice,
            SortOf, FiltersOf, refuseChange: RefuseBusyChange)
        { Own = OwnColumnsOf, Abandoned = ListAbandoned(), StartsOnlyJpk = onlyJpk, Linked = NewLinkedDocument(nameof(VatRegisterOperations)), Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false) };
        vatRegisters.Linked!.ListChanged = vatRegisters.DocumentChanged;
        vatRegisters.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(VatRegistersViewModel.TableId) or "")
                foreach (var name in new[] { nameof(VatEntryTableId), nameof(VatEntryTableView), nameof(VatEntryColumns), nameof(VatEntrySort), nameof(VatEntryFilters) })
                    Changed(name);
        };
        SharePeriod(vatRegisters.Period);
        var opened = vatRegisters;
        WatchScreen(opened, () => vatRegisters == opened, nameof(VatRegisterOperations));
        ChangedAll();
        return LoadVatRegisters();
    }

    // ADR-079 §10: operacje Rejestrów VAT w kolumnie po prawej — zależnie od widoku (ewidencja, dokumenty do ujęcia,
    // złe długi); „Odśwież” i „Zamknij” zawsze na końcu.
    public WorkspaceOperation[] VatRegisterOperations => vatRegisters is not { } v ? [] : [
        .. v.ShowPending ? new[] {
            DocumentOperation("Do ewidencji (zaznaczone)", "VatPendingRegister", () => Fire(v.RegisterSelected), () => v.CanRegisterSelected,
                hint: "Zapisuje propozycję programu (rejestr z rodzaju dokumentu, podpowiedziany miesiąc). Pomija tylko dokumenty, przy których program potrzebuje Twojej decyzji (np. brak rejestru, kursu albo mapy pól) — powód widać w kolumnie „Stan”."),
            DocumentOperation("Rozpatrzono w całości (zaznaczone)", "VatPendingReview", () => Fire(v.ReviewSelected), () => v.CanRegisterSelected,
                hint: "Dla dokumentów, które są już w ewidencji (np. z importu JPK) albo świadomie nie trafiają do ewidencji: zdejmuje je z listy „do ujęcia”. Niczego nie dopisuje do ewidencji."),
            DocumentOperation("Zaznacz wszystkie", "VatPendingSelectAll", () => v.SelectAllPending(true), () => v.CanEdit, gap: true),
            DocumentOperation("Odznacz", "VatPendingSelectNone", () => v.SelectAllPending(false), () => v.CanEdit),
            DocumentOperation("Pokaż dokument", "VatPendingOpenDocument", () => OpenVatRegisterDocument(v), () => v.CanOpenDocument, gap: true) }
        : v.ShowBadDebts ? new[] {
            DocumentOperation(v.BadDebtActionText, "VatBadDebtApply", () => Fire(v.ApplyBadDebts), () => v.CanApplyBadDebts,
                hint: "Dla każdej zaznaczonej faktury zapisuje korektę całej kwoty w miesiącu 90. dnia (sprzedaż: pola stawek na minus, zakup: K_46). Część kwoty albo inny miesiąc — w zakładce „Rejestr VAT” dokumentu."),
            DocumentOperation("Zaznacz wszystkie", "VatBadDebtSelectAll", () => v.SelectAllBadDebts(true), () => v.CanEdit, gap: true),
            DocumentOperation("Odznacz", "VatBadDebtSelectNone", () => v.SelectAllBadDebts(false), () => v.CanEdit),
            DocumentOperation("Pokaż dokument", "VatBadDebtOpenDocument", () => OpenVatRegisterDocument(v), () => v.CanOpenDocument, gap: true) }
        : new[] {
            DocumentOperation("Pokaż dokument (Ctrl+O)", "VatRegisterOpenDocument", () => OpenVatRegisterDocument(v), () => v.CanOpenDocument),
            DocumentOperation("Wycofaj z ewidencji", "VatRegisterWithdraw", () => Fire(v.Withdraw), () => v.CanWithdraw,
                hint: v.CanEdit ? "Usuwa wskazany wiersz z ewidencji (dokument zostaje). Miesiąc, kwoty i uwagi wiersza poprawia się w komórce (F2)." : null),
            DocumentOperation("Drukuj ewidencję VAT (HTML)", "VatRecordsPrint", () => Fire(() => PrintVatRecords(v)), () => FileOpener != null, gap: true,
                hint: "Cała ewidencja VAT wybranych miesięcy: sprzedaż i zakup ze wszystkich rejestrów w kolejności pliku JPK (bez filtrów tabeli) i podsumowanie pól deklaracji JPK_V7 w pełnych złotych. Plik w Dokumenty\\[Firma]\\Raporty\\Rejestry VAT. Wygląd wydruku ustawia administrator instalacji: Ustawienia instalacji → Wydruki."),
            DocumentOperation("Drukuj rejestr (HTML)", "VatRegisterPrint", () => Fire(() => PrintVatRegister(v)), () => FileOpener != null,
                hint: "Ewidencja z ekranu — rejestr, miesiące, „tylko do JPK”, filtry i kolejność tabeli — z sumą strony, przeniesieniem i podsumowaniem miesięcy. Plik w Dokumenty\\[Firma]\\Raporty\\Rejestry VAT. Wygląd wydruku ustawia administrator instalacji: Ustawienia instalacji → Wydruki."),
            SheetOperation("VatRegisterSheet", v.TableId, () => VatEntryColumns, () => v.Rows) },
        .. UndoOperation(v.Linked, "VatRegisterUndoDocument"),
        DocumentOperation("Odśwież", "VatRegisterShow", () => Fire(v.Show), () => true, gap: true),
        CloseOperation("VatRegisterClose", CloseDocumentArea)
    ];

    // ADR-083 §3.3: wydruk ewidencji według szablonu instalacji „Rejestr VAT” z kryteriami ekranu.
    private Task PrintVatRegister(VatRegistersViewModel screen) => Run(async () =>
    {
        if (FileOpener is not { } open || selectedCompany is not { } company || api is null) return;
        var request = screen.Request();
        var html = await api.VatRegisterPrint(company.CompanyId, request);
        var (from, to) = (request.Period.From, request.Period.To);
        var side = request.Register == VatRegisterSides.Purchase ? "zakup" : "sprzedaz";
        var register = request.VatRegisterId is null ? "" : "_" + PrintFiles.NamePart(screen.Register.Label);
        var name = $"Rejestr_VAT_{side}{register}_{from / 100}-{from % 100:00}" + (to == from ? "" : $"_{to / 100}-{to % 100:00}") + ".html";
        var path = await PrintFiles.Save(company.Name, PrintFiles.VatRegisterFolder, name, html);
        await open(path);
        Report("Wydruk ewidencji zapisano w " + path + (request.Filters is { Length: > 0 } ? " (z filtrami tabeli)." : "."));
    });

    // ADR-083 §3.4: cała ewidencja VAT miesięcy ekranu według szablonu instalacji „Ewidencja VAT”.
    private Task PrintVatRecords(VatRegistersViewModel screen) => Run(async () =>
    {
        if (FileOpener is not { } open || selectedCompany is not { } company || api is null) return;
        var (from, to) = (screen.Period.Value.From, screen.Period.Value.To);
        var html = await api.VatRecordsPrint(company.CompanyId, from, to);
        var name = $"Ewidencja_VAT_{from / 100}-{from % 100:00}" + (to == from ? "" : $"_{to / 100}-{to % 100:00}") + ".html";
        var path = await PrintFiles.Save(company.Name, PrintFiles.VatRegisterFolder, name, html);
        await open(path);
        Report("Wydruk ewidencji VAT zapisano w " + path + ".");
    });

    private void OpenVatRegisterDocument(VatRegistersViewModel screen)
    {
        if (screen.DocumentToOpen is { } id) Fire(() => OpenDocumentFromVatRegisters(id));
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
    // Uwaga właściciela 2026-12-13: ekran rejestru zostaje w pamięci (rejestr, okres, widok, wskazany wiersz) — zamknięcie
    // dokumentu wraca do niego, nie na listę dokumentów (wzór: karta kontrahenta z dokumentu, ADR-061).
    private VatRegistersViewModel? parkedVatRegisters;
    public bool IsDocumentFromVatRegisters => parkedVatRegisters != null;

    public async Task OpenDocumentFromVatRegisters(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromVatRegisters(documentId); }); return; }
        var register = vatRegisters;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedVatRegisters = register;
        await documents.OpenId(documentId, register?.DocumentList);
        if (documents?.IsEditing != true) ReturnToVatRegisters();
        else ChangedAll();
    }

    // Zamknięcie dokumentu otwartego z rejestru — ten sam ekran rejestru, odświeżony.
    private bool ReturnToVatRegisters()
    {
        if (parkedVatRegisters is not { } register) return false;
        parkedVatRegisters = null;
        documents?.StopCellWrites(); documents = null;
        vatRegisters = register;
        while (returns.Count > 0 && returns[^1].Key == "VatRegisters") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(register.Refresh);
        return true;
    }

    private string? VatRegisterPreference() => signedInLoginTarget is { } target ? loginPreferences.Find(target)?.VatRegisterChoice : null;

    private void SaveVatRegisterChoice(string choice)
    {
        if (signedInLoginTarget is not { } target || session == null || choice.Length > 128) return;
        try { SaveLoginProfile(ProfileFor(target) with { VatRegisterChoice = choice }); }
        catch (LocalLoginStorageException) { /* Wybór działa do końca sesji okna. */ }
    }
}
