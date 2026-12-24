namespace Vatowiec.DatabaseTools;

// Bazy testowe jednego przebiegu. Usunąć wolno bazę, którą ten przebieg sam utworzył, albo ze znacznikiem bazy testowej. Baza bez dowodu
// własności zostaje i jest zgłaszana — także gdy przygotowanie przerwało się między utworzeniem bazy a zapisem znacznika.
public sealed class TestDatabaseSet(IReadOnlyList<string> names, Func<string, Task<bool>> exists, Func<string, Task<bool>> isMarked,
    Func<string, Task> create, Func<string, Task> mark, Func<string, Task> drop, Action<string> report)
{
    private readonly HashSet<string> created = new(StringComparer.Ordinal);

    public async Task Prepare()
    {
        // Najpierw wszystkie zastane bazy: obca zatrzymuje przebieg, zanim cokolwiek się zmieni.
        foreach (var name in names)
            if (await exists(name) && !await isMarked(name)) throw new InvalidOperationException($"Niepotwierdzone przeznaczenie {name}; nie będzie zmieniana ani usuwana.");
        foreach (var name in names)
        {
            if (await exists(name)) await drop(name);
            await create(name);
            created.Add(name);
            await mark(name);
        }
    }

    // Każda baza osobno: błąd przy jednej nie zatrzymuje pozostałych. Zwraca nazwy, które zostały.
    public async Task<IReadOnlyList<string>> Cleanup()
    {
        var left = new List<string>();
        foreach (var name in names)
        {
            try
            {
                if (!await exists(name)) continue;
                if (created.Contains(name) || await isMarked(name)) { await drop(name); created.Remove(name); continue; }
                report($"Baza {name} nie ma znacznika i nie utworzył jej ten przebieg — zostaje. Sprawdź ją ręcznie.");
            }
            catch (Exception error) { report($"Nie usunięto bazy testowej {name} ({error.GetType().Name})."); }
            left.Add(name);
        }
        return left;
    }
}
