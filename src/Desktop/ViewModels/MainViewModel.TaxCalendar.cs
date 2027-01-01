using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-100: nawigacja i operacje ekranu RAPORTY → „Terminy podatkowe” oraz najbliższe terminy na pulpicie. Odczyt ViewDocuments, oznaczenie EditDocuments.
public sealed partial class MainViewModel
{
    private TaxCalendarViewModel? taxCalendar;
    private (Guid Company, int Year)? taxCalendarChoice; // rok z ostatniego otwarcia — powrót z innego ekranu wraca do niego
    private DashboardDeadlinesViewModel? dashboardDeadlines;
    public TaxCalendarViewModel? TaxCalendar => taxCalendar;
    public DashboardDeadlinesViewModel? DashboardDeadlines => dashboardDeadlines;
    public bool IsTaxCalendarScreen => IsWorkspace && taxCalendar != null && !IsEditing;
    public int TaxCalendarDetailsShare { get => ShareOf("TaxCalendar"); set => KeepShare("TaxCalendar", value); }
    public TableViewResponse TaxCalendarTable => View(TaxCalendarViewModel.TableId);
    public TableColumn[] TaxCalendarColumns => Visible(TaxCalendarTable);
    public TableSort[] TaxCalendarSort => SortOf(TaxCalendarViewModel.TableId);
    public TableFilter[] TaxCalendarFilters => FiltersOf(TaxCalendarViewModel.TableId);

    public Task OpenTaxCalendar() => OpenTaxCalendar(null, null);

    private async Task OpenTaxCalendar(int? year, string? wanted)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenTaxCalendar(year, wanted); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        TaxCalendarViewModel? opened = null;
        opened = taxCalendar = new TaxCalendarViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report, () => TaxCalendarSort, () => TaxCalendarFilters,
            () => PolishTime.Local(clock.GetUtcNow()), year ?? (taxCalendarChoice is { } last && last.Company == selectedCompany.CompanyId ? last.Year : null), wanted)
        {
            Abandoned = ListAbandoned(),
            CopyToClipboard = CopyText,
            CanSendSms = HasCompanyPermission("SendSms"),
            Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false),
            Closed = () => taxCalendar != opened,
            SessionLost = BackgroundSessionLost,
            OpenOwner = CanEditContractors ? OpenOwnerContact : null
        };
        WatchScreen(opened, () => taxCalendar == opened, nameof(TaxCalendarOperations));
        ChangedAll();
        await ReadTableView(TaxCalendarViewModel.TableId);
        ChangedAll();
        if (taxCalendar == opened) await opened.Load();
    }

    // Schowek podaje okno (MainWindow).
    public Func<string, Task<bool>>? CopyText { get; set; }

    // ADR-101: „Przelew do urzędu” z ekranu zaliczek, ryczałtu albo deklaracji — ten sam termin w kalendarzu, z rachunkiem, tytułem i kodem QR.
    private Task OpenTaxPayment(string kind, int period, int? contactId) =>
        OpenTaxCalendar(period % 100 == 12 ? period / 100 + 1 : period / 100, new TaxDeadline(kind, period, contactId, default, default, "", "", null, null, "", null, "").Key);

    private void CloseTaxCalendar()
    {
        if (taxCalendar is { } t && selectedCompany is { } company) taxCalendarChoice = (company.CompanyId, t.Year);
        taxCalendar = null;
    }

    public WorkspaceOperation[] TaxCalendarOperations => taxCalendar is not { } t ? [] : [
        DocumentOperation("Przejdź do (Ctrl+O)", "TaxCalendarOpen", OpenTaxDeadline, () => t.HasCurrent, hint: "Otwiera ekran, na którym załatwia się zaznaczony termin."),
        .. t.HasPaymentAccount ? new[] {
            DocumentOperation("Kopiuj rachunek", "TaxCalendarCopyAccount", () => Fire(t.CopyAccount), () => t.HasPaymentAccount, gap: true, hint: "Numer rachunku podatkowego do wklejenia w banku."),
            DocumentOperation("Kopiuj tytuł", "TaxCalendarCopyTitle", () => Fire(t.CopyTitle), () => t.HasPaymentAccount, hint: "Tytuł przelewu z symbolem, okresem i NIP.") } : [],
        .. t.HasSmsOperation ? new[] { DocumentOperation("SMS do właściciela…", "TaxCalendarSms", () => Fire(t.SendSms), () => t.HasCurrent, gap: true,
            hint: "SMS z kwotą i terminem zaznaczonych wpłat podatku. Przed wysłaniem zobaczysz treść i koszt.") } : [],
        DocumentOperation("Oznacz jako zrobione", "TaxCalendarMark", () => Fire(t.Mark), () => t.CanMark, gap: true,
            hint: "Gdy obowiązek załatwiono poza programem, np. zeznanie złożone w e-Urzędzie albo składki zapłacone przez biuro."),
        DocumentOperation("Cofnij oznaczenie", "TaxCalendarUnmark", () => Fire(t.Unmark), () => t.CanUnmark),
        DocumentOperation("Zapisz do kalendarza", "TaxCalendarIcs", () => Fire(t.SaveCalendar), () => true, gap: true,
            hint: "Plik ICS z niezrobionymi terminami od dziś na 12 miesięcy — do Outlooka, Kalendarza Google albo telefonu, z przypomnieniem dzień wcześniej."),
        DocumentOperation("Otwórz folder", "TaxCalendarFolder", t.OpenFolder, () => true),
        SheetOperation("TaxCalendarSheet", TaxCalendarViewModel.TableId, () => TaxCalendarColumns, () => t.Rows),
        DocumentOperation("Odśwież", "TaxCalendarRefresh", () => Fire(t.Load), () => true, gap: true),
        CloseOperation("TaxCalendarClose", CloseDocumentArea)
    ];

    // Kontakt „Właściciel” z numerem telefonu; zamknięcie karty wraca do terminów, które są pod nią.
    private async Task OpenOwnerContact()
    {
        await Run(OpenOwnCompanyCore);
        if (card is not { Editor.Id: OwnCompanyData.ContractorId } open) return;
        await open.EnterTab(ContractorCardViewModel.ContactsTab);
        Report("Wpisz numer telefonu w kontakcie „Właściciel”. Po zamknięciu karty wrócisz do SMS-a.");
    }

    public void OpenTaxDeadline() { if (taxCalendar?.Current?.Item is { } item) Fire(() => OpenTaxDeadline(item)); }

    // Ekran, na którym załatwia się termin; okres i podatnik są od razu wybrane. „Zamknij” wraca do kalendarza (historia ekranów).
    public Task OpenTaxDeadline(TaxDeadline item)
    {
        if (busy || selectedCompany is not { } company) return Task.CompletedTask;
        var year = item.Period / 100;
        if (OpenTaxReturn(item) is { } opening) return opening;
        switch (item.Kind)
        {
            case TaxDeadlineKinds.Social or TaxDeadlineKinds.SocialAnnual:
                return OpenSocialContributions();
            case TaxDeadlineKinds.IncomeTax or TaxDeadlineKinds.ReturnScale or TaxDeadlineKinds.ReturnLinear:
                incomeTaxChoice = (company.CompanyId, year, item.ContactId, false, false);
                return OpenIncomeTax();
            case TaxDeadlineKinds.LumpSum or TaxDeadlineKinds.ReturnLumpSum:
                lumpSumChoice = (company.CompanyId, year, item.ContactId, false, false);
                return OpenLumpSum();
            case TaxDeadlineKinds.JpkVat:
                return OpenJpkVat(item.Period);
            case TaxDeadlineKinds.VatPayment:
                return OpenDeclarations();
            case TaxDeadlineKinds.EuSummary:
                workingPeriod = (item.Period, item.Period);
                return OpenEuSummary();
            case TaxDeadlineKinds.JpkKpir or TaxDeadlineKinds.JpkRevenue or TaxDeadlineKinds.JpkAssets:
                return OpenJpkLedger();
            case TaxDeadlineKinds.Inventory:
                return OpenKpirInventories();
            default:
                return Task.CompletedTask;
        }
    }

    private async Task OpenKpirInventories()
    {
        await OpenKpir();
        if (kpir is { } open) open.View = KpirViewModel.Views[2];
    }
}
