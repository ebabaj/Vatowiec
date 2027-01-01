using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-085 §5: nawigacja do ekranów DOKUMENTY → Ewidencja przychodów (RevenueViewModel) i Ryczałt (LumpSumViewModel). Prawa jak
// dokumenty: odczyt ViewDocuments, zapis EditDocuments.
public sealed partial class MainViewModel
{
    private RevenueViewModel? revenue;
    private RevenueViewModel? parkedRevenue; // ekran, do którego wraca dokument otwarty z ewidencji
    public RevenueViewModel? Revenue => revenue;
    public bool IsRevenueScreen => IsWorkspace && revenue != null;
    public bool IsDocumentFromRevenue => parkedRevenue != null;
    public TableViewResponse RevenueTable => View(RevenueViewModel.TableId);
    public TableColumn[] RevenueColumns => Visible(RevenueTable);
    public TableSort[] RevenueSort => SortOf(RevenueViewModel.TableId);
    public TableFilter[] RevenueFilters => FiltersOf(RevenueViewModel.TableId);
    public TableViewResponse RevenuePendingTable => View(RevenueViewModel.PendingTableId);
    public TableColumn[] RevenuePendingColumns => Visible(RevenuePendingTable);
    public TableSort[] RevenuePendingSort => SortOf(RevenueViewModel.PendingTableId);
    public TableFilter[] RevenuePendingFilters => FiltersOf(RevenueViewModel.PendingTableId);

    public Task OpenRevenue()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenRevenue(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = revenue = new RevenueViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, SortOf, FiltersOf) { Abandoned = ListAbandoned(), Linked = NewLinkedDocument(nameof(RevenueOperations)) };
        opened.Linked!.ListChanged = opened.DocumentChanged;
        SharePeriod(opened.Period);
        WatchScreen(opened, () => revenue == opened, nameof(RevenueOperations));
        ChangedAll();
        return LoadRevenue();
    }

    private async Task LoadRevenue()
    {
        await ReadTableView(RevenueViewModel.TableId);
        await ReadTableView(RevenueViewModel.PendingTableId);
        ChangedAll();
        if (revenue != null) await revenue.Load();
    }

    public WorkspaceOperation[] RevenueOperations => revenue is not { } r ? [] : [
        .. r.ShowPending ? new[] {
            DocumentOperation("Do ewidencji (zaznaczone)", "RevenueBook", () => Fire(r.BookSelected), () => r.CanBook,
                hint: "Zapisuje propozycję programu dla każdego zaznaczonego dokumentu: stawka z kategorii księgowej pozycji, a bez niej — stawka podstawowa firmy (kolumna „Stawki”). Dokumenty wymagające Twojej decyzji pomija z powodem w kolumnie „Stan”."),
            DocumentOperation("Zaznacz wszystkie", "RevenueSelectAll", () => r.SelectAllPending(true), () => r.CanEdit, gap: true),
            DocumentOperation("Odznacz", "RevenueSelectNone", () => r.SelectAllPending(false), () => r.CanEdit),
            DocumentOperation("Pokaż dokument", "RevenuePendingOpenDocument", () => OpenRevenueDocument(r), () => r.DocumentToOpen is not null, gap: true) }
        : new[] {
            DocumentOperation("Pokaż dokument (Ctrl+O)", "RevenueOpenDocument", () => OpenRevenueDocument(r), () => r.DocumentToOpen is not null),
            DocumentOperation("Dodaj wpis bez dokumentu", "RevenueAdd", r.StartAdding, () => r.CanEdit && !r.IsAdding,
                hint: "Np. raport miesięczny kasy albo dowód wewnętrzny — kwoty według stawek wpisujesz sam."),
            DocumentOperation("Wycofaj z ewidencji", "RevenueWithdraw", () => Fire(r.Withdraw), () => r.CanWithdraw,
                hint: r.CanEdit ? "Usuwa wskazany wpis z ewidencji (dokument zostaje). Miesiąc, daty, kwoty i uwagi poprawia się w komórce (F2)." : null),
            DocumentOperation("Zapisz ewidencję do PDF", "RevenuePrint", () => Fire(() => PrintRevenue(r)), () => r.CanPrint, gap: true,
                hint: r.CanPrint
                    ? "Ewidencja wybranych miesięcy według wzoru: strona tytułowa, podsumowania stron i sumy od początku miesiąca. Plik w Dokumenty\\[Firma]\\Raporty\\Ewidencja przychodów. Wygląd ustawia administrator instalacji: Ustawienia instalacji → Wydruki."
                    : $"Wydruk obejmuje miesiące jednego roku, od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)} — zmień okres."),
            SheetOperation("RevenueSheet", RevenueViewModel.TableId, () => RevenueColumns, () => r.Rows) },
        .. UndoOperation(r.Linked, "RevenueUndoDocument"),
        DocumentOperation("Odśwież", "RevenueRefresh", () => Fire(r.Refresh), () => true, gap: true),
        CloseOperation("RevenueClose", CloseDocumentArea)
    ];

    private Task PrintRevenue(RevenueViewModel screen) => Run(async () =>
    {
        if (selectedCompany is not { } company || api is null || !screen.CanPrint) return;
        var (from, to) = (screen.Period.From, screen.Period.To);
        var html = await api.RevenuePrint(company.CompanyId, from, to);
        await SavePrint(company.Name, PrintFiles.RevenueFolder, $"Ewidencja_przychodow_{from / 100}-{from % 100:00}_{to / 100}-{to % 100:00}", html, "Wydruk ewidencji");
    });

    private Task PrintLumpSum(LumpSumViewModel screen) => Run(async () =>
    {
        if (selectedCompany is not { } company || api is null || screen.ContactId is not { } contact) return;
        var html = await api.LumpSumPrint(company.CompanyId, screen.Year, contact);
        await SavePrint(company.Name, PrintFiles.IncomeTaxFolder, $"Ryczalt_{screen.Year}_{PrintFiles.NamePart(screen.OwnerName)}", html, "Wydruk rozliczenia");
    });

    private void OpenRevenueDocument(RevenueViewModel screen)
    {
        if (screen.DocumentToOpen is { } id) Fire(() => OpenDocumentFromRevenue(id));
    }

    // Jak z księgi: formularz dokumentu, a po jego zamknięciu powrót do ewidencji w tym samym stanie.
    public async Task OpenDocumentFromRevenue(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromRevenue(documentId); }); return; }
        var screen = revenue;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedRevenue = screen;
        await documents.OpenId(documentId, screen?.DocumentList);
        if (documents?.IsEditing != true) ReturnToRevenue();
        else ChangedAll();
    }

    private bool ReturnToRevenue()
    {
        if (parkedRevenue is not { } screen) return false;
        parkedRevenue = null;
        documents?.StopCellWrites(); documents = null;
        revenue = screen;
        while (returns.Count > 0 && returns[^1].Key == "Revenue") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh);
        return true;
    }

    // --- Ryczałt: jedna tabela, której układ zależy od widoku (jak zaliczki) ---

    private LumpSumViewModel? lumpSum;
    private (Guid Firm, int Year, int? Contact, bool Everyone, bool Company)? lumpSumChoice; // wybór z ostatniego otwarcia — powrót z ewidencji wraca do niego
    public LumpSumViewModel? LumpSum => lumpSum;
    public bool IsLumpSumScreen => IsWorkspace && lumpSum != null;
    public string LumpSumTableId => lumpSum?.TableId ?? LumpSumViewModel.TableOf(TaxYearViewModel.Periods);
    public TableViewResponse LumpSumTableView => View(LumpSumTableId);
    public TableColumn[] LumpSumColumns => Visible(LumpSumTableView);
    public TableSort[] LumpSumSort => SortOf(LumpSumTableId);
    public TableFilter[] LumpSumFilters => FiltersOf(LumpSumTableId);
    private static bool IsLumpSumTable(string tableId) => LumpSumViewModel.Tables.Contains(tableId);

    public Task OpenLumpSum()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenLumpSum(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var last = lumpSumChoice is { } choice && choice.Firm == selectedCompany.CompanyId ? lumpSumChoice : null;
        var opened = lumpSum = new LumpSumViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, SortOf, FiltersOf, last?.Year, last?.Contact, everyone: last?.Everyone == true, company: last?.Company == true) { Abandoned = ListAbandoned() };
        var table = opened.TableId;
        opened.PropertyChanged += (_, _) =>
        {
            if (lumpSum != opened || opened.TableId == table) return;
            table = opened.TableId;
            foreach (var name in new[] { nameof(LumpSumTableId), nameof(LumpSumTableView), nameof(LumpSumColumns), nameof(LumpSumSort), nameof(LumpSumFilters) }) Changed(name);
        };
        WatchScreen(opened, () => lumpSum == opened, nameof(LumpSumOperations));
        ChangedAll();
        return LoadLumpSum();
    }

    private async Task LoadLumpSum()
    {
        foreach (var table in LumpSumViewModel.Tables) await ReadTableView(table);
        ChangedAll();
        if (lumpSum != null) await lumpSum.Load();
    }

    public WorkspaceOperation[] LumpSumOperations => lumpSum is not { } t ? [] : t.IsCompany ? [
        DocumentOperation("Pokaż ewidencję", "LumpSumRecords", () => Fire(() => OpenLumpSumRecords(t)), () => t.RecordsRange != null,
            hint: "Ewidencja przychodów zaznaczonego miesiąca, kwartału albo roku. „Zamknij” wraca do ryczałtu."),
        DocumentOperation("Odśwież", "LumpSumRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("LumpSumClose", CloseDocumentArea)
    ] : t.IsPeriods ? [
        DocumentOperation("Zapisz rozliczenie", "LumpSumSave", () => Fire(t.Save), () => t.CanSave, hint: t.SaveHint),
        DocumentOperation("Dodaj wpłatę", "LumpSumPay", () => Fire(t.PayCurrent), () => t.CanEdit && t.HasPeriod,
            hint: "Wpłata ryczałtu za zaznaczony okres — kwotę i datę sprawdzasz przed zapisem."),
        DocumentOperation("Przelew do urzędu", "LumpSumTransfer", () => Fire(() => OpenTaxPayment(TaxDeadlineKinds.LumpSum, t.ShownPeriod!.Value, t.ContactId)), () => t.ShownPeriod != null,
            hint: "Numer rachunku podatkowego, tytuł przelewu i kod QR za zaznaczony okres. „Zamknij” wraca do ryczałtu."),
        DocumentOperation("Obliczenie według stawek", "LumpSumRates", () => Fire(t.OpenRates), () => t.HasPeriod, gap: true,
            hint: "Przychody, odliczenia i ryczałt każdej stawki do zaznaczonego okresu."),
        DocumentOperation("Zestawienie roczne (PIT-28)", "LumpSumYearSummary", () => Fire(t.OpenYearSummary), () => t.HasYearSummary,
            hint: "Kwoty od początku roku do ostatniego okresu, według stawek — do przepisania do zeznania PIT-28."),
        DocumentOperation("Najem prywatny", "LumpSumRents", () => Fire(() => t.Open(LumpSumViewModel.Rents)), () => t.HasTaxpayer, gap: true,
            hint: "Wpływy z najmu prywatnego właściciela i próg wyższej stawki."),
        DocumentOperation("Korekty i odliczenia", "LumpSumAdjustments", () => Fire(() => t.Open(TaxYearViewModel.Adjustments)), () => t.HasTaxpayer,
            hint: "Przychody spoza firmy, dane otwarcia, niezapłacone faktury, inne odliczenia. Straty z lat ubiegłych wpisuje się na ekranie „Zaliczki na podatek dochodowy”."),
        DocumentOperation("Wpłaty", "LumpSumPayments", () => Fire(() => t.Open(TaxYearViewModel.Payments)), () => t.HasTaxpayer),
        .. t.HasOwnData ? new[] { DocumentOperation("Własne dane", "LumpSumOwn", () => Fire(() => t.Open(TaxYearViewModel.OwnData)), () => t.HasTaxpayer,
            hint: "Kwoty, których wymagają reguły podatkowe tego roku, a program sam ich nie zna.") } : [],
        DocumentOperation("Ustawienia roku", "LumpSumChoice", t.StartChoosing, () => t.CanChoose && !t.IsChoosing,
            hint: "Wpłaty miesięczne albo kwartalne tego właściciela, sposób liczenia i najem całego małżeństwa rozliczany u niego."),
        DocumentOperation("Historia wersji", "LumpSumHistory", () => Fire(() => t.Open(TaxYearViewModel.History)), () => t.HasPeriod),
        DocumentOperation("Pokaż ewidencję", "LumpSumRecords", () => Fire(() => OpenLumpSumRecords(t)), () => t.HasPeriod, gap: true,
            hint: "Ewidencja przychodów od początku roku do zaznaczonego okresu. „Zamknij” wraca do ryczałtu."),
        DocumentOperation("Zapisz do PDF", "LumpSumPrint", () => Fire(() => PrintLumpSum(t)), () => t.CanPrint,
            hint: "Rozliczenie roku jednego właściciela z zestawieniem według stawek do PIT-28, zapisane w pliku PDF. W widoku wszystkich — osoby z zaznaczonego wiersza."),
        DocumentOperation("Odśwież", "LumpSumRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("LumpSumClose", CloseDocumentArea)
    ] : [
        .. t.AddsAdjustment || t.AddsPayment || t.AddsRent ? new[] {
            DocumentOperation("Dodaj", "LumpSumAdd", t.StartAdding, () => t.CanEditView && !t.IsAdding, hint: t.CanEditView ? null : "Dodawanie i zmiany wymagają prawa do edycji dokumentów."),
            DocumentOperation("Usuń", "LumpSumDelete", () => Fire(t.Delete), () => t.CanDelete) } : [],
        .. t.View == TaxYearViewModel.OwnData ? new[] { DocumentOperation("Usuń wartość", "LumpSumOwnDelete", () => Fire(t.Delete), () => t.CanDelete,
            hint: "Wartość wpisuje się w komórce (F2). Gdy nic nie przysługuje, wpisz 0 — brak wartości wstrzymuje wynik.") } : [],
        DocumentOperation("Odśwież", "LumpSumRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("LumpSumBack", () => Fire(t.Back), "Wróć do rozliczenia")
    ];

    private async Task OpenLumpSumRecords(LumpSumViewModel screen)
    {
        if (busy || screen.RecordsRange is not { } range) return;
        RememberLumpSumChoice();
        workingPeriod = range;
        await OpenRevenue();
    }

    private void RememberLumpSumChoice()
    {
        if (lumpSum is { } t && selectedCompany is { } company) lumpSumChoice = (company.CompanyId, t.Year, t.ContactId, t.RemembersEveryone, t.RemembersCompany);
    }

    private void CloseLumpSumScreens()
    {
        revenue = null; parkedRevenue = null;
        RememberLumpSumChoice();
        lumpSum = null;
    }
}
