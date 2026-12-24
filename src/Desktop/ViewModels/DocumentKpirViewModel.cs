using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §4: zakładka „Księga” dokumentu — wspólny przebieg w DocumentLedgerViewModel, tu wywołania API i pola księgi.
public sealed class DocumentKpirViewModel(IVatowiecApiClient api, Guid companyId, int documentId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report, DateOnly? issueDate = null)
    : DocumentLedgerViewModel<KpirEntryDraft>(Definition, KpirTexts, canEdit, run, report, issueDate, "kpir_entry_conflict", new(api, companyId, OwnFieldPlaces.Kpir))
{
    private static readonly LedgerTexts KpirTexts = new("Kpir",
        "Dokument nie jest w księdze przychodów i rozchodów. Nic nie trafia do księgi samo — użyj „Do księgi”.",
        "Do księgi", "Propozycja wpisu z pozycji dokumentu i ich kategorii księgowych — nic nie zapisuje.",
        "Propozycja wpisu do księgi (nic nie jest jeszcze zapisane — możesz poprawić miesiąc, datę, opis i kwoty)",
        "Pusty wpis z datą wystawienia dokumentu — kwoty wpisujesz sam.", "Zapisz w księdze", "Wycofaj z księgi",
        "Wpisz kwoty w kolumnach księgi i zapisz.", "Zapisano wpis w księdze.", "Zapisano w księdze", "Zapisano zmianę wpisu księgi.",
        "Wpis księgi nie ma zmian do zapisania.", "Wpis wycofano z księgi. Dokument zostaje; zmiana jest w historii.");

    public static readonly LedgerDefinition<KpirEntryDraft> Definition = new(TableCatalog.KpirEntries,
        ["Period", "EventDate", "ProofNumber", "CounterpartyCountryCode", "CounterpartyTaxId", "CounterpartyName", "CounterpartyAddress",
            "Description", "SalesRevenue", "OtherRevenue", "PurchaseGoods", "IncidentalCosts", "Salaries", "OtherExpenses", "FreeAmount", "FreeText",
            "ResearchAmount", "ResearchDescription", "Notes"],
        Text, KpirViewModel.Changed,
        x => KpirEntryKinds.Label(x.EntryKind) + " wpis" + (x.KsefNumber is { Length: > 0 } ksef ? $" · numer KSeF {ksef}" : ""),
        x => $"Razem przychód: {DocumentText.Amount(x.TotalRevenue)}   Razem wydatki: {DocumentText.Amount(x.TotalExpenses)}",
        x => x.Validate(), x => x.Period, date => new KpirEntryDraft(date.Year * 100 + date.Month, date, KpirEntryKinds.Manual));

    private string? vatState;

    public Task Apply(KpirDocumentEntries state) => Accept(Items(state));

    private static LedgerItem<KpirEntryDraft>[] Items(KpirDocumentEntries state) => [.. state.Entries.Select(x => new LedgerItem<KpirEntryDraft>(x.Id, x.RowVersion, x.Lp, x.Entry))];

    protected override async Task<LedgerItem<KpirEntryDraft>[]> ReadEntries() => Items(await api.KpirState(companyId, documentId));

    protected override async Task<LedgerProposal<KpirEntryDraft>> ReadProposal()
    {
        var x = await api.KpirPropose(companyId, documentId);
        vatState = x.VatState;
        return new(x.DocumentRowVersion, x.Entries, x.Blocking, x.Info);
    }

    protected override async Task<LedgerItem<KpirEntryDraft>[]> WriteEntries(Guid operation, string documentRowVersion, KpirEntryDraft[] drafts) =>
        Items(await api.KpirSave(companyId, documentId, new KpirSaveRequest(operation, documentRowVersion, drafts, vatState)));

    protected override Task UpdateEntry(LedgerItem<KpirEntryDraft> item, KpirEntryDraft draft) => api.UpdateKpirEntry(companyId, item.Id, new KpirUpdateRequest(item.RowVersion, draft));

    protected override async Task<LedgerItem<KpirEntryDraft>[]> RemoveEntry(LedgerItem<KpirEntryDraft> item) => Items(await api.WithdrawKpirEntry(companyId, item.Id, item.RowVersion));

    public static string Text(KpirEntryDraft entry, string column) => column switch
    {
        "Period" => ClosedPeriodAreas.Month(entry.Period),
        "EventDate" => DocumentText.Date(entry.EventDate, ""),
        "ProofNumber" => entry.ProofNumber ?? "",
        "CounterpartyCountryCode" => entry.CounterpartyCountryCode ?? "",
        "CounterpartyTaxId" => entry.CounterpartyTaxId ?? "",
        "CounterpartyName" => entry.CounterpartyName ?? "",
        "CounterpartyAddress" => entry.CounterpartyAddress ?? "",
        "Description" => entry.Description ?? "",
        "FreeText" => entry.FreeText ?? "",
        "ResearchDescription" => entry.ResearchDescription ?? "",
        "Notes" => entry.Notes ?? "",
        _ when KpirViewModel.AmountColumns.TryGetValue(column, out var field) => DocumentText.Amount(entry.Amount(field)),
        _ => ""
    };
}
