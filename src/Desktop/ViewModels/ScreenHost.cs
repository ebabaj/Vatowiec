using System.Text.Json;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Stabilizacja 3 (§12): wspólne usługi okna dla modeli ekranów wydzielonych z MainViewModel — jawnie,
// bez przekazywania całego MainViewModel. Zachowanie jak przed wydzieleniem: jedno wykonanie naraz z obsługą
// błędów i sesji (Run), komunikat na pasku, odświeżenie okna (także panelu operacji) i pytanie o porzucenie zmian.
public sealed record ScreenHost(
    Func<Func<Task>, Task> Run,
    Action<string> Report,
    Action ChangedAll,
    Func<bool> IsBusy,
    Func<bool> IsDiscardPrompt,
    Action<Action> RequestDiscard);

// Sortowanie i autofiltr jednej tabeli ekranu (ADR-057); stan tabel trzyma MainViewModel.
public sealed record TableAccess(Func<TableSort[]> Sort, Func<TableFilter[]> Filters)
{
    public string FilterKey => JsonSerializer.Serialize(Filters());
}
