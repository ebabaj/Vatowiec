using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.17: z wiersza listy dokumentów wprost do jego wpisu w księdze (albo ewidencji przychodów) i w rejestrze VAT.
// Lista dokumentów zostaje w pamięci (miesiąc, filtry, zaznaczenie) — „Zamknij” na ekranie ewidencji wraca do niej w tym samym stanie.
public sealed partial class MainViewModel
{
    // Lista, do której wróci „Zamknij” — tylko w trakcie przejścia: RememberReturn zapisuje powrót do tego obiektu.
    private DocumentsViewModel? keptDocuments;

    private WorkspaceOperation[] DocumentLinkOperations(DocumentsViewModel d) => [
        DocumentOperation("Pokaż w księdze", "ShowDocumentLedger", () => Fire(() => OpenLedgerOf(d.Selected)), () => d.Selected?.InLedger == true, gap: true,
            hint: d.Selected is { InLedger: not true } ? "Dokument nie ma wpisu w księdze ani w ewidencji przychodów." : "Otwiera wpis dokumentu w księdze albo w ewidencji przychodów. „Zamknij” wraca do listy dokumentów."),
        DocumentOperation("Pokaż w rejestrze VAT", "ShowDocumentVat", () => Fire(() => OpenVatEntryOf(d.Selected)), () => d.Selected?.InVatRegister == true,
            hint: d.Selected is { InVatRegister: not true } ? "Dokument jest poza ewidencją VAT." : "Otwiera wiersz dokumentu w ewidencji VAT. „Zamknij” wraca do listy dokumentów.")
    ];

    // Kliknięcie „Tak” w kolumnach „W księdze” i „W ewidencji VAT”.
    public Task OpenDocumentLink(DocumentListItem row, string column) => column switch
    {
        "InLedger" => OpenLedgerOf(row),
        "InVatRegister" => OpenVatEntryOf(row),
        _ => Task.CompletedTask
    };

    public async Task OpenLedgerOf(DocumentListItem? row)
    {
        if (row is null || !CanLeaveDocuments(() => _ = OpenLedgerOf(row)) || api is not { } client || selectedCompany is not { } company || documents is not { } list) return;
        (int Id, int Period)[] ledger = [], revenues = [];
        var read = false;
        await Run(async () =>
        {
            ledger = [.. (await client.KpirState(company.CompanyId, row.Id)).Entries.Select(x => (x.Id, x.Entry.Period)).Order()];
            if (ledger.Length == 0) revenues = [.. (await client.RevenueState(company.CompanyId, row.Id)).Entries.Select(x => (x.Id, x.Entry.Period)).Order()];
            read = true;
        });
        if (!read || documents != list) return;
        var entries = ledger.Length > 0 ? ledger : revenues;
        if (entries.Length == 0) { await NoEntry(list, "Tego dokumentu nie ma już w księdze ani w ewidencji przychodów — odświeżono listę."); return; }
        var entry = entries.MinBy(x => (x.Period, x.Id));
        if (ledger.Length > 0)
        {
            await LeaveDocuments(list, entry.Period, OpenKpir);
            if (kpir is not { } screen) return;
            if (screen.Rows.All(x => x.Item.Id != entry.Id)) await ClearFilters(KpirViewModel.TableId);
            screen.ShowEntry(entry.Id);
            if (screen.Current?.Item.Id != entry.Id) return;
        }
        else
        {
            await LeaveDocuments(list, entry.Period, OpenRevenue);
            if (revenue is not { } screen) return;
            if (screen.Rows.All(x => x.Item.Id != entry.Id)) await ClearFilters(RevenueViewModel.TableId);
            screen.ShowEntry(entry.Id);
            if (screen.Current?.Item.Id != entry.Id) return;
        }
        ReportOthers(row, entries.Select(x => x.Period), entry.Period);
    }

    public async Task OpenVatEntryOf(DocumentListItem? row)
    {
        if (row is null || !CanLeaveDocuments(() => _ = OpenVatEntryOf(row)) || api is not { } client || selectedCompany is not { } company || documents is not { } list) return;
        VatRegisterEntryItem[]? entries = null;
        await Run(async () => entries = (await client.VatEntryState(company.CompanyId, row.Id)).Entries);
        if (entries is null || documents != list) return;
        if (entries.Length == 0) { await NoEntry(list, "Tego dokumentu nie ma już w ewidencji VAT — odświeżono listę."); return; }
        // Nabycie z VAT należnym ma wiersz po obu stronach — najpierw strona samego dokumentu.
        var entry = entries.OrderBy(x => x.Register != row.Direction).ThenBy(x => x.Period).ThenBy(x => x.Id).First();
        await LeaveDocuments(list, entry.Period, () => OpenVatRegisters(entry.Register));
        if (vatRegisters is not { } screen) return;
        if (!await screen.ShowEntry(entry.Id))
        {
            await ClearFilters(screen.TableId);
            if (!await screen.ShowEntry(entry.Id)) { Report("Nie znaleziono wiersza dokumentu w ewidencji — użyj „Odśwież”."); return; }
        }
        ReportOthers(row, entries.Select(x => x.Period), entry.Period);
    }

    private bool CanLeaveDocuments(Action again)
    {
        if (busy) { Report("Trwa inna operacja — otwórz wpis po jej zakończeniu."); return false; }
        if (!HasUnsavedChanges) return true;
        RequestDiscard(() => { documents?.DropPending(); again(); });
        return false;
    }

    private async Task NoEntry(DocumentsViewModel list, string text) { await list.Search(); Report(text); }

    // Ekran ewidencji otwiera się w miesiącu wpisu; okres pracy wraca do poprzedniego razem z listą dokumentów.
    private Task LeaveDocuments(DocumentsViewModel list, int period, Func<Task> open)
    {
        var before = workingPeriod;
        keptDocuments = list; keptPeriod = before;
        workingPeriod = (period, period);
        try { return open(); }
        finally
        {
            keptDocuments = null;
            if (documents == list) workingPeriod = before; // przejście odmówione
        }
    }
    private (int From, int To)? keptPeriod;

    private Func<Task> ReturnToDocuments(DocumentsViewModel list)
    {
        var before = keptPeriod;
        return () =>
        {
            if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
            CancelContractorLoading(); ClearNavigationDrafts();
            workingPeriod = before;
            Show(ActiveScreen.DocumentArea);
            documents = list;
            ChangedAll();
            return list.Returned();
        };
    }

    private void ReportOthers(DocumentListItem row, IEnumerable<int> periods, int shown)
    {
        var all = periods.ToArray();
        if (all.Length < 2) return;
        var others = all.Where(x => x != shown).Distinct().Order().Select(ClosedPeriodAreas.Month).ToArray();
        Report($"Dokument {row.Number ?? $"nr {row.Id}"} ma w ewidencji {all.Length} {(all.Length is 2 or 3 or 4 ? "wpisy" : "wpisów")}" +
            (others.Length == 0 ? " w tym miesiącu — pokazano pierwszy." : $" — pokazano pierwszy, pozostałe miesiące: {string.Join(", ", others)}."));
    }
}
