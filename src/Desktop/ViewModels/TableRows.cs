using System.Collections.ObjectModel;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.22: podmiana wiersza tabeli po zapisie komórki. Lista tworzy wtedy wiersz od nowa, a tabela (ConfigurableTable) oddaje nowemu
// kursor i otwartą komórkę z wpisanym tekstem — użytkownik pisze dalej, jakby nic się nie stało. Wiersze podmieniamy wyłącznie tędy.
public static class TableRows
{
    // Tabele otwartych okien; zdarzenie dotyczy tylko wątku okien, bo wiersze zmienia się wyłącznie na nim.
    [ThreadStatic] private static Action<object, int>? replacing;
    public static event Action<object, int> Replacing { add => replacing += value; remove => replacing -= value; }

    public static void Replace<T>(ObservableCollection<T> rows, int index, T fresh)
    {
        replacing?.Invoke(rows, index);
        rows[index] = fresh;
    }

    // Cała lista z nowego odczytu gubi zaznaczenie — po pokazaniu nowych wierszy ekran podaje, który ma być zaznaczony.
    [ThreadStatic] private static Action<object, object>? refreshed;
    public static event Action<object, object> Refreshed { add => refreshed += value; remove => refreshed -= value; }
    public static void Select(object rows, object? current) { if (current is not null) refreshed?.Invoke(rows, current); }
}
