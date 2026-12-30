using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

public sealed record LegacyVatTarget(int CategoryId, int? RateId, int? RegisterId);

// Zatwierdzone odpowiedniki i słowniki firmy. Contractors — numer ze starego programu → kontrahent w Vatowcu; KnownContractors — wszystkie numery kartoteki.
public sealed record LegacyDocumentSetup(IReadOnlyDictionary<string, int> Kinds, IReadOnlyDictionary<int, string> Directions, IReadOnlyDictionary<string, LegacyVatTarget> Vat,
    IReadOnlyDictionary<string, int> Contractors, IReadOnlySet<string> Currencies, IReadOnlyDictionary<int, VatRegisterSetup> Registers, IReadOnlyList<VatMapRow> Map)
{
    // Kontrahenci z decyzją „nie przenoś”.
    public IReadOnlySet<string> SkippedContractors { get; init; } = new HashSet<string>();
    // Rodzaje dokumentów zatwierdzone jako faktury do paragonów i rodzaj opisu dokumentu z kodem FP.
    public IReadOnlySet<string> ReceiptInvoices { get; init; } = new HashSet<string>();
    public int? ReceiptInvoiceDescription { get; init; }
    public PaymentMethodBook PaymentMethods { get; init; } = PaymentMethodBook.Empty;
    // Klucze LegacyOwnValues z decyzją użytkownika: pole własne albo „nie przenoś”.
    public IReadOnlySet<string> OwnFields { get; init; } = new HashSet<string>();
}

// Wiersz ewidencji VAT do zapisu: kwoty dokładnie ze starego programu, bez ponownego liczenia odliczenia.
public sealed record LegacyVatEntry(string Register, int VatRegisterId, int Period, int? LineNumber, DateOnly? SaleDate, DateOnly? IssueDate, DateOnly? ReceivedDate,
    string? ExclusionReason, decimal? DeductionPercent, decimal? ExchangeRate, VatRegisterAmountItem[] Amounts, string[] Markers, VatEntryBaseItem[] Bases)
{
    public string Key(string document) => $"{document}|{(Register == VatRegisterKind.Sale ? "S" : "Z")}|{VatRegisterId.ToString(CultureInfo.InvariantCulture)}";
}

// Dokument starego programu przygotowany do zapisu. Waits — czego brakuje do przeniesienia (wtedy Data = null), Remarks — do wiadomości.
// CorrectedKey — numer wewnętrzny dokumentu, którego dotyczy korekta; powiązanie dopisuje usługa, gdy zna Id.
public sealed record LegacyDocument(string Key, byte[] Hash, DateOnly Date, string Kind, string Direction, string Number, string ContractorKey, string ContractorName, decimal? Amount,
    int? VatPeriod, decimal Net, decimal Vat, DocumentData? Data, LegacyVatEntry[] Entries, string? CorrectedKey, string[] Waits, string[] Remarks)
{
    public int Year => Date.Year;
    // Skróty sprzed odczytu celu i miejsca oraz formy zapłaty: dokument przeniesiony wcześniej nie jest przez same te pola „zmieniony w starym programie”.
    public byte[][] EarlierHashes { get; init; } = [];
    public bool IsUnchanged(string hash) => hash == Convert.ToHexString(Hash) || EarlierHashes.Any(x => hash == Convert.ToHexString(x));
}

// ADR-080 §4.5: dokument starego programu (KD, RV, RVV, RVP, RVJ, ND) → dokument i wiersze ewidencji VAT Vatowca. Bez EF. Niczego nie poprawia
// i nie zgaduje: czego nie da się przenieść wprost, wstrzymuje dokument albo trafia do uwag.
public static class LegacyDocuments
{
    public const int CorrectionRelation = 1, DocumentRateKind = 5;
    private const int SellerRole = 1, BuyerRole = 2;
    private static readonly string[] LedgerFields = ["DATA", "RD", "ZK", "NDK", "DST_KLI", "OPIS_ZG", "D_WYST", "D_SP", "D_OTRZ", "D_TERMIN", "D_ZAPLATY", "DO_ZAPLATY", "KWOTA", "WALUTA", "KURS", "UWAGI", "NR_DOKZ", "KSEF"];
    private static readonly string[] RegisterFields = ["ZRV", "DATA", "LP", "RD", "NDK", "DST_KLI", "PRZEDMIOT", "NETTO", "VAT", "VPRC", "D_SP", "MARZA", "KSEF"];
    private static readonly string[] FooterFields = ["ZRV", "KAT_RV", "SV", "NETTO", "VAT", "RMV"];
    private static readonly string[] LineFields = ["LP", "KOD_TU", "IL", "CENA", "KAT_RV", "SV", "NETTO", "JPK_VAT"];

    private sealed record Source(string Key, DbfRecord[] Ledger, DbfRecord[] Register, DbfRecord[] Footers, DbfRecord[] Lines, DbfRecord[] Marks, DbfRecord[] Notes);

    public static LegacyDocument[] Read(LegacyPackage package, LegacyDocumentSetup setup)
    {
        static ILookup<string, DbfRecord> By(IEnumerable<DbfRecord> rows, string field) => rows.ToLookup(x => x[field], StringComparer.Ordinal);
        var ledger = By(LegacyRows.Dated(package["KD"]), "NR_DOK");
        var register = By(LegacyRows.Dated(package["RV"]), "NR_DOK");
        ILookup<string, DbfRecord> footers = By(package["RVV"].Active, "NR_DOK"), lines = By(package["RVP"].Active, "NR_DOK"), marks = By(package["RVJ"].Active, "NR_DOK"), notes = By(package["ND"].Active, "NR");
        var names = package["DK"].Active.GroupBy(x => x["DST_KLI"], StringComparer.Ordinal).ToDictionary(g => g.Key, g => LegacyContractors.Name(g.First()), StringComparer.Ordinal);
        var goods = Goods(package);
        return [.. ledger.Select(g => g.Key).Union(register.Select(g => g.Key), StringComparer.Ordinal)
            .Select(key => One(new(key, [.. ledger[key]], [.. register[key]], [.. footers[key]], [.. lines[key]], [.. marks[key]], [.. notes[key]]), ledger, setup, names, goods))
            .OrderBy(x => x.Date).ThenBy(x => x.Key, StringComparer.Ordinal)];
    }

    // Ile dokumentów ma każdy kontrahent starego programu — także dokumenty tylko z rejestru VAT. documents — zakres importu (LegacyScope).
    public static Dictionary<string, int> CountByContractor(LegacyPackage package, IReadOnlySet<string>? documents = null) =>
        LegacyRows.Dated(package["KD"]).Concat(LegacyRows.Dated(package["RV"])).Where(x => documents?.Contains(x["NR_DOK"]) != false).GroupBy(x => x["NR_DOK"], StringComparer.Ordinal).Select(g => g.First()["DST_KLI"])
            .GroupBy(x => x, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

    private static LegacyDocument One(Source s, ILookup<string, DbfRecord> ledger, LegacyDocumentSetup setup, Dictionary<string, string> names, Dictionary<string, DbfRecord> goods)
    {
        var book = s.Ledger.FirstOrDefault();
        var tax = s.Register.FirstOrDefault();
        var main = (book ?? tax)!;
        List<string> waits = [], remarks = [];
        if (s.Key.Length == 0) waits.Add("W starym programie brak numeru wewnętrznego dokumentu.");
        if (s.Ledger.Length > 1 || s.Register.GroupBy(x => x["ZRV"], StringComparer.Ordinal).Any(g => g.Count() > 1)) waits.Add("W starym programie kilka dokumentów ma ten sam numer wewnętrzny — popraw to tam i wskaż katalog jeszcze raz.");
        var side = book is null ? tax!["ZRV"] : book["ZK"];
        var kind = main["RD"];
        var number = main["NDK"];
        var contractor = main["DST_KLI"];
        var contractorName = names.GetValueOrDefault(contractor) ?? contractor;

        decimal Amount(DbfRecord x, string field)
        {
            try { return x.Amount(field) ?? 0; }
            catch (DbfException) { waits.Add($"Nieczytelna liczba w polu {field} — popraw ją w starym programie."); return 0; }
        }
        // Tekst bez cyfr („.  .  ”) to data niewpisana; inny tekst, który nie jest datą, zostaje w uwagach.
        DateOnly? Day(DbfRecord? x, string field, string label)
        {
            if (x is null) return null;
            if (x.Date(field) is { } date) return date;
            if (x[field].Any(char.IsAsciiDigit)) remarks.Add($"{label} w starym programie jest nieczytelna: „{x[field]}”.");
            return null;
        }

        var footers = s.Footers.Select(x => (Row: x, Key: LegacyDictionaries.VatKey(x), Net: Amount(x, "NETTO"), Vat: Amount(x, "VAT"))).ToArray();
        var (net, vat) = (footers.Sum(x => x.Net), footers.Sum(x => x.Vat));
        var periods = s.Register.Select(x => Period(x, s.Footers.Where(f => f["ZRV"] == x["ZRV"]))).Distinct().ToArray();
        int? period = periods.Length == 1 ? periods[0] : periods.Cast<int?>().FirstOrDefault();

        if (!setup.Kinds.TryGetValue(LegacyDictionaries.KindKey(kind, side), out var kindId)) waits.Add("Najpierw zatwierdź rodzaj dokumentu w zakładce „Słowniki”.");
        // Faktura do paragonu: według zatwierdzonego rodzaju dokumentu albo oznaczenia z ewidencji starego programu. Oznaczenie dostaje i dokument, i jego wiersz ewidencji.
        var isReceiptInvoice = setup.ReceiptInvoices.Contains(LegacyDictionaries.KindKey(kind, side)) || (side == "S" && Codes(s).Contains(JpkV7Fields.InvoiceToReceipt));
        if (isReceiptInvoice && setup.ReceiptInvoiceDescription is null) waits.Add($"W słowniku rodzajów opisów dokumentu brakuje kodu {JpkV7Fields.InvoiceToReceipt} (faktura do paragonu) — dodaj go.");
        var direction = setup.Directions.GetValueOrDefault(kindId) ?? DocumentDirection.Internal;
        int? contractorId = setup.Contractors.TryGetValue(contractor, out var known) ? known : null;
        if (contractorId is null && contractor.Length > 0)
        {
            if (setup.SkippedContractors.Contains(contractor)) waits.Add($"Kontrahent {contractor} ma decyzję „nie przenoś”. Cofnij ją w zakładce „Kontrahenci” albo nie przenoś też tego dokumentu.");
            else if (names.ContainsKey(contractor)) waits.Add($"Najpierw przenieś kontrahenta {contractor} w zakładce „Kontrahenci”.");
            else remarks.Add($"Kontrahenta {contractor} nie ma w kartotece starego programu — dokument będzie bez kontrahenta.");
        }

        // Sprzedaż i przychód mają w starym programie kwotę do zapłaty ze znakiem minus, koszt — z plusem; kwota księgi odwrotnie.
        var booked = book is null ? 0 : Amount(book, "KWOTA");
        var isIncome = direction == DocumentDirection.Sale || (direction == DocumentDirection.Internal && (side == "P" || (side != "R" && booked >= 0)));
        var sign = isIncome ? -1 : 1;
        var due = book is null ? 0 : Amount(book, "DO_ZAPLATY");
        var total = due != 0 ? sign * due : footers.Length > 0 ? net + vat : -sign * booked;

        var issued = Day(book, "D_WYST", "Data wystawienia");
        if (issued is null && direction == DocumentDirection.Internal && book is not null) issued = book.Date("DATA");
        if (issued is null) remarks.Add("Brak daty wystawienia w starym programie.");
        var sold = Day(book, "D_SP", "Data sprzedaży") ?? Day(tax, "D_SP", "Data sprzedaży");
        var received = Day(book, "D_OTRZ", "Data wpływu");
        var dueDate = Day(book, "D_TERMIN", "Termin płatności");
        var paid = Day(book, "D_ZAPLATY", "Data zapłaty");

        var currency = book is null || !book.Has("WALUTA") ? null : book["WALUTA"].ToUpperInvariant();
        if (currency is not null && !setup.Currencies.Contains(currency)) { remarks.Add($"Nieznana waluta {currency} — dokument będzie bez waluty."); currency = null; }
        var isForeign = currency is not (null or "PLN");
        var rate = isForeign && Amount(book!, "KURS") is > 0 and var value ? value : (decimal?)null;
        if (isForeign && rate is null) remarks.Add("Dokument w walucie obcej bez kursu w starym programie.");

        // Kwoty rejestru są w złotych. Kwotę w walucie znamy na pewno tylko wtedy, gdy jest jedna stawka bez VAT — to wtedy kwota do zapłaty.
        var targets = footers.Select(x => (x.Row, x.Net, x.Vat, Target: setup.Vat.GetValueOrDefault(x.Key))).ToArray();
        if (targets.Any(x => x.Target is null)) waits.Add("Najpierw zatwierdź kwoty VAT tego dokumentu w zakładce „Słowniki”.");
        var summaries = targets.Where(x => x.Target is not null).GroupBy(x => (x.Target!.CategoryId, x.Target.RateId)).Select(g => (g.Key.CategoryId, g.Key.RateId, Net: g.Sum(x => x.Net), Vat: g.Sum(x => x.Vat))).ToArray();
        var isCertain = isForeign && rate is not null && due != 0 && summaries.Length == 1 && summaries[0].Vat == 0;
        if (isForeign && summaries.Length > 0 && !isCertain) remarks.Add("Kwoty VAT w walucie dokumentu nie wynikają ze starego programu — w ewidencji są kwoty w złotych.");
        DocumentVatSummaryData[] footer = [.. summaries.Select(x => !isForeign ? new DocumentVatSummaryData(x.CategoryId, x.RateId, x.Net, x.Vat)
            : isCertain ? new(x.CategoryId, x.RateId, total, 0, 0) : new(x.CategoryId, x.RateId, null, null, x.Vat))];

        var entries = waits.Count == 0 ? Entries(s, setup, targets.Select(x => (x.Row, x.Net, x.Vat, x.Target!)).ToArray(), isCertain ? (total, rate) : null, issued, sold, received, isReceiptInvoice, waits, remarks) : [];
        if (waits.Count == 0 && s.Register.Any(x => !s.Footers.Any(f => f["ZRV"] == x["ZRV"]))) remarks.Add("W rejestrze VAT starego programu dokument nie ma kwot według stawek — nie będzie miał wiersza ewidencji.");
        if (s.Register.Any(x => x.IsTrue("MARZA"))) waits.Add("Procedury marży import nie obsługuje — wpisz dokument ręcznie.");

        var corrected = book is not null && book.Has("NR_DOKZ") && book["NR_DOKZ"] != s.Key ? book["NR_DOKZ"] : null;
        var original = corrected is null ? null : ledger[corrected].FirstOrDefault();
        var relation = corrected is null ? null : original is null ? null : new DocumentRelationData(CorrectionRelation, null, Clip(original["NDK"], 256), original.Date("D_WYST"));
        if (corrected is not null && original is null) remarks.Add($"Dokumentu {corrected}, którego dotyczy ten dokument, nie ma w starym programie.");

        // Cel i miejsce nie mają zwykłego pola: trafiają do pola własnego, które wskazuje użytkownik. Brak decyzji nie wstrzymuje dokumentu — wartości da się dopisać później.
        foreach (var x in LegacyOwnValues.Sources.Where(x => !setup.OwnFields.Contains(x.Key) && (x.Table == "KD" && book?.Has(x.Field) == true || x.Table == "RVP" && s.Lines.Any(l => l.Has(x.Field)))))
            remarks.Add($"Wartość „{x.Label}” nie ma jeszcze pola własnego — wskaż je w zakładce „Słowniki”, także po przeniesieniu dokumentu.");

        List<DocumentPartyData> parties = [];
        if (contractorId is { } party)
        {
            if (party != 0) parties.Add(new(isIncome ? BuyerRole : SellerRole, party));
            parties.Insert(isIncome ? 0 : parties.Count, new(isIncome ? SellerRole : BuyerRole, 0));
        }
        List<DocumentPaymentData> payments = [];
        if (dueDate is not null) payments.Add(new(DocumentPaymentKind.Due, dueDate));
        if (paid is not null) payments.Add(new(DocumentPaymentKind.Paid, paid));
        var method = setup.PaymentMethods.Named(book?["ZAPLATA"]);
        if (method.Text is { } form) remarks.Add($"Formy zapłaty „{form}” nie ma w słowniku sposobów płatności — zostanie w uwagach dokumentu.");
        var notes = string.Join('\n', new[] { book?["UWAGI"] ?? "" }.Concat(s.Notes.Select(x => x["TXT"])).Append(method.Text is null ? "" : $"Forma zapłaty w starym programie: {method.Text}").Where(x => x.Length > 0));
        var ksef = new[] { book?["KSEF"], tax?["KSEF"] }.FirstOrDefault(x => JpkLedgerXml.IsKsefNumber(x));
        int? author = direction == DocumentDirection.Sale ? 0 : direction == DocumentDirection.Purchase ? contractorId : contractorId == 0 ? 0 : null;
        var data = waits.Count > 0 ? null : new DocumentData(
            new(kindId, ksef, currency, author, issued, null, Clip(number, 256), sold, null, null, total, null, received, Clip(notes, 2000), Clip((book ?? tax)![book is null ? "PRZEDMIOT" : "OPIS_ZG"], 256)),
            Lines(s, setup, goods, remarks), footer, [.. parties], relation is null ? [] : [relation], isReceiptInvoice ? [new(setup.ReceiptInvoiceDescription!.Value)] : [], [], ImportedPayments.With(payments, method.Code), [],
            rate is { } r ? [new(DocumentRateKind, r)] : []);
        return new(s.Key, Hash(s), main.Date("DATA")!.Value, kind, direction, number, contractor, contractorName, total, s.Register.Length == 0 ? null : period, net, vat, data, entries, corrected,
            [.. waits.Distinct()], [.. remarks.Distinct()])
        { EarlierHashes = [Hash(s, withOwn: false), Hash(s, withPayment: false, withOwn: false)] };
    }

    // Miesiąc ewidencji: RMV wierszy stawek, a bez nich — miesiąc daty VAT.
    private static int Period(DbfRecord register, IEnumerable<DbfRecord> footers) =>
        footers.Select(x => x.Period("RMV")).OfType<int>().Cast<int?>().FirstOrDefault() ?? VatEntryCalculator.Period(register.Date("DATA")!.Value);

    internal static Dictionary<string, DbfRecord> Goods(LegacyPackage package) =>
        package["KTLG"].Active.GroupBy(x => x["KOD_TU"], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    // Pozycje dokumentu, które przenosimy, w kolejności numerów Vatowca (1, 2…). Tylko z nazwą towaru; „! NIEZNANA USŁUGA…” to wpis zastępczy starego programu,
    // nie treść dokumentu.
    internal static IEnumerable<(DbfRecord Row, DbfRecord Item, string? Name)> KeptLines(IEnumerable<DbfRecord> lines, Dictionary<string, DbfRecord> goods)
    {
        foreach (var x in lines.OrderBy(x => int.TryParse(x["LP"], CultureInfo.InvariantCulture, out var lp) ? lp : int.MaxValue).ThenBy(x => x.Number))
        {
            if (goods.GetValueOrDefault(x["KOD_TU"]) is not { } item || !item.Has("NAZWA") || item["NAZWA"].StartsWith('!')) continue;
            if (LegacyRows.Value(x, "IL") == 0 && LegacyRows.Value(x, "NETTO") == 0) continue;
            yield return (x, item, Clip(item["NAZWA"], 512));
        }
    }

    private static DocumentLineData[] Lines(Source s, LegacyDocumentSetup setup, Dictionary<string, DbfRecord> goods, List<string> remarks)
    {
        var result = new List<DocumentLineData>();
        foreach (var (x, item, name) in KeptLines(s.Lines, goods))
        {
            var target = setup.Vat.GetValueOrDefault(LegacyDictionaries.VatKey(s.Register.FirstOrDefault()?["ZRV"] ?? "", x["KAT_RV"], x["SV"]));
            result.Add(new(result.Count + 1, Name: name, Unit: Clip(item["JM"], 32), Quantity: LegacyRows.Value(x, "IL"), UnitPriceNet: LegacyRows.Value(x, "CENA"),
                VatCategoryId: target?.CategoryId, VatRateId: target?.RateId, NetAmount: LegacyRows.Value(x, "NETTO")));
        }
        var moved = KeptLines(s.Lines, goods).Select(x => x.Row).ToHashSet();
        foreach (var x in s.Lines.Where(x => x.Has("MIEJSCE") && !moved.Contains(x))) remarks.Add($"Miejsce „{x["MIEJSCE"]}” jest przy pozycji bez nazwy albo bez kwoty, której import nie przenosi.");
        if (result.Count > 0 && result.Sum(x => x.NetAmount) != s.Footers.Sum(x => LegacyRows.Value(x, "NETTO"))) remarks.Add("Suma pozycji różni się od kwot VAT — tak jest w starym programie.");
        return [.. result];
    }

    private static LegacyVatEntry[] Entries(Source s, LegacyDocumentSetup setup, (DbfRecord Row, decimal Net, decimal Vat, LegacyVatTarget Target)[] footers, (decimal Net, decimal? Rate)? foreign,
        DateOnly? issued, DateOnly? sold, DateOnly? received, bool isReceiptInvoice, List<string> waits, List<string> remarks)
    {
        var entries = new List<LegacyVatEntry>();
        foreach (var head in s.Register)
        {
            var kind = head["ZRV"] switch { "S" => VatRegisterKind.Sale, "Z" => VatRegisterKind.Purchase, _ => null };
            if (kind is null) { waits.Add($"Nieznana strona rejestru VAT: „{head["ZRV"]}”."); continue; }
            var own = footers.Where(x => x.Row["ZRV"] == head["ZRV"]).ToArray();
            if (own.Any(x => x.Target.RegisterId is null)) remarks.Add("Część kwot VAT jest poza ewidencją — tak ustawiono w zakładce „Słowniki”.");
            foreach (var group in own.Where(x => x.Target.RegisterId is not null).GroupBy(x => x.Target.RegisterId!.Value).OrderBy(g => g.Key))
            {
                if (!setup.Registers.TryGetValue(group.Key, out var register) || register.Kind != kind) { waits.Add("Rejestr VAT w zakładce „Słowniki” jest po innej stronie niż dokument."); continue; }
                var period = group.Select(x => x.Row.Period("RMV")).FirstOrDefault(x => x is not null) ?? VatEntryCalculator.Period(head.Date("DATA")!.Value);
                if (group.Any(x => x.Row.Period("RMV") is { } other && other != period)) { waits.Add("Kwoty VAT dokumentu są w kilku miesiącach — import tego nie obsługuje."); continue; }
                var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
                var isComputed = period >= JpkV7Fields.FirstEntryPeriod;
                var isOutside = kind == VatRegisterKind.Sale && group.All(x => Map(setup, x.Target)?.OutsideJpk == true);
                var isExcluded = kind == VatRegisterKind.Purchase && register.DeductionPercent == 0;
                if (isComputed && !isOutside && !isExcluded)
                    foreach (var x in group)
                        if (Fields(setup, register, kind, x.Target, x.Net, x.Vat, amounts) is { } problem) waits.Add(problem);
                // Część dokumentu w walucie: znana kwota w walucie i kurs; inaczej kwoty w złotych bez kursu.
                VatEntryBaseItem[] bases = [.. group.GroupBy(x => (x.Target.CategoryId, x.Target.RateId)).Select(g => foreign is { } f
                    ? new VatEntryBaseItem(g.Key.CategoryId, g.Key.RateId, f.Net, 0) : new(g.Key.CategoryId, g.Key.RateId, g.Sum(x => x.Net), g.Sum(x => x.Vat)))];
                entries.Add(new(kind, register.Id, period, int.TryParse(head["LP"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lp) && lp > 0 ? lp : null, sold ?? issued, issued, received,
                    isExcluded ? VatEntryExclusion.NoDeduction : isOutside ? VatEntryExclusion.OutsideJpk : isComputed ? null : VatEntryExclusion.Archive,
                    kind == VatRegisterKind.Sale ? null : isExcluded ? 0 : LegacyRows.Value(head, "VPRC") is > 0 and <= 100 and var percent ? percent : register.DeductionPercent ?? 100m,
                    foreign?.Rate, [.. amounts.OrderBy(x => JpkV7Fields.Order(x.Key)).Select(x => new VatRegisterAmountItem(x.Key, x.Value))],
                    isComputed ? Markers(s, kind, period, isReceiptInvoice, remarks) : [], bases));
            }
        }
        return [.. entries];
    }

    private static VatMapRow? Map(LegacyDocumentSetup setup, LegacyVatTarget x) =>
        (x.RateId is null ? null : setup.Map.FirstOrDefault(m => m.CategoryId == x.CategoryId && m.RateId == x.RateId)) ?? setup.Map.FirstOrDefault(m => m.CategoryId == x.CategoryId && m.RateId is null);

    // Pola JPK_V7. Zakup: kwoty już po odliczeniu — stary program sam dzielił odliczenie 50% na dwie kategorie, więc procentu rejestru nie stosujemy drugi raz.
    private static string? Fields(LegacyDocumentSetup setup, VatRegisterSetup register, string kind, LegacyVatTarget target, decimal net, decimal vat, Dictionary<string, decimal> amounts)
    {
        void Add(string field, decimal value) => amounts[field] = amounts.GetValueOrDefault(field) + value;
        if (kind == VatRegisterKind.Purchase)
        {
            if (register.MarginPurchases) { Add(JpkV7Fields.PurchaseMargin, net + vat); return null; }
            var pair = register.FixedAssets ? JpkV7Fields.FixedAssetsPurchase : JpkV7Fields.OtherPurchase;
            Add(pair.Net, net);
            Add(pair.Vat, vat);
            return null;
        }
        if (net == 0 && vat == 0) return null;
        const string fix = "Wybierz inną kategorię VAT w zakładce „Słowniki”.";
        if (Map(setup, target) is not { } map) return $"Wybrana kategoria VAT nie ma pól JPK. {fix}";
        if (map.OutsideJpk) return null;
        if (map.NetField == JpkV7Fields.SaleMargin) return "Procedury marży import nie obsługuje — wpisz dokument ręcznie.";
        // Faktura wewnętrzna (VAT należny nabywcy) jest w starym programie w rejestrze sprzedaży — w JPK to pola nabywcy.
        var (netField, vatField, subset) = map.BuyerNetField is not null && (map.NetField is null || (vat != 0 && map.VatField is null)) ? (map.BuyerNetField, map.BuyerVatField, null) : (map.NetField, map.VatField, map.NetSubsetField);
        if (netField is null) return $"Wybrana kategoria VAT nie ma pól JPK po stronie sprzedaży. {fix}";
        if (vat != 0 && vatField is null) return $"Kwota VAT nie ma pola JPK w wybranej kategorii VAT. {fix}";
        Add(netField, net);
        if (subset is not null) Add(subset, net);
        if (vatField is not null) Add(vatField, vat);
        return null;
    }

    // Oznaczenia JPK zapisane w starym programie przy dokumencie i jego pozycjach.
    private static string[] Codes(Source s) =>
        [.. s.Marks.Where(x => x.Has("KOD") && (!x.Has("STAN") || x.IsTrue("STAN"))).Select(x => x["KOD"]).Concat(s.Lines.SelectMany(x => x["JPK_VAT"].Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)))
            .Select(x => x.ToUpperInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static string[] Markers(Source s, string kind, int period, bool isReceiptInvoice, List<string> remarks)
    {
        var allowed = kind == VatRegisterKind.Sale ? JpkV7Fields.SaleMarkers : JpkV7Fields.PurchaseMarkers;
        var codes = Codes(s);
        if (isReceiptInvoice && kind == VatRegisterKind.Sale && !codes.Contains(JpkV7Fields.InvoiceToReceipt)) codes = [.. codes.Append(JpkV7Fields.InvoiceToReceipt).Order(StringComparer.Ordinal)];
        var result = new List<string>();
        foreach (var code in codes)
            if (allowed.Contains(code) && JpkV7Fields.MissingMarker(code, period) is null) result.Add(code);
            else remarks.Add($"Oznaczenie {code} nie należy do wiersza ewidencji — pominięte.");
        return [.. result];
    }

    // Skrót tylko pól, które import przenosi: zmiana innego pola w starym programie nie jest zmianą dokumentu.
    private static byte[] Hash(Source s, bool withPayment = true, bool withOwn = true)
    {
        var text = new StringBuilder();
        void Add(string table, IEnumerable<DbfRecord> rows, string[] fields)
        {
            foreach (var row in rows.Select(x => string.Join('\u001f', fields.Select(f => x[f]))).Order(StringComparer.Ordinal)) text.Append(table).Append('\u001e').Append(row).Append('\n');
        }
        Add("KD", s.Ledger, [.. LedgerFields, .. withPayment ? ["ZAPLATA"] : Array.Empty<string>(), .. withOwn ? ["CEL", "MIEJSCE"] : Array.Empty<string>()]);
        Add("RV", s.Register, RegisterFields);
        Add("RVV", s.Footers, FooterFields);
        Add("RVP", s.Lines, withOwn ? [.. LineFields, "MIEJSCE"] : LineFields);
        Add("RVJ", s.Marks, ["KOD", "STAN"]);
        Add("ND", s.Notes, ["TXT"]);
        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }

    private static string? Clip(string? text, int length) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var x && x.Length > length ? x[..length] : x;
}
