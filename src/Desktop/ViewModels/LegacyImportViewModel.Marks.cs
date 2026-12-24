using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080 §10.9: zaznaczanie wielu kontrahentów albo dokumentów i jedna decyzja dla wszystkich zaznaczonych.
public sealed partial class LegacyImportViewModel
{
    private LegacyImportRow[] marked = []; // w kolejności tabeli; poza kontrahentami i dokumentami najwyżej jeden
    private LegacyImportRow? current => marked.Length > 0 ? marked[0] : null;
    private bool isArranging; // lista czyści zaznaczenie przy wymianie wierszy — to nie wybór użytkownika i nie kasuje niezapisanej decyzji

    public bool CanMarkMany => tab is ContractorsTab or ProductsTab or DocumentsTab;
    public bool HasMany => marked.Length > 1;
    public IReadOnlyList<object> Marked { get => marked; set { if (!isArranging) Mark([.. (value ?? []).OfType<LegacyImportRow>()]); } }
    public LegacyImportRow? Current { get => current; set => Mark(value is null ? [] : [value]); }

    private void Mark(LegacyImportRow[] next)
    {
        if (!CanMarkMany)
        {
            if (next.Length == 0 && rows.Contains(current)) { Changed(nameof(Marked)); return; }
            next = [.. next.Take(1)];
        }
        if (next.SequenceEqual(marked)) return;
        if (current != next.FirstOrDefault()) (endKind, closingNotes) = (null, null);
        marked = next;
        Edit();
        ChangedAll();
    }

    private object[] MarkedItems => [.. marked.Select(x => x.Item)];
    private T[] MarkedRows<T>() => [.. marked.Select(x => x.Item).OfType<T>()];
    // Zbiorcze przyciski: zaznaczone wiersze, a gdy nie zaznaczono wielu — wszystkie widoczne w tabeli.
    private IEnumerable<T> Targets<T>() => (HasMany ? marked : rows).Select(x => x.Item).OfType<T>();

    public string ManyText => !HasMany ? "" : tab == ProductsTab
        ? $"Zaznaczono towarów i usług: {Count(marked.Length)} ({States(MarkedRows<LegacyProductRow>().Select(ProductState), [.. LegacyProductStates.All.Select(LegacyProductStates.Label), "zatwierdzony"], x => x)}). „Przenieś zaznaczone” przeniesie gotowe i zatwierdzone; „do decyzji” zatwierdza się pojedynczo pod tabelą."
        : $"Zaznaczono {(tab == ContractorsTab ? "kontrahentów" : "dokumentów")}: {Count(marked.Length)} ({(tab == ContractorsTab
        ? States(MarkedRows<LegacyContractorRow>().Select(x => x.State), LegacyContractorStates.All, LegacyContractorStates.Label)
        : States(MarkedRows<LegacyDocumentRow>().Select(x => x.State), LegacyDocumentStates.All, LegacyDocumentStates.Label))}). „Nie przenoś”, „Przenoś” i „Cofnij decyzję” działają na wszystkich zaznaczonych"
            + (tab == ContractorsTab ? ", a „Przenieś zaznaczonych” przenosi gotowych spośród nich." : ".");

    private static string States(IEnumerable<string> states, IEnumerable<string> order, Func<string, string> label)
    {
        var counts = states.CountBy(x => x).ToDictionary();
        return string.Join(" · ", order.Where(counts.ContainsKey).Select(x => $"{label(x)}: {Count(counts[x])}"));
    }

    private string Unchanged(int changed) => marked.Length > changed ? $" Bez zmian: {Count(marked.Length - changed)}." : "";

    // --- Kontrahenci ---

    private static bool CanSkipRow(LegacyContractorRow x) => x.State != LegacyContractorStates.Skipped && x.Options.Any(o => o.Choice.Action == LegacyContractorActions.Skip);
    private LegacyContractorRow[] ContractorsToSkip => [.. MarkedRows<LegacyContractorRow>().Where(CanSkipRow)];
    private LegacyContractorRow[] ContractorsToUndo => [.. MarkedRows<LegacyContractorRow>().Where(x => x.IsDecided && x.State != LegacyContractorStates.Moved && x.State != LegacyContractorStates.Changed)];
    // „Przenoś”: pominięty wraca do planu programu, „do decyzji” dostaje propozycję — przy jednym zaznaczonym wybór spod tabeli.
    private LegacyContractorDecisionWrite[] ContractorsToTake => [.. MarkedRows<LegacyContractorRow>().Select(x => x.State == LegacyContractorStates.Skipped ? new LegacyContractorDecisionWrite(x.Key, null)
        : x.State == LegacyContractorStates.Decision && Wanted(x) is { } choice ? new(x.Key, choice) : null).OfType<LegacyContractorDecisionWrite>()];
    private LegacyContractorChoice? Wanted(LegacyContractorRow x) => contractor?.Row == x && contractor.Decision is { } own && own.Action != LegacyContractorActions.Skip ? own : x.Proposal;

    public bool CanSkipContractor => canImport && ContractorsToSkip.Length > 0;
    public bool CanTakeContractor => canImport && ContractorsToTake.Length > 0;
    public bool CanUndoDecision => canImport && ContractorsToUndo.Length > 0;

    public Task SkipContractor()
    {
        if (!CanSkipContractor) return Task.CompletedTask;
        var items = ContractorsToSkip;
        var done = HasMany ? $"Tylko w starym programie zostają kontrahenci: {Count(items.Length)}.{Unchanged(items.Length)}" : "Kontrahent zostaje tylko w starym programie.";
        return SaveDecisions([.. items.Select(x => new LegacyContractorDecisionWrite(x.Key, new(LegacyContractorActions.Skip)))], done);
    }

    public Task UndoDecision()
    {
        if (!CanUndoDecision) return Task.CompletedTask;
        var items = ContractorsToUndo;
        return SaveDecisions([.. items.Select(x => new LegacyContractorDecisionWrite(x.Key, null))], HasMany ? $"Cofnięto decyzje: {Count(items.Length)}.{Unchanged(items.Length)}" : "Cofnięto decyzję.");
    }

    public Task TakeContractor()
    {
        if (!CanTakeContractor) return Task.CompletedTask;
        var items = ContractorsToTake;
        var keys = items.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var rest = Unchanged(items.Length);
        return SaveDecisions(items, () => Taken(contractors!.Rows.Where(x => keys.Contains(x.Key)).Select(x => x.State).ToArray(), LegacyContractorStates.Ready, LegacyContractorStates.Decision) + rest);
    }

    // Przywrócony pominięty może jeszcze wymagać decyzji — program nie zatwierdza propozycji, której użytkownik nie widział.
    private static string Taken(string[] states, string ready, string decision)
    {
        var (done, open) = (states.Count(x => x == ready), states.Count(x => x == decision));
        var waiting = states.Length - done - open;
        return $"Do przeniesienia: {Count(done)}." + (open > 0 ? $" Do decyzji: {Count(open)} — sprawdź propozycje w kolumnie „W Vatowcu” i kliknij „Przenoś” jeszcze raz." : "")
            + (waiting > 0 ? $" Czekają: {Count(waiting)} — powód jest w kolumnie „Uwaga”." : "");
    }

    // --- Dokumenty ---

    private LegacyDocumentRow[] DocumentsToSkip => [.. MarkedRows<LegacyDocumentRow>().Where(x => x.State != LegacyDocumentStates.Skipped && x.Options.Any(o => o.Choice.Action == LegacyDocumentActions.Skip))];
    private LegacyDocumentRow[] DocumentsToUndo => [.. MarkedRows<LegacyDocumentRow>().Where(x => x.IsDecided)];
    private LegacyDocumentDecisionWrite[] DocumentsToTake => [.. MarkedRows<LegacyDocumentRow>().Select(x => x.State == LegacyDocumentStates.Skipped ? new LegacyDocumentDecisionWrite(x.Key, null)
        : x.State is LegacyDocumentStates.Decision or LegacyDocumentStates.Changed && Wanted(x) is { } choice ? new(x.Key, choice) : null).OfType<LegacyDocumentDecisionWrite>()];
    private LegacyDocumentChoice? Wanted(LegacyDocumentRow x) => document?.Row == x && document.Choice?.Choice is { } own && own.Action != LegacyDocumentActions.Skip ? own : x.Proposal;

    public bool CanSkipDocument => canImport && DocumentsToSkip.Length > 0;
    public bool CanTakeDocument => canImport && DocumentsToTake.Length > 0;
    public bool CanUndoDocument => canImport && DocumentsToUndo.Length > 0;

    public Task SkipDocument()
    {
        if (!CanSkipDocument) return Task.CompletedTask;
        var items = DocumentsToSkip;
        var done = HasMany ? $"Tylko w starym programie zostają dokumenty: {Count(items.Length)}.{Unchanged(items.Length)}" : "Dokument zostaje tylko w starym programie.";
        return SaveDocumentDecisions([.. items.Select(x => new LegacyDocumentDecisionWrite(x.Key, new(LegacyDocumentActions.Skip)))], done);
    }

    public Task UndoDocument()
    {
        if (!CanUndoDocument) return Task.CompletedTask;
        var items = DocumentsToUndo;
        return SaveDocumentDecisions([.. items.Select(x => new LegacyDocumentDecisionWrite(x.Key, null))], HasMany ? $"Cofnięto decyzje: {Count(items.Length)}.{Unchanged(items.Length)}" : "Cofnięto decyzję.");
    }

    public Task TakeDocument()
    {
        if (!CanTakeDocument) return Task.CompletedTask;
        var items = DocumentsToTake;
        var keys = items.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var rest = Unchanged(items.Length);
        return SaveDocumentDecisions(items, () => Taken(documents!.Rows.Where(x => keys.Contains(x.Key)).Select(x => x.State).ToArray(), LegacyDocumentStates.Ready, LegacyDocumentStates.Decision) + rest);
    }
}
