using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-089 §12: pola własne dokumentu i jego pozycji w formularzu. Nie są treścią dokumentu — zapisują się osobno, zaraz po nim, także przy nowym.
public sealed partial class DocumentEditor
{
    private TableColumn[] ownLineColumns = [];
    public OwnValueInput[] OwnInputs { get; private set; } = [];
    public bool HasOwnInputs => OwnInputs.Length > 0;
    private TableDefinition LineTable => ownLineColumns.Length == 0 ? TableCatalog.DocumentLines : TableCatalog.DocumentLines with { Columns = [.. TableCatalog.DocumentLines.Columns, .. ownLineColumns] };

    // Kolumny pól własnych z widoków tabel dokumentów i pozycji; wartości są w odczytanym dokumencie.
    public void UseOwn(TableColumn[] document, TableColumn[] lines)
    {
        ownLineColumns = lines;
        OwnInputs = OwnValueInput.Create(document.Select(x => OwnColumns.Field(OwnFieldPlaces.Document, x)), Response?.OwnValues, () => { Notify(nameof(IsDirty)); });
        var values = (Response?.LineOwnValues ?? []).ToLookup(x => x.RecordId, x => x.Value);
        foreach (var row in Lines.Where(x => x.Id is not null)) row.ShowOwn([.. values[row.Id!.Value]]);
    }

    public bool IsOwnChanged => OwnInputs.Any(x => x.IsChanged) || Lines.Any(x => x.IsOwnChanged);
    public bool IsContentChanged { get { try { return Snapshot() != original; } catch (ArgumentException) { return true; } } }

    // Zmiany pozycji według miejsca w dokumencie; niepasująca wartość wstrzymuje zapis całego formularza.
    public (int Index, OwnValueChange[] Changes)[] OwnLineChanges()
    {
        var fields = ownLineColumns.Select(x => OwnColumns.Field(OwnFieldPlaces.DocumentLine, x)).ToArray();
        foreach (var (row, i) in Lines.Select((x, i) => (x, i)))
            if (row.OwnValues.Select(x => fields.FirstOrDefault(f => f.Name == x.Name)?.Problem(x)).OfType<string>().FirstOrDefault() is { } problem) throw new ArgumentException($"Pozycja {i + 1}, {problem}");
        return [.. Lines.Select((x, i) => (i, x.OwnChanges())).Where(x => x.Item2.Length > 0)];
    }

    // Po zapisie samego dokumentu: wartości pól własnych, których zapis się nie udał, zostają w formularzu.
    public void KeepOwn(DocumentEditor before)
    {
        foreach (var input in OwnInputs)
            if (before.OwnInputs.FirstOrDefault(x => x.Field.Name == input.Field.Name) is { IsChanged: true } typed) (input.Text, input.Date) = (typed.Text, typed.Date);
        if (before.Lines.Count == Lines.Count)
            for (var i = 0; i < Lines.Count; i++) foreach (var change in before.Lines[i].OwnChanges()) Lines[i].SetOwn(change.Value ?? new(change.Name));
    }
}

public sealed partial class LineRow
{
    private OwnValue[] ownSeen = [];
    public OwnValue[] OwnValues { get; private set; } = [];
    public bool IsOwnChanged => OwnChanges().Length > 0;
    public void ShowOwn(OwnValue[] values) { ownSeen = OwnValues = values; }
    public void SetOwn(OwnValue value)
    {
        OwnValues = [.. OwnValues.Where(x => x.Name != value.Name), .. value.IsEmpty ? [] : new[] { value }];
        Notify(nameof(OwnValues));
    }

    public OwnValueChange[] OwnChanges() => [.. ownSeen.Concat(OwnValues).Select(x => x.Name).Distinct()
        .Select(name => new OwnValueChange(name, ownSeen.FirstOrDefault(x => x.Name == name), OwnValues.FirstOrDefault(x => x.Name == name)))
        .Where(x => x.Value is null ? x.Seen is not null : !x.Value.Same(x.Seen))];
}
