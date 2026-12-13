using System.Globalization;

namespace Vatowiec.Desktop.ViewModels;

// Uwaga właściciela 2026-12-13 (ADR-079 §13): ID nie w eksponowanym miejscu formularza, ale „z doświadczenia się przydaje” —
// dyskretnie na pasku stanu ID zaznaczonego rekordu każdej tabeli: wiersza rejestru VAT, pozycji dokumentu, kontrahenta itd.
// Okno zgłasza zaznaczenie z dowolnej listy (MainWindow — SelectionChanged/GotFocus); tekst liczymy tu, bez wiedzy o kontrolkach.
public sealed partial class MainViewModel
{
    private object? statusRecord;

    public void ShowRecord(object? row)
    {
        statusRecord = row;
        Changed(nameof(StatusRecordText));
    }

    private void ForgetRecord()
    {
        statusRecord = null;
        Changed(nameof(StatusRecordText));
    }

    public string StatusRecordText
    {
        get
        {
            // Formularz dokumentu: zawsze ID dokumentu, a przy zaznaczonej pozycji — także ID pozycji.
            if (screen == ActiveScreen.DocumentArea && documents?.Editor is { } editor)
            {
                var text = editor.Response is { } response ? $"ID dokumentu: {response.Id}" : "Dokument niezapisany";
                if (statusRecord is LineRow line && editor.Lines.Contains(line))
                    text += line.Id is { } id ? $" · ID pozycji: {id}" : " · pozycja niezapisana";
                return text;
            }
            return statusRecord is LineRow ? "" : RecordIdText(statusRecord) ?? "";
        }
    }

    // Identyfikator rekordu z wiersza dowolnej tabeli: własne Id, a gdy wiersz dotyczy dokumentu — także ID dokumentu
    // (np. wiersz rejestru VAT: ID wiersza i ID dokumentu; lista dokumentów do ujęcia: tylko ID dokumentu).
    // Wiersze-opakowania (Item, Detail) pokazują ID rekordu, który opakowują.
    public static string? RecordIdText(object? row)
    {
        if (row is null) return null;
        var item = Property(row, "Item") ?? Property(row, "Detail") ?? row;
        var id = Text(Property(item, "Id"));
        var document = Text(Property(item, "DocumentId"));
        if (id is null && document is null) return null;
        if (id is null) return $"ID dokumentu: {document}";
        return document is null || document == id ? $"ID: {id}" : $"ID: {id} · ID dokumentu: {document}";
    }

    private static object? Property(object value, string name) =>
        value.GetType().GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?.GetValue(value);

    private static string? Text(object? value) => value switch
    {
        null => null,
        int or long or short or byte => Convert.ToString(value, CultureInfo.InvariantCulture),
        Guid guid => guid.ToString(),
        string text when !string.IsNullOrWhiteSpace(text) => text,
        _ => null
    };
}
