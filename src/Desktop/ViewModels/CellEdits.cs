namespace Vatowiec.Desktop.ViewModels;

// Run może odmówić rozpoczęcia operacji albo obsłużyć wyjątek bez przekazania go wywołującemu.
internal sealed class CellEdits(Func<Func<Task>, Task> run, Action<string> report)
{
    public IReadOnlyDictionary<string, TableCellState> States { get; private set; } = new Dictionary<string, TableCellState>();

    public async Task Write(object row, string column, string? text, Action changed, Func<Task> write)
    {
        var key = MainViewModel.CellKey(row, column);
        void Set(TableCellState? state)
        {
            var next = new Dictionary<string, TableCellState>(States);
            if (state is null) next.Remove(key); else next[key] = state;
            States = next;
            changed();
        }
        var started = false;
        var saving = new TableCellState("Saving", text, "Trwa zapis…");
        await run(async () =>
        {
            started = true;
            Set(saving);
            try
            {
                await write();
                if (ReferenceEquals(States.GetValueOrDefault(key), saving)) Set(null);
            }
            catch
            {
                if (ReferenceEquals(States.GetValueOrDefault(key), saving))
                    Set(new("Error", text, "Brak potwierdzenia zapisu. Sprawdź dane przed ponowieniem."));
                throw;
            }
        });
        if (started) return;
        const string message = "Nie rozpoczęto zapisu. Wpisana wartość pozostała w komórce. Ponów po zakończeniu bieżącej operacji.";
        Set(new("Error", text, message));
        report(message);
    }
}
