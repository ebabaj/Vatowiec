using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-092 §11.19: stawka VAT i kwoty wpisywane w wierszu listy dokumentów. Dotyczy dokumentu z najwyżej jedną pozycją i jedną grupą
// podsumowania VAT; kwoty kilku pozycji zmienia się w pozycjach. Liczy wyłącznie DocumentAmounts i tylko po wpisaniu wartości przez użytkownika.
// Podstawą jest kwota wpisana: pozycja „od brutto” nie ma wartości netto (jak P_11A we wzorze FA(3)), więc zmiana stawki zachowuje brutto.
public static class DocumentListAmounts
{
    public const string Code = "document_amounts_locked";
    private static string? Text(decimal? value) => value?.ToString("0.#############################", CultureInfo.InvariantCulture);

    private static decimal? Net(DocumentLineData line) => line.NetAmount ?? line.GrossAmount - line.VatAmount;

    // To samo pokazuje lista (DocumentTableQuery): suma podsumowania VAT, a bez niego — kwoty jedynej pozycji.
    public static string? Current(DocumentData data, string field)
    {
        var (lines, summaries) = (data.Lines ?? [], data.VatSummaries ?? []);
        var only = lines is [{ IsBeforeCorrection: false } line] ? line : null;
        return field switch
        {
            DocumentFields.TotalAmount => Text(data.Header.TotalAmount),
            DocumentFields.NetTotal => Text(summaries.Length > 0 ? summaries.Sum(x => x.NetAmount ?? 0) : only is null ? null : Net(only)),
            DocumentFields.VatTotal => Text(summaries.Length > 0 ? summaries.Sum(x => x.VatAmount ?? 0) : only?.VatAmount),
            DocumentFields.VatRate => DocumentFieldEdits.Join(lines.Any(x => x.VatRateId is not null) ? lines.Select(x => x.VatRateId) : summaries.Select(x => x.VatRateId)),
            _ => throw new ArgumentException("To pole nie jest kwotą.")
        };
    }

    /// <summary>Dlaczego kwot nie zmienia się w wierszu listy; <c>null</c> — można.</summary>
    public static string? Lock(DocumentData data)
    {
        var (lines, summaries) = (data.Lines ?? [], data.VatSummaries ?? []);
        if (lines.Length > 1 || summaries.Length > 1) return "Dokument ma kilka pozycji albo stawek VAT — kwoty zmień w pozycjach i podsumowaniu VAT pod listą.";
        if (lines.Length == 0 && summaries.Length > 0) return "Dokument ma samo podsumowanie VAT, bez pozycji — kwoty zmień w podsumowaniu VAT pod listą.";
        if (lines.Length == 0) return null;
        var line = lines[0];
        if (line.IsBeforeCorrection) return "To pozycja sprzed korekty — kwoty zmień w pozycjach pod listą.";
        if (line.UnitPriceNet is not null || line.UnitPriceGross is not null || line.Discount is not null)
            return "Kwota wynika z ilości i ceny pozycji — zmień ją w pozycjach pod listą albo w formularzu.";
        if (summaries is not [var sum]) return null;
        if (sum.VatAmountPLN is not null) return "Dokument ma kwotę VAT przeliczoną na złote — kwoty zmień w podsumowaniu VAT pod listą.";
        return sum.VatRateId != line.VatRateId || Net(line) is { } net && net != sum.NetAmount || line.VatAmount is { } vat && vat != sum.VatAmount ||
            data.Header.TotalAmount is { } total && total != sum.NetAmount + sum.VatAmount
            ? "Pozycja, podsumowanie VAT i wartość brutto dokumentu różnią się między sobą — kwoty zmień w formularzu dokumentu." : null;
    }

    // rates: procent stawki według Id; null — stawka bez podatku (zw, np, oo).
    public static DocumentData Set(DocumentData data, string field, string? value, IReadOnlyDictionary<int, decimal?> rates)
    {
        if (Lock(data) is { } locked) throw new DocumentFieldException(Code, locked);
        var line = data.Lines is [var one] ? one : new DocumentLineData(1);
        var rate = line.VatRateId;
        if (field == DocumentFields.VatRate)
        {
            rate = DocumentFieldEdits.Id(value);
            if (rate is { } id && !rates.ContainsKey(id)) throw new DocumentFieldException("validation_failed", "Nie ma takiej stawki VAT.");
        }
        var known = rate is { } chosen && rates.ContainsKey(chosen);
        var percent = known ? rates[rate!.Value] : null;
        var amount = field == DocumentFields.VatRate ? null : Number(value);
        // Podstawa: wartość netto albo — w pozycji „od brutto” — wartość brutto.
        var fromGross = line.NetAmount is null && (line.GrossAmount is not null || line.VatAmount is null && data.Header.TotalAmount is not null);
        var (net, vat, gross) = (line.NetAmount, line.VatAmount, line.GrossAmount ?? data.Header.TotalAmount);
        switch (field)
        {
            case DocumentFields.VatRate:
                // Kwotę VAT wpisaną ręcznie, zanim wybrano stawkę, zostawiamy taką, jaka jest na dokumencie.
                if (line.VatRateId is null && vat is not null && known) break;
                vat = !known ? null : fromGross ? gross is { } g ? DocumentAmounts.VatFromGross(g, percent) : null : net is { } n ? DocumentAmounts.VatFromNet(n, percent) : null;
                if (!fromGross) gross = net + vat;
                break;
            case DocumentFields.NetTotal:
                if (amount is null) { net = null; vat = null; gross = null; break; }
                // Netto do wpisanej wcześniej samej wartości brutto, bez stawki: VAT to różnica między nimi.
                vat = known ? DocumentAmounts.VatFromNet(amount.Value, percent) : fromGross && vat is null ? gross - amount : vat;
                (net, gross, fromGross) = (amount, amount + vat, false);
                break;
            case DocumentFields.TotalAmount:
                if (amount is null) { net = null; vat = null; gross = null; break; }
                if (known) { vat = DocumentAmounts.VatFromGross(amount.Value, percent); net = null; fromGross = true; }
                else if (net is not null && vat is null) vat = amount - net;
                else if (net is null && (vat is null || gross is null)) fromGross = true;
                else throw new DocumentFieldException("validation_failed", "Bez stawki VAT nie wiadomo, jak podzielić tę kwotę. Wybierz stawkę albo popraw wartość netto i kwotę VAT — brutto policzy się samo.");
                gross = amount;
                break;
            case DocumentFields.VatTotal:
                // Wyczyszczona kwota VAT wraca do wyliczonej ze stawki.
                vat = amount ?? (!known ? null : fromGross ? gross is { } total ? DocumentAmounts.VatFromGross(total, percent) : null : net is { } value2 ? DocumentAmounts.VatFromNet(value2, percent) : null);
                if (!fromGross) gross = net + vat;
                break;
            default: throw new ArgumentException("To pole nie jest kwotą.");
        }
        line = line with { VatRateId = rate, NetAmount = fromGross ? null : net, VatAmount = vat, GrossAmount = gross };
        var category = line.VatCategoryId ?? (data.VatSummaries is [var sum] ? sum.VatCategoryId : null);
        return Footer(data with { Header = data.Header with { TotalAmount = gross }, Lines = [line] }, category);
    }

    // Podsumowanie VAT z jedynej pozycji — dopiero z kategorią VAT i obiema kwotami.
    private static DocumentData Footer(DocumentData data, int? category)
    {
        var line = data.Lines![0];
        return data with { VatSummaries = category is { } id && Net(line) is { } net && line.VatAmount is { } vat ? [new(id, line.VatRateId, net, vat)] : [] };
    }

    // Kategoria VAT wybrana po wpisaniu kwot: dokument bez podsumowania dostaje je z jedynej pozycji, o ile zgadza się z wartością brutto dokumentu.
    public static DocumentData Complete(DocumentData data) =>
        data.VatSummaries is { Length: > 0 } || data.Lines is not [{ IsBeforeCorrection: false, VatCategoryId: { } category, VatAmount: { } vat } line] || Net(line) is not { } net ||
        data.Header.TotalAmount is { } total && total != net + vat ? data : Footer(data, category);

    private static decimal? Number(string? value) => value is null ? null
        : decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var x) ? x
        : throw new DocumentFieldException("validation_failed", "Nieprawidłowa liczba.");
}
