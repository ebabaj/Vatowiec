using Avalonia.Input;

namespace Vatowiec.Desktop;

// ADR-092 §3.5: Enter i Tab należą do komórek tabeli (ConfigurableTable), a rekord z zaznaczonego wiersza otwiera Ctrl+O — na każdym
// ekranie tak samo. W trakcie edycji komórki skrót nie działa, żeby nie porzucić wpisywanej wartości.
public static class TableKeys
{
    public static bool IsOpen(KeyEventArgs e) => e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control && e.Source is not Avalonia.Controls.TextBox;

    // ADR-079 §16: kopiowanie aktywnej komórki. Dokładnie Ctrl — prawy Alt to w Windows Ctrl+Alt, a z C wpisuje „ć”.
    public static bool IsCopy(KeyEventArgs e) => e.Key is Key.C or Key.Insert && e.KeyModifiers == KeyModifiers.Control;
}
