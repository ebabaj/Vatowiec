namespace Vatowiec.Desktop.ViewModels;

// ADR-057: lista doczytywana porcjami. Kolejna porcja zaczyna się od ostatniego wczytanego wiersza: gdy serwer podaje w tym miejscu
// inny, ktoś w tym czasie dodał, usunął albo przesunął wiersze i na liście mogą być powtórzenia albo braki (Shifted). Na ekranie
// wystarczy odświeżenie, ale takiej listy nie zapisuje się do arkusza (ADR-094).
public sealed class TableChunks
{
    public const int Size = MainViewModel.TableChunk;

    public bool Shifted { get; private set; }
    public bool More { get; private set; }

    public static int Offset(int start) => Math.Max(0, start - 1);

    // found — odpowiedź na zapytanie od Offset(start) o Size + 1 wierszy; isLast — czy to ostatni wczytany wiersz listy.
    public T[] Accept<T>(T[] found, int start, Func<T, bool> isLast)
    {
        More = found.Length > Size;
        if (start == 0) { Shifted = false; return [.. found.Take(Size)]; }
        if (found.Length > 0 && isLast(found[0])) return [.. found.Skip(1).Take(Size - 1)];
        Shifted = true;
        return [.. found.Take(Size)];
    }
}
