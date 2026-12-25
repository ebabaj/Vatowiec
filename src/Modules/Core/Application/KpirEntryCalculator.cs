using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-082 §4: dokument w postaci dla silnika „Do księgi” — pozycje z kategorią księgową, daty, waluta, strona przeciwna
// na dzień wystawienia i VAT odliczony w ewidencji VAT zakupu (null — dokument nie ma wierszy ewidencji VAT zakupu).
public sealed record KpirSourceLine(string? Name, decimal? Net, decimal? Vat, decimal? Gross, int? CategoryId, bool IsBeforeCorrection,
    DateOnly? SaleDate = null);

public sealed record KpirCounterparty(string? CountryCode, string? TaxId, string? VatEuId, string? Name, string? Address);

public sealed record KpirSource(int DocumentId, string Direction, bool IsCorrection, string? Number, string? KsefNumber, DateOnly? IssueDate,
    DateOnly? SaleDate, DateOnly? ReceivedDate, string? CurrencyCode, string? Description, IReadOnlyList<KpirSourceLine> Lines,
    KpirCounterparty? Counterparty, decimal? DeductedVat, string? InvoiceKind = null, bool IsInvoiceToReceipt = false,
    string? Attention = null, decimal? SummaryVat = null, LedgerRate? Currency = null, decimal? DueVat = null)
{
    // DueVat — VAT należny, który firma sama nalicza od tego zakupu (WNT, import usług), z wiersza sprzedaży ewidencji VAT.

    // Dopuszczalna różnica między VAT pozycji a VAT stopki (zaokrąglenia pozycji).
    public decimal VatTolerance => Math.Max(0.05m, 0.01m * Lines.Count);

    // Sprzedaż, której nie wolno samoczynnie uznać za przychód — wspólne dla księgi (ADR-082) i ewidencji przychodów (ADR-085).
    public IEnumerable<string> RevenueProblems()
    {
        if (Direction == DocumentDirection.Purchase) yield break;
        if (InvoiceKind is "ZAL" or "KOR_ZAL")
            yield return "Faktura zaliczkowa: wpłata na poczet przyszłej dostawy nie jest przychodem (art. 14 ust. 3 pkt 1 ustawy o PIT) — ujmij fakturę końcową. Wyjątek, np. zaliczkę zarejestrowaną w kasie, wpisz ręcznie.";
        if (IsInvoiceToReceipt)
            yield return "Faktura do paragonu: sprzedaż jest już w raporcie kasy fiskalnej, więc drugi raz się jej nie wpisuje.";
    }
}

// CostPercent — jaka część wydatku jest kosztem podatkowym (ADR-082 §9); puste — cały wydatek.
public sealed record KpirCategory(int Id, string Code, string? Name, string? KpirField, bool ResearchCost, decimal? LumpSumRate = null, decimal? CostPercent = null)
{
    public bool IsPartialCost => CostPercent is < 100m && IncomeTaxRules.IsCostField(KpirField);
}

// Status VAT i forma opodatkowania w miesiącu (ADR-081) — null: nie ustalono.
public sealed record KpirContext(IReadOnlyDictionary<int, KpirCategory> Categories, Func<int, string?> VatStatusFor, Func<int, string?> IncomeTaxFormFor);

public sealed record KpirCalculation(KpirEntryDraft[] Entries, string[] Blocking, string[] Info);

public static class KpirEntryCalculator
{
    // Kwoty w komunikatach zawsze po polsku — także na serwerze z innym językiem systemu.
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static KpirCalculation Propose(KpirSource source, KpirContext context)
    {
        var blocking = new List<string>();
        var info = new List<string>();
        if (source.Attention is { } attention) blocking.Add(DocumentAttention.Blocking(attention));
        blocking.AddRange(source.RevenueProblems());
        if (source.Lines.Count == 0)
            blocking.Add("Dokument nie ma pozycji — dodaj pozycje z kategorią księgową (kolumną księgi).");
        source = LedgerCurrency.InZloty(source, blocking, info);
        var uncategorized = source.Lines.Where(x => x.CategoryId is null || !context.Categories.ContainsKey(x.CategoryId.Value)).ToList();
        if (uncategorized.Count > 0)
            blocking.Add("Przypisz kategorię księgową pozycjom: " + Names(uncategorized) + ".");
        var lines = source.Lines.Where(x => x.CategoryId is { } id && context.Categories.ContainsKey(id))
            .Select(x => (Line: x, Category: context.Categories[x.CategoryId!.Value])).ToList();
        foreach (var skipped in lines.Where(x => !IncomeTaxRules.IsKpirField(x.Category.KpirField)).GroupBy(x => x.Category.Code))
            info.Add($"Pominięto pozycje kategorii {skipped.Key} (bez kolumny księgi): {Names(skipped.Select(x => x.Line))}.");
        var booked = lines.Where(x => IncomeTaxRules.IsKpirField(x.Category.KpirField)).ToList();
        if (booked.Count == 0)
        {
            if (lines.Count > 0 && uncategorized.Count == 0) blocking.Add("Żadna pozycja nie ma kategorii z kolumną księgi — dokument nie trafia do księgi.");
            return new([], [.. blocking], [.. info]);
        }

        // Daty: przychód — wcześniejsza z dat sprzedaży i wystawienia; koszt — wystawienia, miesiąc według otrzymania.
        var revenue = booked.Any(x => IncomeTaxRules.RevenueFields.Contains(x.Category.KpirField));
        DateOnly? date; DateOnly? monthDate;
        if (revenue)
        {
            date = new[] { source.SaleDate, source.IssueDate }.Where(x => x is not null).Min();
            monthDate = date;
        }
        else
        {
            date = source.IssueDate ?? source.ReceivedDate;
            monthDate = source.ReceivedDate ?? source.IssueDate;
        }
        if (date is null || monthDate is null) blocking.Add("Uzupełnij datę wystawienia dokumentu (data zdarzenia w księdze).");
        var period = monthDate is { } m ? m.Year * 100 + m.Month : 0;
        if (period != 0)
        {
            var form = context.IncomeTaxFormFor(period);
            if (form is null) info.Add($"Nie ustalono formy opodatkowania na {ClosedPeriodAreas.Month(period)} (Ustawienia firmy → Podatki).");
            else if (!IncomeTaxForms.KeepsKpir(form))
                blocking.Add($"W {ClosedPeriodAreas.Month(period)} forma opodatkowania to „{IncomeTaxForms.Label(form)}” — firma nie prowadzi wtedy księgi.");
        }

        // Koszt = netto + nieodliczony VAT. VAT odliczony z ewidencji VAT zakupu dotyczy całego dokumentu, więc dzielimy go na wszystkie
        // pozycje proporcjonalnie do VAT, także na pominięte w księdze. Gdy odliczono cały VAT stopki, kosztem jest samo netto — również przy
        // fakturze rozliczającej zaliczkę, której pozycje mają pełną wartość, a stopka tylko resztę.
        var status = period == 0 ? null : context.VatStatusFor(period);
        // Brak kwoty to nie zero, a samo brutto to nie netto (ADR-082 §4): bez kwoty choć jednej pozycji wpis byłby niepełny.
        var unpriced = booked.Select(x => x.Line).Where(x => x.Net is null && (x.Gross is null || x.Vat is null && status != VatStatuses.Exempt)).ToList();
        if (unpriced.Count > 0) blocking.Add("Pozycje bez kwoty netto — uzupełnij netto albo stawkę VAT w dokumencie: " + Names(unpriced) + ".");
        var signedVat = booked.Where(x => IncomeTaxRules.IsCostField(x.Category.KpirField)).Select(x => Sign(x.Line) * (x.Line.Vat ?? 0)).ToList();
        var costVat = signedVat.Sum();
        var hasCostVat = signedVat.Any(x => x != 0) ||
            source.SummaryVat is not (null or 0) && booked.Any(x => IncomeTaxRules.IsCostField(x.Category.KpirField) && x.Line.Vat is null);
        if (hasCostVat && status != VatStatuses.Exempt && source.DeductedVat is null)
            blocking.Add(status is null
                ? "Nie ustalono statusu VAT firmy, a dokument nie jest w ewidencji VAT zakupu — wpisz status w Ustawieniach firmy → Podatki albo najpierw ujmij dokument w ewidencji VAT."
                : "Dokument z VAT nie jest w ewidencji VAT zakupu — najpierw ujmij go w ewidencji VAT (program nie zgaduje prawa do odliczenia) albo wpisz kwoty ręcznie.");
        if (source is { DueVat: { } due, DeductedVat: { } input } && Math.Abs(due) > Math.Abs(input) && status != VatStatuses.Exempt && booked.Any(x => IncomeTaxRules.IsCostField(x.Category.KpirField)))
            blocking.Add(string.Create(Polish, $"Z naliczonego przez firmę VAT ({due:N2} zł) odliczono tylko {input:N2} zł — nieodliczona część może być kosztem. Sprawdź kwotę i wpisz koszt ręcznie."));
        if (hasCostVat && status is null && source.DeductedVat is not null)
            info.Add("Nie ustalono statusu VAT firmy — nieodliczony VAT policzono z ewidencji VAT zakupu dokumentu.");
        var deducted = status == VatStatuses.Exempt ? 0m : source.DeductedVat ?? 0m;
        var skippedVat = lines.Where(x => !IncomeTaxRules.IsKpirField(x.Category.KpirField)).Select(x => x.Line).Concat(uncategorized).Select(x => Sign(x) * (x.Vat ?? 0)).ToList();
        var totalVat = costVat + skippedVat.Sum();
        // Odliczenie w całości to VAT stopki (bez stopki — suma VAT pozycji) co do grosza: tolerancja nie może ukryć odliczenia części małej kwoty.
        // Kilka groszy ponad tę kwotę nie zmniejsza kosztu.
        // Bez stopki pozycja z nieznanym VAT nie pozwala ustalić VAT dokumentu, więc nie wiadomo też, czy odliczono go w całości.
        var withoutVat = source.SummaryVat is null ? source.Lines.Where(UnknownVat).ToList() : [];
        var invoiceVat = source.SummaryVat ?? totalVat;
        var fullyDeducted = deducted != 0 && withoutVat.Count == 0 && (deducted == invoiceVat || Math.Sign(deducted) == Math.Sign(invoiceVat) &&
            Math.Abs(deducted) > Math.Abs(invoiceVat) && Math.Abs(deducted - invoiceVat) <= source.VatTolerance);
        // Koszt pozycji o nieznanym VAT byłby samym netto: gdy brutto albo stopka pokazują VAT, zniknąłby on z księgi po cichu.
        var exemptGap = status == VatStatuses.Exempt && source.SummaryVat is { } exemptVat && Math.Abs(exemptVat - totalVat) > source.VatTolerance;
        var lostVat = fullyDeducted ? [] : booked.Where(x => IncomeTaxRules.IsCostField(x.Category.KpirField) && x.Line.Net is not null && UnknownVat(x.Line) &&
            (x.Line.Gross is not null || exemptGap)).Select(x => x.Line).ToList();
        if (status != VatStatuses.Exempt && source.DeductedVat is not null && !fullyDeducted && booked.Any(x => IncomeTaxRules.IsCostField(x.Category.KpirField)))
        {
            if (source.SummaryVat is { } summary && Math.Abs(summary - totalVat) > source.VatTolerance)
                blocking.Add(string.Create(Polish, $"VAT pozycji ({totalVat:N2}) różni się od VAT stopki dokumentu ({summary:N2}), a VAT nie jest odliczony w całości — program nie ustali kosztu. Wpisz kwoty ręcznie."));
            else if (deducted != 0 && withoutVat.Count > 0)
            {
                blocking.Add($"Odliczono VAT, ale pozycje nie mają kwoty VAT ({Names(withoutVat)}) i dokument nie ma stopki VAT — program nie ustali, ile VAT jest kosztem. Uzupełnij VAT pozycji albo wpisz koszt ręcznie.");
                lostVat = [];
            }
            else if (deducted != 0 && skippedVat.Any(x => x != 0))
                blocking.Add("VAT odliczono tylko w części, a dokument ma też pozycje spoza księgi — program nie wie, których pozycji dotyczy odliczenie. Sprawdź kwotę kosztu i wpisz ją ręcznie.");
        }
        if (lostVat.Count > 0)
            blocking.Add($"Pozycje nie mają kwoty VAT ({Names(lostVat)}), a dokument pokazuje, że VAT w nich jest — uzupełnij VAT pozycji albo wpisz koszt ręcznie.");
        // Nieodliczony VAT = stopka − odliczenie: różnicę zaokrągleń między pozycjami a stopką przejmuje ostatnia pozycja.
        var remaining = deducted + (status != VatStatuses.Exempt && source.SummaryVat is { } vatTotal && Math.Abs(vatTotal - totalVat) <= source.VatTolerance ? totalVat - vatTotal : 0m);
        // Ostatnia pozycja kosztowa przejmuje resztę, chyba że część odliczenia należy do pozycji pominiętych.
        var costLines = skippedVat.Any(x => x != 0) ? 0 : booked.Count(x => IncomeTaxRules.IsCostField(x.Category.KpirField) && (x.Line.Vat ?? 0) != 0);

        // Wydatki sumujemy kategoriami: część niebędącą kosztem odejmuje się od całego wydatku (netto z nieodliczonym VAT), nie od samego netto.
        var spent = new Dictionary<int, decimal>();
        var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var research = 0m;
        var researchNames = new List<string>();
        var seenCost = 0;
        foreach (var (line, category) in booked)
        {
            var sign = Sign(line);
            var vat = sign * (line.Vat ?? 0);
            var net = sign * (line.Net ?? (line.Gross is { } g ? g - (line.Vat ?? 0) : 0));
            var amount = net;
            if (IncomeTaxRules.IsCostField(category.KpirField) && vat != 0 && !fullyDeducted)
            {
                seenCost++;
                var share = seenCost == costLines ? remaining : totalVat == 0 ? 0 : decimal.Round(deducted * vat / totalVat, 2, MidpointRounding.AwayFromZero);
                remaining -= share;
                amount = net + vat - share;
            }
            spent[category.Id] = spent.GetValueOrDefault(category.Id) + amount;
            if (category.ResearchCost && !string.IsNullOrWhiteSpace(line.Name)) researchNames.Add(line.Name.Trim());
        }
        foreach (var category in booked.Select(x => x.Category).DistinctBy(x => x.Id))
        {
            var amount = spent[category.Id];
            if (category.IsPartialCost)
            {
                var all = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
                amount = decimal.Round(all * category.CostPercent!.Value / 100m, 2, MidpointRounding.AwayFromZero);
                info.Add(string.Create(Polish, $"Kategoria {category.Code}: kosztem jest {category.CostPercent.Value:0.####}% wydatku — {amount:N2} z {all:N2}. Pozostałe {all - amount:N2} nie trafia do księgi."));
            }
            amounts[category.KpirField!] = amounts.GetValueOrDefault(category.KpirField!) + amount;
            if (category.ResearchCost) research += amount;
        }

        var counterparty = source.Direction == DocumentDirection.Internal ? null : source.Counterparty;
        var draft = new KpirEntryDraft(period, date, source.IsCorrection ? KpirEntryKinds.Correction : KpirEntryKinds.Regular,
            Text(source.KsefNumber, 64), Text(source.Number, 256), Text(TaxId(counterparty), 100), Text(counterparty?.Name, 512), Text(counterparty?.Address, 512),
            Text(source.Description ?? source.Lines.Select(x => x.Name).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)), 1000),
            Amount(amounts, IncomeTaxRules.SalesRevenue), Amount(amounts, IncomeTaxRules.OtherRevenue), Amount(amounts, IncomeTaxRules.PurchaseGoods),
            Amount(amounts, IncomeTaxRules.IncidentalCosts), Amount(amounts, IncomeTaxRules.Salaries), Amount(amounts, IncomeTaxRules.OtherExpenses),
            Amount(amounts, IncomeTaxRules.FreeColumn), null, research == 0 ? null : decimal.Round(research, 2),
            researchNames.Count == 0 ? null : Text(string.Join("; ", researchNames.Distinct()), 500), CounterpartyCountryCode: Country(counterparty));
        if (!draft.HasAmount) blocking.Add("Kwoty pozycji z kolumną księgi wynoszą zero.");
        if (counterparty is null && source.Direction != DocumentDirection.Internal) info.Add("Dokument nie ma kontrahenta (strony przeciwnej).");
        return new([draft], [.. blocking], [.. info]);
    }

    // Identyfikator podatkowy kontrahenta z kodem kraju (zagraniczny — numer VAT UE, a bez niego kraj i numer podatkowy).
    public static string? TaxId(KpirCounterparty? party)
    {
        if (party is null) return null;
        if (party.CountryCode is null or "PL") return string.IsNullOrWhiteSpace(party.TaxId) ? null : party.TaxId.Trim();
        if (!string.IsNullOrWhiteSpace(party.VatEuId)) return party.VatEuId.Trim();
        return string.IsNullOrWhiteSpace(party.TaxId) ? null : party.CountryCode + party.TaxId.Trim();
    }

    // ADR-088 §4.2: kraj numeru podatkowego — tylko razem z numerem.
    public static string? Country(KpirCounterparty? party) => TaxId(party) is null ? null : CounterpartyCountries.Normalize(party!.CountryCode);

    // Równe netto i brutto oznaczają pozycję bez VAT; każdy inny brak kwoty VAT to brak danych, a nie zero.
    private static bool UnknownVat(KpirSourceLine line) => line.Vat is null && (line.Net is null || line.Gross != line.Net);

    private static int Sign(KpirSourceLine line) => line.IsBeforeCorrection ? -1 : 1;

    private static decimal? Amount(Dictionary<string, decimal> amounts, string field) =>
        amounts.TryGetValue(field, out var value) ? decimal.Round(value, 2, MidpointRounding.AwayFromZero) : null;

    public static string Names(IEnumerable<KpirSourceLine> lines)
    {
        var names = lines.Select((x, i) => string.IsNullOrWhiteSpace(x.Name) ? $"pozycja bez nazwy" : x.Name.Trim()).Distinct().ToList();
        return string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" i {names.Count - 5} innych" : "");
    }

    public static string? Text(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var t && t.Length > max ? t[..max] : value.Trim();
}

// ADR-082 §3: Lp. księgi — numeracja od 1 w każdym roku, kolejność: miesiąc księgi, data zdarzenia, Id. Jedyne miejsce liczenia Lp.
// ADR-080 §9 pkt 5: wpis ze starego VATowca zostaje przy swojej Lp. (w tamtym programie od nowa w każdym miesiącu) i stoi w miesiącu według niej.
public sealed record KpirOrderRow(int Id, int Period, DateOnly? EventDate, int? LegacyNumber = null);

// Order — miejsce w roku, Number — Lp. do pokazania (0 — stary program nie nadał Lp.).
public readonly record struct KpirPosition(int Order, int Number);

public static class KpirOrder
{
    public static Dictionary<int, KpirPosition> Positions(IEnumerable<KpirOrderRow> rows)
    {
        var result = new Dictionary<int, KpirPosition>();
        foreach (var year in rows.GroupBy(x => x.Period / 100))
        {
            var lp = 0;
            foreach (var row in year.OrderBy(x => x.Period).ThenBy(x => x.LegacyNumber switch { > 0 => 0, 0 => 1, _ => 2 }).ThenBy(x => x.LegacyNumber)
                         .ThenBy(x => x.EventDate ?? DateOnly.MinValue).ThenBy(x => x.Id))
                result[row.Id] = new(++lp, row.LegacyNumber ?? lp);
        }
        return result;
    }
}
