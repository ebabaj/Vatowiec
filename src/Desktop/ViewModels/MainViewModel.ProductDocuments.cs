namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.32 (polecenie właściciela 2027-01-01): z kartoteki towarów i usług wprost do dokumentów z zaznaczonym towarem. Kartoteka
// zostaje w pamięci (filtr, przewinięcie, zaznaczenie) — „Zamknij” na liście dokumentów wraca do niej w tym samym stanie.
public sealed partial class MainViewModel
{
    public const string ProductsDictionary = "Products";

    // Kartoteka, do której wróci „Zamknij” — tylko w trakcie przejścia: RememberReturn zapisuje powrót do tego obiektu.
    private DocumentDictionariesViewModel? keptDictionaries;

    private WorkspaceOperation[] ProductDocumentsOperation(DocumentDictionariesViewModel s) => s.Definition?.Name != ProductsDictionary ? [] : [
        DocumentOperation("Pokaż dokumenty towaru", "ProductDocuments", () => Fire(OpenProductDocuments), () => s.Selected is not null && !s.IsEditing, gap: true,
            hint: "Pokazuje wszystkie dokumenty sprzedaży i zakupu, których pozycja jest powiązana z tym towarem, ze wszystkich miesięcy, od najnowszych. „Zamknij” wraca do tego towaru.")];

    public Task OpenProductDocuments() => documentDictionaries is { Definition.Name: ProductsDictionary, IsEditing: false, Selected: { } row }
        ? OpenDocumentsOfProduct(row.Id, row.ToString()) : Task.CompletedTask;

    private Task OpenDocumentsOfProduct(int id, string name, bool discard = false)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (!discard && HasUnsavedChanges) { RequestDiscard(() => _ = OpenDocumentsOfProduct(id, name, true)); return Task.CompletedTask; }
        // Autofiltr z poprzedniej pracy na liście dokumentów ukryłby część dokumentów towaru.
        tableFilters.Remove("Documents");
        keptDictionaries = documentDictionaries;
        try { return ShowDocuments(api, selectedCompany, product: new(id, name)); }
        finally { keptDictionaries = null; }
    }

    private Task ReturnToDictionaries(DocumentDictionariesViewModel list)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        documentDictionaries = list;
        ChangedAll();
        return list.Returned();
    }
}
