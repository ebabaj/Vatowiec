using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed class DocumentFieldException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

// ADR-092 §4.1, §4.3: zmiana jednego pola w treści dokumentu (bez bazy). Reszta dokumentu zostaje dokładnie taka, jak była;
// zmiana kategorii VAT przenosi albo dzieli grupę stopki tylko wtedy, gdy jej suma się nie zmieni.
public static class DocumentFieldEdits
{
    private static string? Text(int? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? Text(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DocumentFieldException Invalid(string message) => new("validation_failed", message);

    /// <summary>Różne wartości rosnąco po przecinku; puste pomijamy.</summary>
    public static string? Join(IEnumerable<int?> values)
    {
        var list = values.OfType<int>().Distinct().Order().ToList();
        return list.Count == 0 ? null : string.Join(",", list.Select(x => Text(x)));
    }

    // Płatność pokazywana w nagłówku formularza: pierwszy wiersz „Termin płatności”, metoda także z innego wiersza.
    private static DocumentPaymentData? Due(DocumentData data) => (data.Payments ?? []).FirstOrDefault(x => x.PaymentKind == DocumentPaymentKind.Due);

    public static string? Current(DocumentData data, string field, int? line, int? counterpartyRole)
    {
        var h = data.Header;
        var lines = data.Lines ?? [];
        if (DocumentRowFields.Is(field))
        {
            var place = line ?? 0;
            var count = DocumentRowFields.IsSummary(field) ? (data.VatSummaries ?? []).Length : lines.Length;
            if (place < 1 || place > count + 1) throw new DocumentFieldException("document_line_not_found", "Nie ma już tego wiersza — odśwież dokument.");
            if (place > count) return null;
            return DocumentRowFields.IsSummary(field) ? DocumentRowFields.Get(data.VatSummaries![place - 1], field[DocumentRowFields.SummaryPrefix.Length..])
                : DocumentRowFields.Get(lines[place - 1], field[DocumentRowFields.LinePrefix.Length..]);
        }
        if (line is { } ordinal)
        {
            if (ordinal < 1 || ordinal > lines.Length) throw new DocumentFieldException("document_line_not_found", "Nie ma już tej pozycji — odśwież dokument.");
            return field switch
            {
                DocumentFields.VatCategory => Text(lines[ordinal - 1].VatCategoryId),
                DocumentFields.AccountingCategory => Text(lines[ordinal - 1].AccountingCategoryId),
                _ => throw Invalid("Tego pola nie zmienia się w pojedynczej pozycji.")
            };
        }
        return field switch
        {
            DocumentFields.Number => h.Number,
            DocumentFields.InternalNumber => h.InternalNumber,
            DocumentFields.IssueDate => Text(h.IssueDate),
            DocumentFields.SaleDate => Text(h.SaleDate),
            DocumentFields.ReceivedDate => Text(h.ReceivedDate),
            DocumentFields.IssuePlace => h.IssuePlace,
            DocumentFields.Description => h.Description,
            DocumentFields.Notes => h.Notes,
            DocumentFields.Attention => h.Attention,
            DocumentFields.Kind => Text(h.DocumentKindId),
            DocumentFields.Currency => h.CurrencyCode,
            DocumentFields.Counterparty => Text((data.Parties ?? []).FirstOrDefault(x => x.PartyRoleId == counterpartyRole)?.ContractorId),
            DocumentFields.PaymentDue => Text(Due(data)?.Date),
            DocumentFields.PaidDate => Text((data.Payments ?? []).Where(x => x.PaymentKind == DocumentPaymentKind.Paid).Max(x => x.Date)),
            DocumentFields.PaymentMethod => ImportedPayments.Shown(data.Payments)?.PaymentMethodCode,
            DocumentFields.VatCategory => Join(VatCategories(data)),
            DocumentFields.AccountingCategory => Join(lines.Select(x => x.AccountingCategoryId)),
            DocumentFields.ItemName => lines.FirstOrDefault(x => !x.IsBeforeCorrection)?.Name,
            _ when DocumentFields.Amounts.Contains(field) => DocumentListAmounts.Current(data, field),
            _ => throw Invalid("Tego pola nie zmienia się w tabeli.")
        };
    }

    // Kategorie z pozycji; gdy żadna pozycja jej nie ma — ze stopki (tak samo liczy silnik ewidencji VAT).
    private static IEnumerable<int?> VatCategories(DocumentData data) => (data.Lines ?? []).Any(x => x.VatCategoryId is not null)
        ? data.Lines!.Select(x => x.VatCategoryId) : (data.VatSummaries ?? []).Select(x => (int?)x.VatCategoryId);

    // rates: procent stawki według Id — do przeliczenia pozycji po zmianie ilości, ceny, stawki albo kwoty.
    public static DocumentData Apply(DocumentData data, string field, string? value, int? line, int? counterpartyRole, IReadOnlyDictionary<int, decimal?>? rates = null)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var h = data.Header;
        DocumentData With(DocumentHeaderData header) => data with { Header = header };
        if (DocumentRowFields.Is(field)) return Row(data, field, value, line!.Value, rates ?? NoRates);
        switch (field)
        {
            case DocumentFields.Number: return With(h with { Number = value });
            case DocumentFields.InternalNumber: return With(h with { InternalNumber = value });
            case DocumentFields.IssueDate: return With(h with { IssueDate = Date(value) });
            case DocumentFields.SaleDate: return With(h with { SaleDate = Date(value) });
            case DocumentFields.ReceivedDate: return With(h with { ReceivedDate = Date(value) });
            case DocumentFields.IssuePlace: return With(h with { IssuePlace = value });
            case DocumentFields.Description: return With(h with { Description = value });
            case DocumentFields.Notes: return With(h with { Notes = value });
            case DocumentFields.Attention: return With(h with { Attention = value });
            case DocumentFields.Kind: return With(h with { DocumentKindId = Id(value) ?? throw Invalid("Dokument musi mieć rodzaj.") });
            case DocumentFields.Currency: return With(h with { CurrencyCode = value });
            case DocumentFields.Counterparty: return Counterparty(data, Id(value), counterpartyRole);
            case DocumentFields.PaymentDue: return Payment(data, x => x with { Date = Date(value) }, value is null);
            case DocumentFields.PaidDate: return Paid(data, Date(value));
            case DocumentFields.PaymentMethod: return Method(data, value);
            case DocumentFields.ItemName: return ItemName(data, value);
            case DocumentFields.VatCategory: return DocumentListAmounts.Complete(VatCategory(data, Id(value), line, rates ?? NoRates), rates ?? NoRates);
            case DocumentFields.AccountingCategory: return AccountingCategory(data, Id(value), line);
            default: throw Invalid("Tego pola nie zmienia się w tabeli.");
        }
    }

    // §11.22: nazwa jedynej pozycji; w dokumencie bez treści zakłada tę pozycję.
    private static DocumentData ItemName(DocumentData data, string? value) => (data.Lines ?? []) switch
    {
        [{ IsBeforeCorrection: false } one] => data with { Lines = [one with { Name = value }] },
        [] when data.VatSummaries is not { Length: > 0 } => value is null ? data : data with { Lines = [new DocumentLineData(1, Name: value)] },
        [] => throw new DocumentFieldException(DocumentListAmounts.Code, "Dokument ma samo podsumowanie VAT, bez pozycji — pozycję dodaj pod listą."),
        _ => throw new DocumentFieldException(DocumentListAmounts.Code, "Dokument ma kilka pozycji — nazwy zmień w pozycjach pod listą.")
    };

    // „Uzupełnij tylko puste” (§4.7): kategoria w pozycjach, które jej nie mają. Dokument z kategorią w samym podsumowaniu jest wypełniony.
    // Opis (§11.15) — tylko dokument bez opisu.
    public static DocumentData Fill(DocumentData data, string field, string? value, IReadOnlyDictionary<int, decimal?>? rates = null)
    {
        if (field == DocumentFields.Description)
            return value is null || !string.IsNullOrWhiteSpace(data.Header.Description) ? data : Apply(data, field, value, null, null);
        if (Id(value) is not { } target) return data;
        var lines = data.Lines ?? [];
        var place = Enumerable.Range(1, lines.Length);
        switch (field)
        {
            case DocumentFields.AccountingCategory:
                return lines.Length == 0 ? AccountingCategory(data, target, null) : data with { Lines = [.. lines.Select(x => x.AccountingCategoryId is null ? x with { AccountingCategoryId = target } : x)] };
            case DocumentFields.VatCategory:
                return Current(data, field, null, null) is null ? VatCategory(data, target, null, rates ?? NoRates)
                    : lines.All(x => x.VatCategoryId is null) ? data
                    : place.Where(i => lines[i - 1].VatCategoryId is null).Aggregate(data, (x, i) => VatCategory(x, target, i, rates ?? NoRates));
            default: throw Invalid("Tylko kategorie i rejestr VAT można uzupełnić w pustych polach.");
        }
    }

    private static readonly IReadOnlyDictionary<int, decimal?> NoRates = new Dictionary<int, decimal?>();

    // Pole wiersza; miejsce o jeden za ostatnim dopisuje wiersz (Lp. — kolejna po największej). Zmiana ilości, ceny, rabatu, stawki albo kwoty
    // przelicza resztę pozycji (§11.22); podsumowanie VAT i kwota dokumentu idą za pozycjami w DocumentListAmounts.Follow. Wiersz podsumowania
    // zapisuje się tak, jak go wpisano.
    private static DocumentData Row(DocumentData data, string field, string? value, int place, IReadOnlyDictionary<int, decimal?> rates)
    {
        try
        {
            if (DocumentRowFields.IsSummary(field))
            {
                var column = field[DocumentRowFields.SummaryPrefix.Length..];
                var rows = data.VatSummaries ?? [];
                if (place > rows.Length && column != "VatCategory") throw Invalid("Najpierw wybierz kategorię VAT nowego wiersza.");
                return data with
                {
                    VatSummaries = place > rows.Length ? [.. rows, DocumentRowFields.Set(new DocumentVatSummaryData(0), column, value)]
                    : [.. rows.Select((x, i) => i == place - 1 ? DocumentRowFields.Set(x, column, value) : x)]
                };
            }
            var name = field[DocumentRowFields.LinePrefix.Length..];
            var lines = data.Lines ?? [];
            return data with
            {
                Lines = place > lines.Length ? [.. lines, DocumentListAmounts.Line(new DocumentLineData((lines.Max(x => x.LineNumber) ?? 0) + 1), name, value, rates)]
                : [.. lines.Select((x, i) => i == place - 1 ? DocumentListAmounts.Line(x, name, value, rates) : x)]
            };
        }
        catch (FormatException error) { throw Invalid(error.Message); }
    }

    public static int? Id(string? value) => value is null ? null
        : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw Invalid("Wybierz wartość z listy.");

    private static DateOnly? Date(string? value) => value is null ? null
        : DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : throw Invalid("Nieprawidłowa data.");

    private static DocumentData Counterparty(DocumentData data, int? contractor, int? role)
    {
        if (role is not { } roleId) throw new DocumentFieldException("document_field_form", "Dokument wewnętrzny nie ma kontrahenta — strony zmień w formularzu.");
        if (contractor is not { } id) throw Invalid("Dokument musi zachować kontrahenta — wybierz innego z listy albo zmień strony w formularzu.");
        var parties = data.Parties ?? [];
        var own = parties.Where(x => x.PartyRoleId == roleId).ToList();
        if (own.Count == 0) return data with { Parties = [.. parties, new(roleId, id)] };
        if (own.Count > 1 || parties.Count(x => x.ContractorId == own[0].ContractorId) > 1)
            throw new DocumentFieldException("document_field_form", "Kontrahent występuje na dokumencie w kilku rolach — zmień strony w formularzu dokumentu.");
        return data with { Parties = [.. parties.Select(x => ReferenceEquals(x, own[0]) ? x with { ContractorId = id } : x)] };
    }

    private static DocumentData Payment(DocumentData data, Func<DocumentPaymentData, DocumentPaymentData> change, bool clearing)
    {
        var payments = data.Payments ?? [];
        var due = payments.Where(x => x.PaymentKind == DocumentPaymentKind.Due).ToList();
        if (due.Count > 1) throw new DocumentFieldException("document_field_form", "Dokument ma kilka terminów płatności — zmień je w formularzu, na zakładce „Płatności”.");
        if (due.Count == 0) return clearing ? data : data with { Payments = [.. payments, change(new(DocumentPaymentKind.Due))] };
        return data with { Payments = [.. payments.Select(x => ReferenceEquals(x, due[0]) ? change(x) : x)] };
    }

    // ADR-069 §7.3: data zapłaty — wiersz „Zapłacono”; wiersz bez innych danych znika razem z datą.
    private static DocumentData Paid(DocumentData data, DateOnly? date)
    {
        var payments = data.Payments ?? [];
        var paid = payments.Where(x => x.PaymentKind == DocumentPaymentKind.Paid).ToList();
        if (paid.Count > 1) throw new DocumentFieldException("document_field_form", "Dokument ma kilka zapłat — zmień je w formularzu, na zakładce „Płatności”.");
        if (paid.Count == 0) return date is null ? data : data with { Payments = [.. payments, new(DocumentPaymentKind.Paid, date)] };
        var changed = paid[0] with { Date = date };
        return changed == new DocumentPaymentData(DocumentPaymentKind.Paid) ? data with { Payments = [.. payments.Where(x => !ReferenceEquals(x, paid[0]))] }
            : data with { Payments = [.. payments.Select(x => ReferenceEquals(x, paid[0]) ? changed : x)] };
    }

    // Forma płatności stoi w wierszu terminu albo — gdy tam jej nie ma — w innym wierszu; zmieniamy ją tam, gdzie jest.
    private static DocumentData Method(DocumentData data, string? code)
    {
        var payments = data.Payments ?? [];
        var holders = payments.Where(x => x.PaymentMethodCode is not null).ToList();
        if (holders.Count == 1)
        {
            // Wiersz samej formy płatności bez formy niczego już nie mówi — znika.
            var changed = holders[0] with { PaymentMethodCode = code };
            return changed == new DocumentPaymentData(DocumentPaymentKind.Method) ? data with { Payments = [.. payments.Where(x => !ReferenceEquals(x, holders[0]))] }
                : data with { Payments = [.. payments.Select(x => ReferenceEquals(x, holders[0]) ? changed : x)] };
        }
        if (holders.Count > 1) throw new DocumentFieldException("document_field_form", "Dokument ma kilka form płatności — zmień je w formularzu, na zakładce „Płatności”.");
        return Payment(data, x => x with { PaymentMethodCode = code }, code is null);
    }

    private static DocumentData AccountingCategory(DocumentData data, int? category, int? line)
    {
        if (WithoutContent(data)) return category is null ? data : data with { Lines = [new(1, AccountingCategoryId: category)] };
        if (data.Lines is not { Length: > 0 } lines)
            throw new DocumentFieldException("document_without_lines", "Dokument nie ma pozycji — kategorię księgową wpisuje się przy pozycjach, dodaj je w formularzu.");
        return data with { Lines = [.. lines.Select((x, i) => line is null || line == i + 1 ? x with { AccountingCategoryId = category } : x)] };
    }

    private static bool WithoutContent(DocumentData data) => data.Lines is not { Length: > 0 } && data.VatSummaries is not { Length: > 0 };

    /// <summary>Zmiana rodzaju, która zmienia kierunek: własna firma i kontrahent zamieniają się rolami. Inne strony i opisy zmienia się w formularzu.</summary>
    public static DocumentData Turn(DocumentData data, string direction, int sellerRole, int buyerRole)
    {
        var parties = data.Parties ?? [];
        var own = parties.Where(x => x.ContractorId == Contractor.OwnCompanyId).ToArray();
        var other = parties.Except(own).ToArray();
        if (own.Length > 1 || other.Length > 1 || parties.Any(x => x.PartyRoleId != sellerRole && x.PartyRoleId != buyerRole) || data.Descriptions is { Length: > 0 } ||
            other.Length > 0 && direction == DocumentDirection.Internal)
            throw new DocumentFieldException("document_field_form", "Ten rodzaj zmienia kierunek dokumentu (sprzedaż, zakup), a z nim strony — zmień go w formularzu dokumentu.");
        if (direction == DocumentDirection.Internal) return data with { Parties = [] };
        var (mine, theirs) = direction == DocumentDirection.Sale ? (sellerRole, buyerRole) : (buyerRole, sellerRole);
        return data with { Parties = [new(mine, Contractor.OwnCompanyId), .. other.Select(x => x with { PartyRoleId = theirs })] };
    }

    private static DocumentData VatCategory(DocumentData data, int? category, int? line, IReadOnlyDictionary<int, decimal?> rates)
    {
        var lines = data.Lines ?? [];
        var summaries = data.VatSummaries ?? [];
        // Dokument dodany jako wiersz listy (§11.19): pierwsza wybrana kategoria zakłada jego jedyną pozycję.
        if (WithoutContent(data)) return category is null ? data : data with { Lines = [new(1, VatCategoryId: category)] };
        var changed = data with { Lines = data.Lines is null ? null : [.. lines.Select((x, i) => line is null || line == i + 1 ? x with { VatCategoryId = category } : x)] };
        if (category is not { } target)
        {
            // Grupa stopki musi mieć kategorię: czyszczenie dotyczy tylko pozycji.
            if (lines.Length == 0) throw new DocumentFieldException("document_field_form", "Podsumowanie VAT musi mieć kategorię — wybierz inną.");
            return changed;
        }
        if (line is null || lines.Length == 1) return changed with { VatSummaries = data.VatSummaries is null ? null : Move(summaries, _ => true, target) };
        if (summaries.Length == 0) return changed;
        var source = lines[line.Value - 1];
        if (source.VatCategoryId == target) return changed;
        var rate = source.VatRateId;
        // Pozycja bez kategorii: stopka zgodna z pozostałymi pozycjami pójdzie za nimi (DocumentListAmounts.Follow), inna zostaje,
        // jeśli ma już grupę, do której pozycja trafia.
        if (source.VatCategoryId is not { } from)
            return DocumentListAmounts.Agrees(data, rates) || summaries.Any(x => x.VatCategoryId == target && x.VatRateId == rate) ? changed : throw Split();
        bool Group(DocumentVatSummaryData x) => x.VatCategoryId == from && x.VatRateId == rate;
        var group = lines.Where(x => x.VatCategoryId == from && x.VatRateId == rate).ToList();
        if (group.Count == 1) return changed with { VatSummaries = Move(summaries, Group, target) };
        // Część grupy: tylko gdy pozycje dokładnie odpowiadają stopce — kwot program sam nie rozkłada.
        var rows = summaries.Where(Group).ToList();
        if (rows.Count != 1 || rows[0] is not { NetAmount: { } net, VatAmount: { } vat } row || group.Any(x => x.NetAmount is null || x.VatAmount is null) ||
            group.Sum(x => Sign(x) * x.NetAmount!.Value) != net || group.Sum(x => Sign(x) * x.VatAmount!.Value) != vat ||
            row.VatAmountPLN is { } pln && pln != vat)
            throw Split();
        var (partNet, partVat) = (Sign(source) * source.NetAmount!.Value, Sign(source) * source.VatAmount!.Value);
        var split = summaries.Select(x => ReferenceEquals(x, row)
            ? x with { NetAmount = net - partNet, VatAmount = vat - partVat, VatAmountPLN = x.VatAmountPLN is null ? null : vat - partVat } : x);
        return changed with
        {
            VatSummaries = Merge([.. split, new(target, rate, partNet, partVat, row.VatAmountPLN is null ? null : partVat)], target)
        };

        static DocumentFieldException Split() => new("vat_summary_split",
            "Kwoty pozycji nie odpowiadają dokładnie podsumowaniu VAT dokumentu, a program sam ich nie rozkłada. Zmień kategorię i podsumowanie VAT w formularzu.");
    }

    private static decimal Sign(DocumentLineData line) => line.IsBeforeCorrection ? -1 : 1;

    private static DocumentVatSummaryData[] Move(DocumentVatSummaryData[] summaries, Func<DocumentVatSummaryData, bool> group, int target) =>
        summaries.All(x => !group(x) || x.VatCategoryId == target) ? summaries
            : Merge([.. summaries.Select(x => group(x) ? x with { VatCategoryId = target } : x)], target);

    // Dwie grupy docelowej kategorii o tej samej stawce stają się jedną; suma stopki bez zmian. Pozostałe wiersze zostają, jak były.
    private static DocumentVatSummaryData[] Merge(DocumentVatSummaryData[] summaries, int target)
    {
        static decimal? Sum(IEnumerable<decimal?> values) => values.All(x => x is null) ? null : values.Sum(x => x ?? 0);
        var groups = summaries.Select((x, i) => (Row: x, Own: x.VatCategoryId == target ? -1 : i))
            .GroupBy(x => (x.Row.VatCategoryId, x.Row.VatRateId, x.Own), x => x.Row).ToList();
        // Kwota VAT w złotych znana tylko w części grup nie może dać pełnej sumy.
        if (groups.Any(g => g.Count() > 1 && g.Any(x => x.VatAmountPLN is null) && g.Any(x => x.VatAmountPLN is not null)))
            throw new DocumentFieldException("vat_summary_split", "Tylko część podsumowania VAT ma kwotę w złotych — połącz grupy w formularzu.");
        return [.. groups.Select(g => g.Count() == 1 ? g.First() : new DocumentVatSummaryData(g.Key.VatCategoryId, g.Key.VatRateId,
            Sum(g.Select(x => x.NetAmount)), Sum(g.Select(x => x.VatAmount)), Sum(g.Select(x => x.VatAmountPLN))))];
    }
}
