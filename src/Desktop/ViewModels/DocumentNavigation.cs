namespace Vatowiec.Desktop.ViewModels;

/// <summary>
/// Lista, z której otwarto dokument: dokumenty jej wierszy w kolejności na ekranie (z filtrami, sortowaniem i okresem), doczytanie następnej
/// porcji i zaznaczenie wiersza dokumentu. Wiersz bez dokumentu daje <c>null</c>.
/// </summary>
public sealed record DocumentListSource(Func<IEnumerable<int?>> Documents, Action<int> Select, Func<bool>? HasMore = null, Func<Task>? LoadMore = null);

// ADR-092 §11.28: „Poprzedni dokument” i „Następny dokument” formularza. Kolejność jest taka jak na liście w chwili otwarcia, a dalsze porcje dochodzą na
// końcu — zapis dokumentu (np. inna data) nie przestawia ani nie gubi pozostałych. Dokument z kilkoma wierszami (rejestr VAT) jest w niej raz.
public sealed class DocumentNavigation
{
    private readonly List<int> order = [];
    public DocumentListSource Source { get; }

    public DocumentNavigation(DocumentListSource source) { Source = source; Extend(); }

    public bool Contains(int id) => order.Contains(id);
    public bool HasPrevious(int id) => order.IndexOf(id) > 0;
    public bool HasNext(int id) => order.IndexOf(id) is >= 0 and var at && (at + 1 < order.Count || Source.HasMore?.Invoke() == true);

    public int? Previous(int id) => order.IndexOf(id) is > 0 and var at ? order[at - 1] : null;

    /// <summary>Następny dokument; na końcu wczytanej części lista doczytuje kolejną porcję. <c>null</c> — nie ma albo nie udało się doczytać.</summary>
    public async Task<int?> Next(int id)
    {
        var at = order.IndexOf(id);
        if (at < 0) return null;
        while (at + 1 >= order.Count)
        {
            if (Source.LoadMore is not { } load || Source.HasMore?.Invoke() != true) return null;
            var before = Source.Documents().Count();
            await load();
            Extend();
            if (at + 1 >= order.Count && Source.Documents().Count() <= before) return null; // odczyt się nie udał — komunikat pokazał już ekran
        }
        return order[at + 1];
    }

    /// <summary>Dokument usunięty w międzyczasie.</summary>
    public void Forget(int id) => order.Remove(id);

    private void Extend()
    {
        var known = order.ToHashSet();
        foreach (var id in Source.Documents()) if (id is { } document && known.Add(document)) order.Add(document);
    }
}
