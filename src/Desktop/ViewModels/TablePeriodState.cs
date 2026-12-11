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
    public TextChoice[] Kinds { get; }
    // Jeden rodzaj daty (np. miesiąc ewidencji VAT) — bez wyboru „według:”.
    public bool HasKindChoice => Kinds.Length > 1;
    public TablePeriod Value => new(kind.Code!, from, isRange ? to : from);
    public string FromLabel => TablePeriods.MonthLabel(from);
    public string ToLabel => TablePeriods.MonthLabel(isRange ? to : from);
    public string Label => TablePeriods.Label(Value);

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

    public Task Previous() => Move(-1);
    public Task Next() => Move(1);

    private Task Move(int delta)
    {
        var next = TablePeriods.Shift(from, delta);
        if (!TablePeriods.ValidMonth(next)) return Task.CompletedTask;
        from = next;
        if (!isRange || to < from) to = from;
        else if (TablePeriods.Months(from, to) > TablePeriods.MaxMonths) to = TablePeriods.Shift(from, TablePeriods.MaxMonths - 1);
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

    private void Notify([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name == nameof(Kind) ? nameof(Kind) : string.Empty));
        if (name == nameof(Kind)) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
    }
}
