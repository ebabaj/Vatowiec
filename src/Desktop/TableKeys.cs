using Avalonia.Input;

namespace Vatowiec.Desktop;

// ADR-092 §3.5: Enter i Tab należą do komórek tabeli (ConfigurableTable), a rekord z zaznaczonego wiersza otwiera Ctrl+O — na każdym
// ekranie tak samo. W trakcie edycji komórki skrót nie działa, żeby nie porzucić wpisywanej wartości.
public static class TableKeys
{
    public static bool IsOpen(KeyEventArgs e) => e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control && e.Source is not Avalonia.Controls.TextBox;
}
