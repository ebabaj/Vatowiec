using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-088 §8: nawigacja i operacje ekranu RAPORTY → „Pliki JPK: księga, ryczałt, środki trwałe” (logika w JpkLedgerViewModel).
// Podgląd ViewDocuments, wytworzenie pliku i uzupełnienie kontrahentów EditDocuments.
public sealed partial class MainViewModel
{
    private JpkLedgerViewModel? jpkLedger;
    private JpkLedgerViewModel? lastJpkLedger; // powrót z wpisu, karty środka albo deklaracji — ten sam okres i wpisane dane
    public JpkLedgerViewModel? JpkLedger => jpkLedger;
    public bool IsJpkLedgerScreen => IsWorkspace && jpkLedger != null;
    public string JpkLedgerTableId => jpkLedger?.TableId ?? JpkLedgerViewModel.RemarksTable;
    public TableViewResponse JpkLedgerTableView => View(JpkLedgerTableId);
    public TableColumn[] JpkLedgerColumns => Visible(JpkLedgerTableView);
    public TableSort[] JpkLedgerSort => SortOf(JpkLedgerTableId);
    public TableFilter[] JpkLedgerFilters => FiltersOf(JpkLedgerTableId);
    private static bool IsJpkLedgerTable(string tableId) => JpkLedgerViewModel.Tables.Contains(tableId);

    public Task OpenJpkLedger() => OpenJpkLedger(null);
    private Task ReopenJpkLedger() => OpenJpkLedger(lastJpkLedger);

    private async Task OpenJpkLedger(JpkLedgerViewModel? last)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenJpkLedger(last); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = jpkLedger = last?.BelongsTo(api, selectedCompany.CompanyId) == true ? last : NewJpkLedger(api, selectedCompany.CompanyId);
        ChangedAll();
        foreach (var id in JpkLedgerViewModel.Tables) await ReadTableView(id);
        ChangedAll();
        if (jpkLedger == opened) await opened.Load();
    }

    private JpkLedgerViewModel NewJpkLedger(IVatowiecApiClient client, Guid companyId)
    {
        var created = new JpkLedgerViewModel(client, companyId, CurrentCompany, CanEditDocuments, Run, Report, SortOf, FiltersOf)
        { Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false) };
        var table = created.TableId;
        created.PropertyChanged += (_, _) =>
        {
            if (jpkLedger != created || created.TableId == table) return;
            table = created.TableId;
            foreach (var name in new[] { nameof(JpkLedgerTableId), nameof(JpkLedgerTableView), nameof(JpkLedgerColumns), nameof(JpkLedgerSort), nameof(JpkLedgerFilters) }) Changed(name);
        };
        WatchScreen(created, () => jpkLedger == created, nameof(JpkLedgerOperations));
        return created;
    }

    private void CloseJpkLedger()
    {
        if (jpkLedger is { } open) lastJpkLedger = open;
        jpkLedger = null;
    }

    public WorkspaceOperation[] JpkLedgerOperations => jpkLedger is not { } t ? [] : [
        DocumentOperation("Przelicz", "JpkLedgerCalculate", () => Fire(t.Calculate), () => true, hint: "Liczy plik z danych programu i sprawdza go schematem Ministerstwa Finansów. Niczego nie zapisuje."),
        DocumentOperation("Wytwórz plik", "JpkLedgerGenerate", () => Fire(t.Generate), () => t.CanGenerate,
            hint: t.GenerateHint ?? "Zapisuje plik w tabeli deklaracji i w katalogu Dokumenty\\[Firma]\\Raporty\\JPK."),
        DocumentOperation(t.Target?.AssetId is not null ? "Pokaż kartę środka (Enter)" : "Otwórz wpis (Enter)", "JpkLedgerOpen", () => Fire(() => OpenJpkLedgerTarget(t)), () => t.Target is not null, gap: true,
            hint: "Miejsce, w którym poprawia się dane z zaznaczonej uwagi. „Zamknij” wraca do pliku."),
        DocumentOperation("Uzupełnij kontrahentów…", "JpkLedgerFill", () => Fire(t.FillCounterparties), () => t.CanFill && AdministrationPrompts != null,
            hint: "Wpisuje z kartoteki brakujący kraj, nazwę i adres kontrahenta we wpisach tego okresu."),
        DocumentOperation("Drukuj podsumowanie", "JpkLedgerPrint", () => Fire(() => PrintJpkLedger(t)), () => FileOpener != null && t.PrintRequest is not null, gap: true),
        DocumentOperation("Deklaracje", "JpkLedgerDeclarations", () => Fire(OpenDeclarations), () => true, hint: "Tabela wytworzonych plików: wysyłka do MF, status i UPO."),
        ColumnsOperation(t.TableId, "JpkLedgerColumnsOperation", () => true),
        CloseOperation("JpkLedgerClose", CloseDocumentArea)
    ];

    private async Task OpenJpkLedgerTarget(JpkLedgerViewModel screen)
    {
        if (busy || screen.Target is not { } target || screen.Period is not { } period) return;
        if (target.AssetId is { } asset)
        {
            await OpenAssets(async opened => { await opened.Load(); await opened.OpenCard(asset); });
            return;
        }
        if (target.EntryId is not { } entry) return;
        workingPeriod = (TablePeriods.Of(period.From), TablePeriods.Of(period.To));
        if (screen.Kind.Code == JpkLedgerKinds.Revenue) { await OpenRevenue(); revenue?.ShowEntry(entry); }
        else { await OpenKpir(); kpir?.ShowEntry(entry); }
    }

    public void OpenJpkLedgerTarget() { if (jpkLedger is { } screen) Fire(() => OpenJpkLedgerTarget(screen)); }

    private Task PrintJpkLedger(JpkLedgerViewModel screen) => Run(async () =>
    {
        if (FileOpener is not { } open || selectedCompany is not { } company || api is null || screen.PrintRequest is not { } request || screen.Period is not { } period) return;
        var html = await api.JpkLedgerPrint(company.CompanyId, request);
        var path = await PrintFiles.Save(company.Name, PrintFiles.JpkFolder, $"Podsumowanie_{request.Kind}_{period.From:yyyyMMdd}-{period.To:yyyyMMdd}.html", html);
        await open(path);
        Report("Podsumowanie pliku zapisano w " + path + ".");
    });
}
