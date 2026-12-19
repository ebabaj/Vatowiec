using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-089 §5: pola własne kontrahenta — w formularzu karty i w podglądzie (tylko wypełnione). Nowy kontrahent dostaje je po pierwszym zapisie.
public sealed partial class ContractorCardViewModel
{
    private readonly OwnFieldTable own;
    public OwnValueInput[] OwnInputs { get; private set; } = [];
    public bool HasOwnFields => OwnInputs.Length > 0;

    private void ShowOwn() => OwnInputs = editor is { IsNew: false } saved ? own.Inputs(saved.Id, host.ChangedAll) : [];

    // Odmowa albo awaria odczytu nie może wyglądać jak brak pól.
    private async Task LoadOwn()
    {
        OwnInputs = [];
        if (editor is not { IsNew: false } saved) return;
        try { await own.Read(saved.Id); }
        catch (ApiException error) { host.Report("Nie wczytano pól własnych kontrahenta: " + error.Message); return; }
        ShowOwn();
    }

    private async Task SaveOwn(int id, OwnValueChange[] changes)
    {
        if (changes.Length == 0) return;
        try { await own.Save(id, changes); }
        catch (ApiException error) when (error.Code == OwnFieldTable.ConflictCode) { await LoadOwn(); throw; }
        ShowOwn();
    }

    private CardFact[] OwnFacts => [.. OwnInputs.Where(x => x.Seen is not null).Select(x => new CardFact(x.Label, OwnValueInput.Show(x.Seen)))];
}
