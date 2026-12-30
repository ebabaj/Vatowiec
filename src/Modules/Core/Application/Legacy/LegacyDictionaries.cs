using System.Globalization;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Pozycja słownika starego programu użyta w danych firmy.
public sealed record LegacyDictionaryItem(string Kind, string Key, string Source, string Description, int Uses, int? FirstYear, int? LastYear)
{
    // Cechy potrzebne do propozycji: strona dokumentu albo rejestru, kolumna księgi, stawka ryczałtu, znacznik przychodu i kosztu.
    public string Side { get; init; } = "";
    public string Code { get; init; } = "";
    public string Rate { get; init; } = "";
    public int FromPeriod { get; init; }
    public int Column { get; init; }
    public decimal LumpSumRate { get; init; }
    public string Nature { get; init; } = "";
    // Rekordy starego programu z tą pozycją: numery wewnętrzne dokumentów, a dla kraju — numery kontrahentów.
    public string[] Records { get; init; } = [];
}

public sealed record LegacyKindOption(int Id, string Symbol, string Direction, bool IsActive);
public sealed record LegacyCategoryOption(int Id, string Code, string? KpirField, bool ResearchCost, decimal? LumpSumRate, bool IsActive);
public sealed record LegacyVatOption(int Id, string Code, bool IsActive);
public sealed record LegacyRegisterOption(int Id, string Kind, decimal? DeductionPercent, bool FixedAssets, bool IsPlain, bool IsActive);
public sealed record LegacyTargets(LegacyKindOption[] Kinds, LegacyCategoryOption[] Categories, LegacyVatOption[] VatCategories, LegacyVatOption[] VatRates, LegacyRegisterOption[] Registers)
{
    // Pola własne włączone przez administratora (ADR-089 §12).
    public OwnField[] OwnFields { get; init; } = [];
}

// ADR-080 §4.3: pozycje słowników starego programu, których używają dane, i propozycje odpowiedników. Propozycję zatwierdza użytkownik; tam, gdzie opis
// nie rozstrzyga (odwrotne obciążenie, WNT, import usług, reklama i reprezentacja), propozycji nie ma.
public static class LegacyDictionaries
{
    private const char Separator = '|';

    // --- Klucze — te same dla propozycji i dla kolejnych kroków importu ---

    public static string KindKey(string kind, string side) => $"{kind}{Separator}{side}";
    public static string VatKey(string register, string category, string rate) => $"{register}{Separator}{category}{Separator}{rate}";
    public static string VatKey(DbfRecord x) => VatKey(x["ZRV"], x["KAT_RV"], x["SV"]);

    // Znaczenie kategorii księgi zależy od miesiąca: obowiązuje wpis słownika o najpóźniejszym „od”, nie późniejszym od miesiąca dokumentu.
    public static string CategoryKey(LegacyPackage package, string category, int period) =>
        $"{category}{Separator}{Category(package, category, period).From.ToString(CultureInfo.InvariantCulture)}";

    private static (int From, DbfRecord? Row) Category(LegacyPackage package, string category, int period) =>
        package["KPK"].Active.Where(x => x["KAT_KP"] == category).Select(x => (From: x.Period("RM") ?? 0, Row: (DbfRecord?)x))
            .Where(x => x.From <= period).OrderByDescending(x => x.From).FirstOrDefault();

    public static DbfRecord? CategoryRow(LegacyPackage package, string category, int period) => Category(package, category, period).Row;

    // Kraj wpisany kodem ISO albo prefiksem numeru VAT UE jest jednoznaczny; w pozostałych rekordach decyduje zatwierdzony odpowiednik nazwy kraju.
    public static (string? Code, string? Key) Country(DbfRecord x)
    {
        var code = x["KK"].ToUpperInvariant();
        if (IsCountry(code)) return (code == "EL" ? "GR" : code, null);
        var number = LegacyContractors.Number(x);
        if (number.Length > 4 && TaxSchemeSeed.VatEuPrefixes.Contains(number[..2])) return (number[..2] == "EL" ? "GR" : number[..2], null);
        return (null, $"{code}{Separator}{Fold(x["KRAJ"])}");
    }

    public static bool IsCountry(string? code) => code is { Length: 2 } && code.All(char.IsAsciiLetterUpper);

    // --- Pozycje użyte w danych ---

    // startYear i documents (LegacyScope) zawężają listę do tego, czego potrzebują dokumenty od wybranego roku; null — cała historia.
    public static LegacyDictionaryItem[] Used(LegacyPackage package, int? startYear = null, IReadOnlySet<string>? documents = null)
    {
        bool InScope(DbfRecord x) => documents?.Contains(x["NR_DOK"]) != false;
        var all = LegacyRows.Dated(package["KD"]).ToLookup(x => x["NR_DOK"], StringComparer.Ordinal);
        var ledger = LegacyRows.Dated(package["KD"]).Where(InScope).ToLookup(x => x["NR_DOK"], StringComparer.Ordinal);
        var vat = LegacyRows.Dated(package["RV"]).Where(InScope).ToArray();
        // Wpis księgi należy do roku swojego miesiąca, więc kategoria bywa potrzebna także dokumentowi z poprzedniego roku.
        return [.. Kinds(package, ledger, vat), .. Categories(package, all, (x, period) => InScope(x) || period / 100 >= startYear), .. Vat(package, vat),
            .. Countries(package, LegacyScope.Contractors(package, documents)), .. Own(package, documents)];
    }

    // Kilka pierwszych rekordów pozycji słownika, żeby użytkownik od razu wiedział, czego szukać w starym programie.
    public const int ExampleCount = 3;
    public static Func<LegacyDictionaryItem, LegacyRecordRef[]> Examples(LegacyPackage package)
    {
        static Dictionary<string, DbfRecord> First(IEnumerable<DbfRecord> rows, string key) => rows.GroupBy(x => x[key], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Dictionary<string, DbfRecord> ledger = First(LegacyRows.Dated(package["KD"]), "NR_DOK"), vat = First(LegacyRows.Dated(package["RV"]), "NR_DOK"), contractors = First(package["DK"].Active, "DST_KLI");
        LegacyRecordRef Describe(LegacyDictionaryItem item, string key) => LegacyMappingKinds.IsOfContractor(item.Kind, item.Key)
            ? new(key, null, contractors.TryGetValue(key, out var c) ? LegacyContractors.Name(c) : "")
            : (ledger.GetValueOrDefault(key) ?? vat.GetValueOrDefault(key)) is { } x ? new(key, x.Date("DATA"), x["NDK"]) : new(key, null, "");
        return item => [.. item.Records.Select(key => Describe(item, key)).OrderBy(x => x.Date).ThenBy(x => x.Key, StringComparer.Ordinal).Take(ExampleCount)];
    }

    private static string[] Keys(IEnumerable<string> keys) => [.. keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static (int? First, int? Last) Years(IEnumerable<int> years)
    {
        int? first = null, last = null;
        foreach (var year in years) (first, last) = (Math.Min(first ?? year, year), Math.Max(last ?? year, year));
        return (first, last);
    }

    private static IEnumerable<LegacyDictionaryItem> Kinds(LegacyPackage package, ILookup<string, DbfRecord> ledger, DbfRecord[] vat)
    {
        var documents = ledger.SelectMany(g => g.Select(x => (Key: x["NR_DOK"], Kind: x["RD"], Side: x["ZK"], x.Date("DATA")!.Value.Year)))
            .Concat(vat.Where(x => !ledger.Contains(x["NR_DOK"])).Select(x => (Key: x["NR_DOK"], Kind: x["RD"], Side: x["ZRV"], x.Date("DATA")!.Value.Year)));
        return documents.GroupBy(x => (x.Kind, x.Side)).OrderBy(g => g.Key.Kind, StringComparer.Ordinal).ThenBy(g => g.Key.Side, StringComparer.Ordinal).Select(g =>
        {
            var (kind, side) = g.Key;
            var text = package["RD"].Active.Where(x => x["RD"] == kind && x["ZN"] == side && x.Has("OPIS")).Select(x => x["OPIS"]).FirstOrDefault() ?? "";
            var (first, last) = Years(g.Select(x => x.Year));
            var sideText = side switch { "S" => "sprzedaż", "Z" => "zakup", "P" => "przychód", "R" => "rozchód", "" => "bez strony", _ => side };
            return new LegacyDictionaryItem(LegacyMappingKinds.DocumentKind, KindKey(kind, side), $"{(kind.Length == 0 ? "(brak)" : kind)} — {sideText}", text, g.Count(), first, last)
            { Code = kind, Side = side, Records = Keys(g.Select(x => x.Key)) };
        });
    }

    private static IEnumerable<LegacyDictionaryItem> Categories(LegacyPackage package, ILookup<string, DbfRecord> ledger, Func<DbfRecord, int, bool> inScope)
    {
        var rows = package["KP"].Active.Where(x => ledger.Contains(x["NR_DOK"]))
            .Select(x => (Row: x, Key: x["NR_DOK"], Category: x["KAT_KP"], Period: x.Period("RMD") ?? Period(ledger[x["NR_DOK"]].First()))).Where(x => inScope(x.Row, x.Period));
        return rows.GroupBy(x => (x.Category, Category(package, x.Category, x.Period).From)).OrderBy(g => g.Key.Category, StringComparer.Ordinal).ThenBy(g => g.Key.From).Select(g =>
        {
            var (category, from) = g.Key;
            var row = Category(package, category, g.First().Period).Row;
            var (first, last) = Years(g.Select(x => x.Period / 100));
            var source = category.Length == 0 ? "(brak)" : category;
            return new LegacyDictionaryItem(LegacyMappingKinds.Category, $"{category}{Separator}{from.ToString(CultureInfo.InvariantCulture)}",
                from == 0 ? source : $"{source} — od {from % 100:00}.{from / 100}", row?["OPIS"] ?? "Brak w słowniku starego programu", g.Count(), first, last)
            {
                Code = category,
                FromPeriod = from,
                Column = row is null ? 0 : (int)LegacyRows.Value(row, "KPIR"),
                LumpSumRate = row is null ? 0 : LegacyRows.Value(row, "RE"),
                Nature = row?["KP"] ?? "",
                Records = Keys(g.Select(x => x.Key))
            };
        });
    }

    private static int Period(DbfRecord x) => x.Date("DATA")!.Value is var date ? date.Year * 100 + date.Month : 0;

    private static IEnumerable<LegacyDictionaryItem> Vat(LegacyPackage package, DbfRecord[] vat)
    {
        var documents = vat.GroupBy(x => x["NR_DOK"] + Separator + x["ZRV"]).ToDictionary(g => g.Key, g => g.First().Date("DATA")!.Value.Year, StringComparer.Ordinal);
        return package["RVV"].Active.Where(x => documents.ContainsKey(x["NR_DOK"] + Separator + x["ZRV"])).GroupBy(VatKey).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var x = g.First();
            var text = package["RVK"].Active.Where(r => r["ZRV"] == x["ZRV"] && r["KAT_RV"] == x["KAT_RV"]).Select(r => r["OPIS"]).FirstOrDefault(t => t.Length > 0) ?? "Brak w słowniku starego programu";
            var (first, last) = Years(g.Select(r => documents[r["NR_DOK"] + Separator + r["ZRV"]]));
            var side = x["ZRV"] switch { "S" => "Sprzedaż", "Z" => "Zakup", var other => other };
            return new LegacyDictionaryItem(LegacyMappingKinds.Vat, g.Key, $"{side} {x["KAT_RV"]}, stawka {(x.Has("SV") ? x["SV"] : "(brak)")}", text, g.Count(), first, last)
            { Side = x["ZRV"], Code = x["KAT_RV"], Rate = x["SV"], Records = Keys(g.Select(r => r["NR_DOK"])) };
        });
    }

    private static IEnumerable<LegacyDictionaryItem> Countries(LegacyPackage package, IReadOnlySet<string>? contractors) =>
        package["DK"].Active.Where(x => x["DST_KLI"] != LegacyRows.OwnCompany && contractors?.Contains(x["DST_KLI"]) != false).Select(x => (Row: x, Country(x).Key)).Where(x => x.Key is not null)
            .GroupBy(x => x.Key!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
            {
                var x = g.First().Row;
                return new LegacyDictionaryItem(LegacyMappingKinds.Country, g.Key, x.Has("KRAJ") ? x["KRAJ"] : x.Has("KK") ? x["KK"] : "(brak)", "Kraj z kartoteki kontrahentów", g.Count(), null, null)
                { Code = x["KK"], Side = Fold(x["KRAJ"]), Records = Keys(g.Select(r => r.Row["DST_KLI"])) };
            });

    // Cel i miejsce transakcji: jedna pozycja na pole starego programu, które ma wartości. Dokument z kilkoma miejscami pozycji liczy się tyle razy, ile ma pozycji.
    private static IEnumerable<LegacyDictionaryItem> Own(LegacyPackage package, IReadOnlySet<string>? documents)
    {
        var contractors = LegacyScope.Contractors(package, documents);
        foreach (var source in LegacyOwnValues.Sources)
        {
            var scope = source.Place == OwnFieldPlaces.Contractor ? contractors : documents;
            var values = LegacyOwnValues.Read(package, source).Where(x => scope?.Contains(x.Record) != false).ToArray();
            if (values.Length == 0) continue;
            var text = string.Join(", ", values.Select(x => x.Text).Distinct(StringComparer.Ordinal).Take(3).Select(x => $"„{x}”"));
            yield return new(LegacyMappingKinds.OwnField, source.Key, source.Label, $"{source.Description}, np. {text}", values.Length, null, null) { Records = Keys(values.Select(x => x.Record)) };
        }
    }

    // --- Propozycje ---

    // Propozycje całej listy dają się zatwierdzić razem: symbol rodzaju jest jeden, więc skrót używany po dwóch stronach rozstrzyga użytkownik.
    public static (LegacyDictionaryItem Item, LegacyTarget? Target, string? Remark)[] ProposeAll(IEnumerable<LegacyDictionaryItem> items, LegacyTargets targets)
    {
        var all = items.Select(x => (Item: x, Proposal: Propose(x, targets))).ToArray();
        var clashing = all.Where(x => x.Proposal.Target?.NewSymbol is not null).GroupBy(x => x.Proposal.Target!.NewSymbol!, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(x => Direction(x.Item.Side)).Distinct().Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. all.Select(x => x.Proposal.Target?.NewSymbol is { } symbol && clashing.Contains(symbol)
            ? (x.Item, null, $"Skrót {symbol} jest w starym programie po różnych stronach, a symbol rodzaju musi być jeden — wybierz istniejący rodzaj albo podaj symbol nowego.")
            : (x.Item, x.Proposal.Target, x.Proposal.Remark))];
    }

    public static (LegacyTarget? Target, string? Remark) Propose(LegacyDictionaryItem x, LegacyTargets targets) => x.Kind switch
    {
        LegacyMappingKinds.DocumentKind => Kind(x, targets.Kinds),
        LegacyMappingKinds.Category => Category(x, targets.Categories),
        LegacyMappingKinds.Vat => Vat(x, targets),
        LegacyMappingKinds.OwnField => Own(x, targets.OwnFields),
        _ => Country(x)
    };

    public static string Direction(string side) => side switch { "S" => "Sale", "Z" => "Purchase", _ => "Internal" };

    // Faktura do paragonu po skrócie albo opisie ze słownika starego programu.
    private static bool IsReceiptInvoice(LegacyDictionaryItem x) => x.Side == "S"
        && (x.Code.Equals(JpkV7Fields.InvoiceToReceipt, StringComparison.OrdinalIgnoreCase) || Fold(x.Description).Contains("DO PARAGON", StringComparison.Ordinal));

    private static (LegacyTarget?, string?) Kind(LegacyDictionaryItem x, LegacyKindOption[] kinds)
    {
        var (target, remark) = KindBySymbol(x, kinds);
        if (!IsReceiptInvoice(x)) return (target, remark);
        const string receipt = "Faktury do paragonów — dokumenty dostaną oznaczenie FP. Odznacz je, jeżeli to inne faktury.";
        return (target is null ? null : target with { IsReceiptInvoice = true }, remark is null ? receipt : $"{remark} {receipt}");
    }

    // Najpierw ten sam symbol i ta sama strona, potem zwykłe skróty faktur i rachunków; inny skrót — nowy rodzaj o dotychczasowym symbolu.
    private static (LegacyTarget?, string?) KindBySymbol(LegacyDictionaryItem x, LegacyKindOption[] kinds)
    {
        LegacyKindOption? Find(string symbol) => kinds.FirstOrDefault(k => k.IsActive && k.Direction == Direction(x.Side) && k.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));
        var usual = IsReceiptInvoice(x) ? "FS" : (x.Code.ToUpperInvariant(), x.Side) switch { ("FA" or "FV", "S") => "FS", ("FA" or "FV", "Z") => "FZ", ("RA", "S") => "RS", ("RA", "Z") => "RZ", _ => null };
        if ((Find(x.Code) ?? (usual is null ? null : Find(usual))) is { } found) return (new(DocumentKindId: found.Id), null);
        if (x.Code.Length is 0 or > 16) return (null, "Dokumenty bez rodzaju — wybierz go.");
        var symbol = x.Code.ToUpperInvariant();
        return kinds.Any(k => k.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase)) ? (null, $"Symbol {symbol} oznacza w Vatowcu inny rodzaj — wybierz rodzaj z listy.")
            : (new(NewSymbol: symbol), "Nowy rodzaj dokumentu.");
    }

    // Numery kolumn księgi zmieniły się od 2007 r.: wynagrodzenia z 13 na 12, pozostałe wydatki z 14 na 13 (tak też opisuje je słownik starego programu).
    private static (LegacyTarget?, string?) Category(LegacyDictionaryItem x, LegacyCategoryOption[] categories)
    {
        (LegacyTarget?, string?) One(Func<LegacyCategoryOption, bool> match, string missing)
        {
            var found = categories.Where(c => c.IsActive && match(c)).ToArray();
            return found.Length == 1 ? (new(AccountingCategoryId: found[0].Id), null) : (null, found.Length == 0 ? missing : "Pasuje kilka kategorii — wybierz właściwą.");
        }
        if (x.LumpSumRate > 0) return One(c => c.LumpSumRate == x.LumpSumRate, "Brak kategorii z tą stawką ryczałtu — dodaj ją w słowniku kategorii księgowych.");
        var since2007 = x.FromPeriod >= 200701 || x.FirstYear >= 2007;
        var field = (x.Nature, x.Column) switch
        {
            ("P", 7) => IncomeTaxRules.SalesRevenue,
            ("P", 8) => IncomeTaxRules.OtherRevenue,
            ("K", 10) => IncomeTaxRules.PurchaseGoods,
            ("K", 11) => IncomeTaxRules.IncidentalCosts,
            ("K", 12) when since2007 => IncomeTaxRules.Salaries,
            ("K", 13) when since2007 => IncomeTaxRules.OtherExpenses,
            ("K", 13) => IncomeTaxRules.Salaries,
            ("K", 14) when !since2007 => IncomeTaxRules.OtherExpenses,
            _ => null
        };
        if (x.Nature is "P" or "K")
            return field is null ? (null, "Kolumna księgi nie wynika ze słownika starego programu — wybierz kategorię.")
                : One(c => c.KpirField == field && !c.ResearchCost && c.Code.StartsWith("KPIR-", StringComparison.Ordinal), "Brak kategorii dla tej kolumny księgi — dodaj ją albo wybierz inną.");
        return x.Description.Length == 0 && x.Code.Length == 0 ? (null, "Kwoty bez kategorii — wybierz ją.")
            : (new(), "W starym programie poza przychodami i kosztami. Propozycja: bez ujęcia w księdze.");
    }

    private static (LegacyTarget?, string?) Vat(LegacyDictionaryItem x, LegacyTargets targets)
    {
        const string decide = "Opis nie rozstrzyga (np. odwrotne obciążenie, WNT, import usług) — wybierz kategorię VAT i rejestr.";
        var text = Fold(x.Description);
        var category = x.Side switch
        {
            "S" when text.StartsWith("SPRZEDAZ OPODATKOWANA", StringComparison.Ordinal) || text.StartsWith("SPRZEDAZ ZE STAWKA ZERO", StringComparison.Ordinal)
                || text.StartsWith("SPRZEDAZ ZWOLNIONA", StringComparison.Ordinal) => "KR",
            "S" when text.StartsWith("SPRZEDAZ TRAKTOWANA JAKO EKSPORT", StringComparison.Ordinal) => "EX",
            "S" when text.StartsWith("WEWNATRZWSPOLNOTOWA DOSTAWA", StringComparison.Ordinal) => "WDT",
            "Z" when text.StartsWith("ZAKUPY", StringComparison.Ordinal) && !text.Contains("SAMOCHOD", StringComparison.Ordinal) => "KR",
            _ => null
        };
        if (category is null || targets.VatCategories.FirstOrDefault(c => c.IsActive && c.Code == category) is not { } found) return (null, decide);
        var numeric = x.Rate.Length > 0 && x.Rate.All(char.IsAsciiDigit);
        if (targets.VatRates.FirstOrDefault(r => r.IsActive && r.Code == x.Rate) is not { } rate || (!numeric && x.Rate != "ZW")
            || (category is "EX" or "WDT" && x.Rate != "0")) return (null, $"Stawka „{x.Rate}” nie rozstrzyga — wybierz kategorię VAT, stawkę i rejestr.");
        var excluded = text.Contains("NIE PRZYSLUGUJE", StringComparison.Ordinal) || text.Contains("NIE PODLEGAJA ODLICZENIU", StringComparison.Ordinal);
        var assets = text.Contains("TRWALYCH", StringComparison.Ordinal);
        var registers = targets.Registers.Where(r => r.IsActive && (x.Side == "S" ? r.Kind == "Sale" && r.IsPlain
            : r.Kind == "Purchase" && (excluded ? r.DeductionPercent == 0 && !r.FixedAssets : r.FixedAssets == assets && r.DeductionPercent is null or 100 && (assets || r.IsPlain)))).ToArray();
        return registers.Length == 1 ? (new(VatCategoryId: found.Id, VatRateId: rate.Id, VatRegisterId: registers[0].Id), null)
            : (null, assets && registers.Length == 0 ? "Załóż rejestr VAT dla środków trwałych (Słowniki dokumentów → Rejestry VAT) i wybierz go tutaj." : "Wybierz rejestr VAT.");
    }

    // Pole własne o tej samej nazwie, tekstowe i jedno — inaczej wybiera użytkownik.
    private static (LegacyTarget?, string?) Own(LegacyDictionaryItem x, OwnField[] fields)
    {
        var source = LegacyOwnValues.Source(x.Key)!;
        var mine = fields.Where(f => f.Place == source.Place && f.Kind == OwnFieldKinds.Text).ToArray();
        if (mine.Length == 0) return (null, $"Nie ma pola własnego typu „tekst” w miejscu „{OwnFieldPlaces.Label(source.Place)}”. Dodaje je administrator: Ustawienia instalacji → Pola własne. Możesz też wybrać „nie przenoś”.");
        var same = mine.Where(f => Fold(f.Label) == source.Field || f.Name.Equals(source.Field, StringComparison.OrdinalIgnoreCase)).ToArray();
        return same.Length == 1 ? (new(OwnField: same[0].Name), null) : (null, "Wybierz pole własne albo „nie przenoś”.");
    }

    private static (LegacyTarget?, string?) Country(LegacyDictionaryItem x) => (x.Code, x.Side) switch
    {
        ("", "POLSKA" or "PL" or "RP") => (new(CountryCode: "PL"), null),
        ("", "") => (new(CountryCode: "PL"), "W starym programie nie podano kraju. Zwykle oznacza to Polskę — sprawdź na liście kontrahentów."),
        _ => (null, "Podaj dwuliterowy kod kraju.")
    };

    // Porównywanie opisów: wielkie litery bez polskich znaków i powtórzonych spacji.
    public static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD).ToUpperInvariant())
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) result.Append(c == 'Ł' ? 'L' : char.IsWhiteSpace(c) || char.IsControl(c) ? ' ' : c);
        return string.Join(' ', result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
