namespace Vatowiec.Desktop.ViewModels;

// ADR-079 §10: wybór pliku z dysku dla operacji z kolumny po prawej (np. „Dodaj z pliku…”, „Wybierz plik JPK…”).
// Okno dialogowe systemu podaje okno (MainWindow), model widoku dostaje tylko nazwę i treść pliku.
// TooLarge — komunikat, gdy plik przekracza MaxBytes (sprawdzane przed i po odczycie: strumień może nie znać długości).
public sealed record FilePickRequest(string Title, string TypeName, string[] Patterns, long MaxBytes, string TooLarge);

public sealed record PickedFile(string Name, byte[] Content, string? Path);

// Wynik wyboru: plik, rezygnacja użytkownika albo plik za duży (komunikat dla ekranu).
public sealed record FilePickResult(PickedFile? File, string? Rejected)
{
    public static readonly FilePickResult Cancelled = new(null, null);
}

public sealed partial class MainViewModel
{
    public Func<FilePickRequest, Task<FilePickResult>>? FilePicker { get; set; }
}
