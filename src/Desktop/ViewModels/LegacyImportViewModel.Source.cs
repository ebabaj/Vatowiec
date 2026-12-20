using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Część zapisu starego programu na ekranie: nazwa tabeli i po jednym wierszu tekstu na rekord.
public sealed record LegacySourceText(string Title, string Text);

// ADR-080 §10.8: od pozycji słownika do dokumentów (albo kontrahentów), które jej używają, i pełny zapis dokumentu ze starego programu.
public sealed partial class LegacyImportViewModel
{
    private sealed record UseScope(string Tab, HashSet<string> Keys, string Text, LegacyMappingRow Origin);

    private UseScope? scope;             // lista zawężona do rekordów jednej pozycji słownika
    private LegacySourceRecord? source;  // zapis zaznaczonego dokumentu

    private T[] Scoped<T>(T[]? items, Func<T, string> key) => items is null ? [] : scope is { } x && x.Tab == tab ? [.. items.Where(i => x.Keys.Contains(key(i)))] : items;

    public bool HasScope => scope is not null;
    public string ScopeText => scope?.Text ?? "";
    public bool CanShowUses => mapping is { Row.Records.Length: > 0 };
    public string UsesText => mapping?.Row.Kind == LegacyMappingKinds.Country ? "Pokaż kontrahentów" : "Pokaż dokumenty";
    public string? UsesTableId => mapping is not { } x ? null : x.Row.Kind == LegacyMappingKinds.Country ? ContractorsTable : DocumentsTable;

    // Pierwszy rekord jest od razu zaznaczony, a dokument — od razu z pełnym zapisem: zwykle chodzi o jeden.
    public Task ShowUses() => !CanShowUses ? Task.CompletedTask : run(async () =>
    {
        var row = mapping!.Row;
        var next = row.Kind == LegacyMappingKinds.Country ? ContractorsTab : DocumentsTab;
        scope = new(next, row.Records.ToHashSet(StringComparer.Ordinal),
            $"Tylko {(next == ContractorsTab ? "kontrahenci" : "dokumenty")} z pozycją słownika „{LegacyMappingKinds.Label(row.Kind)}: {row.Source}”.", row);
        tab = next;
        Arrange(null);
        await ReadStep();
        current = rows.FirstOrDefault();
        Edit();
        ChangedAll();
        await ReadSource();
    });

    public Task ShowAllRows()
    {
        scope = null;
        Arrange(current?.Item);
        return Task.CompletedTask;
    }

    public Task BackToMappings() => scope is not { } from ? Task.CompletedTask : run(async () =>
    {
        (scope, tab) = (null, MappingsTab);
        Arrange(null);
        await ReadStep();
        Arrange(from.Origin);
    });

    public bool CanShowSource => document is not null && !HasSource;
    public bool HasSource => source is not null;
    public LegacySourceText[] Source => source is not { } x ? [] : [.. x.Sections.Select(s => new LegacySourceText(s.Title,
        s.Rows.Length == 0 ? "brak" : string.Join(Environment.NewLine, s.Rows.Select(r => string.Join(" · ", r.Select(f => $"{f.Label}: {f.Value}"))))))];

    public Task ShowSource() => CanShowSource ? run(ReadSource) : Task.CompletedTask;

    private async Task ReadSource()
    {
        if (Batch is not { } batch || document?.Row.Key is not { } key) return;
        var value = await api.LegacyDocumentSource(companyId, batch.Id, key);
        if (document?.Row.Key != key || Batch?.Id != batch.Id) return; // w tym czasie zaznaczono inny dokument
        source = value;
        ChangedAll();
    }
}
