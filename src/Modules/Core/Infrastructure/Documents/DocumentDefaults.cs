using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.22–§11.23 (polecenia właściciela 2026-12-26: „Wszystko, co się da ustalić w sposób deterministyczny, ma się wpisywać samo”): puste pola
// nowego wiersza. Przy zakupie numer, daty, rejestr VAT i kategorię księgową zawsze podaje użytkownik, a stawka i termin nie wynikają z wcześniejszych faktur (§11.24). Źródła sprzedaży: ustawienia firmy,
// warunki kontrahenta i wcześniejsze dokumenty tego rodzaju — te tylko wtedy, gdy wszystkie mają tę samą wartość. Bez jednej odpowiedzi pole zostaje puste. Wartości wpisanej program nie zmienia. Zapisuje wyłącznie DocumentWriter.
internal sealed class DocumentDefaults(CompanyDbContext db, TimeProvider clock)
{
    private const int Recent = 20;
    private const string Domestic = "KR", Exempt = "ZW";

    private sealed record Past(int Id, int? AuthorContractorId, string? IssuePlace, DateOnly? IssueDate);

    private readonly Dictionary<int, Past[]> recent = [];

    private static T? Only<T>(IEnumerable<T?> values) where T : struct => values.OfType<T>().Distinct().Take(2).ToArray() is [var one] ? one : null;
    private static string? Only(IEnumerable<string?> values) => values.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(2).ToArray() is [var one] ? one : null;

    // Treść uzupełnia się tylko w zwykłej fakturze: korekta i zaliczka zależą od dokumentu, z którego wynikają.
    private async Task<string?> Direction(int kindId, CancellationToken ct) =>
        await db.DocumentKinds.AsNoTracking().Where(x => x.Id == kindId && x.InvoiceKind == "VAT" && x.Direction != DocumentDirection.Internal).Select(x => x.Direction).SingleOrDefaultAsync(ct);

    private async Task<Past[]> History(int kindId, int? except, CancellationToken ct) => recent.TryGetValue(kindId, out var known) ? known : recent[kindId] = await db.Documents.AsNoTracking()
        .Where(x => x.DocumentKindId == kindId && x.Id != except && x.IssueDate != null).OrderByDescending(x => x.IssueDate).ThenByDescending(x => x.Id)
        .Take(Recent).Select(x => new Past(x.Id, x.AuthorContractorId, x.IssuePlace, x.IssueDate)).ToArrayAsync(ct);

    /// <summary>Numer dokumentu według serii, którą użytkownik przypisał rodzajowi (§11.23); null — rodzaj nie ma czynnej serii.</summary>
    public async Task<string?> SeriesNumber(DocumentHeaderData h, int? documentId, CancellationToken ct)
    {
        var kind = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == h.DocumentKindId).Select(x => new { x.Symbol, x.DocumentNumberSeriesId }).SingleOrDefaultAsync(ct);
        if (kind?.DocumentNumberSeriesId is not { } id || await db.NumberingSeries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.IsActive, ct) is not { } series) return null;
        var date = DocumentNumbering.DateOf(series.DateSource, h.IssueDate, h.ReceivedDate, h.SaleDate) ?? h.IssueDate ?? PolishTime.Today(clock);
        // Wspólny licznik mają wszystkie rodzaje z tą samą serią.
        var used = await (from d in db.Documents.AsNoTracking()
                          join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                          where k.DocumentNumberSeriesId == id && d.Id != documentId && d.Number != null
                          select new { d.Number, d.IssueDate, d.ReceivedDate, d.SaleDate, k.Symbol }).ToArrayAsync(ct);
        return DocumentNumbering.Next(series.Pattern, series.ResetPeriod, used.Select(x => (x.Number, x.Symbol, Date: DocumentNumbering.DateOf(series.DateSource, x.IssueDate, x.ReceivedDate, x.SaleDate) ?? x.IssueDate))
            .Where(x => x.Date is not null).Select(x => new NumberedDocument(x.Number!, x.Date!.Value, x.Symbol)), date, kind.Symbol);
    }

    // Rodzaj zmieniony w nowym wierszu (FS → FZ): to, co program sam wpisał dla dawnego rodzaju, znika; wpisane przez użytkownika zostaje.
    private async Task<DocumentData> Cleared(DocumentData data, int oldKind, int documentId, CancellationToken ct)
    {
        var h = data.Header;
        // Wartości z chwili dodania wiersza i te, które program wpisałby dzisiaj (rodzaj mógł się zmienić drugi raz).
        var first = await db.DocumentChanges.AsNoTracking().Where(x => x.RecordType == "Document" && x.RecordId == documentId && x.Operation == "Create").Select(x => x.AfterJson).FirstOrDefaultAsync(ct);
        var created = first is null ? null : JsonSerializer.Deserialize<DocumentData>(first, JsonSerializerOptions.Web)?.Header;
        foreach (var own in new[] { created, (await Header(new(new DocumentHeaderData(oldKind)), documentId, ct)).Header }.OfType<DocumentHeaderData>())
            h = h with
            {
                Number = h.Number == own.Number ? null : h.Number,
                IssueDate = h.IssueDate == own.IssueDate ? null : h.IssueDate,
                SaleDate = h.SaleDate == own.SaleDate ? null : h.SaleDate,
                IssuePlace = h.IssuePlace == own.IssuePlace ? null : h.IssuePlace,
                AuthorContractorId = h.AuthorContractorId == own.AuthorContractorId ? null : h.AuthorContractorId,
                CurrencyCode = h.CurrencyCode == own.CurrencyCode ? null : h.CurrencyCode
            };
        return data with { Header = h };
    }

    // Nagłówek nowego dokumentu. Sprzedaż: dziś, następny numer, miejsce i wystawca jak dotąd. Zakup: sama waluta — numer i daty są na fakturze dostawcy.
    public async Task<DocumentData> Header(DocumentData data, int? documentId, CancellationToken ct)
    {
        var h = data.Header;
        var kind = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == h.DocumentKindId).Select(x => new { x.Direction, x.InvoiceKind }).SingleOrDefaultAsync(ct);
        if (kind is null || kind.Direction == DocumentDirection.Internal) return data;
        if (string.IsNullOrWhiteSpace(h.CurrencyCode)) h = h with { CurrencyCode = "PLN" };
        if (kind.Direction != DocumentDirection.Sale || kind.InvoiceKind is null) return data with { Header = h };
        var issued = h.IssueDate ?? PolishTime.Today(clock);
        // Korekta i zaliczka własna: data wystawienia; daty dostawy i numeru bez serii program nie ustala.
        if (kind.InvoiceKind != "VAT") return data with { Header = h with { IssueDate = issued, Number = string.IsNullOrWhiteSpace(h.Number) ? await SeriesNumber(h with { IssueDate = issued }, documentId, ct) : h.Number } };
        var past = await History(h.DocumentKindId, documentId, ct);
        var number = string.IsNullOrWhiteSpace(h.Number) ? await SeriesNumber(h with { IssueDate = issued, SaleDate = h.SaleDate ?? issued }, documentId, ct) : h.Number;
        // Rodzaj bez serii: numer według dotychczasowych faktur.
        if (string.IsNullOrWhiteSpace(number))
        {
            var from = new DateOnly(issued.Year - 1, 1, 1);
            var used = await db.Documents.AsNoTracking().Where(x => x.DocumentKindId == h.DocumentKindId && x.Id != documentId && x.Number != null && x.IssueDate >= from)
                .Select(x => new IssuedNumber(x.Number!, x.IssueDate!.Value)).ToArrayAsync(ct);
            number = DocumentNumberSequence.Next(used, issued);
        }
        return data with
        {
            Header = h with
            {
                IssueDate = issued,
                SaleDate = h.SaleDate ?? issued,
                Number = number,
                IssuePlace = string.IsNullOrWhiteSpace(h.IssuePlace) ? Only(past.Select(x => x.IssuePlace)) : h.IssuePlace,
                AuthorContractorId = h.AuthorContractorId ?? Only(past.Select(x => x.AuthorContractorId))
            }
        };
    }

    /// <summary>Uzupełnia puste pola po zmianie w wierszu; pól z tej zmiany (także właśnie wyczyszczonych) nie rusza.</summary>
    public async Task<DocumentData> Fill(DocumentData old, DocumentData data, int documentId, IReadOnlyCollection<DocumentFieldChange> changed, KpirContext context, Func<int, decimal?> lumpSumRate,
        IReadOnlyDictionary<int, decimal?> percents, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(data.Header.KsefNumber)) return data;
        bool Changed(string field) => changed.Any(x => x.Field == field);
        if (Changed(DocumentFields.Kind) && old.Header.DocumentKindId != data.Header.DocumentKindId) data = await Header(await Cleared(data, old.Header.DocumentKindId, documentId, ct), documentId, ct);
        if (await Direction(data.Header.DocumentKindId, ct) is not { } direction) return data;
        var party = await Party(data, direction == DocumentDirection.Sale ? "Buyer" : "Seller", ct);
        // Datę wystawienia faktury zakupu wpisuje się po dostawcy — termin zapłaty liczy się dopiero od niej.
        if (party is { } chosen && (Changed(DocumentFields.Counterparty) || direction == DocumentDirection.Purchase && Changed(DocumentFields.IssueDate)))
            data = await Payment(data, documentId, chosen, direction, ct);
        // Dokument z podsumowaniem VAT jest już wypełniony: przy kilku pozycjach program uzupełnia tylko tę, którą użytkownik właśnie wpisuje.
        if (data.Lines is not { Length: > 0 } lines || lines.Any(x => x.IsBeforeCorrection)) return data;
        var places = Enumerable.Range(1, lines.Length).Where(i => lines.Length == 1 || data.VatSummaries is not { Length: > 0 } || changed.Any(x => x.Line == i)).ToArray();
        return places.Length == 0 ? data : await Lines(data, places, documentId, party, direction, changed, context, lumpSumRate, percents, ct);
    }

    private async Task<int?> Party(DocumentData data, string code, CancellationToken ct)
    {
        var role = await db.DocumentPartyRoles.AsNoTracking().Where(x => x.Code == code).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        return (data.Parties ?? []).Where(x => x.PartyRoleId == role).Select(x => (int?)x.ContractorId).ToArray() is [{ } one] ? one : null;
    }

    // Zakup: wyłącznie warunki z karty kontrahenta (§11.24). Sprzedaż: warunki, potem wcześniejsze faktury kontrahenta, na końcu ostatnie faktury firmy.
    private async Task<DocumentData> Payment(DocumentData data, int documentId, int buyer, string direction, CancellationToken ct)
    {
        var terms = await db.ContractorTradeTerms.AsNoTracking().Where(x => x.ContractorId == buyer && x.Direction == direction)
            .Select(x => new { x.PaymentDays, x.PaymentMethodCode, x.CurrencyCode }).FirstOrDefaultAsync(ct);
        if (terms?.CurrencyCode is { } currency && data.Header.CurrencyCode is null or "PLN" && data.Lines is not { Length: > 0 })
            data = data with { Header = data.Header with { CurrencyCode = terms?.CurrencyCode ?? data.Header.CurrencyCode } };
        if (data.Payments is { Length: > 0 } || data.Header.IssueDate is not { } issued) return data;
        DocumentData With(int? days, string? method) => days is null && method is null ? data
            : data with { Payments = [new(DocumentPaymentKind.Due, days is { } n && n >= 0 ? issued.AddDays(n) : null, PaymentMethodCode: method)] };
        if (direction != DocumentDirection.Sale) return With(terms?.PaymentDays, terms?.PaymentMethodCode);
        var kind = data.Header.DocumentKindId;
        var due = from p in db.DocumentPayments.AsNoTracking()
                  join d in db.Documents.AsNoTracking() on p.DocumentId equals d.Id
                  where p.PaymentKind == DocumentPaymentKind.Due && d.Id != documentId && d.DocumentKindId == kind && d.IssueDate != null
                  select new { d.Id, Issued = d.IssueDate, p.Date, p.PaymentMethodCode };
        int[] ids = [.. (await History(kind, documentId, ct)).Select(x => x.Id)];
        var all = await due.Where(x => ids.Contains(x.Id)).ToArrayAsync(ct);
        var own = await due.Where(x => db.DocumentParties.Any(p => p.DocumentId == x.Id && p.ContractorId == buyer))
            .OrderByDescending(x => x.Issued).ThenByDescending(x => x.Id).Take(Recent).ToArrayAsync(ct);
        static int? Days(DateOnly? from, DateOnly? to) => from is { } a && to is { } b ? b.DayNumber - a.DayNumber : null;
        // Kontrahent z różnymi terminami albo formami płatności nie dostaje wartości innych kontrahentów.
        var days = terms?.PaymentDays ?? (own.Any(x => x.Date is not null) ? Only(own.Select(x => Days(x.Issued, x.Date))) : Only(all.Select(x => Days(x.Issued, x.Date))));
        var method = terms?.PaymentMethodCode ?? (own.Any(x => x.PaymentMethodCode is not null) ? Only(own.Select(x => x.PaymentMethodCode)) : Only(all.Select(x => x.PaymentMethodCode)));
        return With(days, method);
    }

    // §11.24, zakup: stawka towaru o tej nazwie z kartoteki, a gdy go nie ma — domyślna z ustawień dokumentów firmy. Domyślna tylko od polskiego
    // dostawcy: podatek od zakupu za granicą rozlicza się inaczej i stawkę wybiera użytkownik.
    private async Task<int?> PurchaseRate(DocumentLineData line, bool domesticSeller, IReadOnlyCollection<int> active, CancellationToken ct)
    {
        var name = line.Name?.Trim();
        var known = line.ProductId is { } id ? await db.Products.AsNoTracking().Where(x => x.Id == id).Select(x => x.VatRateId).ToArrayAsync(ct)
            : string.IsNullOrEmpty(name) ? [] : await db.Products.AsNoTracking().Where(x => x.IsActive && x.Name == name && x.VatRateId != null).Select(x => x.VatRateId).Distinct().Take(2).ToArrayAsync(ct);
        if (known is [{ } rate] && active.Contains(rate)) return rate;
        // Dwa towary o tej samej nazwie i różnych stawkach: wybiera użytkownik.
        return known.Length < 2 && domesticSeller && await DefaultPurchaseRate(db, ct) is { } usual && active.Contains(usual) ? usual : null;
    }

    public const string StandardRate = "23";
    public static async Task<int?> DefaultPurchaseRate(CompanyDbContext db, CancellationToken ct) =>
        await db.CompanyProfiles.AsNoTracking().Select(x => x.DefaultPurchaseVatRateId).SingleOrDefaultAsync(ct)
        ?? await db.VatRates.AsNoTracking().Where(x => x.Code == StandardRate).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);

    private async Task<DocumentData> Lines(DocumentData data, int[] places, int documentId, int? buyer, string direction, IReadOnlyCollection<DocumentFieldChange> changed, KpirContext context,
        Func<int, decimal?> lumpSumRate, IReadOnlyDictionary<int, decimal?> percents, CancellationToken ct)
    {
        var sale = direction == DocumentDirection.Sale;
        var kind = data.Header.DocumentKindId;
        int[] ids = sale ? [.. (await History(kind, documentId, ct)).Select(x => x.Id)] : [];
        var past = await db.DocumentLines.AsNoTracking().Where(x => ids.Contains(x.DocumentId) && !x.IsBeforeCorrection).Select(x => new { x.Unit, x.VatRateId }).ToArrayAsync(ct);
        var period = data.Header.IssueDate is { } day ? day.Year * 100 + day.Month : (int?)null;
        var rates = await db.VatRates.AsNoTracking().Select(x => new { x.Id, x.Code, x.Rate, x.IsActive }).ToArrayAsync(ct);
        // Firma zwolniona z VAT wystawia faktury ze stawką „zw”; pozostałe — tą stawką, którą mają wszystkie ostatnie faktury.
        var rate = sale && period is { } p && context.VatStatusFor(p) == VatStatuses.Exempt ? rates.Where(x => x.Code == Exempt && x.IsActive).Select(x => (int?)x.Id).FirstOrDefault()
            : Only(past.Select(x => x.VatRateId)) is { } usual && rates.Any(x => x.Id == usual && x.IsActive) ? usual : null;
        var unit = Only(past.Select(x => x.Unit));
        // Polski nabywca i stawka krajowa: transakcja krajowa. Zagranicznego nabywcę klasyfikuje użytkownik (dostawa, eksport albo usługa).
        var polish = buyer is { } contractor && await db.Contractors.AsNoTracking().AnyAsync(x => x.Id == contractor && x.CountryCode == "PL", ct);
        var domestic = polish ? await db.VatCategories.AsNoTracking().Where(x => x.Code == Domestic && x.IsActive).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct) : null;
        int[] active = [.. rates.Where(x => x.IsActive).Select(x => x.Id)];
        // Dokument z kategorią w samym podsumowaniu jest wypełniony — pozycje jej nie dostają.
        var classified = data.VatSummaries is not { Length: > 0 } || data.Lines!.Any(x => x.VatCategoryId is not null);
        var book = sale && period is { } month ? await Book(month, context, lumpSumRate, ct) : null;
        foreach (var place in places)
        {
            bool Changed(string list, string? column = null) => changed.Any(x => x.Field == list && (x.Line is null || x.Line == place) || column is not null && x.Field == DocumentRowFields.LinePrefix + column && x.Line == place);
            DocumentLineData Now() => data.Lines![place - 1];
            void Put(DocumentLineData value) => data = data with { Lines = [.. data.Lines!.Select((x, i) => i == place - 1 ? value : x)] };
            if (Now().VatRateId is null && (sale ? rate : await PurchaseRate(Now(), polish, active, ct)) is { } id && !Changed(DocumentFields.VatRate, "VatRate"))
            {
                var text = id.ToString(CultureInfo.InvariantCulture);
                if (data.Lines!.Length > 1) Put(DocumentListAmounts.Line(Now(), "VatRate", text, percents));
                else if (DocumentListAmounts.Lock(data) is null) data = DocumentListAmounts.Set(data, DocumentFields.VatRate, text, percents);
            }
            if (Now().VatCategoryId is null && classified && domestic is { } category && !Changed(DocumentFields.VatCategory) &&
                rates.FirstOrDefault(x => x.Id == Now().VatRateId) is { } known && (known.Rate > 0 || known.Code == Exempt))
                Put(Now() with { VatCategoryId = category });
            // Kategoria księgowa dopiero z kwotą: wcześniej wpisu nie da się wyliczyć, a program zgłaszałby brak, zanim użytkownik doszedł do kwoty.
            if ((Now().NetAmount ?? Now().GrossAmount) is not null || data.VatSummaries is { Length: > 0 })
                if (Now().AccountingCategoryId is null && book is not null && !Changed(DocumentFields.AccountingCategory)) Put(Now() with { AccountingCategoryId = book });
            // Ilości i jednostki z faktury dostawcy program nie zna.
            if (!sale) continue;
            if (Now() is { Quantity: null, UnitPriceNet: null, UnitPriceGross: null } && !Changed(DocumentFields.ItemQuantity, "Quantity") && !Changed(DocumentFields.ItemPrice, "UnitPriceNet") && !Changed(DocumentFields.ItemPrice, "UnitPriceGross"))
                Put(DocumentListAmounts.WithPrice(Now() with { Quantity = 1 }));
            else if (Now() is { Quantity: 1, UnitPriceNet: null, UnitPriceGross: null, Discount: null }) Put(DocumentListAmounts.WithPrice(Now()));
            if (Now().Unit is null && !Changed(DocumentRowFields.LinePrefix + "Unit")) Put(Now() with { Unit = unit });
        }
        return data;
    }

    // Ryczałt: kategoria ze stawką podstawową firmy (ADR-085). Księga: jedyna kategoria sprzedaży towarów i usług.
    private async Task<int?> Book(int period, KpirContext context, Func<int, decimal?> lumpSumRate, CancellationToken ct)
    {
        var active = db.AccountingCategories.AsNoTracking().Where(x => x.IsActive);
        if (context.IncomeTaxFormFor(period) is not { } form) return null;
        if (RevenueRecordRules.KeepsRecords(form)) active = lumpSumRate(period) is { } rate ? active.Where(x => x.LumpSumRate == rate) : active.Where(x => false);
        else if (IncomeTaxForms.KeepsKpir(form)) active = active.Where(x => x.KpirField == IncomeTaxRules.SalesRevenue);
        else return null;
        return await active.OrderBy(x => x.Id).Select(x => x.Id).Take(2).ToArrayAsync(ct) is [var one] ? one : null;
    }

    // Dokument kompletny do ujęcia: nabywca, data i podsumowanie VAT.
    public async Task<bool> Ready(DocumentData data, CancellationToken ct) =>
        data.VatSummaries is { Length: > 0 } && (data.Header.SaleDate ?? data.Header.IssueDate) is not null && await Party(data, "Buyer", ct) is not null;

    // Rejestr rodzaju dokumentu, a bez niego jedyny rejestr sprzedaży. Firma zwolniona i miesiąc zamknięty — bez wpisu, z wyjaśnieniem.
    public async Task<int?> Register(DocumentData data, KpirContext context, List<string> notes, CancellationToken ct)
    {
        if (await Direction(data.Header.DocumentKindId, ct) != DocumentDirection.Sale || (data.Header.SaleDate ?? data.Header.IssueDate) is not { } day) return null;
        var period = day.Year * 100 + day.Month;
        if (context.VatStatusFor(period) == VatStatuses.Exempt) return null;
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Vat, [period], ct) is { } closed) { notes.Add("Dokumentu nie wpisano do ewidencji VAT. " + closed); return null; }
        var registers = await db.VatRegisters.AsNoTracking().Where(x => x.IsActive && x.Kind == VatRegisterKind.Sale).Select(x => x.Id).ToArrayAsync(ct);
        var wanted = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == data.Header.DocumentKindId).Select(x => x.DefaultSaleVatRegisterId).FirstOrDefaultAsync(ct);
        return wanted is { } id && registers.Contains(id) ? id : registers is [var one] ? one : null;
    }
}
