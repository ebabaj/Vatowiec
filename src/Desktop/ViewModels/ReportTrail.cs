using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

/// <summary>
/// ADR-090 §18.3 (polecenie właściciela 2026-12-26): droga użytkownika do błędu — ekrany, przyciski, zmieniane kolumny i chwile,
/// w których program pokazał błąd. Tylko w pamięci okna i tylko nazwy z programu: nigdy treść komunikatu, pola ani nazwa rekordu.
/// </summary>
public sealed class ReportTrail
{
    public const int Limit = 15;
    public const string ErrorShown = "Program pokazał komunikat o błędzie";
    private readonly List<string> steps = [];
    private string? place, shownError;

    public void Place(string? value)
    {
        if (value is null || value == place) return;
        place = value;
        Add(value);
    }

    public void Action(string value)
    {
        shownError = null; // ten sam komunikat po kolejnym kliknięciu to nowe zdarzenie
        Add(value);
    }

    /// <param name="error">Treść służy wyłącznie do rozpoznania, że to ciągle ten sam komunikat. Null — na ekranie nie ma błędu.</param>
    public void Error(string? error)
    {
        if (error == shownError) return;
        shownError = error;
        if (error is not null) Add(ErrorShown);
    }

    private void Add(string step)
    {
        if (steps.Count > 0 && steps[^1] == step) return;
        steps.Add(step);
        if (steps.Count > Limit) steps.RemoveAt(0);
    }

    public string Text => string.Join("\n", steps.Select((x, i) => $"{i + 1}. {x}"));

    /// <summary>Opis przycisku ze stałym napisem z programu; null, gdy napis może pochodzić z danych.</summary>
    public static string? Button(string? label, string? part = null)
    {
        // Dopisek w nawiasie to skrót klawiszowy albo liczba zaznaczonych wierszy.
        var name = label?.Split(" (")[0].Trim();
        return name is { Length: >= 3 and <= 60 } && name.Any(char.IsLetter) && !name.Any(char.IsDigit)
            ? $"Przycisk „{name}”" + (part is null ? "" : $" w okienku „{part}”") : null;
    }

    // Nazwę pola własnego nadaje użytkownik, więc jej nie podajemy.
    public static string Cell(string columnId, string label) => OwnColumns.Is(columnId) ? "Zmiana pola własnego w tabeli" : $"Zmiana w kolumnie „{label}”";
}

public sealed partial class MainViewModel
{
    public ReportTrail Trail { get; } = new();

    // Wołane przy każdym odświeżeniu ekranu albo jego operacji; powtórzenia pomija ReportTrail.
    private void FollowTrail(string? changed)
    {
        if (disposed) return;
        if (string.IsNullOrEmpty(changed) || changed.EndsWith("Operations", StringComparison.Ordinal)) Trail.Place(ReportPlace);
        if (string.IsNullOrEmpty(changed) || changed == nameof(Message)) Trail.Error(MessageTone == MessageTone.Error ? message : null);
    }
}
