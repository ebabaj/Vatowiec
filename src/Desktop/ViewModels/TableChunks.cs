namespace Vatowiec.Desktop.ViewModels;

public static class TableChunks
{
    public const int Size = MainViewModel.TableChunk;
    public static int Offset(int start) => Math.Max(0, start - 1);
}

// ADR-057: lista doczytywana porcjami. Kolejna porcja zaczyna się od ostatniego wczytanego wiersza: gdy serwer podaje w tym miejscu
// inny albo powtarza wiersz już wczytany, ktoś w tym czasie dodał, usunął albo przesunął wiersze i na liście mogą być braki (Shifted).
// Na ekranie wystarczy odświeżenie, ale takiej listy nie zapisuje się do arkusza (ADR-094). Powtórzony wiersz nie trafia na listę.
public sealed class TableChunks<T>(Func<T, long> id, Func<T, string?>? version = null)
{
    private Func<int, int, Task<T[]>>? page;

    public bool Shifted { get; private set; }
    public bool More { get; private set; }

    // found — odpowiedź na zapytanie od Offset(start) o Size + 1 wierszy; rows — wiersze już wczytane; source — to samo zapytanie
    // dla innej porcji (początek, liczba wierszy).
    public T[] Accept(T[] found, int start, IEnumerable<T> rows, Func<int, int, Task<T[]>> source)
    {
        More = found.Length > TableChunks.Size;
        page = source;
        if (start == 0) { Shifted = false; return [.. found.Take(TableChunks.Size)]; }
        var loaded = rows.Select(id).ToList();
        var follows = found.Length > 0 && id(found[0]) == loaded[^1];
        var next = (follows ? found.Skip(1).Take(TableChunks.Size - 1) : found.Take(TableChunks.Size)).ToArray();
        var fresh = next.ExceptBy(loaded, id).ToArray();
        if (!follows || fresh.Length != next.Length) Shifted = true;
        return fresh;
    }

    // Czy lista wczytana w kilku porcjach jest nadal listą serwera: czytamy ją drugi raz i porównujemy kolejność i wersje wierszy.
    // Zamiany wierszy po dwóch stronach granicy porcji nie widać przy samym doczytywaniu. Jedna porcja to jedna odpowiedź serwera,
    // więc czytamy ją ponownie tylko wtedy, gdy do wierszy dochodzi drugi odczyt, np. sumy (always).
    public async Task<bool> IsCurrent(IEnumerable<T> rows, bool always = false)
    {
        var shown = rows.Select(Key).ToArray();
        if (page is not { } read || !always && shown.Length <= TableChunks.Size) return true;
        for (var start = 0; ; start += TableChunks.Size)
        {
            var found = await read(start, TableChunks.Size + 1);
            if (!found.Take(TableChunks.Size).Select(Key).SequenceEqual(shown.Skip(start).Take(TableChunks.Size))) return false;
            if (found.Length <= TableChunks.Size) return start + found.Length == shown.Length;
        }
    }

    private (long, string?) Key(T row) => (id(row), version?.Invoke(row));
}
