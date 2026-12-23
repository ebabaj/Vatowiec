using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §3.4: liczby przy zakładkach miesięcy pokazanego roku — w tle, bez blokowania pracy. Zmiana w trakcie liczenia liczy jeszcze raz.
// Brak odpowiedzi — zakładki bez liczb.
internal sealed class MonthCounter(Func<TablePeriodState> period, Func<int, int, Task<DocumentMonthCount[]>> read, Action changed)
{
    private bool again;
    public DocumentMonthCount[] Items { get; private set; } = [];
    public Task Counting { get; private set; } = Task.CompletedTask;

    public void Count()
    {
        if (!Counting.IsCompleted) { again = true; return; }
        Counting = Read();
    }

    private async Task Read()
    {
        do
        {
            again = false;
            var year = period().From / 100 * 100;
            try { Items = await read(year + 1, year + 12); }
            catch (Exception error) when (QuietRead.Failed(error)) { Items = []; }
            changed();
        } while (again);
    }
}

// Odczyt w tle, którego niepowodzenie nie przerywa pracy: ekran zostaje taki, jaki jest, a dane odświeży następny odczyt.
internal static class QuietRead
{
    public static bool Failed(Exception error) => error is ApiException or NotSupportedException or JsonException || CellWriteQueue.IsUnknownOutcome(error);

    // Podmienia tylko wiersze, które się zmieniły — lista nie traci położenia ani kursora.
    public static void Sync<T>(System.Collections.ObjectModel.ObservableCollection<T> rows, IReadOnlyList<T> fresh, Func<T, T, bool> same)
    {
        for (var i = 0; i < fresh.Count; i++)
        {
            if (i >= rows.Count) rows.Add(fresh[i]);
            else if (!same(rows[i], fresh[i])) rows[i] = fresh[i];
        }
        while (rows.Count > fresh.Count) rows.RemoveAt(rows.Count - 1);
    }
}
