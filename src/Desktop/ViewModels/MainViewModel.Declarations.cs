using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-072: nawigacja do ekranu RAPORTY → Deklaracje (logika w DeclarationsViewModel). Prawa jak dokumenty:
// odczyt ViewDocuments, dopisywanie i zmiany EditDocuments.
public sealed partial class MainViewModel
{
    // Tyle przyjmuje baza plików (CompanyFileStorage.MaxFileBytes).
    public const long DeclarationMaxFileBytes = 20 * 1024 * 1024;
    private const string DeclarationTooLarge = "Plik jest większy niż 20 MB — tyle przyjmuje baza plików. Nie wczytano pliku.";

    private DeclarationsViewModel? declarations;
    public DeclarationsViewModel? Declarations => declarations;
    public bool IsDeclarationsScreen => IsWorkspace && declarations != null;
    public TableViewResponse DeclarationTable => View(DeclarationsViewModel.TableId);
    public TableColumn[] DeclarationColumns => Visible(DeclarationTable);
    public TableSort[] DeclarationSort => SortOf(DeclarationsViewModel.TableId);
    public TableFilter[] DeclarationFilters => FiltersOf(DeclarationsViewModel.TableId);

    public Task OpenDeclarations()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDeclarations(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        declarations = new DeclarationsViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report,
            () => DeclarationSort, () => DeclarationFilters)
        { Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false) };
        var opened = declarations;
        WatchScreen(opened, () => declarations == opened, nameof(DeclarationOperations));
        ChangedAll();
        return LoadDeclarations();
    }

    private async Task LoadDeclarations()
    {
        await ReadTableView(DeclarationsViewModel.TableId);
        ChangedAll();
        if (declarations != null) await declarations.Load();
    }

    // ADR-079 §10: operacje ekranu Deklaracje w kolumnie po prawej (wzór — ekran Dokumenty). Panel wysyłki pod tabelą
    // zostaje z własnymi przyciskami (działania jednej wysyłki), otwiera go „Wyślij do MF…”.
    public WorkspaceOperation[] DeclarationOperations => declarations is not { } d ? [] : [
        DocumentOperation("Dodaj z pliku…", "DeclarationAdd", () => Fire(() => AddDeclarationFromFile(d)), () => d.CanEdit && FilePicker != null,
            hint: d.CanEdit ? "Deklaracja wytworzona albo wysłana innym programem (plik XML JPK_V7, JPK_PKPIR, JPK_EWP, JPK_ST, VAT-UE albo zeznanie PIT)" : "Dodawanie i zmiany wymagają prawa do edycji dokumentów."),
        DocumentOperation("Dołącz UPO…", "DeclarationAttachUpo", () => Fire(() => AttachDeclarationUpo(d)), () => d.CanAttachUpo && FilePicker != null,
            hint: "UPO zaznaczonej deklaracji (XML albo PDF)"),
        DocumentOperation("Pokaż deklarację", "DeclarationOpen", () => Fire(() => d.Open(DeclarationFileKinds.Xml)), () => d.CanOpenFile, gap: true),
        DocumentOperation("Pokaż UPO", "DeclarationOpenUpo", () => Fire(d.OpenUpo), () => d.CanOpenUpo),
        DocumentOperation("Wyślij do MF…", "DeclarationSubmit", () => Fire(d.OpenSubmission), () => d.CanOpenSubmission, gap: true,
            hint: d.Selected?.IsEDeclaration == true ? "VAT-UE i zeznania roczne wysyła się na stronie Ministerstwa Finansów — zobacz „Strona wysyłki MF” w RAPORTY → VAT-UE albo Zeznania roczne." : "Wysyłka deklaracji do bramki JPK Ministerstwa Finansów — podpisem (profil zaufany albo kwalifikowany) albo danymi autoryzującymi"),
        DocumentOperation("Przelew do urzędu", "DeclarationTransfer", () => Fire(() => OpenTaxPayment(TaxDeadlineKinds.VatPayment, d.Selected!.Item.Period!.Value, null)), () => d.CanPay,
            hint: "Numer rachunku podatkowego, tytuł przelewu i kod QR wpłaty VAT z zaznaczonej deklaracji. „Zamknij” wraca do deklaracji."),
        DocumentOperation("Usuń niewysłaną", "DeclarationDelete", () => Fire(d.Delete), () => d.CanDelete),
        DocumentOperation("Otwórz folder", "DeclarationFolder", d.OpenFolder, () => true, gap: true, hint: d.Folder),
        DocumentOperation("Odśwież", "DeclarationRefresh", () => Fire(d.Refresh), () => true),
        CloseOperation("DeclarationsClose", CloseDocumentArea)
    ];

    private async Task AddDeclarationFromFile(DeclarationsViewModel screen)
    {
        if (await PickFile(new("Wybierz plik deklaracji (JPK_V7, JPK_PKPIR, JPK_EWP, JPK_ST, VAT-UE)", "Plik deklaracji (XML)", ["*.xml"], DeclarationMaxFileBytes, DeclarationTooLarge))
            is { } file) await screen.AddFromFile(file.Name, file.Content, file.Path, isExternal: true);
    }

    private async Task AttachDeclarationUpo(DeclarationsViewModel screen)
    {
        if (await PickFile(new("Wybierz UPO (XML albo PDF)", "UPO (XML, PDF)", ["*.xml", "*.pdf"], DeclarationMaxFileBytes, DeclarationTooLarge))
            is { } file) await screen.AttachUpo(file.Name, file.Content);
    }

    // Wybór pliku przez okno; za duży plik — zwykły komunikat (Stabilizacja 2, przegląd §2.1 A8), nie „nieoczekiwany błąd”.
    public async Task<PickedFile?> PickFile(FilePickRequest request)
    {
        if (FilePicker is not { } pick) return null;
        var result = await pick(request);
        if (result.Rejected is { } message) ReportNotice(message);
        return result.File;
    }
}
