using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-089 §5: pola własne jednego miejsca (księga, ewidencja przychodów, środki, kontrahent) — wartości do kolumn tabeli i pól formularza oraz zapis
// tylko zmienionych pól. Serwer zgłasza konflikt, gdy ktoś zmienił w tym czasie to samo pole.
public sealed class OwnFieldTable(IVatowiecApiClient api, Guid companyId, string place)
{
    public const string ConflictCode = "own_field_conflict";
    private readonly Dictionary<int, OwnValue[]> values = [];
    private OwnField[] fields = [];

    public string[] Columns { get; private set; } = [];
    public OwnValue[]? Of(int? recordId) => recordId is { } id ? values.GetValueOrDefault(id) : null;
    public TableDefinition With(TableDefinition table) => OwnColumns.With(table, fields);

    // Wartości wszystkich rekordów miejsca (tabela), jednego (formularz) albo pozycji karty jednego kontrahenta. Serwer bez pól własnych — brak pól.
    public async Task Read(int? recordId = null, int? contractorId = null)
    {
        OwnFieldsResponse read;
        try { read = await api.OwnFields(companyId, place, recordId, contractorId); }
        catch (NotSupportedException) { return; }
        if (recordId is { } id) values.Remove(id); else values.Clear();
        Accept(read);
    }

    private void Accept(OwnFieldsResponse read)
    {
        fields = read.Fields;
        Columns = [.. fields.Select(x => OwnColumns.Id(x.Name))];
        foreach (var x in read.Values.GroupBy(x => x.RecordId, x => x.Value)) values[x.Key] = [.. x];
    }

    public async Task Save(int recordId, OwnValueChange[] changes)
    {
        if (changes.Length == 0) return;
        var saved = await api.SaveOwnFields(companyId, place, recordId, new(changes));
        values.Remove(recordId);
        Accept(saved);
    }

    // Zapis komórki; false — wartość bez zmian.
    public async Task<bool> Write(int recordId, string column, string? text)
    {
        var field = fields.FirstOrDefault(x => OwnColumns.Id(x.Name) == column) ?? throw new ArgumentException("Administrator ukrył to pole własne. Odśwież ekran.");
        if (Change(field, Of(recordId), text) is not { } change) return false;
        await Save(recordId, [change]);
        return true;
    }

    public static OwnValueChange? Change(OwnField field, OwnValue[]? values, string? text)
    {
        var seen = values?.FirstOrDefault(x => x.Name == field.Name);
        var value = OwnValueInput.Read(field, text, out var problem);
        if (problem is not null) throw new ArgumentException(problem);
        return value.IsEmpty ? seen is null ? null : new(field.Name, seen, null) : value.Same(seen) ? null : new(field.Name, seen, value);
    }

    // ADR-089 §12: komórka tabeli, której wiersze mają wartości pól własnych z serwera. Zwraca wszystkie wartości rekordu po zapisie; null — bez zmian.
    public static async Task<OwnValue[]?> Write(IVatowiecApiClient api, Guid companyId, string place, int recordId, TableColumn column, OwnValue[]? values, string? text) =>
        Change(OwnColumns.Field(place, column), values, text) is not { } change ? null
            : [.. (await api.SaveOwnFields(companyId, place, recordId, new([change]))).Values.Select(x => x.Value)];

    public static TableColumn[] ColumnsOf(TableViewResponse view) => [.. view.Columns.Where(x => OwnColumns.Is(x.Id))];

    public OwnValueInput[] Inputs(int? recordId, Action changed) => OwnValueInput.Create(fields, Of(recordId), changed);
}
