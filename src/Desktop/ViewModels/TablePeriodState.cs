using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-057 krok 5: wybór okresu listy — miesiąc „◀ grudzień 2026 ▶”, opcjonalnie zakres miesięcy
// i data podziału (wystawienia / operacji / wpływu). Zmiana wywołuje changed (ponowne wczytanie listy).
public sealed class TablePeriodState : INotifyPropertyChanged
{
    private readonly Func<Task> changed;
    private readonly Action<string> kindChosen;
    private int from, to;
    private bool isRange;
    private TextChoice kind;

    public TablePeriodState(string[] kinds, string? kind, Func<Task> changed, Action<string> kindChosen, DateOnly? today = null)
    {
        Kinds = [.. kinds.Select(k => new TextChoice(k, char.ToUpper(TablePeriods.KindLabel(k)[0]) + TablePeriods.KindLabel(k)[1..]))];
        this.kind = Kinds.FirstOrDefault(x => x.Code == kind) ?? Kinds[0];
        from = to = TablePeriods.Of(today ?? DateOnly.FromDateTime(DateTime.Today));
        this.changed = changed;
        this.kindChosen = kindChosen;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    // Zmiana miesięcy (nie rodzaju daty) — MainViewModel zapamiętuje okres pracy dla innych ekranów (uwaga właściciela 2026-12-13).
    public event Action<int, int>? Moved;
    public TextChoice[] Kinds { get; }
    // Jeden rodzaj daty (np. miesiąc ewidencji VAT) — bez wyboru „według:”.
    public bool HasKindChoice => Kinds.Length > 1;
    public TablePeriod Value => new(kind.Code!, from, isRange ? to : from);
    public string FromLabel => TablePeriods.MonthLabel(from);
    public string ToLabel => TablePeriods.MonthLabel(isRange ? to : from);
    public string Label => TablePeriods.Label(Value);
    // Pasek nad tabelą: zwarty zapis („11.2026”, „2026”, „01–03.2026”); pełny opis — w komunikacie pod tabelą.
    public string ShortLabel => TablePeriods.ShortLabel(from, isRange ? to : from);
    public int From => from;
    public int To => isRange ? to : from;

    public TextChoice Kind
    {
        get => kind;
        set
        {
            if (value is null || value.Code == kind.Code || Kinds.All(x => x.Code != value.Code)) return;
            kind = value; Notify(); kindChosen(value.Code!); _ = changed();
        }
    }

    // Zakres miesięcy: po włączeniu „do” zaczyna od miesiąca „od”; po wyłączeniu — znów jeden miesiąc.
    public bool IsRange
    {
        get => isRange;
        set { if (value == isRange) return; isRange = value; to = from; Notify(); _ = changed(); }
    }

    // ◀ / ▶ — jeden miesiąc albo cały zakres o jego długość (kwartał → następny kwartał, rok → następny rok).
    public Task Previous() => Move(-1);
    public Task Next() => Move(1);

    private Task Move(int direction)
    {
        var length = isRange ? TablePeriods.Months(from, to) : 1;
        var nextFrom = TablePeriods.Shift(from, direction * length);
        var nextTo = TablePeriods.Shift(isRange ? to : from, direction * length);
        if (!TablePeriods.ValidMonth(nextFrom) || !TablePeriods.ValidMonth(nextTo)) return Task.CompletedTask;
        from = nextFrom; to = nextTo;
        Notify();
        return changed();
    }

    // Zakres z dwóch kalendarzy miesięcy (od – do). Ten sam miesiąc = jeden miesiąc; odwrócona kolejność jest zamieniana.
    public Task SetRange(int first, int last)
    {
        if (first > last) (first, last) = (last, first);
        if (!TablePeriods.ValidMonth(first) || !TablePeriods.ValidMonth(last) || TablePeriods.Months(first, last) > TablePeriods.MaxMonths)
            return Task.CompletedTask;
        if (first == from && last == To) return Task.CompletedTask;
        from = first; to = last; isRange = first != last;
        Notify();
        return changed();
    }

    public Task PreviousTo() => MoveTo(-1);
    public Task NextTo() => MoveTo(1);

    private Task MoveTo(int delta)
    {
        var next = TablePeriods.Shift(to, delta);
        if (!isRange || next < from || TablePeriods.Months(from, next) > TablePeriods.MaxMonths) return Task.CompletedTask;
        to = next;
        Notify();
        return changed();
    }

    // Okres startowy ekranu (np. okres pracy z innego ekranu) — przed pierwszym wczytaniem, bez ponownego wczytania listy.
    public void Preset(int first, int last)
    {
        if (first > last) (first, last) = (last, first);
        if (!TablePeriods.ValidMonth(first) || !TablePeriods.ValidMonth(last) || TablePeriods.Months(first, last) > TablePeriods.MaxMonths) return;
        from = first; to = last; isRange = first != last;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private void Notify([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name == nameof(Kind) ? nameof(Kind) : string.Empty));
        if (name == nameof(Kind)) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
        else Moved?.Invoke(from, To);
    }
}
