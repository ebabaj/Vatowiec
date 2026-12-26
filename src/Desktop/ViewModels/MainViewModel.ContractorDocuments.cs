namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.21 (polecenie właściciela 2026-12-25): z kartoteki kontrahentów i z karty kontrahenta wprost do wszystkich jego
// dokumentów. „Zamknij” na liście dokumentów wraca do tego samego kontrahenta — na listę albo na kartę.
public sealed partial class MainViewModel
{
    // Powrót do kontrahenta — ustawiony tylko w trakcie przejścia, żeby zapamiętał go RememberReturn.
    private Func<Task>? contractorReturn;

    private WorkspaceOperation[] ContractorDocumentsOperation(bool gap) => !CanViewDocuments ? [] : [
        new("Dokumenty kontrahenta", new WorkspaceCommand(() => Fire(OpenContractorDocuments), () => CanInteract && DocumentsOwner is not null), "ContractorDocuments", gap,
            "Pokazuje wszystkie dokumenty tego kontrahenta, ze wszystkich miesięcy, od najnowszych. „Zamknij” wraca do kontrahenta.")];

    // Na karcie — kontrahent karty; zaznaczenie listy może być puste (karta spoza listy).
    private (int Id, string Name)? DocumentsOwner => card is { HasSavedContractor: true, Editor: { } open } ? (open.Id, open.Name)
        : selectedContractor is { } row ? (row.Id, row.Name) : null;
    public Task OpenContractorDocuments() => DocumentsOwner is { } owner ? OpenDocumentsOf(owner.Id, owner.Name) : Task.CompletedTask;

    private Task OpenDocumentsOf(int id, string name, bool discard = false)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (!discard && HasUnsavedChanges) { RequestDiscard(() => _ = OpenDocumentsOf(id, name, true)); return Task.CompletedTask; }
        // Autofiltr z poprzedniej pracy na liście dokumentów ukryłby część dokumentów kontrahenta.
        tableFilters.Remove("Documents");
        var fromCard = card is not null;
        contractorReturn = screen == ActiveScreen.Contractors ? () => ReturnToContractor(id, fromCard) : null;
        try { return ShowDocuments(api, selectedCompany, new(id, name)); }
        finally { contractorReturn = null; }
    }

    private async Task ReturnToContractor(int id, bool openCard)
    {
        reselectContractorId = id;
        await NavigateContractors();
        if (!openCard || screen != ActiveScreen.Contractors || card is not null) return;
        await Run(async () =>
        {
            if (api is null || profile is null) return;
            var row = await api.Contractor(profile.CompanyId, id);
            CheckContractorCompany(row);
            CancelContractorLoading();
            selectedContractor = row;
            card = NewCard();
            await card.Open(row, true);
        });
    }
}
