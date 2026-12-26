namespace Vatowiec.Desktop.ViewModels;

// ADR-079 §10: okna potwierdzeń i haseł tymczasowych dla operacji z kolumny po prawej (ekran Użytkownicy).
// Okna dialogowe tworzy okno programu (AdministrationDialogs); model widoku zna tylko wynik.
public interface IAdministrationPrompts
{
    Task<bool> Confirm(string text);
    // Pytanie z nazwanymi odpowiedziami; null — „Anuluj”.
    Task<int?> Choose(string text, string[] answers) => Task.FromResult<int?>(null);
    // null — rezygnacja; Password == null — hasło wygeneruje serwer.
    Task<TemporaryPasswordChoice?> ChooseTemporaryPassword(string action, string description);
    Task ShowTemporaryPassword(string login, string password, bool generated);
}

public sealed record TemporaryPasswordChoice(string? Password)
{
    public override string ToString() => "TemporaryPasswordChoice [redacted]";
}

public sealed partial class MainViewModel
{
    public IAdministrationPrompts? AdministrationPrompts { get; set; }
}
