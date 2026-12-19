using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-087: wiersz dowolnej tabeli ekranu środków trwałych — środek, składnik wartości, zasady, odpis, zdarzenie, zestawienie.
public sealed class AssetRow(object item, Func<string, object?> cell) : EditorRow, ITableRowValues
{
    public object Item => item; // ID rekordu na pasku stanu
    public object? Cell(string column) => cell(column);
    // Miesiąc jako data pierwszego dnia — kolumny „MM.RRRR” sortują się i filtrują jak daty.
    public static DateOnly? Month(int? period) => period is { } x && ClosedPeriodAreas.IsPeriod(x) ? TablePeriods.First(x) : null;
}

// Składnik wartości początkowej w szkicu karty. Kwota zostaje tekstem, dopóki nie da się jej odczytać.
public sealed class AssetItemRow
{
    public string Name { get; set; } = "Cena zakupu";
    public string Amount { get; set; } = "";
    public int? DocumentId { get; init; }
    public string DocumentNumber { get; set; } = "";

    public static AssetItemRow From(AssetValueItem x) => new() { Name = x.Name, Amount = DocumentText.Format(x.Amount), DocumentId = x.DocumentId, DocumentNumber = x.DocumentNumber ?? "" };
    public AssetValueItem Build() => new(Name.Trim(), DocumentText.Decimal(Amount, Name.Trim() is { Length: > 0 } name ? name : "Składnik wartości")
        ?? throw new ArgumentException($"{(Name.Trim().Length > 0 ? Name.Trim() : "Składnik wartości")}: wpisz kwotę."), DocumentId, DocumentText.Text(DocumentNumber));

    public object? Cell(string column) => column switch { "Name" => Name, "Amount" => AssetText.Number(Amount), "DocumentNumber" => DocumentNumber, _ => null };
    public void SetCell(string column, string? text)
    {
        if (column == "Name") Name = text ?? "";
        else if (column == "Amount") Amount = AssetText.Typed(text);
        else DocumentNumber = text ?? "";
    }
}

// Odpisy sprzed prowadzenia kartoteki w programie.
public sealed class AssetOpeningRow
{
    public string Period { get; set; } = "";
    public string Amount { get; set; } = "";
    public string Cost { get; set; } = "";

    public static AssetOpeningRow From(AssetOpening x) => new() { Period = ClosedPeriodAreas.Month(x.Period), Amount = DocumentText.Format(x.Amount), Cost = DocumentText.Format(x.Cost) };
    public AssetOpening Build()
    {
        var period = AssetText.Month(Period, "Dotychczasowe odpisy, do miesiąca");
        return new(period, DocumentText.Decimal(Amount, "Dotychczasowe odpisy") ?? throw new ArgumentException($"Dotychczasowe odpisy do {Period}: wpisz sumę."),
            DocumentText.Decimal(Cost, "Dotychczasowe odpisy — koszt") ?? throw new ArgumentException($"Dotychczasowe odpisy do {Period}: wpisz, ile było kosztem (gdy nic — 0)."));
    }

    public object? Cell(string column) => column switch { "Period" => Period, "Amount" => AssetText.Number(Amount), "Cost" => AssetText.Number(Cost), _ => null };
    public void SetCell(string column, string? text)
    {
        if (column == "Period") Period = AssetText.MonthText(text, "Do miesiąca");
        else if (column == "Amount") Amount = AssetText.Typed(text);
        else Cost = AssetText.Typed(text);
    }
}

// Zasady odpisów od miesiąca. Te same pola pokazuje formularz (ostatnie zasady) i tabela wszystkich zmian.
public sealed class AssetTermsRow : EditorRow
{
    public static readonly TaxCodeChoice[] Methods = [.. DepreciationMethods.All.Select(x => new TaxCodeChoice(x, DepreciationMethods.Label(x)))];
    public static readonly TaxCodeChoice[] Frequencies = [.. DepreciationFrequencies.All.Select(x => new TaxCodeChoice(x, DepreciationFrequencies.Label(x)))];
    public static readonly TaxCodeChoice[] Limits = [new(null, "(nie wybrano)"), .. OneOffLimits.All.Select(x => new TaxCodeChoice(x, OneOffLimits.Label(x)))];
    public static readonly TaxCodeChoice[] RestMethods = [new(null, "(nie wybrano)"),
        .. new[] { DepreciationMethods.Linear, DepreciationMethods.Declining }.Select(x => new TaxCodeChoice(x, DepreciationMethods.Label(x)))];

    private string fromPeriod = "", rate = "", factor = "1", months = "", oneOffAmount = "", oneOffPeriod = "", businessShare = "100", seasonFrom = "", seasonTo = "", notes = "";
    private TaxCodeChoice? method;
    private TaxCodeChoice frequency = Frequencies[0], oneOffLimit = Limits[0], restMethod = RestMethods[0];
    private bool seasonFullRate;

    public string FromPeriod { get => fromPeriod; set { Set(ref fromPeriod, value ?? ""); Notify(nameof(Title)); } }
    public TaxCodeChoice? Method
    {
        get => method;
        // ComboBox przy wymianie ekranu oddaje null — raz wybrana metoda zostaje.
        set
        {
            if (value is null) return;
            Set(ref method, value);
            foreach (var name in new[] { nameof(UsesRate), nameof(UsesMonths), nameof(IsOneOff), nameof(IsDepreciated) }) Notify(name);
        }
    }
    public string Rate { get => rate; set => Set(ref rate, value ?? ""); }
    public string Factor { get => factor; set => Set(ref factor, value ?? ""); }
    public string Months { get => months; set => Set(ref months, value ?? ""); }
    public TaxCodeChoice Frequency { get => frequency; set { if (value is not null) Set(ref frequency, value); } }
    public TaxCodeChoice OneOffLimit { get => oneOffLimit; set { if (value is not null) Set(ref oneOffLimit, value); } }
    public string OneOffAmount { get => oneOffAmount; set => Set(ref oneOffAmount, value ?? ""); }
    public string OneOffPeriod { get => oneOffPeriod; set => Set(ref oneOffPeriod, value ?? ""); }
    public TaxCodeChoice RestMethod { get => restMethod; set { if (value is not null) Set(ref restMethod, value); } }
    public string BusinessShare { get => businessShare; set => Set(ref businessShare, value ?? ""); }
    public string SeasonFrom { get => seasonFrom; set => Set(ref seasonFrom, value ?? ""); }
    public string SeasonTo { get => seasonTo; set => Set(ref seasonTo, value ?? ""); }
    public bool SeasonFullRate { get => seasonFullRate; set => Set(ref seasonFullRate, value); }
    public string Notes { get => notes; set => Set(ref notes, value ?? ""); }

    public string Title => fromPeriod.Length == 0 ? "Amortyzacja" : $"Amortyzacja — zasady od {fromPeriod}";
    public bool IsDepreciated => method?.Code is not (null or DepreciationMethods.None);
    public bool IsOneOff => method?.Code == DepreciationMethods.OneOff;
    public bool UsesMonths => method?.Code == DepreciationMethods.Individual;
    public bool UsesRate => method?.Code is DepreciationMethods.Linear or DepreciationMethods.Declining or DepreciationMethods.OneOff;

    public static AssetTermsRow From(AssetTerms x) => new()
    {
        fromPeriod = ClosedPeriodAreas.Month(x.FromPeriod),
        method = Methods.FirstOrDefault(m => m.Code == x.Method),
        rate = DocumentText.Format(x.Rate),
        factor = DocumentText.Format(x.Factor),
        months = Whole(x.Months),
        frequency = Frequencies.FirstOrDefault(m => m.Code == x.Frequency) ?? Frequencies[0],
        oneOffLimit = Limits.FirstOrDefault(m => m.Code == x.OneOffLimit) ?? Limits[0],
        oneOffAmount = DocumentText.Format(x.OneOffAmount),
        oneOffPeriod = x.OneOffPeriod is { } period ? ClosedPeriodAreas.Month(period) : "",
        restMethod = RestMethods.FirstOrDefault(m => m.Code == x.RestMethod) ?? RestMethods[0],
        businessShare = DocumentText.Format(x.BusinessShare),
        seasonFrom = Whole(x.SeasonFrom),
        seasonTo = Whole(x.SeasonTo),
        seasonFullRate = x.SeasonFullRate,
        notes = x.Notes ?? ""
    };

    private static string Whole(int? x) => x?.ToString(CultureInfo.InvariantCulture) ?? "";

    // Nowe zasady od miesiąca zaczynają się od dotychczasowych.
    public AssetTermsRow Copy(string from) => new()
    {
        fromPeriod = from,
        method = method,
        rate = rate,
        factor = factor,
        months = months,
        frequency = frequency,
        oneOffLimit = oneOffLimit,
        oneOffAmount = oneOffAmount,
        oneOffPeriod = oneOffPeriod,
        restMethod = restMethod,
        businessShare = businessShare,
        seasonFrom = seasonFrom,
        seasonTo = seasonTo,
        seasonFullRate = seasonFullRate
    };

    // Bez metody zasad jeszcze nie ma; wpisanej wartości nie wolno przy tym po cichu zgubić.
    public AssetTerms? Build(int? from)
    {
        if (method?.Code is not { } code)
            return rate.Trim().Length + months.Trim().Length + oneOffAmount.Trim().Length + notes.Trim().Length > 0 ? throw new ArgumentException("Wybierz metodę amortyzacji.") : null;
        return new(from ?? AssetText.Month(fromPeriod, "Zasady odpisów, od miesiąca"), code, DocumentText.Decimal(rate, "Stawka"), DocumentText.Decimal(factor, "Współczynnik") ?? 1,
            DocumentText.Int(months, "Liczba miesięcy"), frequency.Code!, oneOffLimit.Code, DocumentText.Decimal(oneOffAmount, "Odpis jednorazowy"),
            string.IsNullOrWhiteSpace(oneOffPeriod) ? null : AssetText.Month(oneOffPeriod, "Miesiąc odpisu jednorazowego"), restMethod.Code,
            DocumentText.Decimal(businessShare, "Używany w działalności") ?? 100, DocumentText.Int(seasonFrom, "Sezon od miesiąca"), DocumentText.Int(seasonTo, "Sezon do miesiąca"),
            seasonFullRate, DocumentText.Text(notes));
    }

    public static TaxCodeChoice[]? ChoicesOf(string column) => column switch { "Method" => Methods, "Frequency" => Frequencies, "OneOffLimit" => Limits, "RestMethod" => RestMethods, _ => null };

    public object? Cell(string column) => column switch
    {
        "FromPeriod" => fromPeriod,
        "Method" => method?.Label,
        "Rate" => AssetText.Number(rate),
        "Factor" => AssetText.Number(factor),
        "Months" => AssetText.Number(months) is { } x ? (int)x : null,
        "Frequency" => frequency.Label,
        "OneOffLimit" => oneOffLimit.Code is null ? null : oneOffLimit.Label,
        "OneOffAmount" => AssetText.Number(oneOffAmount),
        "OneOffPeriod" => oneOffPeriod,
        "RestMethod" => restMethod.Code is null ? null : restMethod.Label,
        "BusinessShare" => AssetText.Number(businessShare),
        "SeasonFrom" => AssetText.Number(seasonFrom) is { } x ? (int)x : null,
        "SeasonTo" => AssetText.Number(seasonTo) is { } x ? (int)x : null,
        "SeasonFullRate" => seasonFullRate,
        "Notes" => notes,
        _ => null
    };

    public void SetCell(string column, string? text)
    {
        if (ChoicesOf(column) is { } choices)
        {
            var chosen = choices.FirstOrDefault(x => x.Code == DocumentText.Text(text) || string.Equals(x.Label, text?.Trim(), StringComparison.CurrentCultureIgnoreCase))
                ?? throw new ArgumentException("Wybierz pozycję z listy.");
            switch (column)
            {
                case "Method": Method = chosen; break;
                case "Frequency": Frequency = chosen; break;
                case "OneOffLimit": OneOffLimit = chosen; break;
                default: RestMethod = chosen; break;
            }
            return;
        }
        switch (column)
        {
            case "FromPeriod": FromPeriod = AssetText.MonthText(text, "Od miesiąca"); break;
            case "Rate": Rate = AssetText.Typed(text); break;
            case "Factor": Factor = AssetText.Typed(text); break;
            case "Months": Months = AssetText.Typed(text); break;
            case "OneOffAmount": OneOffAmount = AssetText.Typed(text); break;
            case "OneOffPeriod": OneOffPeriod = string.IsNullOrWhiteSpace(text) ? "" : AssetText.MonthText(text, "Miesiąc odpisu jednorazowego"); break;
            case "BusinessShare": BusinessShare = AssetText.Typed(text); break;
            case "SeasonFrom": SeasonFrom = AssetText.Typed(text); break;
            case "SeasonTo": SeasonTo = AssetText.Typed(text); break;
            case "SeasonFullRate": SeasonFullRate = string.Equals(text, "true", StringComparison.OrdinalIgnoreCase); break;
            case "Notes": Notes = text ?? ""; break;
        }
    }
}

// Teksty pól karty: liczba z pola do tabeli (nieczytelna — pusta, błąd zgłasza zapis) i liczba z komórki do pola.
internal static class AssetText
{
    public static decimal? Number(string? text) => UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(text ?? ""), out var x) ? x : null;
    public static string Typed(string? canonical) => string.IsNullOrWhiteSpace(canonical) ? "" : DocumentText.Format(DocumentText.Decimal(canonical, "Wartość"));
    public static int Month(string? text, string label) => CompanyTaxSettingsViewModel.ParseMonth(text) ?? throw new ArgumentException($"{label}: wpisz miesiąc, np. 01.2026.");
    public static string MonthText(string? text, string label) => ClosedPeriodAreas.Month(Month(text, label));
}
