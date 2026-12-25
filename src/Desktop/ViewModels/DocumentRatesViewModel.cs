using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-095 §3.9: „Uzupełnij kurs” dla zaznaczonych dokumentów w walucie obcej. Kurs dobiera wyłącznie serwer; kursu z faktury i wpisanego
// przez użytkownika nie zastępuje.
public sealed class DocumentRatesViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
    Func<string, Task<bool>> confirm, Func<bool> cellsSaving) : DocumentBatchViewModel(api, companyId, canEdit, run, report, confirm, cellsSaving)
{
    public const string TabLabel = "Uzupełnij kurs";

    public static bool Foreign(DocumentListItem row) => row.CurrencyCode is { Length: > 0 } currency && currency != "PLN";

    public string Title => $"{TabLabel} — {Documents(Rows.Length)}";
    protected override bool HasChoice => Rows.Any(Foreign);
    protected override string NothingChosen => "nie jest w walucie obcej";
    protected override string Unchanged => "kursy są już wpisane";
    protected override string[] Explained(DocumentFieldsResponse response) => [.. response.Messages.Where(x => x.StartsWith("Kurs ", StringComparison.Ordinal))];

    // Te same dokumenty po odświeżeniu listy: wynik sprawdzenia zostaje.
    public void Show(IEnumerable<DocumentListItem> documents) { Rows = [.. documents]; Changed(nameof(Title)); }

    public async Task Load()
    {
        Forget(); ChangedAll();
        if (!HasChoice) { Status = "Żaden z zaznaczonych dokumentów nie jest w walucie obcej."; return; }
        await Check();
    }

    protected override DocumentFieldsRequest? Request(DocumentListItem row) =>
        Foreign(row) ? new(Guid.NewGuid(), [new(DocumentFields.FillRates, null, null)]) : null;
}
