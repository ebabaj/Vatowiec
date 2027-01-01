using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Vatowiec.Desktop.ViewModels;

// ADR-079 (uwaga właściciela 2026-12-12): komunikat na dole okna ma kolor według rodzaju — informacja (np. „Zapisano…”)
// zielona, ostrzeżenie pomarańczowe, błąd czerwony. Błędy z obsługi wyjątków (MainViewModel.Run, nieoczekiwany błąd)
// i ostrzeżenia oznaczone jawnie mają rodzaj z miejsca powstania; pozostałe teksty rozpoznaje Infer.
public enum MessageTone { Info, Warning, Error }

public static class MessageTones
{
    // Rozpoznanie zachowawcze: najpierw oznaki błędu, potem ostrzeżenia; reszta to informacja.
    private static readonly string[] ErrorMarks =
    [
        "nie można", "nie udało", "nie powiodło", "błąd", "błęd", "odmowa", "odmówiono", "brak uprawnień", "brak prawa",
        "nie masz", "konflikt", "odrzuc", "nieprawidłow", "niepoprawn", "nie znaleziono", "nie zapisano", "nie został",
        "nie została", "nie zostało", "przekroczono", "zabronion", "nieoczekiwan", "nie pozwala", "nie jest dostępn"
    ];
    private static readonly string[] WarningMarks =
    [
        "uwaga", "wymaga", "ostrzeż", "sprawdź", "nie potwierdzono", "bez zastosowania", "najpierw", "wybierz", "wpisz",
        "popraw", "nieustalon", "mogła nie", "mógł nie", "wygasł", "zablokowan", "tylko w formularzu", "zmienić można tylko",
        "uzupełnij", "potwierdź"
    ];

    public static MessageTone Infer(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return MessageTone.Info;
        var lower = text.ToLowerInvariant();
        if (ErrorMarks.Any(lower.Contains)) return MessageTone.Error;
        if (WarningMarks.Any(lower.Contains)) return MessageTone.Warning;
        return MessageTone.Info;
    }

    public static readonly IBrush InfoBrush = new ImmutableSolidColorBrush(Color.Parse("#0F6B51"));
    public static readonly IBrush WarningBrush = new ImmutableSolidColorBrush(Color.Parse("#B35C00"));
    public static readonly IBrush ErrorBrush = new ImmutableSolidColorBrush(Color.Parse("#A5281B"));

    // Uwaga pod tabelą: ostrzeżenie pomarańczowe, informacja zielona.
    public static readonly FuncValueConverter<bool, IBrush> WarningWhenTrue = new(warning => warning ? WarningBrush : InfoBrush);

    public static IBrush Brush(MessageTone tone) => tone switch
    {
        MessageTone.Error => ErrorBrush,
        MessageTone.Warning => WarningBrush,
        _ => InfoBrush
    };
}
