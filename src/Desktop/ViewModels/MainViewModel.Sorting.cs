using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-057 krok 2: sortowanie kliknięciem nagłówka i doczytywanie wierszy przy przewijaniu.
// Sortowanie pamiętamy na czas pracy z firmą (zmiana firmy je czyści).
public sealed partial class MainViewModel
{
    // Liczba wierszy doczytywanych naraz przy przewijaniu (zastępuje strony 25/50/100/200).
    public const int TableChunk = 100;
    private readonly Dictionary<string, TableSort[]> tableSorts = new(StringComparer.Ordinal);

    public TableSort[] ContractorSort => SortOf("Contractors");
    public TableSort[] CurrencySort => SortOf("Currencies");
    public TableSort[] RateSort => SortOf("CurrencyRates");
    public TableSort[] DocumentSort => SortOf("Documents");
    public TableSort[] KsefSort => SortOf("KsefInvoices");
    public TableSort[] DictionarySort => SortOf(DictionaryTableId);
    public TableSort[] UserSort => SortOf("Users");
    public TableSort[] VatImportSort => SortOf("VatImports");
    public TableSort[] SortOf(string tableId) => tableSorts.TryGetValue(tableId, out var sort) ? sort : [];

    public Task ChangeSort(string tableId, string columnId, bool add)
    {
        if (busy || !TableOpen(tableId)) return Task.CompletedTask;
        if (!ColumnsOf(tableId).Any(c => c.Id == columnId)) return Task.CompletedTask;
        tableSorts[tableId] = TableSorts.Toggle(SortOf(tableId), columnId, add);
        NotifyTableState();
        return ReloadTable(tableId);
    }

    // ADR-079 §18: czym sortuje nagłówek — jeden wybór dla wszystkich tabel, zapamiętany lokalnie dla API/loginu (domyślnie pojedyncze kliknięcie).
    public bool SortsOnDoubleClick { get; private set; }
    public Task SetSortOnDoubleClick(bool on)
    {
        if (on == SortsOnDoubleClick) return Task.CompletedTask;
        // Pozostałe okna tego samego logowania mają od razu działać tak samo.
        foreach (var window in SessionWindows.Append(this)) { window.SortsOnDoubleClick = on; window.Changed(nameof(SortsOnDoubleClick)); }
        if (signedInLoginTarget is { } target && session != null)
            try { SaveLoginProfile(ProfileFor(target) with { SortOnDoubleClick = on ? true : null }); }
            catch (LocalLoginStorageException) { /* Wybór działa do końca sesji okna. */ }
        return Task.CompletedTask;
    }
    private void ApplySortPreference(LoginTarget target)
    {
        SortsOnDoubleClick = loginPreferences.Find(target)?.SortOnDoubleClick ?? false;
        Changed(nameof(SortsOnDoubleClick));
    }

    private void ResetTableSorts()
    {
        tableSorts.Clear();
        NotifyTableState();
    }

    // Sortowanie listy w pamięci (pełny słownik walut): puste na końcu, tekst według polskich reguł.
    public static T[] SortLocally<T>(IEnumerable<T> rows, TableSort[] sort, Func<T, string, object?> value)
    {
        var result = rows.ToArray();
        if (sort.Length == 0) return result;
        var culture = CultureInfo.GetCultureInfo("pl-PL").CompareInfo;
        int Compare(object? a, object? b)
        {
            var emptyA = a is null || a is string { Length: 0 }; var emptyB = b is null || b is string { Length: 0 };
            if (emptyA || emptyB) return emptyA == emptyB ? 0 : emptyA ? 1 : -1;
            return a is string x && b is string y ? culture.Compare(x, y, CompareOptions.IgnoreCase) : Comparer<object>.Default.Compare(a, b);
        }
        return result.Select((row, index) => (row, index)).OrderBy(x => x, Comparer<(T row, int index)>.Create((a, b) =>
        {
            foreach (var item in sort)
            {
                var left = value(a.row, item.Column); var right = value(b.row, item.Column);
                var empty = (left is null || left is string { Length: 0 }) != (right is null || right is string { Length: 0 });
                var order = Compare(left, right);
                // Puste zawsze na końcu, także przy sortowaniu malejącym.
                if (order != 0) return item.Descending && !empty ? -order : order;
            }
            return a.index.CompareTo(b.index);
        })).Select(x => x.row).ToArray();
    }
}
