using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-069 §7: dane dokumentu potrzebne do „Do ewidencji” — odczytane z tabel dokumentów przez usługę w Infrastructure.
// Ordinal — miejsce pozycji w dokumencie od 1 (kolejność zapisu).
public sealed record VatEntrySource(int DocumentId, string Direction, DateOnly? IssueDate, DateOnly? SaleDate, DateOnly? ReceivedDate,
    DateTimeOffset? KsefAssignedAt, string? CurrencyCode, decimal? DocumentRate, string? JpkProofCode, int? DefaultSaleRegisterId,
    int? DefaultPurchaseRegisterId, IReadOnlyList<VatSourceLine> Lines, IReadOnlyList<VatSourceSummary> Summaries, IReadOnlySet<string> Descriptions,
    string? InvoiceKind = null, VatCorrectionSource? Correction = null, string? Attention = null,
    bool ByReceipt = false, IReadOnlyList<VatSourcePayment>? Paid = null, decimal? Total = null)
{
    // Faktura korygująca (FA(3) RodzajFaktury KOR, KOR_ZAL, KOR_ROZ — rodzaj dokumentu, ADR-049).
    public bool IsCorrection => InvoiceKind?.StartsWith("KOR", StringComparison.Ordinal) == true;
}

// §7.3: zapłata dokumentu (PAID, przy zaliczce ADVANCE); bez kwoty — zapłacono całość.
public sealed record VatSourcePayment(DateOnly? Date, decimal? Amount);

// §7.12: powiązanie korekty z fakturą pierwotną — skutek wskazany przez wystawcę (TypKorekty: 1 — w dacie ujęcia faktury
// pierwotnej, 2 — w dacie wystawienia korekty, 3 — w innej dacie), okres faktury korygowanej (tekst, do wglądu) i okresy
// VAT zwykłych wierszy faktur pierwotnych po każdej stronie (Sale/Purchase).
public sealed record VatCorrectionSource(byte? Effect, string? CorrectedPeriod, IReadOnlyDictionary<string, int[]> OriginalPeriods);

public sealed record VatSourceLine(int Ordinal, int? LineNumber, string? LineUid, string? Name, int? CategoryId, int? RateId, decimal? Net,
    decimal? Vat, DateOnly? SaleDate, bool IsBeforeCorrection, decimal? ExchangeRate, string? Gtu, string? Procedure, decimal? Gross = null);

public sealed record VatSourceSummary(int CategoryId, int? RateId, decimal? Net, decimal? Vat, decimal? VatPln);

public sealed record VatMapRow(int CategoryId, int? RateId, string? NetField, string? VatField, string? NetSubsetField, string? BuyerNetField,
    string? BuyerVatField, string? Annotation, bool OutsideJpk);

public sealed record VatRegisterSetup(int Id, string Name, string Kind, decimal? DeductionPercent, bool FixedAssets, bool ApplyProportion,
    bool ReduceNetAmount, bool MarginPurchases);

// Registered — pozycje (Ordinal) już ujęte po danej stronie; SidesWithEntries — strony, które mają zwykłe wiersze.
public sealed record VatEntryContext(IReadOnlyList<VatMapRow> Map, IReadOnlyDictionary<int, VatRegisterSetup> Registers,
    IReadOnlyDictionary<int, decimal?> Rates, IReadOnlyDictionary<int, string> Categories, IReadOnlyDictionary<int, decimal?> Proportions,
    string? JpkVatForm, DateOnly Today, IReadOnlyDictionary<string, IReadOnlySet<int>> Registered, IReadOnlySet<string> SidesWithEntries,
    IReadOnlyList<VatPriorPart>? PriorParts = null);

public sealed record VatPriorPart(string Side, DateOnly? Date, VatEntryBaseItem[] Bases, bool Manual);

// Blocking — uwagi wymagające decyzji użytkownika (podzbiór Warnings); pozostałe są informacją. Wpis zbiorczy pomija dokument z Blocking.
public sealed record VatEntryCalculation(VatEntryDraft[] Entries, VatEntryProposalLine[] Lines, string[] Warnings, string[] Blocking, bool HasBuyerRate = false, bool HasMargin = false);

// Silnik propozycji wierszy ewidencji (§7.2–§7.10): podpowiedź miesiąca, podział sprzedaży według dat pozycji, kwoty pól K
// z mapy JPK_V7(3) i rejestru, kwoty w złotych kursem pozycji albo dokumentu, oznaczenia wiersza. Nic nie zapisuje.
public static class VatEntryCalculator
{
    private const string Sale = VatRegisterKind.Sale, Purchase = VatRegisterKind.Purchase;

    // Przedrostek uwagi informacyjnej (niewymagającej decyzji); Propose go usuwa przed zwróceniem tekstu.
    private const string Info = "\u0001";

    // Kwoty w komunikatach zawsze po polsku — także na serwerze z innym językiem systemu.
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    private sealed class Cell
    {
        public DateOnly Date;
        public int Category;
        public int? Rate;
        public decimal Net, Vat;
        public decimal? NetPln, VatPln;
        public decimal NetOnly, GrossOnly; // pozycje bez podanego VAT: podatek liczony od sumy części, jak w stopce
        public readonly List<VatSourceLine> Lines = [];
        public readonly List<VatEntryLineItem> Copies = [];
    }

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static int Period(DateOnly date) => date.Year * 100 + date.Month;

    public static VatEntryCalculation Propose(VatEntrySource doc, VatEntryContext ctx, VatEntryProposalRequest? choice)
    {
        choice ??= new();
        var warnings = new List<string>();
        var blocking = new List<string>();
        void Warn(string text)
        {
            var info = text.StartsWith(Info, StringComparison.Ordinal);
            if (info) text = text[Info.Length..];
            if (!warnings.Contains(text)) warnings.Add(text);
            if (!info && !blocking.Contains(text)) blocking.Add(text);
        }
        var overrides = (choice.LineDates ?? []).GroupBy(x => x.Ordinal).ToDictionary(x => x.Key, x => x.Last().Date);
        var fallback = doc.SaleDate ?? doc.IssueDate;
        if (fallback is null && (doc.Direction != DocumentDirection.Sale || doc.IsCorrection || doc.Lines.Count == 0 ||
            doc.Lines.All(x => x.CategoryId is null) || doc.Lines.Any(x => x.SaleDate is null)))
        {
            Warn("Brak daty sprzedaży i wystawienia — uzupełnij dokument przed wpisem do ewidencji.");
            return new([], [], [.. warnings], [.. blocking]);
        }
        if (doc.IssueDate is null && (doc.Descriptions.Contains("FP") || doc.IsCorrection && KsefDate(doc) is null))
        {
            Warn("Brak daty wystawienia niezbędnej do ustalenia okresu.");
            return new([], [], [.. warnings], [.. blocking]);
        }
        DateOnly LineDate(VatSourceLine line) => overrides.TryGetValue(line.Ordinal, out var date) ? date : line.SaleDate ?? fallback!.Value;
        var lines = doc.Lines.Select(x => (Line: x, Filled: Amounts(ctx, x))).Select(p => p.Line with { Net = p.Filled.Net, Vat = p.Filled.Vat })
            .Select(x => new VatEntryProposalLine(x.Ordinal, x.LineNumber, x.Name, x.Net, x.Vat, x.CategoryId, x.RateId, x.SaleDate,
            LineDate(x), x.IsBeforeCorrection, ctx.Registered.Where(r => r.Value.Contains(x.Ordinal)).Select(r => r.Key).Order().ToArray())).ToArray();

        var main = doc.Direction switch
        {
            DocumentDirection.Sale => Sale,
            DocumentDirection.Purchase => Purchase,
            _ => doc.DefaultSaleRegisterId is not null ? Sale : doc.DefaultPurchaseRegisterId is not null ? Purchase : null
        };
        if (main is null)
        {
            Warn("Rodzaj dokumentu nie ma domyślnego rejestru VAT — wybierz rejestr.");
            return new([], lines, [.. warnings], [.. blocking]);
        }

        var rates = CheckRates(doc, ctx, choice, main, Warn);
        if (blocking.Count > 0) return new([], lines, [.. warnings], [.. blocking], rates.Buyer, rates.Margin);
        var entries = new List<VatEntryDraft>();
        if (main == Sale) entries.AddRange(SaleEntries(doc, ctx, choice, LineDate, Warn));
        else
        {
            var buyer = BuyerEntry(doc, ctx, choice, Warn);
            if (buyer is not null) entries.Add(buyer);
            var purchase = PurchaseEntry(doc, ctx, choice, buyer?.Period, Warn);
            if (purchase is not null) entries.Add(purchase);
        }
        // Bez uwagi „okres już rozliczony” liczonej z terminu JPK: o zamknięciu okresu decyduje użytkownik (właściciel
        // 2026-12-11); ostrzeżenie wróci razem z tabelą zamkniętych okresów firmy (osobny temat, poza ADR-069).
        if (doc.Attention is { } attention) Warn(DocumentAttention.Blocking(attention));
        return new([.. entries], lines, [.. warnings], [.. blocking], rates.Buyer, rates.Margin);
    }

    public static (bool Buyer, bool Margin) CheckRates(VatEntrySource doc, VatEntryContext ctx, VatEntryProposalRequest choice,
        string main, Action<string> warn)
    {
        var groups = doc.Lines.Where(x => x.CategoryId.HasValue).Select(x => (CategoryId: x.CategoryId!.Value, x.RateId)).Distinct().ToList();
        if (groups.Count == 0) groups = [.. doc.Summaries.Select(x => (x.CategoryId, x.RateId))];
        bool buyer = false, margin = false;
        foreach (var group in groups)
        {
            var map = Map(ctx, group.CategoryId, group.RateId);
            buyer |= main == Purchase && map?.BuyerVatField is not null;
            margin |= main == Sale && map?.NetField == JpkV7Fields.SaleMargin;
            if (main == Purchase && map?.BuyerVatField is not null && BuyerPercent(ctx, group.RateId, choice) is null)
                warn($"Brak stawki VAT należnego dla {Group(ctx, group.CategoryId, group.RateId)} — wybierz polską stawkę i przelicz.");
            if (main == Sale && map?.NetField == JpkV7Fields.SaleMargin && choice.MarginPurchaseValue is not null &&
                (choice.MarginRateId is not { } id || ctx.Rates.GetValueOrDefault(id) is not > 0 ||
                 !ctx.Categories.Any(x => x.Value == "KR" && Map(ctx, x.Key, id) is { NetField: not null, VatField: not null })))
                warn("Wybierz stawkę VAT od marży z mapą pól JPK i przelicz.");
        }
        return (buyer, margin);
    }

    private static VatMapRow? Map(VatEntryContext ctx, int category, int? rate) =>
        ctx.Map.FirstOrDefault(x => x.CategoryId == category && x.RateId == rate && rate is not null) ??
        ctx.Map.FirstOrDefault(x => x.CategoryId == category && x.RateId is null);

    private static string Group(VatEntryContext ctx, int category, int? rate) =>
        (ctx.Categories.TryGetValue(category, out var code) ? code : $"#{category}") +
        (rate is { } r && ctx.Rates.TryGetValue(r, out var p) && p is { } percent ? string.Create(Polish, $" {percent:0.##}%") : "");

    // Komórki: grupa kategoria + stawka w jednej dacie, kwoty w walucie i w złotych (§7.2 „Grosze” i „Waluta”).
    private static List<Cell> Cells(VatEntrySource doc, VatEntryContext ctx, string side, Func<VatSourceLine, DateOnly> lineDate,
        Action<string> warn, bool splitByDate)
    {
        var pln = doc.CurrencyCode is null || doc.CurrencyCode == "PLN";
        var registered = ctx.Registered.TryGetValue(side, out var set) ? set : new HashSet<int>();
        var withCategory = doc.Lines.Where(x => x.CategoryId is not null).ToList();
        // Bez kategorii w żadnej pozycji kwoty bierzemy ze stopki — nic nie ginie, więc to tylko informacja.
        var fromSummaries = withCategory.Count == 0 && doc.Summaries.Count > 0;
        // Pozycja bez kategorii nie wstrzymuje wpisu, gdy pozycje razem dają stopkę: kwoty i tak są ze stopki.
        var covered = fromSummaries || doc.Summaries.Count > 0 && registered.Count == 0 && doc.Summaries.All(x => x.Net is not null) &&
            withCategory.Select(x => splitByDate ? lineDate(x) : default).Distinct().Count() == 1 &&
            doc.Summaries.Sum(x => x.Net) == doc.Lines.Sum(x => (x.IsBeforeCorrection ? -1 : 1) * Amounts(ctx, x).Net);
        foreach (var line in doc.Lines.Where(x => x.CategoryId is null && (x.Net ?? x.Gross ?? 0) != 0))
            warn(covered ? Info + $"Pozycja {line.Ordinal} nie ma kategorii VAT — kwoty wzięto ze stopki VAT dokumentu."
                : $"Pozycja {line.Ordinal} nie ma kategorii VAT — pominięta.");
        var cells = new List<Cell>();
        if (withCategory.Count == 0)
        {
            if (ctx.SidesWithEntries.Contains(side)) return cells;
            var date = (doc.SaleDate ?? doc.IssueDate)!.Value;
            foreach (var s in doc.Summaries)
            {
                var cell = new Cell { Date = date, Category = s.CategoryId, Rate = s.RateId, Net = s.Net ?? 0, Vat = s.Vat ?? 0 };
                cell.NetPln = pln ? cell.Net : doc.DocumentRate is { } rate ? Round(cell.Net * rate) : null;
                cell.VatPln = pln ? cell.Vat : s.VatPln ?? (doc.DocumentRate is { } r2 ? Round(cell.Vat * r2) : null);
                cells.Add(cell);
            }
            if (!pln && doc.DocumentRate is null && cells.Count > 0) warn("Brak kursu waluty dokumentu — kwoty w złotych wpisz ręcznie.");
            return cells;
        }
        var open = withCategory.Where(x => !registered.Contains(x.Ordinal)).ToList();
        if (open.Count == 0) return cells;
        var missingRate = false;
        foreach (var line in open)
        {
            var sign = line.IsBeforeCorrection ? -1 : 1;
            var date = splitByDate ? lineDate(line) : doc.SaleDate ?? doc.IssueDate ?? lineDate(line);
            var percent = line.RateId is { } id && ctx.Rates.TryGetValue(id, out var p) ? p : null;
            var filled = Amounts(ctx, line);
            var net = sign * (filled.Net ?? 0);
            var vat = sign * (filled.Vat ?? 0);
            var exchange = pln ? (decimal?)null : line.ExchangeRate ?? doc.DocumentRate;
            var source = pln ? null : line.ExchangeRate is not null ? VatEntryRateSource.Line : doc.DocumentRate is not null ? VatEntryRateSource.Document : null;
            if (!pln && exchange is null) missingRate = true;
            decimal? netPln = pln ? net : exchange is { } e ? Round(net * e) : null;
            decimal? vatPln = pln ? vat : exchange is { } e2 ? Round(vat * e2) : null;
            var cell = cells.FirstOrDefault(x => x.Date == date && x.Category == line.CategoryId && x.Rate == line.RateId);
            if (cell is null) cells.Add(cell = new Cell { Date = date, Category = line.CategoryId!.Value, Rate = line.RateId, NetPln = 0, VatPln = 0 });
            if (line.Vat is null && percent is not null && line.Net is { } netOnly) cell.NetOnly += sign * netOnly;
            else if (line.Vat is null && percent is not null && line.Gross is { } grossOnly) cell.GrossOnly += sign * grossOnly;
            else { cell.Net += net; cell.Vat += vat; }
            cell.NetPln = cell.NetPln is { } a && netPln is { } b ? a + b : null;
            cell.VatPln = cell.VatPln is { } c && vatPln is { } d ? c + d : null;
            cell.Lines.Add(line);
            cell.Copies.Add(new(line.Ordinal, line.LineNumber, line.LineUid, line.Name, line.Net, line.Vat, line.CategoryId, line.RateId,
                line.IsBeforeCorrection, exchange, source, netPln, vatPln));
        }
        if (missingRate) warn("Brak kursu waluty — kwoty w złotych wpisz ręcznie.");
        foreach (var cell in cells.Where(x => x.NetOnly != 0 || x.GrossOnly != 0))
        {
            var percent = ctx.Rates[cell.Rate!.Value]!.Value;
            var tax = DocumentLineAmounts.VatFromGross(cell.GrossOnly, percent);
            cell.Net += cell.NetOnly + cell.GrossOnly - tax;
            cell.Vat += Round(cell.NetOnly * percent / 100) + tax;
            if (pln) (cell.NetPln, cell.VatPln) = (cell.Net, cell.Vat);
        }
        AddFooterGroups(doc, ctx, cells, registered.Count == 0, pln, warn);
        // §7.13: źródłem kwot jest stopka VAT, a pozycje tylko dzielą ją na daty. Cała grupa w jednej części — kwoty ze stopki;
        // kilka części — kwoty z pozycji, a różnica zaokrągleń trafia do ostatniej (najpóźniejszej) części grupy.
        var previous = ctx.PriorParts?.Where(x => x.Side == side).ToList();
        foreach (var group in cells.GroupBy(x => (x.Category, x.Rate)))
        {
            var summaries = doc.Summaries.Where(x => x.CategoryId == group.Key.Category && x.RateId == group.Key.Rate).ToList();
            if (summaries.Count == 0) continue;
            var summary = new VatSourceSummary(group.Key.Category, group.Key.Rate,
                summaries.All(x => x.Net.HasValue) ? summaries.Sum(x => x.Net) : null,
                summaries.All(x => x.Vat.HasValue) ? summaries.Sum(x => x.Vat) : null,
                summaries.All(x => x.VatPln.HasValue) ? summaries.Sum(x => x.VatPln) : null);
            var parts = group.OrderBy(x => x.Date).ToList();
            var last = parts[^1];
            var name = Group(ctx, group.Key.Category, group.Key.Rate);
            var prior = withCategory.Where(x => registered.Contains(x.Ordinal) && x.CategoryId == group.Key.Category && x.RateId == group.Key.Rate).ToList();
            var priorCount = 0;
            if (prior.Count > 0)
            {
                // ADR-069 §7.2 — odejmujemy rzeczywiście objęte podstawy. Nie poprawiamy zapisanych wierszy.
                var used = previous?.SelectMany(x => x.Bases.Where(b => b.VatCategoryId == group.Key.Category && b.VatRateId == group.Key.Rate)
                    .Select(b => (x.Date, x.Manual, b.NetAmount, b.VatAmount))).ToList()
                    ?? [];
                priorCount = used.Count;
                if (!pln || side == Purchase || doc.IsCorrection || priorCount == 0 || used.Any(x => x.Manual || x.Date is null || x.Date >= last.Date))
                {
                    warn($"Grupa {name} ma zapisane części — sprawdź ręcznie podział i rozliczenie zaokrągleń.");
                    if (previous is not null && (priorCount == 0 || used.Any(x => x.Manual) ||
                        summary.Net is { } net && net != used.Sum(x => x.NetAmount) + parts.Sum(x => x.Net) ||
                        summary.Vat is { } tax && tax != used.Sum(x => x.VatAmount) + parts.Sum(x => x.Vat)))
                        return [];
                    continue;
                }
                summary = summary with { Net = summary.Net - used.Sum(x => x.NetAmount), Vat = summary.Vat - used.Sum(x => x.VatAmount) };
                if (summary.Net is { } netLeft && Math.Abs(netLeft - parts.Sum(x => x.Net)) > (parts.Any(x => x.GrossOnly != 0) ? .01m * (parts.Count + priorCount) : 0) ||
                    summary.Vat is { } vatLeft && Math.Abs(vatLeft - parts.Sum(x => x.Vat)) > .01m * (parts.Count + priorCount))
                {
                    warn($"Grupa {name} — suma części nie odpowiada stopce. Sprawdź zapisane wiersze przed kolejnym wpisem.");
                    return [];
                }
            }
            if (parts.Count == 1 && prior.Count == 0 && (pln || last.Lines.Select(x => x.ExchangeRate ?? doc.DocumentRate).Distinct().Count() <= 1))
            {
                var (net, tax) = (summary.Net ?? last.Net, summary.Vat ?? last.Vat);
                if (Math.Abs(net - last.Net) > .01m * last.Lines.Count || Math.Abs(tax - last.Vat) > .01m * last.Lines.Count)
                    warn(Info + string.Create(Polish, $"Pozycje {name} dają netto {last.Net:0.00} i VAT {last.Vat:0.00}, a stopka VAT {net:0.00} i {tax:0.00} — do ewidencji przyjęto kwoty ze stopki."));
                if (!pln && tax != last.Vat && (last.Lines.Count == 0 ? doc.DocumentRate : last.Lines[0].ExchangeRate ?? doc.DocumentRate) is { } exchange) last.VatPln = Round(tax * exchange);
                (last.Net, last.Vat) = (net, tax);
            }
            Reconcile(parts, summary.Net, x => x.Net, (x, v) => x.Net = v, last, name, "Netto", warn, priorCount);
            Reconcile(parts, summary.Vat, x => x.Vat, (x, v) => x.Vat = v, last, name, "VAT", warn, priorCount);
            if (pln) { foreach (var part in parts) (part.NetPln, part.VatPln) = (part.Net, part.Vat); continue; }
            if (parts.Count == 1 && parts[0].Lines.Count > 0 && summary.Net is { } single && parts[0].Lines.Select(x => x.ExchangeRate ?? doc.DocumentRate).Distinct().Count() == 1 &&
                (parts[0].Lines[0].ExchangeRate ?? doc.DocumentRate) is { } oneRate)
                parts[0].NetPln = Round(single * oneRate);
            if (parts.All(x => x.VatPln is not null))
                Reconcile(parts, summary.VatPln, x => x.VatPln!.Value, (x, v) => x.VatPln = v, last, name, "VAT w złotych", warn);
        }
        return cells;
    }

    // §7.13: grupy stopki, których nie ma żadna pozycja. Jeden wpis — wchodzą ze stopki; podział na daty albo pozycje w innej grupie niż
    // stopka — nie wiadomo, gdzie należą, więc decyduje użytkownik.
    private static void AddFooterGroups(VatEntrySource doc, VatEntryContext ctx, List<Cell> cells, bool first, bool pln, Action<string> warn)
    {
        if (!first) return;
        var missing = doc.Summaries.Where(s => ((s.Net ?? 0) != 0 || (s.Vat ?? 0) != 0) && !doc.Lines.Any(x => x.CategoryId == s.CategoryId && x.RateId == s.RateId)).ToList();
        if (missing.Count == 0) return;
        var names = string.Join(", ", missing.Select(x => Group(ctx, x.CategoryId, x.RateId)).Distinct());
        var foreign = cells.Where(c => (c.Net != 0 || c.Vat != 0) && !doc.Summaries.Any(s => s.CategoryId == c.Category && s.RateId == c.Rate)).ToList();
        if (foreign.Count > 0)
        {
            warn($"Pozycje mają kategorię albo stawkę VAT ({string.Join(", ", foreign.Select(x => Group(ctx, x.Category, x.Rate)).Distinct())}), której nie ma w stopce VAT ({names}) — popraw pozycje albo stopkę.");
            return;
        }
        var dates = cells.Select(x => x.Date).Distinct().ToList();
        if (dates.Count > 1)
        {
            warn($"Stopka VAT ma kwoty {names}, których nie ma w pozycjach — nie wiadomo, do której daty należą. Uzupełnij pozycje albo wpisz kwoty ręcznie.");
            return;
        }
        foreach (var s in missing)
        {
            var (net, tax) = (s.Net ?? 0, s.Vat ?? 0);
            cells.Add(new Cell
            {
                Date = dates[0],
                Category = s.CategoryId,
                Rate = s.RateId,
                Net = net,
                Vat = tax,
                NetPln = pln ? net : doc.DocumentRate is { } a ? Round(net * a) : null,
                VatPln = pln ? tax : s.VatPln ?? (doc.DocumentRate is { } b ? Round(tax * b) : null)
            });
        }
    }

    private static (decimal? Net, decimal? Vat) Amounts(VatEntryContext ctx, VatSourceLine line) =>
        DocumentLineAmounts.Fill(line.RateId, line.Net, line.Vat, line.Gross, ctx.Rates);

    private static void Reconcile(List<Cell> parts, decimal? total, Func<Cell, decimal> get, Action<Cell, decimal> set, Cell last, string name,
        string what, Action<string> warn, int priorCount = 0)
    {
        if (total is not { } expected) return;
        var difference = expected - parts.Sum(get);
        if (difference == 0) return;
        if (Math.Abs(difference) <= 0.01m * (parts.Count + priorCount)) set(last, get(last) + difference);
        else warn(string.Create(Polish, $"{what} grupy {name} różni się od stopki o {difference:0.00} — program jej nie rozkłada; sprawdź kwoty części."));
    }

    private static int? RegisterFor(VatEntryContext ctx, int? chosen, int? fallback, string kind, string what, Action<string> warn)
    {
        var id = chosen ?? fallback;
        if (id is null) { warn($"Rodzaj dokumentu nie ma domyślnego rejestru {what} — wybierz rejestr."); return null; }
        if (!ctx.Registers.TryGetValue(id.Value, out var register) || register.Kind != kind)
        {
            warn($"Wybrany rejestr nie jest rejestrem {what}.");
            return null;
        }
        return id;
    }

    private static IEnumerable<VatEntryDraft> SaleEntries(VatEntrySource doc, VatEntryContext ctx, VatEntryProposalRequest choice,
        Func<VatSourceLine, DateOnly> lineDate, Action<string> warn)
    {
        // Faktura korygująca — jeden wiersz skutku korekty (§7.12), bez podziału według dat pozycji.
        var cells = Cells(doc, ctx, Sale, lineDate, warn, !doc.IsCorrection);
        if (cells.Count == 0)
        {
            if (ctx.SidesWithEntries.Contains(Sale)) warn("Dokument jest już w ewidencji sprzedaży (wszystkie pozycje ujęte).");
            yield break;
        }
        var registerId = RegisterFor(ctx, choice.SaleRegisterId, doc.DefaultSaleRegisterId, Sale, "sprzedaży", warn);
        if (registerId is null) yield break;
        int? correctionPeriod = doc.IsCorrection && choice.SalePeriod is null ? SaleCorrectionPeriod(doc, ctx, cells, warn) : null;
        var fp = !doc.IsCorrection && doc.Descriptions.Contains("FP");
        var proof = fp ? JpkV7Fields.InvoiceToReceipt : doc.JpkProofCode is JpkV7Fields.Receipts or JpkV7Fields.Internal ? doc.JpkProofCode : null;
        if (fp && doc.JpkProofCode is not null) warn(Info + $"Dokument ma opis FP i rodzaj z oznaczeniem {doc.JpkProofCode} — przyjęto FP.");
        if (fp) warn(Info + "Faktura do paragonu (FP): miesiąc wystawienia; kwoty nie wchodzą do sum i deklaracji.");
        var general = false;
        // §7.7: automat liczy jedną marżę z jedną stawką na dokument; kilka grup albo części marży — kwoty ręcznie.
        var marginCells = cells.Count(x => Map(ctx, x.Category, x.Rate)?.NetField == JpkV7Fields.SaleMargin);
        if (marginCells > 1)
            warn("Dokument ma kilka rozliczeń marży (różne grupy albo daty) — podstawę i VAT od marży wpisz ręcznie w wierszach.");
        foreach (var part in cells.GroupBy(x => x.Date).OrderBy(x => x.Key))
        {
            var period = choice.SalePeriod ?? correctionPeriod ?? (fp && doc.IssueDate is { } issued ? Period(issued) : Period(part.Key));
            general |= choice.SalePeriod is null && !fp && !doc.IsCorrection;
            var amounts = new Dictionary<string, decimal>();
            var markers = new SortedSet<string>(StringComparer.Ordinal);
            var bases = new List<VatEntryBaseItem>();
            var copies = new List<VatEntryLineItem>();
            var computable = period >= JpkV7Fields.FirstEntryPeriod;
            decimal? marginValue = null;
            foreach (var cell in part)
            {
                var map = Map(ctx, cell.Category, cell.Rate);
                var name = Group(ctx, cell.Category, cell.Rate);
                if (map?.OutsideJpk == true) { warn(Info + $"Kwoty grupy {name} nie trafiają do JPK_V7 (procedura poza ewidencją JPK)."); continue; }
                bases.Add(new(cell.Category, cell.Rate, cell.Net, cell.Vat));
                copies.AddRange(cell.Copies);
                if (map is null) { warn($"Brak mapy pól JPK dla grupy {name} — kwoty wpisz ręcznie."); continue; }
                if (map.Annotation is { } note && JpkV7Fields.SaleMarkers.Contains(note)) markers.Add(note);
                if (!computable || cell.NetPln is not { } net) continue;
                if (map.NetField is null) { warn($"Grupa {name} nie ma pól JPK po stronie sprzedawcy — kwoty wpisz ręcznie."); continue; }
                Add(amounts, map.NetField, net);
                if (map.NetSubsetField is { } subset) Add(amounts, subset, net);
                if (map.NetField == JpkV7Fields.SaleMargin)
                {
                    if (marginCells == 1 && Margin(ctx, choice, net, warn) is { } margin)
                    {
                        foreach (var (field, amount) in margin.Amounts) Add(amounts, field, amount);
                        marginValue = choice.MarginPurchaseValue;
                    }
                }
                else if (map.VatField is { } vatField && cell.VatPln is { } vat) Add(amounts, vatField, vat);
                else if (cell.VatPln is { } other && other != 0) warn($"Grupa {name} ma VAT, a mapa nie ma pola VAT — sprawdź kwoty.");
            }
            if (bases.Count == 0) continue;
            if (!computable) warn("Dla okresów przed październikiem 2020 (JPK_VAT, inna numeracja pól) program nie wylicza kwot pól K — wpisz je ręcznie.");
            if (proof is not null) markers.Add(proof);
            if (proof is not (JpkV7Fields.Receipts or JpkV7Fields.Internal))
                foreach (var gtu in part.SelectMany(x => x.Lines).Select(x => x.Gtu).OfType<string>()) markers.Add(gtu);
            foreach (var procedure in part.SelectMany(x => x.Lines).Select(x => x.Procedure).OfType<string>().Where(JpkV7Fields.SaleMarkers.Contains))
                markers.Add(procedure);
            if (doc.Descriptions.Contains("TP")) markers.Add(JpkV7Fields.RelatedParty);
            if (doc.Descriptions.Contains("TRIANGULAR")) markers.Add(JpkV7Fields.TriangularSecond);
            FitSchema(period, amounts, markers, warn);
            var rates = copies.Select(x => x.ExchangeRate).Distinct().ToList();
            yield return new VatEntryDraft(Sale, registerId.Value, period, part.Key, doc.IssueDate, doc.ReceivedDate, false, Items(amounts),
                [.. markers], [.. bases], [.. copies], ExchangeRate: rates.Count == 1 ? rates[0] : doc.Lines.Count == 0 ? doc.DocumentRate : null,
                EventKind: EventKind(doc), MarginPurchaseValue: marginValue,
                MarginRateId: marginValue is null ? null : choice.MarginRateId, MarginNote: marginValue is null ? null : string.IsNullOrWhiteSpace(choice.MarginNote) ? null : choice.MarginNote.Trim());
        }
        if (general) warn(Info + "Miesiąc podpowiedziany według zasad ogólnych (art. 19a ust. 1) — przy zaliczkach, usługach ciągłych, WDT i metodzie kasowej wybierz go sam.");
    }

    // §7.7 (broszura MF 01.2026 s. 37): marża = brutto − wartość nabycia; VAT = marża × stawka / (100 + stawka), do grosza;
    // marża ujemna — podstawa ujemna, VAT 0,00. Pola stawki z wiersza mapy KR dla wybranej stawki.
    // Bez wartości nabycia wiersz ma tylko brutto (SprzedazVAT_Marza) — sposób „suma marż za okres” (dowód WEW).
    private static (List<(string Field, decimal Amount)> Amounts, decimal Margin)? Margin(VatEntryContext ctx, VatEntryProposalRequest choice,
        decimal gross, Action<string> warn)
    {
        if (choice.MarginPurchaseValue is not { } bought)
        {
            warn("Procedura marży: podaj wartość nabycia (marża liczona dla tej faktury). Przy sumie marż za okres zostaw ją pustą — " +
                "wiersz będzie miał tylko kwotę brutto, a podstawę i VAT od sumy marż wpiszesz na dowodzie wewnętrznym (WEW).");
            return null;
        }
        var rateId = choice.MarginRateId;
        var percent = rateId is { } id && ctx.Rates.TryGetValue(id, out var p) ? p : null;
        var kr = ctx.Categories.Where(x => x.Value == "KR").Select(x => (int?)x.Key).FirstOrDefault();
        var map = kr is { } category && rateId is not null ? Map(ctx, category, rateId) : null;
        if (percent is not > 0 || map?.NetField is null || map.VatField is null)
        {
            warn("Procedura marży: nie ma mapy pól JPK dla wybranej stawki (kategoria KR) — wybierz inną stawkę albo wpisz kwoty ręcznie.");
            return null;
        }
        var margin = gross - bought;
        var vat = margin > 0 ? Round(margin * percent.Value / (100 + percent.Value)) : 0m;
        warn(Info + string.Create(Polish, $"Marża {margin:0.00} zł (brutto {gross:0.00} − nabycie {bought:0.00}): podstawa {margin - vat:0.00}, VAT {vat:0.00} według stawki {percent:0.##}%") +
            (margin < 0 ? " — marża ujemna, VAT 0,00." : "."));
        return ([(map.NetField, margin - vat), (map.VatField, vat)], margin);
    }

    private static string? EventKind(VatEntrySource doc) => doc.IsCorrection ? VatEntryEventKind.Correction : null;

    // Data nadania numeru KSeF według czasu polskiego (§7.3, §13.2).
    private static DateOnly? KsefDate(VatEntrySource doc) =>
        doc.KsefAssignedAt is { } assigned ? PolishTime.Date(assigned) : null;

    // Kierunek korekty: VAT w walucie dokumentu, przy zerowym VAT — netto. Zero (np. korekta danych) — jak zmniejszenie.
    private static bool Decreases(IEnumerable<Cell> cells)
    {
        var list = cells.ToList();
        var vat = list.Sum(x => x.Vat);
        return vat != 0 ? vat < 0 : list.Sum(x => x.Net) <= 0;
    }

    // §7.12 — miesiąc korekty sprzedaży (art. 29a ust. 13, 13a, 15, 17). Program nie zna przyczyny korekty ani daty
    // potwierdzenia poza KSeF — wtedy podpowiada, a uwaga wymaga decyzji.
    private static int SaleCorrectionPeriod(VatEntrySource doc, VatEntryContext ctx, List<Cell> cells, Action<string> warn)
    {
        var issued = (KsefDate(doc) ?? doc.IssueDate)!.Value;
        if (Decreases(cells))
        {
            if (doc.KsefAssignedAt is not null)
            {
                warn(Info + "Korekta zmniejszająca wystawiona w KSeF — miesiąc wystawienia korekty w KSeF (art. 29a ust. 13).");
                return Period(issued);
            }
            warn("Korekta zmniejszająca poza KSeF — wybierz miesiąc, w którym masz potwierdzenie otrzymania korekty przez nabywcę " +
                "(art. 29a ust. 13a; bez potwierdzenia m.in. eksport, WDT, sprzedaż opodatkowana poza krajem — ust. 15).");
            return Period(issued);
        }
        var originals = doc.Correction?.OriginalPeriods.GetValueOrDefault(Sale) ?? [];
        switch (doc.Correction?.Effect)
        {
            case 1 when originals.Length == 1:
                warn(Info + $"Korekta zwiększająca w dacie ujęcia faktury pierwotnej — okres faktury pierwotnej {VatRegisterText.Period(originals[0])} " +
                    "(art. 29a ust. 17); jeśli ten okres jest złożony, potrzebna korekta pliku JPK.");
                return originals[0];
            case 1 when originals.Length > 1:
                warn($"Faktura pierwotna jest w ewidencji w kilku miesiącach ({string.Join(", ", originals.Select(VatRegisterText.Period))}) — " +
                    "wybierz miesiąc korekty (albo podziel ją ręcznie).");
                return originals[^1];
            case 1:
                warn("Korekta zwiększająca w dacie ujęcia faktury pierwotnej, a faktury pierwotnej nie ma w ewidencji — wybierz okres jej sprzedaży.");
                return Period(issued);
            case 2:
                warn(Info + "Korekta zwiększająca ze skutkiem w dacie wystawienia korekty — miesiąc wystawienia (art. 29a ust. 17).");
                return Period(issued);
            default:
                warn("Korekta zwiększająca: wybierz miesiąc według przyczyny — istniała przy sprzedaży: okres faktury pierwotnej, " +
                    "powstała później: miesiąc jej powstania (art. 29a ust. 17)." +
                    (doc.Correction?.CorrectedPeriod is { } text ? $" Okres korygowany według wystawcy: {text}." : ""));
                return originals.Length == 1 ? originals[0] : Period(issued);
        }
    }

    private static decimal? BuyerPercent(VatEntryContext ctx, int? own, VatEntryProposalRequest choice)
    {
        if (own is { } id && ctx.Rates.TryGetValue(id, out var rate) && rate is > 0) return rate;
        return choice.BuyerRateId is { } chosen && ctx.Rates.TryGetValue(chosen, out var picked) && picked is >= 0 ? picked : null;
    }

    // §7.3a: dokument zakupu z kategorią, której mapa ma pola nabywcy — wiersz sprzedaży z VAT należnym.
    private static VatEntryDraft? BuyerEntry(VatEntrySource doc, VatEntryContext ctx, VatEntryProposalRequest choice, Action<string> warn)
    {
        var cells = Cells(doc, ctx, Sale, _ => (doc.SaleDate ?? doc.IssueDate)!.Value, warn, false)
            .Where(x => Map(ctx, x.Category, x.Rate)?.BuyerNetField is not null).ToList();
        if (cells.Count == 0) return null;
        var registerId = RegisterFor(ctx, choice.SaleRegisterId, doc.DefaultSaleRegisterId, Sale, "sprzedaży (VAT należny)", warn);
        if (registerId is null) return null;
        var date = (doc.SaleDate ?? doc.IssueDate)!.Value;
        var period = choice.SalePeriod ?? Period(date);
        var amounts = new Dictionary<string, decimal>();
        if (period >= JpkV7Fields.FirstEntryPeriod)
            foreach (var cell in cells)
            {
                var map = Map(ctx, cell.Category, cell.Rate)!;
                if (cell.NetPln is not { } net) continue;
                Add(amounts, map.BuyerNetField!, net);
                if (map.BuyerVatField is { } vatField && BuyerPercent(ctx, cell.Rate, choice) is { } percent) Add(amounts, vatField, Round(net * percent / 100));
            }
        else warn("Dla okresów przed październikiem 2020 (JPK_VAT, inna numeracja pól) program nie wylicza kwot pól K — wpisz je ręcznie.");
        FitSchema(period, amounts, null, warn);
        // §7.12: zmniejszenie przy WNT, imporcie usług i nabyciach z art. 17 ust. 1 pkt 5 — oba skutki w miesiącu przyczyny.
        if (doc.IsCorrection && choice.SalePeriod is null && Decreases(cells))
            warn("Korekta zmniejszająca nabycia z VAT należnym (WNT, import usług, odwrotne obciążenie) — oba skutki w miesiącu, " +
                "w którym zaistniała przyczyna obniżenia (art. 30a ust. 1a, art. 29a ust. 15a, art. 86 ust. 19c) — wybierz go.");
        else warn(Info + "Miesiąc VAT należnego podpowiedziany według zasad ogólnych — przy WNT (art. 20) wybierz go sam.");
        var copies = cells.SelectMany(x => x.Copies).ToList();
        var rates = copies.Select(x => x.ExchangeRate).Distinct().ToList();
        return new VatEntryDraft(Sale, registerId.Value, period, date, doc.IssueDate, doc.ReceivedDate, true, Items(amounts), [],
            [.. cells.Select(x => new VatEntryBaseItem(x.Category, x.Rate, x.Net, x.Vat))], [.. copies],
            ExchangeRate: rates.Count == 1 ? rates[0] : doc.Lines.Count == 0 ? doc.DocumentRate : null, EventKind: EventKind(doc), BuyerRateId: choice.BuyerRateId);
    }

    // §7.3: najwcześniejszy miesiąc odliczenia — później z miesięcy sprzedaży i otrzymania faktury (KSeF: data nadania numeru).
    // Dostawca oznaczony na karcie (ByReceipt, art. 19a ust. 5 pkt 4): obowiązek powstaje z wystawieniem faktury, więc data operacji się nie liczy.
    // Metoda kasowa sprzedawcy (art. 21 ust. 1, art. 86 ust. 10 i 10b pkt 1): miesiąc zapłaty; null — nie da się go ustalić (CashProblem mówi dlaczego).
    public static int? DeductionPeriod(VatEntrySource doc) =>
        !IsCash(doc) ? InvoicePeriod(doc) : CashProblem(doc) is null ? CashPeriods(doc)[0] : null;

    private static bool IsCash(VatEntrySource doc) => doc.Direction == DocumentDirection.Purchase && doc.Descriptions.Contains("CASH");

    private static int[] CashPeriods(VatEntrySource doc) =>
        [.. (doc.Paid ?? []).Select(x => x.Date).OfType<DateOnly>().Select(x => (KsefDate(doc) ?? doc.ReceivedDate) is { } got && got > x ? got : x).Select(Period).Distinct().Order()];

    private static string? CashProblem(VatEntrySource doc)
    {
        const string head = "Faktura z metodą kasową — VAT odlicza się w miesiącu zapłaty. ", entry = " na zakładce „Rejestr VAT” dokumentu.";
        var paid = doc.Paid ?? [];
        if (paid.Count == 0 || paid.Any(x => x.Date is null))
            return head + "Wpisz datę zapłaty w kolumnie „Data zapłaty” listy dokumentów (włączysz ją prawym przyciskiem na nagłówku tabeli) albo wybierz miesiąc" + entry;
        if (paid.All(x => x.Amount is not null) && doc.Total is { } total && Math.Abs(paid.Sum(x => x.Amount!.Value)) < Math.Abs(total))
            return head + "Zapłacono tylko część, więc odliczasz tylko część VAT — wpisz kwoty i miesiąc" + entry;
        return CashPeriods(doc).Length > 1 ? head + "Zapłaty są z różnych miesięcy, więc VAT dzieli się między nie — wpisz kwoty i miesiące" + entry : null;
    }

    private static int? InvoicePeriod(VatEntrySource doc)
    {
        var sale = doc.ByReceipt ? doc.IssueDate ?? doc.SaleDate : doc.SaleDate ?? doc.IssueDate;
        var received = KsefDate(doc) ?? doc.ReceivedDate;
        var dates = new[] { sale, received }.OfType<DateOnly>().ToList();
        return dates.Count == 0 ? null : Period(dates.Max());
    }

    private static VatEntryDraft? PurchaseEntry(VatEntrySource doc, VatEntryContext ctx, VatEntryProposalRequest choice, int? buyerPeriod, Action<string> warn)
    {
        var cells = Cells(doc, ctx, Purchase, _ => (doc.SaleDate ?? doc.IssueDate)!.Value, warn, false);
        if (cells.Count == 0)
        {
            if (ctx.SidesWithEntries.Contains(Purchase)) warn("Dokument jest już w ewidencji zakupu (wszystkie pozycje ujęte).");
            return null;
        }
        var registerId = RegisterFor(ctx, choice.PurchaseRegisterId, doc.DefaultPurchaseRegisterId, Purchase, "zakupu", warn);
        if (registerId is null) return null;
        var register = ctx.Registers[registerId.Value];
        // Metoda kasowa nie dotyczy nabyć z VAT należnym, rejestru zakupów do marży ani rejestru bez prawa do odliczenia — tam miesiąc jak bez niej.
        var cash = buyerPeriod is null && IsCash(doc) && !register.MarginPurchases && register.DeductionPercent != 0;
        var right = buyerPeriod ?? (cash ? DeductionPeriod(doc) : InvoicePeriod(doc));
        // §7.12: zmniejszenie odliczenia przy korekcie krajowej — obowiązkowo miesiąc otrzymania korekty (KSeF: nadanie
        // numeru), a jeśli fakturę pierwotną odliczono później — miesiąc tamtego odliczenia (art. 86 ust. 19a). To nie jest
        // dobrowolne późniejsze odliczenie, więc bez okna z §7.3.
        var reduction = doc.IsCorrection && buyerPeriod is null && Decreases(cells);
        if (reduction)
        {
            right = (KsefDate(doc) ?? doc.ReceivedDate ?? doc.IssueDate) is { } got ? Period(got) : null;
            var originals = doc.Correction?.OriginalPeriods.GetValueOrDefault(Purchase) ?? [];
            if (right is { } r0 && originals.Length > 0 && originals[^1] > r0) right = originals[^1];
        }
        if (cash && !reduction && CashProblem(doc) is { } problem)
        {
            if (choice.PurchasePeriod is null) { warn(problem); return null; }
            warn(Info + problem);
        }
        if (right is null && choice.PurchasePeriod is null) { warn("Brak daty do ustalenia miesiąca odliczenia."); return null; }
        var period = choice.PurchasePeriod ?? right!.Value;
        if (reduction && right is { } suggested)
        {
            if (period != suggested)
                warn(Info + $"Zmniejszenie odliczenia z korekty należy do miesiąca {VatRegisterText.Period(suggested)} (art. 86 ust. 19a) — wybrano inny.");
            else warn(Info + "Korekta zmniejszająca zakup — miesiąc otrzymania korekty (art. 86 ust. 19a).");
        }
        // §7.7: zakup do marży ujmuje się w okresie sprzedaży w marży, nie w oknie odliczenia — bez ostrzeżeń z §7.3.
        else if (right is { } r && !register.MarginPurchases) DeductionWindow(r, period, ctx.JpkVatForm, warn);
        if (cash && !reduction && right == period) warn(Info + "Miesiąc z daty zapłaty, bo sprzedawca stosuje metodę kasową.");
        else if (doc.ByReceipt && !cash && buyerPeriod is null && !reduction && right == period && InvoicePeriod(doc with { ByReceipt = false }) != right)
            warn(Info + "Miesiąc z daty otrzymania faktury — tak ustawiono na karcie kontrahenta.");
        var amounts = new Dictionary<string, decimal>();
        var markers = new SortedSet<string>(StringComparer.Ordinal);
        decimal net = 0, vat = 0;
        var known = true;
        foreach (var cell in cells)
        {
            var map = Map(ctx, cell.Category, cell.Rate);
            if (map?.Annotation is { } note && JpkV7Fields.PurchaseMarkers.Contains(note)) markers.Add(note);
            if (cell.NetPln is not { } n) { known = false; continue; }
            net += n;
            if (map?.BuyerVatField is not null) vat += BuyerPercent(ctx, cell.Rate, choice) is { } p ? Round(n * p / 100) : 0;
            else if (cell.VatPln is { } v) vat += v;
            else known = false;
        }
        if (doc.JpkProofCode is JpkV7Fields.FarmerInvoice or JpkV7Fields.Internal) markers.Add(doc.JpkProofCode);
        if (doc.Descriptions.Contains("CASH"))
        {
            if (doc.JpkProofCode is JpkV7Fields.FarmerInvoice or JpkV7Fields.Internal) { markers.Remove(doc.JpkProofCode); warn(Info + $"Dokument ma metodę kasową i rodzaj z oznaczeniem {doc.JpkProofCode} — przyjęto MK."); }
            markers.Add(JpkV7Fields.CashMethod);
        }
        var percent = register.DeductionPercent ?? 100m;
        short? proportionYear = null;
        decimal? proportion = null;
        var exclusion = (string?)null;
        if (register.ApplyProportion)
        {
            proportionYear = choice.ProportionYear ?? (short)((right ?? period) / 100);
            proportion = ctx.Proportions.TryGetValue(proportionYear.Value, out var value) ? value : null;
            if (proportion is null) { warn($"Brak współczynnika z art. 90 na rok {proportionYear} — kwotę odliczenia wpisz ręcznie."); known = false; }
        }
        var factor = percent / 100 * (proportion ?? 100m) / 100;
        if (register.MarginPurchases)
        {
            if (known && period >= JpkV7Fields.FirstEntryPeriod) Add(amounts, JpkV7Fields.PurchaseMargin, net + vat);
        }
        else if (factor == 0 && (!register.ApplyProportion || proportion is not null)) exclusion = VatEntryExclusion.NoDeduction;
        else if (known && period >= JpkV7Fields.FirstEntryPeriod)
        {
            var (netField, vatField) = register.FixedAssets ? JpkV7Fields.FixedAssetsPurchase : JpkV7Fields.OtherPurchase;
            Add(amounts, netField, register.ReduceNetAmount ? Round(net * factor) : net);
            Add(amounts, vatField, Round(vat * factor));
        }
        FitSchema(period, amounts, markers, warn);
        if (period < JpkV7Fields.FirstEntryPeriod) warn("Dla okresów przed październikiem 2020 (JPK_VAT, inna numeracja pól) program nie wylicza kwot pól K — wpisz je ręcznie.");
        if (exclusion is not null) warn(Info + $"Rejestr „{register.Name}” nie daje prawa do odliczenia — wiersz zostanie w ewidencji, ale nie trafi do JPK.");
        var copies = cells.SelectMany(x => x.Copies).ToList();
        var rates = copies.Select(x => x.ExchangeRate).Distinct().ToList();
        return new VatEntryDraft(Purchase, registerId.Value, period, doc.SaleDate ?? doc.IssueDate, doc.IssueDate, doc.ReceivedDate, false,
            exclusion is null ? Items(amounts) : [], [.. markers], [.. cells.Select(x => new VatEntryBaseItem(x.Category, x.Rate, x.Net, x.Vat))],
            [.. copies], exclusion is null, exclusion, register.DeductionPercent ?? 100m, proportionYear, proportion,
            percent < 100 || register.ApplyProportion ? register.ReduceNetAmount : null,
            rates.Count == 1 ? rates[0] : doc.Lines.Count == 0 ? doc.DocumentRate : null, EventKind: EventKind(doc), BuyerRateId: choice.BuyerRateId);
    }

    // Wiersz według wzoru JPK_V7 obowiązującego w jego miesiącu (JpkV7Fields.MissingField/MissingMarker): pola i oznaczenia,
    // których ten wzór nie ma, program nie wpisuje — uwaga wstrzymuje zapis, decyzję podejmuje użytkownik.
    private static void FitSchema(int period, Dictionary<string, decimal> amounts, ISet<string>? markers, Action<string> warn)
    {
        foreach (var field in amounts.Keys.ToList())
            if (JpkV7Fields.MissingField(field, period) is { } text) { amounts.Remove(field); warn(text + " Kwoty nie wpisano — zdecyduj, jak ją ująć."); }
        foreach (var marker in markers?.ToList() ?? [])
            if (JpkV7Fields.MissingMarker(marker, period) is { } text) { markers!.Remove(marker); warn(text + " Oznaczenia nie wpisano — sprawdź wiersz."); }
    }

    // §7.3: okno bieżącego odliczenia (art. 86 ust. 11) — ostrzeżenie, bez blokady.
    public static void DeductionWindow(int right, int period, string? jpkForm, Action<string> warn)
    {
        static int Add(int p, int months) { var m = p / 100 * 12 + p % 100 - 1 + months; return m / 12 * 100 + m % 12 + 1; }
        var end = jpkForm == JpkVatForms.Quarterly ? Add(right, (3 - (right % 100 - 1) % 3) + 5) : Add(right, 3);
        if (period < right) warn($"Miesiąc {VatRegisterText.Period(period)} jest wcześniejszy niż powstanie prawa do odliczenia ({VatRegisterText.Period(right)}).");
        else if (period > end)
            warn($"Termin bieżącego odliczenia minął ({VatRegisterText.Period(end)}) — odliczenie wymaga korekty JPK za miesiąc w terminie.");
    }

    private static void Add(Dictionary<string, decimal> amounts, string field, decimal value) =>
        amounts[field] = amounts.TryGetValue(field, out var old) ? old + value : value;

    private static VatRegisterAmountItem[] Items(Dictionary<string, decimal> amounts) =>
        [.. amounts.OrderBy(x => JpkV7Fields.Order(x.Key)).Select(x => new VatRegisterAmountItem(x.Key, x.Value))];
}
