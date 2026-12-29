using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §5: nawigacja do ekranu DOKUMENTY → Księga przychodów i rozchodów (logika w KpirViewModel). Prawa jak dokumenty:
// odczyt ViewDocuments, wpis do księgi, zmiany i wycofanie EditDocuments.
public sealed partial class MainViewModel
{
    private KpirViewModel? kpir;
    public KpirViewModel? Kpir => kpir;
    public bool IsKpirScreen => IsWorkspace && kpir != null;
    public TableViewResponse KpirTable => View(KpirViewModel.TableId);
    public TableColumn[] KpirColumns => Visible(KpirTable);
    public TableSort[] KpirSort => SortOf(KpirViewModel.TableId);
    public TableFilter[] KpirFilters => FiltersOf(KpirViewModel.TableId);
    public TableViewResponse KpirPendingTable => View(KpirViewModel.PendingTableId);
    public TableColumn[] KpirPendingColumns => Visible(KpirPendingTable);
    public TableSort[] KpirPendingSort => SortOf(KpirViewModel.PendingTableId);
    public TableFilter[] KpirPendingFilters => FiltersOf(KpirViewModel.PendingTableId);
    // ADR-082 §8: spisy z natury i pozycje otwartego spisu.
    public TableViewResponse KpirInventoryTable => View(KpirViewModel.InventoriesTableId);
    public TableColumn[] KpirInventoryColumns => Visible(KpirInventoryTable);
    public TableSort[] KpirInventorySort => SortOf(KpirViewModel.InventoriesTableId);
    public TableFilter[] KpirInventoryFilters => FiltersOf(KpirViewModel.InventoriesTableId);
    public TableViewResponse KpirInventoryItemTable => View(KpirInventoryEditor.ItemsTableId);
    public TableColumn[] KpirInventoryItemColumns => Visible(KpirInventoryItemTable);
    public TableSort[] KpirInventoryItemSort => SortOf(KpirInventoryEditor.ItemsTableId);
    public TableFilter[] KpirInventoryItemFilters => FiltersOf(KpirInventoryEditor.ItemsTableId);

    public Task OpenKpir()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenKpir(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        kpir = new KpirViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, SortOf, FiltersOf) { Abandoned = ListAbandoned(), Linked = NewLinkedDocument(nameof(KpirOperations)) };
        kpir.Linked!.ListChanged = kpir.DocumentChanged;
        SharePeriod(kpir.Period);
        var opened = kpir;
        WatchScreen(opened, () => kpir == opened, nameof(KpirOperations));
        ChangedAll();
        return LoadKpir();
    }

    private async Task LoadKpir()
    {
        await ReadTableView(KpirViewModel.TableId);
        await ReadTableView(KpirViewModel.PendingTableId);
        await ReadTableView(KpirViewModel.InventoriesTableId);
        await ReadTableView(KpirInventoryEditor.ItemsTableId);
        ChangedAll();
        if (kpir != null) await kpir.Load();
    }

    // ADR-079 §10: operacje w kolumnie po prawej — zależnie od widoku; „Odśwież” i „Zamknij” zawsze na końcu.
    public WorkspaceOperation[] KpirOperations => kpir is not { } k ? [] : k.Inventory is { } inventory && k.IsInventoryView ? InventoryOperations(k, inventory) : [
        .. k.ShowInventories ? new[] {
            DocumentOperation("Nowy spis z natury", "KpirInventoryNew", () => Fire(k.NewInventory), () => k.CanEdit,
                hint: "Spis z natury (remanent) — m.in. na 1 stycznia, na koniec roku podatkowego, na dzień rozpoczęcia i likwidacji działalności, utraty prawa do ryczałtu, zmiany wspólnika."),
            DocumentOperation("Otwórz spis (Ctrl+O)", "KpirInventoryOpen", () => Fire(k.OpenInventory), () => k.CanOpenInventory),
            DocumentOperation(k.DeleteArmed ? "Potwierdź usunięcie spisu" : "Usuń spis", "KpirInventoryDelete", () => Fire(k.DeleteInventory), () => k.CanDeleteInventory, gap: true,
                hint: "Usuwa spis zapisany omyłkowo — stan spisu zostaje w historii zmian. W zamkniętym okresie PIT usunięcie jest wstrzymane.") }
        : k.ShowPending ? new[] {
            DocumentOperation("Do księgi (zaznaczone)", "KpirBook", () => Fire(k.BookSelected), () => k.CanBook,
                hint: "Zapisuje propozycję programu (kolumny z kategorii księgowych pozycji, podpowiedziany miesiąc). Pomija dokumenty, przy których program potrzebuje Twojej decyzji (np. pozycja bez kategorii, waluta, brak ewidencji VAT zakupu) — powód widać w kolumnie „Stan”."),
            DocumentOperation("Zaznacz wszystkie", "KpirSelectAll", () => k.SelectAllPending(true), () => k.CanEdit, gap: true),
            DocumentOperation("Odznacz", "KpirSelectNone", () => k.SelectAllPending(false), () => k.CanEdit),
            DocumentOperation("Pokaż dokument", "KpirPendingOpenDocument", () => OpenKpirDocument(k), () => k.CanOpenDocument, gap: true) }
        : new[] {
            DocumentOperation("Pokaż dokument (Ctrl+O)", "KpirOpenDocument", () => OpenKpirDocument(k), () => k.CanOpenDocument),
            DocumentOperation("Wycofaj z księgi", "KpirWithdraw", () => Fire(k.Withdraw), () => k.CanWithdraw,
                hint: k.CanEdit ? "Usuwa wskazany wpis z księgi (dokument zostaje). Miesiąc, datę, opis, kwoty i uwagi poprawia się w komórce (F2)." : null),
            DocumentOperation("Drukuj księgę (HTML)", "KpirPrint", () => Fire(() => PrintKpirBook(k)), () => FileOpener != null && k.Period.From / 100 == k.Period.To / 100, gap: true,
                hint: k.Period.From / 100 == k.Period.To / 100
                    ? "Księga wybranych miesięcy według wzoru roku: strona tytułowa, sumy stron, przeniesienia i podsumowania miesięcy. Plik w Dokumenty\\[Firma]\\Raporty\\KPiR. Wygląd wydruku ustawia administrator instalacji: Ustawienia instalacji → Wydruki."
                    : "Wydruk obejmuje miesiące jednego roku — wybierz okres w jednym roku."),
            SheetOperation("KpirSheet", KpirViewModel.TableId, () => KpirColumns, () => k.Rows) },
        .. k.ShowsDetails ? UndoOperation(k.Linked, "KpirUndoDocument") : [],
        DocumentOperation("Odśwież", "KpirRefresh", () => Fire(k.Refresh), () => true, gap: true),
        CloseOperation("KpirClose", CloseDocumentArea)
    ];

    // Formularz spisu: pozycje w tabeli (edycja w komórce, F2), zapis całego spisu, wydruk arkusza do podpisu.
    private WorkspaceOperation[] InventoryOperations(KpirViewModel k, KpirInventoryEditor inventory) => [
        DocumentOperation("Zapisz spis", "KpirInventorySave", () => Fire(inventory.Save), () => inventory.CanEdit && (inventory.IsChanged || inventory.IsNew)),
        DocumentOperation("Dodaj pozycję", "KpirInventoryAddItem", inventory.AddItem, () => inventory.CanEdit, gap: true,
            hint: "Nowa pozycja pod zaznaczoną — określenie, jednostkę, ilość i cenę wpisz w komórkach (F2 albo pisanie)."),
        DocumentOperation("Usuń pozycję", "KpirInventoryRemoveItem", inventory.RemoveItem, () => inventory.CanRemoveItem),
        DocumentOperation("Wskaźnik kosztów ubocznych", "KpirInventoryIndex", () => Fire(inventory.LoadIndex), () => inventory.Date is not null, gap: true,
            hint: "Koszty uboczne zakupu / zakup towarów i materiałów z księgi od początku roku (objaśnienia do wzoru księgi, pkt 21)."),
        DocumentOperation("Drukuj spis (HTML)", "KpirInventoryPrint", () => Fire(() => PrintInventory(inventory)), () => FileOpener != null && inventory.Date is not null,
            hint: "Arkusz spisu do podpisu: pozycje, łączna wartość, klauzula „Spis zakończono na pozycji …” i miejsce na podpisy. Plik w Dokumenty\\[Firma]\\Raporty\\Spisy z natury."),
        CloseOperation("KpirInventoryClose", () => CloseInventory(k), "Zamknij spis")
    ];

    private void CloseInventory(KpirViewModel screen)
    {
        void Close() => Fire(screen.CloseInventory);
        if (screen.InventoryChanged) RequestDiscard(Close); else Close();
    }

    // ADR-083: arkusz spisu tworzy serwer według szablonu instalacji ze stanu formularza (także niezapisanego).
    private Task PrintInventory(KpirInventoryEditor inventory) => Run(async () =>
    {
        if (FileOpener is not { } open || selectedCompany is not { } company || api is null) return;
        KpirInventoryDraft draft;
        try { draft = inventory.Draft(); }
        catch (ArgumentException error) { Report(error.Message); return; }
        var html = await api.KpirInventoryPrint(company.CompanyId, draft);
        var path = await PrintFiles.Save(company.Name, PrintFiles.InventoryFolder, $"Spis_z_natury_{draft.Date:yyyy-MM-dd}.html", html);
        await open(path);
        Report("Arkusz spisu z natury zapisano w " + path + (inventory.IsChanged ? " (z niezapisanymi zmianami formularza)." : "."));
    });

    // ADR-083: księga wybranych miesięcy jednego roku według szablonu instalacji.
    private Task PrintKpirBook(KpirViewModel screen) => Run(async () =>
    {
        if (FileOpener is not { } open || selectedCompany is not { } company || api is null) return;
        var (from, to) = (screen.Period.From, screen.Period.To);
        if (from / 100 != to / 100) { Report("Wydruk księgi obejmuje miesiące jednego roku — wybierz okres w jednym roku."); return; }
        var html = await api.KpirPrint(company.CompanyId, from, to);
        var path = await PrintFiles.Save(company.Name, PrintFiles.KpirFolder, $"KPiR_{from / 100}-{from % 100:00}_{to / 100}-{to % 100:00}.html", html);
        await open(path);
        Report("Wydruk księgi zapisano w " + path + ".");
    });

    private void OpenKpirDocument(KpirViewModel screen)
    {
        if (screen.DocumentToOpen is { } id) Fire(() => OpenDocumentFromKpir(id));
    }

    // „Pokaż dokument” — formularz dokumentu; ekran księgi zostaje w pamięci (okres, widok, wskazany wiersz) i zamknięcie
    // dokumentu wraca do niego (jak z Rejestrów VAT, uwaga właściciela 2026-12-13).
    private KpirViewModel? parkedKpir;
    public bool IsDocumentFromKpir => parkedKpir != null;

    public async Task OpenDocumentFromKpir(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromKpir(documentId); }); return; }
        var screen = kpir;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedKpir = screen;
        await documents.OpenId(documentId, screen?.DocumentList);
        if (documents?.IsEditing != true) ReturnToKpir();
        else ChangedAll();
    }

    private bool ReturnToKpir()
    {
        if (parkedKpir is not { } screen) return false;
        parkedKpir = null;
        documents?.StopCellWrites(); documents = null;
        kpir = screen;
        while (returns.Count > 0 && returns[^1].Key == "Kpir") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh);
        return true;
    }
}
