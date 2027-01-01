using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-084 §7: nawigacja do ekranu DOKUMENTY → Zaliczki na podatek dochodowy (logika w IncomeTaxViewModel). Prawa jak dokumenty:
// odczyt ViewDocuments, zapis EditDocuments; straty — „Parametry podatkowe firmy”. Ekran ma jedną tabelę, której układ zależy
// od widoku — IncomeTaxTableId wskazuje bieżący (jak w Rejestrach VAT).
public sealed partial class MainViewModel
{
    private IncomeTaxViewModel? incomeTax;
    private (Guid Firm, int Year, int? Contact, bool Everyone, bool Company)? incomeTaxChoice; // wybór z ostatniego otwarcia — powrót z księgi wraca do niego
    public IncomeTaxViewModel? IncomeTax => incomeTax;
    public bool IsIncomeTaxScreen => IsWorkspace && incomeTax != null;
    public string IncomeTaxTableId => incomeTax?.TableId ?? IncomeTaxViewModel.TableOf(IncomeTaxViewModel.Periods);
    public TableViewResponse IncomeTaxTableView => View(IncomeTaxTableId);
    public TableColumn[] IncomeTaxColumns => Visible(IncomeTaxTableView);
    public TableSort[] IncomeTaxSort => SortOf(IncomeTaxTableId);
    public TableFilter[] IncomeTaxFilters => FiltersOf(IncomeTaxTableId);
    private static bool IsIncomeTaxTable(string tableId) => IncomeTaxViewModel.Tables.Contains(tableId);

    public Task OpenIncomeTax()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenIncomeTax(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var last = incomeTaxChoice is { } choice && choice.Firm == selectedCompany.CompanyId ? incomeTaxChoice : null;
        incomeTax = new IncomeTaxViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, SortOf, FiltersOf, last?.Year, last?.Contact, everyone: last?.Everyone == true, company: last?.Company == true) { Abandoned = ListAbandoned() };
        var opened = incomeTax;
        var table = opened.TableId;
        opened.PropertyChanged += (_, _) =>
        {
            if (incomeTax != opened || opened.TableId == table) return;
            table = opened.TableId;
            foreach (var name in new[] { nameof(IncomeTaxTableId), nameof(IncomeTaxTableView), nameof(IncomeTaxColumns), nameof(IncomeTaxSort), nameof(IncomeTaxFilters) }) Changed(name);
        };
        WatchScreen(opened, () => incomeTax == opened, nameof(IncomeTaxOperations));
        ChangedAll();
        return LoadIncomeTax();
    }

    private async Task LoadIncomeTax()
    {
        foreach (var table in IncomeTaxViewModel.Tables) await ReadTableView(table);
        ChangedAll();
        if (incomeTax != null) await incomeTax.Load();
    }

    // ADR-079 §10: operacje w kolumnie po prawej — inne przy okresach, inne w widoku korekt, wpłat, strat i wersji.
    public WorkspaceOperation[] IncomeTaxOperations => incomeTax is not { } t ? [] : t.IsCompany ? [
        DocumentOperation("Pokaż księgę", "IncomeTaxLedger", () => Fire(() => OpenIncomeTaxLedger(t)), () => t.LedgerRange != null,
            hint: "Księga zaznaczonego miesiąca, kwartału albo roku. „Zamknij” wraca do zaliczek."),
        DocumentOperation("Odśwież", "IncomeTaxRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("IncomeTaxClose", CloseDocumentArea)
    ] : t.IsPeriods ? [
        DocumentOperation("Zapisz rozliczenie", "IncomeTaxSave", () => Fire(t.Save), () => t.CanSave, hint: t.SaveHint),
        DocumentOperation("Dodaj wpłatę", "IncomeTaxPay", () => Fire(t.PayCurrent), () => t.CanEdit && t.HasDetails,
            hint: "Wpłata zaliczki za zaznaczony okres — kwotę i datę sprawdzasz przed zapisem."),
        DocumentOperation("Przelew do urzędu", "IncomeTaxTransfer", () => Fire(() => OpenTaxPayment(TaxDeadlineKinds.IncomeTax, t.ShownPeriod!.Value, t.ContactId)), () => t.ShownPeriod != null,
            hint: "Numer rachunku podatkowego, tytuł przelewu i kod QR za zaznaczony okres. „Zamknij” wraca do zaliczek."),
        .. t.OffersQuarter ? new[] { DocumentOperation("Obliczenie kwartału", "IncomeTaxQuarter", t.ShowQuarter, () => t.QuarterRow != null,
            hint: "Przechodzi z miesiąca do podsumowania jego kwartału — tam jest obliczenie zaliczki krok po kroku i wpłata.") } : [],
        .. t.HasVariant ? new[] { DocumentOperation(t.VariantOperation, "IncomeTaxVariant", () => Fire(t.SwitchVariant), () => true,
            hint: "Spis z natury na koniec roku domyślnie nie wchodzi do zaliczki za ostatni okres — pod tabelą widać obie kwoty.") } : [],
        DocumentOperation("Korekty i odliczenia", "IncomeTaxAdjustments", () => Fire(() => t.Open(IncomeTaxViewModel.Adjustments)), () => t.HasTaxpayer, gap: true,
            hint: "Przychody i koszty spoza firmy, dane otwarcia, niezapłacone faktury, inne odliczenia."),
        .. !t.OffersUnpaid ? Array.Empty<WorkspaceOperation>() : [DocumentOperation("Niezapłacone faktury", "IncomeTaxUnpaid", () => Fire(() => t.Open(IncomeTaxViewModel.Unpaid)), () => t.ContactId != null && t.HasTaxpayer && !t.IsSimplified,
            hint: t.IsSimplified ? "Przy zaliczkach uproszczonych tych korekt się nie stosuje." : "Faktury, od których terminu płatności minęło 90 dni — podpowiedzi korekt dochodu. Niezapłacone zaznaczasz sam.")],
        DocumentOperation("Wpłaty", "IncomeTaxPayments", () => Fire(() => t.Open(IncomeTaxViewModel.Payments)), () => t.HasTaxpayer),
        DocumentOperation("Straty z lat ubiegłych", "IncomeTaxLosses", () => Fire(() => t.Open(IncomeTaxViewModel.Losses)), () => t.HasTaxpayer),
        .. t.OffersBases ? new[] { DocumentOperation("Podstawa uproszczona", "IncomeTaxBases", () => Fire(() => t.Open(IncomeTaxViewModel.Bases)), () => t.HasTaxpayer && t.IsSimplified,
            hint: "Dochód z zeznania, od którego liczy się zaliczki uproszczone.") } : [],
        .. t.HasOwnData ? new[] { DocumentOperation("Własne dane", "IncomeTaxOwn", () => Fire(() => t.Open(TaxYearViewModel.OwnData)), () => t.HasTaxpayer,
            hint: "Kwoty, których wymagają reguły podatkowe tego roku, a program sam ich nie zna.") } : [],
        DocumentOperation("Historia wersji", "IncomeTaxHistory", () => Fire(() => t.Open(IncomeTaxViewModel.History)), () => t.HasDetails),
        DocumentOperation("Pokaż księgę", "IncomeTaxLedger", () => Fire(() => OpenIncomeTaxLedger(t)), () => t.LedgerRange != null, gap: true,
            hint: "Księga od początku roku do zaznaczonego okresu, a przy miesiącu kwartału — księga tego miesiąca. „Zamknij” wraca do zaliczek."),
        DocumentOperation("Zapisz do PDF", "IncomeTaxPrint", () => Fire(() => PrintIncomeTax(t)), () => t.CanPrint,
            hint: "Rozliczenie całego roku jednego podatnika według szablonu instalacji, zapisane w pliku PDF. W widoku wszystkich — podatnika z zaznaczonego wiersza."),
        DocumentOperation("Odśwież", "IncomeTaxRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("IncomeTaxClose", CloseDocumentArea)
    ] : t.IsUnpaid ? [
        DocumentOperation("Dodaj korekty (zaznaczone)", "IncomeTaxUnpaidApply", () => Fire(t.ApplyUnpaid), () => t.CanApplyUnpaid,
            hint: t.CanEditView ? "Zapisuje korektę dochodu dla każdej zaznaczonej faktury. Zaznacz tylko te, których nie zapłacono." : "Dodawanie korekt wymaga prawa do edycji dokumentów."),
        DocumentOperation("Zaznacz wszystkie", "IncomeTaxUnpaidSelectAll", () => t.SelectAllUnpaid(true), () => t.CanEditView, gap: true),
        DocumentOperation("Odznacz", "IncomeTaxUnpaidSelectNone", () => t.SelectAllUnpaid(false), () => t.CanEditView),
        DocumentOperation("Odśwież", "IncomeTaxRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("IncomeTaxBack", () => Fire(t.Back), "Wróć do rozliczenia")
    ] : [
        .. t.View == TaxYearViewModel.OwnData ? new[] { DocumentOperation("Usuń wartość", "IncomeTaxOwnDelete", () => Fire(t.Delete), () => t.CanDelete,
            hint: "Wartość wpisuje się w komórce (F2). Gdy nic nie przysługuje, wpisz 0 — brak wartości wstrzymuje wynik.") }
        : t.View != IncomeTaxViewModel.History ? new[] {
            DocumentOperation("Dodaj", "IncomeTaxAdd", t.StartAdding, () => t.CanEditView && !t.IsAdding,
                hint: t.CanEditView ? null : t.View == IncomeTaxViewModel.Losses ? "Straty zmienia osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji."
                    : "Dodawanie i zmiany wymagają prawa do edycji dokumentów."),
            DocumentOperation("Usuń", "IncomeTaxDelete", () => Fire(t.Delete), () => t.CanDelete) } : [],
        .. t.View == IncomeTaxViewModel.Adjustments ? new[] { DocumentOperation("Zapłacono…", "IncomeTaxSettle", t.StartSettlement, () => t.CanSettle,
            hint: "Cofa wskazaną korektę za niezapłaconą fakturę od miesiąca zapłaty.") } : [],
        DocumentOperation("Odśwież", "IncomeTaxRefresh", () => Fire(t.Refresh), () => true, gap: true),
        CloseOperation("IncomeTaxBack", () => Fire(t.Back), "Wróć do rozliczenia")
    ];

    private Task PrintIncomeTax(IncomeTaxViewModel screen) => Run(async () =>
    {
        if (selectedCompany is not { } company || api is null || screen.ContactId is not { } contact) return;
        var html = await api.IncomeTaxPrint(company.CompanyId, screen.Year, contact, screen.YearEndInventory);
        await SavePrint(company.Name, PrintFiles.IncomeTaxFolder, $"Zaliczki_PIT_{screen.Year}_{PrintFiles.NamePart(screen.OwnerName)}", html, "Wydruk rozliczenia");
    });

    private async Task OpenIncomeTaxLedger(IncomeTaxViewModel screen)
    {
        if (busy || screen.LedgerRange is not { } range) return;
        RememberIncomeTaxChoice();
        workingPeriod = range;
        await OpenKpir();
    }

    private void RememberIncomeTaxChoice()
    {
        if (incomeTax is { } t && selectedCompany is { } company) incomeTaxChoice = (company.CompanyId, t.Year, t.ContactId, t.RemembersEveryone, t.RemembersCompany);
    }
}
