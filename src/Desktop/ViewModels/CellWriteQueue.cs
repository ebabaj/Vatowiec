using System.Net.Http;

namespace Vatowiec.Desktop.ViewModels;

// ADR-079: wspólne zasady zapisu komórek tabel.
// - Zapisy jednego rekordu idą po kolei: kolejna zmiana tego samego wiersza czeka na odpowiedź poprzedniej i bierze
//   jego aktualną wersję (rowversion) w chwili wysłania — bez wyścigu odpowiedzi i bez fałszywych konfliktów.
// - Zapisy różnych rekordów nie czekają na siebie; interfejs nie jest blokowany.
// - Stany komórki: Saving (zapis w toku), Saved (zapisano — krótko), Warning (zapisano mimo ostrzeżenia),
//   Validation (wartość niepoprawna, nie wysłano), Error (serwer odrzucił), Conflict (ktoś zmienił to samo pole),
//   Unknown (brak odpowiedzi — nie wiadomo, czy zapisano). Wartość odrzucona zostaje w komórce z komunikatem.
public sealed class CellWriteQueue
{
    public const string UnknownMessage =
        "Brak potwierdzenia zapisu — nie wiadomo, czy wartość została zapisana. Odśwież listę, sprawdź wartość i w razie potrzeby wpisz ją ponownie.";
    public static readonly TimeSpan SavedVisibleFor = TimeSpan.FromSeconds(1.5);

    private readonly Dictionary<string, Task> tails = new(StringComparer.Ordinal);
    private long generation;

    // Zapis w kolejce rekordu; write wykonuje się dopiero po zakończeniu poprzednich zapisów tego rekordu.
    public Task Enqueue(string record, Func<Task> write)
    {
        Task next;
        lock (tails)
        {
            var started = generation;
            var previous = tails.GetValueOrDefault(record) ?? Task.CompletedTask;
            next = Chain(previous, () => Volatile.Read(ref generation) == started ? write() : Task.CompletedTask);
            tails[record] = next;
        }
        _ = next.ContinueWith(done => { lock (tails) if (tails.GetValueOrDefault(record) == done) tails.Remove(record); }, TaskScheduler.Default);
        return next;
    }

    // Zmiana firmy / wylogowanie: zapisy jeszcze niewysłane nie zostaną wysłane.
    public void Reset() { lock (tails) { generation++; tails.Clear(); } }

    private static async Task Chain(Task previous, Func<Task> write)
    {
        try { await previous; } catch (Exception) { /* błąd poprzedniego zapisu ma już stan w swojej komórce */ }
        await write();
    }

    // Brak odpowiedzi serwera po wysłaniu żądania (przekroczenie czasu, zerwane połączenie) — wynik nieustalony.
    public static bool IsUnknownOutcome(Exception failure) => failure is TaskCanceledException or TimeoutException or HttpRequestException;
}
