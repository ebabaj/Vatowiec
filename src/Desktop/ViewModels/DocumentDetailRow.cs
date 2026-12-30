using System.ComponentModel;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §3.2, §4.1: wiersz szczegółów pod listą dokumentów — pozycja albo wiersz podsumowania VAT. Komórka zapisuje się od razu
// (DocumentCellWriter), a po zapisie zmienia się w miejscu, żeby kursor został tam, gdzie był. Ostatni, pusty wiersz dopisuje nowy.
public sealed class DocumentDetailRow(bool summary, int documentId, int place) : INotifyPropertyChanged, ITableRowValues, IDefaultedValues
{
    private Func<string, object?>? cell;
    private Func<string, string?>? seen;
    private bool inKsef;
    private string[] gaps = [];
    // ADR-089 §12: wartości pól własnych pozycji.
    public OwnValue[]? OwnValues { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsSummary { get; } = summary;
    public int DocumentId { get; } = documentId;
    // Miejsce wiersza w dokumencie od 1 (nie Lp. z faktury).
    public int Place { get; } = place;
    public int? Id { get; private set; }
    public bool IsNew => cell is null;
    public bool IsBeforeCorrection { get; private set; }

    public void Show(Func<string, object?>? values, Func<string, string?>? canonical, int? id, bool beforeCorrection, bool ksef, string[] missing, OwnValue[]? own = null)
    {
        OwnValues = own; cell = values; seen = canonical; Id = id; IsBeforeCorrection = beforeCorrection; inKsef = ksef; gaps = missing;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public void ShowOwn(OwnValue[] values) { OwnValues = values; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); }

    public object? Cell(string column) => OwnColumns.Is(column) ? OwnColumns.Cell(OwnValues, column) : cell?.Invoke(column);
    // Pola Tak/Nie nowego wiersza znaczą „Nie” — wybranie „Nie” nie dopisuje pozycji.
    public string? Seen(string column) => OwnColumns.Is(column) ? TableFilters.Canonical(Cell(column)) : seen is null ? column is "Annex15" or "IsBeforeCorrection" ? "false" : null : seen(column);

    // Data pozycji pokazana z nagłówka — pozycja jej nie ma, więc edycja zaczyna się od pustego pola.
    public bool IsDefault(string column) => !IsNew && column == "LineSaleDate" && Seen(column) is null;

    // Kategorie istniejącej pozycji zmieniają też podsumowanie VAT i księgę, więc mają własne pola.
    private bool IsCategory(string column) => !IsSummary && DocumentFields.Lines.Contains(column);
    public string Field(string column) => IsCategory(column) ? column : (IsSummary ? DocumentRowFields.SummaryPrefix : DocumentRowFields.LinePrefix) + column;

    // Powiązanie z towarem to klasyfikacja w VATowcu, nie treść faktury. Pola własne też nią nie są.
    public string? Lock(string column) => OwnColumns.Is(column) ? IsNew ? "Najpierw wpisz nazwę albo kwotę nowej pozycji." : null : inKsef && !IsCategory(column) && (IsSummary || column != ProductSearch.Column) ? DocumentCellWriter.KsefLockMessage
        : !IsNew ? null
        : IsSummary ? column == "VatCategory" ? null : "Najpierw wybierz kategorię VAT nowego wiersza."
        : IsCategory(column) ? "Najpierw wpisz nazwę albo kwotę nowej pozycji." : null;

    public string? Missing(string column) => IsNew || !IsCategory(column) || Seen(column) is not null ? null : DocumentCellWriter.Missing(gaps, column);

    public static string KeyPrefix(int documentId) => $"Doc:{documentId}:";
    public string Key(string column) => $"{KeyPrefix(DocumentId)}{(IsSummary ? "Summary" : "Line")}:{Place}|{column}";
}
