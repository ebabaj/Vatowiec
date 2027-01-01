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
            DocumentFields.ItemQuantity => Text(only?.Quantity),
            DocumentFields.ItemPrice => Text(only?.UnitPriceNet),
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
        if (summaries is not [var sum]) return null;
        if (sum.VatAmountPLN is not null) return "Dokument ma kwotę VAT przeliczoną na złote — kwoty zmień w podsumowaniu VAT pod listą.";
        return sum.VatRateId != line.VatRateId || Net(line) is { } net && net != sum.NetAmount || line.VatAmount is { } vat && vat != sum.VatAmount ||
            data.Header.TotalAmount is { } total && total != sum.NetAmount + sum.VatAmount
            ? "Pozycja, podsumowanie VAT i wartość brutto dokumentu różnią się między sobą — kwoty zmień w formularzu dokumentu." : null;
    }

    // §11.22: jedna sztuka bez rabatu — cena jest tą samą liczbą co wartość: nowy wiersz dostaje ją z wartości, a wyczyszczona wartość czyści też cenę.
    // Za wpisaną wartością cena idzie w każdej pozycji (DocumentAmounts.FollowPrice, §11.31).
    private static bool IsOnePiece(DocumentLineData x) => x is { Quantity: 1, Discount: null } &&
        (x is { UnitPriceNet: { } net, UnitPriceGross: null } && net == x.NetAmount || x is { UnitPriceNet: null, UnitPriceGross: { } gross } && gross == x.GrossAmount);
    public static DocumentLineData WithPrice(DocumentLineData x) => x is not { Quantity: 1, Discount: null } ? x
        : x with { UnitPriceNet = x.NetAmount, UnitPriceGross = x.NetAmount is null ? x.GrossAmount : null };

    private static readonly string[] Computed = ["Quantity", "UnitPriceNet", "UnitPriceGross", "Discount", "VatRate", "NetAmount", "VatAmount", "GrossAmount"];

    // Kolumna pozycji: wpisana wartość i pola z niej wynikające (DocumentAmounts.Follow — ta sama reguła co w formularzu).
    public static DocumentLineData Line(DocumentLineData line, string column, string? value, IReadOnlyDictionary<int, decimal?> rates)
    {
        var x = DocumentRowFields.Set(line, column, value);
        if (!Computed.Contains(column)) return x;
        var known = x.VatRateId is { } id && rates.ContainsKey(id);
        // Wyczyszczona kwota VAT wraca do wyliczonej ze stawki.
        var from = column == "VatAmount" && value is null && known ? "VatRate" : column;
        var a = DocumentAmounts.Follow(new(x.Quantity, x.UnitPriceNet, x.UnitPriceGross, x.Discount, x.NetAmount, x.VatAmount, x.GrossAmount,
            DocumentAmounts.IsFromGross(line.UnitPriceNet, line.UnitPriceGross, line.NetAmount, line.GrossAmount)), from, known, known ? rates[x.VatRateId!.Value] : null);
        x = x with { UnitPriceNet = a.PriceNet, UnitPriceGross = a.PriceGross, NetAmount = a.Net, VatAmount = a.Vat, GrossAmount = a.Gross };
        return value is null && IsOnePiece(line) && (column == "NetAmount" && line.UnitPriceNet is not null || column == "GrossAmount" && line.UnitPriceGross is not null)
            ? x with { UnitPriceNet = null, UnitPriceGross = null } : x;
    }

    private static decimal Sign(DocumentLineData x) => x.IsBeforeCorrection ? -1 : 1;
    private static DocumentAmounts.Summary[]? Summaries(IEnumerable<DocumentLineData> lines, IReadOnlyDictionary<int, decimal?> rates) => DocumentAmounts.Summaries(
        [.. lines.Select(x => new DocumentAmounts.Line(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.GrossAmount,
            DocumentAmounts.IsFromGross(x.UnitPriceNet, x.UnitPriceGross, x.NetAmount, x.GrossAmount), x.IsBeforeCorrection))], rates);
    // Podsumowanie pozycji, które mają już kategorię VAT — pozostałe jeszcze do niego nie weszły.
    private static DocumentLineData[] Classified(DocumentData data) => [.. (data.Lines ?? []).Where(x => x.VatCategoryId is not null)];
    // Podsumowanie jako zwykła suma kwot pozycji — od podatku liczonego z sumy netto może różnić się groszami; program je rozpoznaje, a sam
    // zakłada tylko wtedy, gdy tak wynika z wartości brutto wpisanej na dokumencie.
    private static DocumentAmounts.Summary[]? Sums(IEnumerable<DocumentLineData> lines)
    {
        var used = lines.Where(HasAmount).ToArray();
        return used.Length == 0 || used.Any(x => x.VatCategoryId is null || Net(x) is null || x.VatAmount is null) ? null
            : [.. used.GroupBy(x => (Category: x.VatCategoryId!.Value, Rate: x.VatRateId)).OrderBy(g => g.Key.Category).ThenBy(g => g.Key.Rate)
                .Select(g => new DocumentAmounts.Summary(g.Key.Category, g.Key.Rate, g.Sum(x => Sign(x) * Net(x)!.Value), g.Sum(x => Sign(x) * x.VatAmount!.Value)))];
    }
    private static DocumentAmounts.Summary[]? Footer(DocumentData data, decimal? total, IReadOnlyDictionary<int, decimal?> rates)
    {
        var rows = Summaries(data.Lines ?? [], rates);
        return rows is not null && total is not null && total != DocumentAmounts.Total(rows) && Sums(data.Lines ?? []) is { } sums && total == DocumentAmounts.Total(sums) ? sums : rows;
    }
    private static decimal? Gross(DocumentData data) => (data.Lines ?? []).Where(HasAmount).ToArray() is { Length: > 0 } used && used.All(x => x.GrossAmount is not null) ? used.Sum(x => Sign(x) * x.GrossAmount!.Value) : null;
    private static bool HasAmount(DocumentLineData x) => x.NetAmount is not null || x.VatAmount is not null || x.GrossAmount is not null;
    private static bool Same(DocumentVatSummaryData[]? footer, DocumentAmounts.Summary[]? lines) => footer is { Length: > 0 } && lines is not null && footer.All(x => x is { NetAmount: not null, VatAmount: not null }) &&
        footer.Select(x => new DocumentAmounts.Summary(x.VatCategoryId, x.VatRateId, x.NetAmount!.Value, x.VatAmount!.Value)).OrderBy(x => x.CategoryId).ThenBy(x => x.RateId).SequenceEqual(lines);
    private static DocumentVatSummaryData[] Rows(DocumentAmounts.Summary[] rows) => [.. rows.Select(x => new DocumentVatSummaryData(x.CategoryId, x.RateId, x.Net, x.Vat))];

    /// <summary>Podsumowanie VAT zgadza się z pozycjami, które mają kategorię, więc pójdzie za zmianą pozycji.</summary>
    public static bool Agrees(DocumentData data, IReadOnlyDictionary<int, decimal?> rates) => string.IsNullOrWhiteSpace(data.Header.KsefNumber) && Agrees(data.VatSummaries, Classified(data), rates);
    private static bool Agrees(DocumentVatSummaryData[]? footer, DocumentLineData[] lines, IReadOnlyDictionary<int, decimal?> rates) => Same(footer, Summaries(lines, rates)) || Same(footer, Sums(lines));

    // Podsumowanie VAT i wartość brutto dokumentu po zmianie pozycji (§11.22): puste albo zgodne z pozycjami sprzed zmiany idą za nimi, a poprawione
    // ręcznie zostają — wtedy program mówi o różnicy (notes). Faktury z KSeF nie zmienia.
    public static DocumentData Follow(DocumentData before, DocumentData data, IReadOnlyDictionary<int, decimal?> rates, List<string>? notes = null)
    {
        if (!string.IsNullOrWhiteSpace(data.Header.KsefNumber)) return data;
        static bool Equal(DocumentData a, DocumentData b) => (a.Lines ?? []).Select(x => (x.NetAmount, x.VatAmount, x.GrossAmount, x.IsBeforeCorrection)).SequenceEqual((b.Lines ?? []).Select(x => (x.NetAmount, x.VatAmount, x.GrossAmount, x.IsBeforeCorrection)));
        var then = Classified(before);
        var empty = data.VatSummaries is not { Length: > 0 };
        var total = data.Header.TotalAmount;
        // Same kategorie albo stawki, kwoty bez zmian: wartość brutto dokumentu zostaje taka, jak ją wpisano.
        var now = Footer(data, Equal(before, data) ? total : null, rates);
        var follows = total is null || total == Gross(before) || Summaries(then, rates) is { } old && total == DocumentAmounts.Total(old);
        // Bez kategorii VAT podsumowania nie da się policzyć — wartość brutto dokumentu wynika wprost z pozycji.
        if (now is null) return empty && follows && Gross(data) is { } gross ? data with { Header = data.Header with { TotalAmount = gross } } : data;
        if (!empty && !Same(data.VatSummaries, now))
        {
            if (data.VatSummaries!.Any(x => x.VatAmountPLN is not null) || !Agrees(data.VatSummaries, then, rates))
            {
                notes?.Add("Podsumowanie VAT różniło się od pozycji (albo ma kwotę VAT w złotych), więc program go nie zmienił. Popraw je pod listą albo wybierz „Przelicz podsumowanie” w formularzu.");
                return data;
            }
            empty = true;
        }
        if (empty) data = data with { VatSummaries = Rows(now) };
        if (total == DocumentAmounts.Total(now)) return data;
        if (follows) return data with { Header = data.Header with { TotalAmount = DocumentAmounts.Total(now) } };
        notes?.Add("Wartość brutto dokumentu różni się od sumy pozycji — program jej nie zmienił, bo wpisano ją osobno.");
        return data;
    }

    /// <summary>Uwaga, gdy wpisana wartość pozycji nie wynika z jej ilości i ceny; <c>null</c> — zgadza się albo nie ma czego porównać.</summary>
    public static string? PriceNote(DocumentLineData x)
    {
        var fromNet = x.UnitPriceNet is not null;
        if (x.Quantity is not { } quantity || (x.UnitPriceNet ?? x.UnitPriceGross) is not { } price || (fromNet ? Net(x) : x.GrossAmount) is not { } entered) return null;
        var value = DocumentAmounts.Value(quantity, price, x.Discount ?? 0);
        return value == entered ? null : $"Zapisano wartość taką, jak ją wpisano. Z ilości i ceny pozycji wynika {value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',')} {(fromNet ? "netto" : "brutto")} — popraw ilość albo cenę, jeśli mają się zgadzać.";
    }

    // rates: procent stawki według Id; null — stawka bez podatku (zw, np, oo).
    public static DocumentData Set(DocumentData data, string field, string? value, IReadOnlyDictionary<int, decimal?> rates)
    {
        if (Lock(data) is { } locked) throw new DocumentFieldException(Code, locked);
        var line = data.Lines is [var one] ? one : new DocumentLineData(1);
        var rate = line.VatRateId;
        var onePiece = IsOnePiece(line);
        if (field is DocumentFields.ItemQuantity or DocumentFields.ItemPrice)
        {
            _ = Number(value);
            var priced = field == DocumentFields.ItemPrice;
            var next = Line(priced && value is not null && line.Quantity is null ? line with { Quantity = 1 } : line, priced ? "UnitPriceNet" : "Quantity", value, rates);
            data = data with { Lines = [next] };
            // Bez ceny albo ilości wartość zostaje taka, jaką wpisano.
            return (next.NetAmount, next.VatAmount, next.GrossAmount) == (line.NetAmount, line.VatAmount, line.GrossAmount) ? data
                : Footer(data with { Header = data.Header with { TotalAmount = next.GrossAmount } }, next.VatCategoryId ?? (data.VatSummaries is [var old] ? old.VatCategoryId : null));
        }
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
        // Pozycja z ceną netto zachowuje wartość netto także wtedy, gdy wpisano brutto.
        if (fromGross && line.UnitPriceNet is not null && vat is not null) (net, fromGross) = (gross - vat, false);
        var (netBefore, grossBefore) = (Net(line), line.GrossAmount);
        line = line with { VatRateId = rate, NetAmount = fromGross ? null : net, VatAmount = vat, GrossAmount = gross };
        if (onePiece && net is null && gross is null) line = WithPrice(line);
        var follow = DocumentAmounts.FollowPrice(new(line.Quantity, line.UnitPriceNet, line.UnitPriceGross, line.Discount, Net(line), line.VatAmount, line.GrossAmount, fromGross),
            field == DocumentFields.NetTotal || Net(line) != netBefore, field == DocumentFields.TotalAmount || line.GrossAmount != grossBefore);
        line = line with { UnitPriceNet = follow.PriceNet, UnitPriceGross = follow.PriceGross };
        var category = line.VatCategoryId ?? (data.VatSummaries is [var sum] ? sum.VatCategoryId : null);
        return Footer(data with { Header = data.Header with { TotalAmount = gross }, Lines = [line] }, category);
    }

    // Podsumowanie VAT z jedynej pozycji — dopiero z kategorią VAT i obiema kwotami.
    private static DocumentData Footer(DocumentData data, int? category)
    {
        var line = data.Lines![0];
        return data with { VatSummaries = category is { } id && Net(line) is { } net && line.VatAmount is { } vat ? [new(id, line.VatRateId, net, vat)] : [] };
    }

    // Dokument bez podsumowania VAT dostaje je z pozycji, gdy mają już kategorię, stawkę i kwoty, a wartość brutto dokumentu jest pusta albo się z nimi zgadza.
    public static DocumentData Complete(DocumentData data, IReadOnlyDictionary<int, decimal?> rates) =>
        !string.IsNullOrWhiteSpace(data.Header.KsefNumber) || data.VatSummaries is { Length: > 0 } || Footer(data, data.Header.TotalAmount, rates) is not { } rows ||
        data.Header.TotalAmount is { } total && total != DocumentAmounts.Total(rows) ? data
            : data with { Header = data.Header with { TotalAmount = DocumentAmounts.Total(rows) }, VatSummaries = Rows(rows) };

    private static decimal? Number(string? value) => value is null ? null
        : decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var x) ? x
        : throw new DocumentFieldException("validation_failed", "Nieprawidłowa liczba.");
}
