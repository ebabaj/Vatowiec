using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-085 §3.2: zakładka „Ewidencja przychodów” dokumentu (firma na ryczałcie) — wspólny przebieg w DocumentLedgerViewModel,
// tu wywołania API i pola ewidencji. Definition służy też wpisowi bez dokumentu na ekranie ewidencji.
public sealed class DocumentRevenueViewModel(IVatowiecApiClient api, Guid companyId, int documentId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report, DateOnly? issueDate = null)
    : DocumentLedgerViewModel<RevenueEntryDraft>(Definition, RevenueTexts, canEdit, run, report, issueDate, "revenue_entry_conflict", new(api, companyId, OwnFieldPlaces.Revenue))
{
    private static readonly LedgerTexts RevenueTexts = new("Revenue",
        "Dokumentu nie ma w ewidencji przychodów. Nic nie trafia do ewidencji samo — użyj „Do ewidencji”.",
        "Do ewidencji", "Propozycja wpisu: stawka ryczałtu z kategorii księgowej pozycji, a bez niej — stawka podstawowa firmy. Nic nie zapisuje.",
        "Propozycja wpisu do ewidencji przychodów (nic nie jest jeszcze zapisane — sprawdź miesiąc, daty i kwoty według stawek)",
        "Pusty wpis z datą wystawienia dokumentu — kwoty według stawek wpisujesz sam.", "Zapisz w ewidencji", "Wycofaj z ewidencji",
        "Wpisz kwoty przy stawkach ryczałtu i zapisz.", "Zapisano wpis w ewidencji przychodów.", "Zapisano w ewidencji przychodów", "Zapisano zmianę wpisu ewidencji.",
        "Wpis ewidencji nie ma zmian do zapisania.", "Wpis wycofano z ewidencji przychodów. Dokument zostaje; zmiana jest w historii.");

    public static readonly LedgerDefinition<RevenueEntryDraft> Definition = new(TableCatalog.RevenueEntries,
        ["Period", "EntryDate", "RevenueDate", "ProofNumber", "CounterpartyCountryCode", "CounterpartyTaxId", .. RevenueRecordRules.RateColumns.Keys, RevenueRecordRules.OtherRates, "Notes"],
        Text, RevenueViewModel.Changed,
        x => KpirEntryKinds.Label(x.EntryKind) + " wpis" + (x.KsefNumber is { Length: > 0 } ksef ? $" · numer KSeF {ksef}" : ""),
        x => $"Ogółem przychód: {DocumentText.Amount(x.Total)}",
        x => x.Validate(), x => x.Period, date => new RevenueEntryDraft(date.Year * 100 + date.Month, date, [], DateOnly.FromDateTime(DateTime.Today), KpirEntryKinds.Manual));

    // Firma w miesiącu dokumentu prowadzi ewidencję przychodów — wtedy zakładka jest widoczna także bez wpisu.
    public bool KeepsRecords { get; private set; }

    public Task Apply(RevenueDocumentEntries state)
    {
        KeepsRecords = state.KeepsRecords;
        return Accept(Items(state));
    }

    private static LedgerItem<RevenueEntryDraft>[] Items(RevenueDocumentEntries state) =>
        [.. state.Entries.Select(x => new LedgerItem<RevenueEntryDraft>(x.Id, x.RowVersion, x.Lp, x.Entry))];

    protected override async Task<LedgerItem<RevenueEntryDraft>[]> ReadEntries() => Items(await api.RevenueState(companyId, documentId));

    protected override async Task<LedgerProposal<RevenueEntryDraft>> ReadProposal()
    {
        var x = await api.RevenuePropose(companyId, documentId);
        return new(x.DocumentRowVersion, x.Entries, x.Blocking, x.Info);
    }

    protected override async Task<LedgerItem<RevenueEntryDraft>[]> WriteEntries(Guid operation, string documentRowVersion, RevenueEntryDraft[] drafts) =>
        Items(await api.RevenueSave(companyId, documentId, new RevenueSaveRequest(operation, documentRowVersion, drafts)));

    protected override Task UpdateEntry(LedgerItem<RevenueEntryDraft> item, RevenueEntryDraft draft) =>
        api.UpdateRevenueEntry(companyId, item.Id, new RevenueUpdateRequest(item.RowVersion, draft));

    protected override async Task<LedgerItem<RevenueEntryDraft>[]> RemoveEntry(LedgerItem<RevenueEntryDraft> item)
    {
        await api.WithdrawRevenueEntry(companyId, item.Id, item.RowVersion);
        return await ReadEntries();
    }

    public static string Text(RevenueEntryDraft entry, string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(entry.Period),
        "EntryDate" => DocumentText.Date(entry.EntryDate, ""),
        "RevenueDate" => DocumentText.Date(entry.RevenueDate, ""),
        "ProofNumber" => entry.ProofNumber ?? "",
        "CounterpartyCountryCode" => entry.CounterpartyCountryCode ?? "",
        "CounterpartyTaxId" => entry.CounterpartyTaxId ?? "",
        "Notes" => entry.Notes ?? "",
        RevenueRecordRules.OtherRates => RevenueRecordRules.OtherRatesText(entry.Amounts) ?? "",
        _ when RevenueRecordRules.RateColumns.TryGetValue(column, out var rate) => DocumentText.Amount(entry.Amount(rate)),
        _ => ""
    };
}
