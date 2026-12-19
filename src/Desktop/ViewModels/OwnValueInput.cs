using System.ComponentModel;
using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-089 §5: pole własne w formularzu — wartość wpisywana tekstem, datą albo wybierana z listy. Puste pole to brak wartości, nigdy zero.
public sealed class OwnValueInput(OwnField definition, OwnValue? value) : INotifyPropertyChanged
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
    private string text = Show(value);
    private DateTime? date = value?.Date?.ToDateTime(TimeOnly.MinValue);
    public event PropertyChangedEventHandler? PropertyChanged;

    public OwnField Field => definition;
    public OwnValue? Seen { get; } = value;
    public string Label => definition.Label;
    public string AutomationId => "OwnField_" + definition.Name;
    public bool IsAmount => definition.Kind == OwnFieldKinds.Amount;
    public bool IsText => definition.Kind == OwnFieldKinds.Text;
    public bool IsDate => definition.Kind == OwnFieldKinds.Date;
    public bool IsChoice => definition.Kind == OwnFieldKinds.Choice;
    // Pusta pozycja na początku — wybór można cofnąć.
    public string[] Options { get; } = ["", .. definition.Options ?? []];
    public string Text { get => text; set { if (value is null || value == text) return; text = value; Changed(); } }
    public DateTime? Date { get => date; set { if (value == date) return; date = value; Changed(); } }
    private void Changed() => PropertyChanged?.Invoke(this, new(string.Empty));

    // Kwota pokazywana bez utraty miejsc po przecinku, data po polsku.
    public static string Show(OwnValue? x) => x switch
    {
        { Amount: { } amount } => amount.ToString("#,##0.00######", Pl),
        { Date: { } day } => day.ToString("dd.MM.yyyy", Pl),
        _ => x?.Text ?? ""
    };

    // Odczyt tego, co wpisał użytkownik (formularz i komórka tabeli); problem — tekst dla użytkownika.
    public static OwnValue Read(OwnField field, string? text, out string? problem)
    {
        var clean = text?.Trim() ?? "";
        var read = new OwnValue(field.Name);
        problem = null;
        if (clean.Length == 0) return read;
        if (field.Kind == OwnFieldKinds.Amount)
        {
            if (UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(clean), out var amount)) read = read with { Amount = amount };
            else problem = $"{field.Label}: wpisz kwotę, np. 1234,56.";
        }
        else if (field.Kind == OwnFieldKinds.Date)
        {
            if (DateOnly.TryParseExact(clean, ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd"], Pl, DateTimeStyles.None, out var day)) read = read with { Date = day };
            else problem = $"{field.Label}: wpisz datę, np. 31.12.2026.";
        }
        else read = read with { Text = clean };
        problem ??= field.Problem(read);
        return read;
    }

    public OwnValue Read(out string? problem)
    {
        if (!IsDate) return Read(definition, text, out problem);
        var read = new OwnValue(definition.Name, Date: date is { } x ? DateOnly.FromDateTime(x) : null);
        problem = definition.Problem(read);
        return read;
    }

    public static OwnValueInput[] Create(IEnumerable<OwnField>? fields, IReadOnlyCollection<OwnValue>? values, Action changed)
    {
        OwnValueInput[] made = [.. (fields ?? []).Select(x => new OwnValueInput(x, values?.FirstOrDefault(v => v.Name == x.Name)))];
        foreach (var x in made) x.PropertyChanged += (_, _) => changed();
        return made;
    }

    // Wszystkie wartości formularza; null — są błędy, dopisane do listy.
    public static OwnValue[]? ReadAll(IEnumerable<OwnValueInput> inputs, List<string> errors)
    {
        var before = errors.Count;
        var values = new List<OwnValue>();
        foreach (var input in inputs)
        {
            var read = input.Read(out var problem);
            if (problem is not null) errors.Add(problem);
            else if (!read.IsEmpty) values.Add(read);
        }
        return errors.Count > before ? null : [.. values];
    }
}
