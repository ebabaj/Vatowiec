using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-092 §4.1: pola pozycji i podsumowania VAT zapisywane pojedynczo tym samym PATCH co pola dokumentu. Nazwa pola to przedrostek
// i kolumna tabeli (TableCatalog.DocumentLines, DocumentVatSummaries), miejsce wiersza — Line (od 1; o jeden za ostatnim — nowy wiersz).
// Wartości jak w DocumentFields: data RRRR-MM-DD, liczba z kropką, słownik — Id, puste — null. Kategorii VAT i księgowej istniejącej
// pozycji tu nie ma: zmieniają też podsumowanie VAT i księgę, więc mają własne pola (DocumentFields.Lines).
public static class DocumentRowFields
{
    public const string LinePrefix = "Line.", SummaryPrefix = "VatSummary.";

    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private sealed record Field<T>(Func<T, string?> Get, Func<T, string?, T> Set);

    private static string? Text(decimal? value) => value?.ToString("0.#############################", Culture);
    private static string? Text(int? value) => value?.ToString(Culture);
    private static string? Text(bool value) => value ? "true" : "false";
    private static string? Text(DateOnly? value) => value?.ToString("yyyy-MM-dd", Culture);
    private static decimal? Number(string? value) => value is null ? null
        : decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Culture, out var x) ? x : throw new FormatException("Nieprawidłowa liczba.");
    private static int? Whole(string? value) => value is null ? null
        : int.TryParse(value, NumberStyles.AllowLeadingSign, Culture, out var x) ? x : throw new FormatException("Nieprawidłowa liczba całkowita.");
    private static DateOnly? Date(string? value) => value is null ? null
        : DateOnly.TryParseExact(value, "yyyy-MM-dd", Culture, DateTimeStyles.None, out var x) ? x : throw new FormatException("Nieprawidłowa data.");
    private static bool Flag(string? value) => value switch { "true" => true, "false" or null => false, _ => throw new FormatException("Wybierz Tak albo Nie.") };

    private static readonly Dictionary<string, Field<DocumentLineData>> Lines = new(StringComparer.Ordinal)
    {
        ["LineNumber"] = new(x => Text(x.LineNumber), (x, v) => x with { LineNumber = Whole(v) }),
        ["LineSaleDate"] = new(x => Text(x.LineSaleDate), (x, v) => x with { LineSaleDate = Date(v) }),
        ["Name"] = new(x => x.Name, (x, v) => x with { Name = v }),
        ["Quantity"] = new(x => Text(x.Quantity), (x, v) => x with { Quantity = Number(v) }),
        ["Unit"] = new(x => x.Unit, (x, v) => x with { Unit = v }),
        ["UnitPriceNet"] = new(x => Text(x.UnitPriceNet), (x, v) => x with { UnitPriceNet = Number(v) }),
        ["UnitPriceGross"] = new(x => Text(x.UnitPriceGross), (x, v) => x with { UnitPriceGross = Number(v) }),
        ["VatRate"] = new(x => Text(x.VatRateId), (x, v) => x with { VatRateId = Whole(v) }),
        ["NetAmount"] = new(x => Text(x.NetAmount), (x, v) => x with { NetAmount = Number(v) }),
        ["VatAmount"] = new(x => Text(x.VatAmount), (x, v) => x with { VatAmount = Number(v) }),
        ["GrossAmount"] = new(x => Text(x.GrossAmount), (x, v) => x with { GrossAmount = Number(v) }),
        ["GtuCode"] = new(x => Text(x.GtuCodeId), (x, v) => x with { GtuCodeId = Whole(v) }),
        ["ProcedureCode"] = new(x => Text(x.ProcedureCodeId), (x, v) => x with { ProcedureCodeId = Whole(v) }),
        ["Discount"] = new(x => Text(x.Discount), (x, v) => x with { Discount = Number(v) }),
        ["ProductIndex"] = new(x => x.ProductIndex, (x, v) => x with { ProductIndex = v }),
        ["Gtin"] = new(x => x.Gtin, (x, v) => x with { Gtin = v }),
        ["Pkwiu"] = new(x => x.Pkwiu, (x, v) => x with { Pkwiu = v }),
        ["Cn"] = new(x => x.Cn, (x, v) => x with { Cn = v }),
        ["Pkob"] = new(x => x.Pkob, (x, v) => x with { Pkob = v }),
        ["OssVatRate"] = new(x => Text(x.OssVatRate), (x, v) => x with { OssVatRate = Number(v) }),
        ["ExciseAmount"] = new(x => Text(x.ExciseAmount), (x, v) => x with { ExciseAmount = Number(v) }),
        ["Annex15"] = new(x => Text(x.Annex15), (x, v) => x with { Annex15 = Flag(v) }),
        ["IsBeforeCorrection"] = new(x => Text(x.IsBeforeCorrection), (x, v) => x with { IsBeforeCorrection = Flag(v) }),
        ["LineUid"] = new(x => x.LineUid, (x, v) => x with { LineUid = v }),
        ["ProductId"] = new(x => Text(x.ProductId), (x, v) => x with { ProductId = Whole(v) })
    };

    private static readonly Dictionary<string, Field<DocumentVatSummaryData>> Summaries = new(StringComparer.Ordinal)
    {
        ["VatCategory"] = new(x => x.VatCategoryId > 0 ? Text(x.VatCategoryId) : null, (x, v) => x with { VatCategoryId = Whole(v) ?? throw new FormatException("Wiersz podsumowania VAT musi mieć kategorię — wybierz ją z listy.") }),
        ["VatRate"] = new(x => Text(x.VatRateId), (x, v) => x with { VatRateId = Whole(v) }),
        ["NetAmount"] = new(x => Text(x.NetAmount), (x, v) => x with { NetAmount = Number(v) }),
        ["VatAmount"] = new(x => Text(x.VatAmount), (x, v) => x with { VatAmount = Number(v) }),
        ["VatAmountPLN"] = new(x => Text(x.VatAmountPLN), (x, v) => x with { VatAmountPLN = Number(v) })
    };

    public static readonly string[] LineColumns = [.. Lines.Keys];
    public static readonly string[] SummaryColumns = [.. Summaries.Keys];

    public static bool Is(string field) =>
        field.StartsWith(LinePrefix, StringComparison.Ordinal) && Lines.ContainsKey(field[LinePrefix.Length..]) ||
        field.StartsWith(SummaryPrefix, StringComparison.Ordinal) && Summaries.ContainsKey(field[SummaryPrefix.Length..]);
    public static bool IsSummary(string field) => field.StartsWith(SummaryPrefix, StringComparison.Ordinal);

    public static string? Get(DocumentLineData line, string column) => Lines[column].Get(line);
    public static string? Get(DocumentVatSummaryData row, string column) => Summaries[column].Get(row);
    // FormatException — wartość w nieprawidłowej postaci.
    public static DocumentLineData Set(DocumentLineData line, string column, string? value) => Lines[column].Set(line, value);
    public static DocumentVatSummaryData Set(DocumentVatSummaryData row, string column, string? value) => Summaries[column].Set(row, value);
}
