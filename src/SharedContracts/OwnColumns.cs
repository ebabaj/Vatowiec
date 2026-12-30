namespace Vatowiec.SharedContracts;

// ADR-089 §5: pole własne jako kolumna tabeli. Definicje tabel są stałe, a pola dodaje administrator, więc kolumny własne dokłada się do definicji
// w chwili odczytu — tak samo na serwerze i w programie. Kod kolumny to „Own:” i nazwa pola.
public static class OwnColumns
{
    private const string Prefix = "Own:";

    public static bool Is(string? column) => column?.StartsWith(Prefix, StringComparison.Ordinal) == true;
    public static string Id(string name) => Prefix + name;
    public static string Name(string column) => column[Prefix.Length..];

    // Miejsce pól własnych pokazywanych w tabeli; null — tabela ich nie ma.
    public static string? PlaceOf(string? tableId) => tableId switch
    {
        "KpirEntries" => OwnFieldPlaces.Kpir,
        "RevenueEntries" => OwnFieldPlaces.Revenue,
        "Assets" => OwnFieldPlaces.Asset,
        "Contractors" => OwnFieldPlaces.Contractor,
        "ContractorAddresses" => OwnFieldPlaces.Address,
        "ContractorContacts" => OwnFieldPlaces.Contact,
        "ContractorBankAccounts" => OwnFieldPlaces.BankAccount,
        "Documents" => OwnFieldPlaces.Document,
        "DocumentLines" => OwnFieldPlaces.DocumentLine,
        VatEntryTable.SaleTableId or VatEntryTable.PurchaseTableId => OwnFieldPlaces.VatEntry,
        "KpirInventories" => OwnFieldPlaces.Inventory,
        _ when tableId == TableCatalog.DictionaryId("Products") => OwnFieldPlaces.Product,
        _ when tableId == TableCatalog.DictionaryId("ProductGroups") => OwnFieldPlaces.ProductGroup,
        _ => null
    };

    public static TableDefinition With(TableDefinition table, IEnumerable<OwnField>? fields)
    {
        var place = PlaceOf(table.Id);
        var last = table.Columns.Max(x => x.Order);
        TableColumn[] own = place is null ? [] : [.. (fields ?? []).Where(x => x.Place == place).Select((x, i) => Column(x, last + 1 + i))];
        return own.Length == 0 ? table : table with { Columns = [.. table.Columns, .. own] };
    }

    private static TableColumn Column(OwnField x, int order) => new(Id(x.Name), x.Label, x.Kind switch { OwnFieldKinds.Amount => "Decimal", OwnFieldKinds.Date => "Date", _ => "Text" }, order, true,
        Format: x.Kind switch { OwnFieldKinds.Amount => "#,##0.00######", OwnFieldKinds.Date => "dd.MM.yyyy", _ => null }, Width: x.Kind is OwnFieldKinds.Amount or OwnFieldKinds.Date ? 120 : 180,
        Hint: "Pole własne dodane przez administratora (Ustawienia instalacji → Pola własne).", Choices: x.Kind == OwnFieldKinds.Choice ? x.Options : null);

    // Pole odtworzone z kolumny — tabela, która nie czyta osobno listy pól, sprawdza nim wpisaną wartość.
    public static OwnField Field(string place, TableColumn x) => new(place, Name(x.Id), x.Label,
        x.Choices is not null ? OwnFieldKinds.Choice : x.DataType switch { "Decimal" => OwnFieldKinds.Amount, "Date" => OwnFieldKinds.Date, _ => OwnFieldKinds.Text }, x.Choices);

    public static object? Cell(OwnValue[]? values, string column)
    {
        var name = Name(column);
        return values?.FirstOrDefault(x => x.Name == name) is not { IsEmpty: false } found ? null : found.Amount ?? (object?)found.Date ?? found.Text;
    }
}
