using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Dokument przeniesiony wcześniej: numer, data nabycia (sprzedaży albo wystawienia) i numer KSeF.
public sealed record LegacyAssetDocument(int Id, string? Number, DateOnly? Date, string? KsefNumber);

// Numbers — numery inwentarzowe kart dodanych w Vatowcu poza importem.
public sealed record LegacyAssetSetup(Func<int, LegacyFormSetting?> FormFor, IReadOnlyDictionary<string, LegacyAssetDocument> Documents, IReadOnlySet<string> Numbers)
{
    // Dokumenty z decyzją „nie przenoś”.
    public IReadOnlySet<string> SkippedDocuments { get; init; } = new HashSet<string>();
}

// Karta przeniesiona wcześniej. Hash — skrót karty (32 znaki) i odpisów (32 znaki); IsChanged — zmieniono ją w Vatowcu, IsLocked — ma tu zatwierdzone odpisy.
public sealed record LegacyMovedAsset(string Key, int AssetId, string Hash, bool IsDeleted, bool IsChanged, bool IsLocked, AssetOpening[] Openings, string? EndKind);

// Karta gotowa do zapisu: Documents — miesiąc odpisu → dokument kosztu.
public sealed record LegacyAssetCard(AssetData Data, AssetEventDraft[] Events, IReadOnlyDictionary<int, int> Documents);

// OnlyWriteOffs — w starym programie doszły tylko odpisy: reszta karty zostaje taka jak w Vatowcu.
public sealed record LegacyAssetPlan(LegacyAssetRow Row, LegacyAssetCard? Card, string Hash, bool OnlyWriteOffs, LegacyMovedAsset? Moved);

// ADR-080 §4.6: karty środków (ST), zmiany wartości (STZ), odpisy (STP) i wyposażenie (WYPOSAZ) → karta, zdarzenia i dotychczasowe odpisy Vatowca. Bez EF.
// Stary program zapisuje odpisy z góry na cały okres, więc wykonany jest tylko odpis z dokumentem kosztu. Metody amortyzacji program nie zgaduje:
// wpisuje liniową tylko wtedy, gdy wynika z niej każdy zapisany odpis; w pozostałych przypadkach wybiera ją użytkownik na karcie.
public static class LegacyAssets
{
    public const string EquipmentPrefix = "W|";
    private const string FromOld = "ze starego VATowca";

    public static LegacyAssetPlan[] Plan(LegacyPackage package, LegacyAssetSetup setup, LegacyMovedAsset[] moved, int? startYear)
    {
        var source = new Source(package, setup);
        var earlier = moved.ToDictionary(x => x.Key, StringComparer.Ordinal);
        var result = new List<LegacyAssetPlan>();
        foreach (var group in package["ST"].Active.GroupBy(x => x["NR_ST"], StringComparer.Ordinal))
            result.Add(Fixed(source, group.Key, group.First(), group.Count() > 1, earlier.GetValueOrDefault(group.Key), startYear));
        foreach (var group in package["WYPOSAZ"].Active.GroupBy(x => $"{EquipmentPrefix}{x["KOD_TU"]}|{x["NR_DST"]}", StringComparer.Ordinal))
            result.Add(Equipment(source, group.Key, group.First(), group.Count() > 1, earlier.GetValueOrDefault(group.Key), startYear));
        var keys = result.Select(x => x.Row.Key).ToHashSet(StringComparer.Ordinal);
        return [.. result.OrderBy(x => x.Row.EnteredOn ?? DateOnly.MaxValue).ThenBy(x => x.Row.Key, StringComparer.Ordinal),
            .. moved.Where(x => !x.IsDeleted && !keys.Contains(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new LegacyAssetPlan(new(x.Key, LegacyLedgerStates.Missing, "", "", "", null, null, 0, null,
                0, 0, 0, null, null, null, "Środka nie ma już w starym programie. Import niczego nie usuwa — sprawdź kartę w Vatowcu.", x.AssetId), null, x.Hash, false, x))];
    }

    // Karta do zapisu z rodzajem wykreślenia wybranym przez użytkownika albo zapisanym już na karcie. Wartość niezamortyzowana nie staje się tu
    // kosztem: jeśli nim była, jest w księdze starego programu.
    public static LegacyAssetCard WithEnd(LegacyAssetPlan plan, string? endKind)
    {
        var card = plan.Card!;
        return plan.Row.EndedOn is not { } day ? card
            : card with { Events = [.. card.Events, new(endKind!, day, ResidualExcluded: true, Notes: Cut($"Wykreślenie {FromOld}" + (plan.Row.EndReason is { } reason ? $": {reason}" : ""), 2000))] };
    }

    private sealed class Source
    {
        public Source(LegacyPackage package, LegacyAssetSetup setup)
        {
            Setup = setup;
            Form = LegacyLedger.FormResolver(package, setup.FormFor);
            WriteOffs = package["STP"].Active.ToLookup(x => x["NR_ST"], StringComparer.Ordinal);
            Values = package["STZ"].Active.ToLookup(x => x["NR_ST"], StringComparer.Ordinal);
            Notes = package["ST_NT"].Active.ToLookup(x => x["NR"], StringComparer.Ordinal);
            Splits = package["STFK"].Active.Select(x => x["NR_ST"]).ToHashSet(StringComparer.Ordinal);
            Numbers = package["KD"].Active.Where(x => x.Has("NDK")).GroupBy(x => x["NR_DOK"], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First()["NDK"], StringComparer.Ordinal);
            Goods = package["KTLG"].Active.GroupBy(x => x["KOD_TU"], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            // Koszt ma w starej księdze znak minus.
            Posted = package["KP"].Active.GroupBy(x => x["NR_DOK"], StringComparer.Ordinal).ToDictionary(g => g.Key, g => -g.Sum(x => LegacyRows.Value(x, "KWOTA")), StringComparer.Ordinal);
            OnDocument = package["STP"].Active.Where(x => x.Has("NR_DOK")).GroupBy(x => x["NR_DOK"], StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (g.Count(), g.Sum(x => LegacyRows.Value(x, "ODPIS"))), StringComparer.Ordinal);
            Repeated = package["ST"].Active.Select(Number).Concat(package["WYPOSAZ"].Active.Select(EquipmentNumber)).GroupBy(x => x, StringComparer.CurrentCultureIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        }

        public LegacyAssetSetup Setup { get; }
        public Func<int, (string? Form, string? Problem)> Form { get; }
        public ILookup<string, DbfRecord> WriteOffs { get; }
        public ILookup<string, DbfRecord> Values { get; }
        public ILookup<string, DbfRecord> Notes { get; }
        public HashSet<string> Splits { get; }
        public Dictionary<string, string> Numbers { get; }
        public Dictionary<string, DbfRecord> Goods { get; }
        public Dictionary<string, decimal> Posted { get; }
        public Dictionary<string, (int Rows, decimal Amount)> OnDocument { get; }
        public HashSet<string> Repeated { get; }

        public static string Number(DbfRecord x) => x.Has("NR_INW") ? x["NR_INW"] : x["NR_ST"];
        public static string EquipmentNumber(DbfRecord x) => $"W/{(x.Has("LP") ? x["LP"] : x["NR_DST"])}";

        public (int? Id, string? Number, LegacyAssetDocument? Document) Document(string key) =>
            key.Length == 0 ? (null, null, null) : Setup.Documents.GetValueOrDefault(key) is { } x ? (x.Id, x.Number ?? Numbers.GetValueOrDefault(key), x) : (null, Numbers.GetValueOrDefault(key), null);
    }

    private static string? Cut(string? text, int max) => text is null || text.Trim() is not { Length: > 0 } x ? null : x[..Math.Min(x.Length, max)];
    private static decimal Round(decimal x) => decimal.Round(x, 2, MidpointRounding.AwayFromZero);
    private static string Zl(decimal x) => AssetCard.Zl(x);

    private sealed record Executed(int Period, decimal Amount, decimal Cost, int? DocumentId);

    private static LegacyAssetPlan Fixed(Source source, string key, DbfRecord row, bool isRepeated, LegacyMovedAsset? moved, int? startYear)
    {
        List<string> waits = [], remarks = [];
        decimal Money(DbfRecord x, string field, string what)
        {
            try { return x.Amount(field) ?? 0; }
            catch (DbfException) { waits.Add($"Nieczytelna liczba ({what}) — popraw ją w starym programie."); return 0; }
        }
        if (isRepeated) waits.Add("W starym programie kilka środków ma ten sam numer komputerowy — popraw to tam i wskaż katalog jeszcze raz.");
        var name = Cut(row["OPIS"], 256);
        if (name is null) waits.Add("W starym programie środek nie ma opisu — uzupełnij go i wskaż katalog jeszcze raz.");
        var entered = row.Date("DATA");
        if (entered is null) waits.Add("W starym programie brak daty przekazania środka — uzupełnij ją i wskaż katalog jeszcze raz.");
        var value = Money(row, "WAR_POCZ", "wartość początkowa");
        if (value <= 0) waits.Add("W starym programie brak wartości początkowej.");
        var entry = entered is { } day ? TablePeriods.Of(day) : 0;

        var number = Source.Number(row);
        if (!row.Has("NR_INW")) remarks.Add("Brak numeru inwentarzowego — numerem karty jest numer komputerowy środka.");
        if (source.Repeated.Contains(number))
        {
            number = $"{number}/{key}";
            remarks.Add("Numer inwentarzowy powtarza się w starym programie — dopisano numer komputerowy środka.");
        }
        var symbol = Cut(row["KRST"], 4);
        if (symbol is not null && !FixedAssetClasses.IsKind(symbol))
        {
            remarks.Add($"Symbolu KŚT „{symbol}” nie ma w obecnej klasyfikacji — wybierz go na karcie.");
            symbol = null;
        }
        if (symbol == "741") remarks.Add("Samochód osobowy — wybierz na karcie jego rodzaj (limit kosztu).");
        if (source.Splits.Contains(key)) remarks.Add("Stary program dzieli odpisy tego środka na kilka kategorii (STFK) — w Vatowcu kategorię wybiera się przy odpisach miesiąca.");

        // Zmiany wartości: STZ podaje nową wartość środka, a zdarzenie — różnicę.
        var events = new List<AssetEventDraft>();
        var steps = new List<(int From, decimal Value)> { (0, value) };
        foreach (var x in source.Values[key].OrderBy(x => x["DATA"], StringComparer.Ordinal).ThenBy(x => x["RM"], StringComparer.Ordinal))
        {
            var changed = Money(x, "WARTOSC", "zmiana wartości");
            var difference = changed - steps[^1].Value;
            if (difference == 0) continue;
            var (documentId, documentNumber, _) = source.Document(x["NR_DOK"]);
            var draft = new AssetEventDraft(AssetEventKinds.ValueCorrection, x.Date("DATA"), x.Period("RM"), Amount: difference, DocumentId: documentId, DocumentNumber: Cut(documentNumber, 256),
                Notes: Cut($"Zmiana wartości {FromOld}" + (x.Has("UWAGI") ? $": {x["UWAGI"]}" : ""), 2000));
            if (draft.Validate().Values.FirstOrDefault() is { } error) waits.Add($"Zmiana wartości środka: {error[0]}");
            else if (draft.Date < entered || draft.Effective < entry) waits.Add("Zmiana wartości środka jest przed jego wprowadzeniem do ewidencji.");
            events.Add(draft);
            steps.Add((draft.Effective, changed));
        }
        if (events.Count > 0) remarks.Add("Zmiany wartości są na karcie jako korekty wartości — stary program nie podaje, czy to ulepszenie.");
        decimal ValueAt(int period) => steps.Last(x => x.From <= period).Value;

        // Odpisy.
        var rows = source.WriteOffs[key].Select(x => (Row: x, Period: x.Period("RM"), Amount: Money(x, "ODPIS", "odpis"), Base: Money(x, "PODSTAWA", "podstawa odpisu"), Rate: Money(x, "STAWKA", "stawka")))
            .OrderBy(x => x.Period).ToArray();
        if (rows.Any(x => x.Period is null)) waits.Add("Nieczytelny miesiąc odpisu — popraw go w starym programie.");
        if (rows.GroupBy(x => x.Period).Any(g => g.Count() > 1)) waits.Add("W starym programie kilka odpisów środka jest w tym samym miesiącu — popraw to tam.");
        if (rows.Any(x => x.Amount < 0)) waits.Add("W starym programie jest odpis z minusem — import tego nie obsługuje. Dodaj kartę ręcznie.");
        var executed = new List<Executed>();
        var planned = 0;
        if (waits.Count == 0)
        {
            var lastDone = rows.Where(x => x.Row.Has("NR_DOK")).Select(x => x.Period!.Value).DefaultIfEmpty(0).Max();
            foreach (var x in rows.Where(x => x.Amount > 0))
            {
                var period = x.Period!.Value;
                if (period > lastDone)
                {
                    planned = planned == 0 ? period : planned;
                    continue;
                }
                if (Cost(x.Row, period, x.Amount) is { } done) executed.Add(done);
            }
        }
        if (planned != 0) remarks.Add($"Od {ClosedPeriodAreas.Month(planned)} odpisy są w starym programie tylko zaplanowane (bez dokumentu kosztu) — zatwierdzisz je w Vatowcu jako „Odpisy miesiąca”.");
        if (executed.Count(x => x.DocumentId is null && x.Cost == 0) is > 0 and var without) remarks.Add($"Odpisy bez dokumentu kosztu pomiędzy wykonanymi: {without}. Przenoszą się z kosztem 0,00.");

        Executed? Cost(DbfRecord x, int period, decimal amount)
        {
            if (!x.Has("NR_DOK")) return new(period, amount, 0, null);
            var document = x["NR_DOK"];
            var (form, problem) = source.Form(period);
            if (form is null) { waits.Add(problem!); return null; }
            var id = source.Setup.Documents.GetValueOrDefault(document)?.Id;
            if (id is null && source.Setup.SkippedDocuments.Contains(document)) remarks.Add("Dokument odpisu ma decyzję „nie przenoś” — odpis nie wskaże dokumentu kosztu.");
            else if (id is null && source.Numbers.ContainsKey(document) && !(period / 100 < startYear)) waits.Add("Najpierw przenieś dokumenty odpisów w zakładce „Dokumenty”.");
            if (!IncomeTaxForms.KeepsKpir(form)) return new(period, amount, 0, id); // bez księgi odpis nie jest kosztem
            var (count, total) = source.OnDocument[document];
            var posted = source.Posted.GetValueOrDefault(document);
            if (posted == total) return new(period, amount, amount, id);
            if (count == 1 && posted >= 0 && posted <= amount) return new(period, amount, posted, id);
            waits.Add($"Odpis za {ClosedPeriodAreas.Month(period)}: w księdze jest {Zl(posted)}, a odpisy tego dokumentu to {Zl(total)}. Nie da się ustalić, ile było kosztem — dodaj kartę ręcznie.");
            return null;
        }

        var written = executed.Sum(x => x.Amount);
        if (waits.Count == 0 && written > steps[^1].Value) waits.Add("Odpisy są większe od wartości środka — popraw to w starym programie.");
        var terms = waits.Count > 0 ? null : Linear([.. rows.Where(x => x.Amount > 0).Select(x => (x.Period!.Value, x.Amount, x.Base, x.Rate))], entry, ValueAt);
        if (terms is null) remarks.Add($"Wybierz na karcie metodę amortyzacji{(row.Has("MET") ? $" (kod w starym programie: {row["MET"]})" : "")} — z zapisanych odpisów nie wynika, że jest liniowa.");
        if (row.Has("PODSTAWA") && Money(row, "PODSTAWA", "podstawa odpisów") is > 0 and var basis && basis != value)
            remarks.Add($"Podstawa odpisów w starym programie ({Zl(basis)}) jest inna niż wartość początkowa — sprawdź na karcie limit kosztu samochodu i dotację.");

        var (purchaseId, purchaseNumber, purchase) = source.Document(row["NR_DOK"]);
        var acquired = purchase?.Date is { } bought && bought <= entered ? bought : (DateOnly?)null;
        var notes = string.Join(Environment.NewLine, source.Notes[key].OrderBy(x => x["STR"], StringComparer.Ordinal).Select(x => x["TXT"]).Where(x => x.Length > 0));
        var data = new AssetData(Cut(number, 40), name, AssetStatuses.FixedAsset, symbol, AcquiredOn: acquired, AcceptedOn: entered, EnteredOn: entered, DocumentId: purchaseId,
            DocumentNumber: Cut(purchaseNumber, 256), KsefNumber: purchase?.KsefNumber, Place: Cut(row["MIEJSCE"], 200), Notes: Cut(notes, 2000),
            Items: [new($"Wartość początkowa {FromOld}", value, purchaseId, Cut(purchaseNumber, 256))], Terms: terms ?? [], Openings: [.. executed.Select(x => new AssetOpening(x.Period, x.Amount, x.Cost))]);
        var card = new LegacyAssetCard(data, [.. events], executed.Where(x => x.DocumentId is not null).ToDictionary(x => x.Period, x => x.DocumentId!.Value));
        var content = Half(row.Values.Concat(source.Values[key].SelectMany(x => x.Values)).Concat(source.Notes[key].SelectMany(x => x.Values)).Select(x => $"{x.Key}={x.Value}").Append(source.Numbers.GetValueOrDefault(row["NR_DOK"]) ?? ""));
        var plannedYear = rows.Select(x => x.Period ?? 0).DefaultIfEmpty(entry).Max() / 100;
        return Finish(source, key, row, card, content, waits, remarks, moved, startYear, steps[^1].Value - written, value, rows.Length == 0 ? null : LegacyRows.Value(row, "STAWKA"), plannedYear);
    }

    private static LegacyAssetPlan Equipment(Source source, string key, DbfRecord row, bool isRepeated, LegacyMovedAsset? moved, int? startYear)
    {
        List<string> waits = [], remarks = [];
        if (isRepeated) waits.Add("W starym programie ta pozycja wyposażenia jest kilka razy — popraw to tam i wskaż katalog jeszcze raz.");
        var name = Cut(source.Goods.GetValueOrDefault(row["KOD_TU"])?["NAZWA"], 256) ?? Cut(row["UWAGI"], 256);
        if (name is null) waits.Add("Wyposażenie nie ma w starym programie nazwy — dodaj kartę ręcznie.");
        var entered = row.Date("DATA");
        if (entered is null) waits.Add("W starym programie brak daty wprowadzenia wyposażenia.");
        decimal price = 0, quantity = 1;
        try { (price, quantity) = (row.Amount("CEN") ?? 0, row.Has("IL") ? row.Amount("IL")!.Value : 1); }
        catch (DbfException) { waits.Add("Nieczytelna cena albo ilość wyposażenia — popraw ją w starym programie."); }
        if (quantity <= 0) waits.Add("Wyposażenie ma w starym programie ilość 0 — popraw ją tam albo dodaj kartę ręcznie.");
        var number = Source.EquipmentNumber(row);
        if (source.Repeated.Contains(number)) number = $"{number}/{row["NR_DST"]}";
        var (documentId, documentNumber, document) = source.Document(row["NR_DOKZ"]);
        var value = Round(price * quantity);
        string?[] notes = [row["UWAGI"], row.Has("NR_FABR") ? $"Numer fabryczny: {row["NR_FABR"]}" : null, quantity == 1 ? null : $"Ilość: {quantity.ToString("0.####", CultureInfo.GetCultureInfo("pl-PL"))} {row["JM"]}".Trim()];
        var data = new AssetData(Cut(number, 40), name, AssetStatuses.Equipment, AcquiredOn: document?.Date is { } bought && bought <= entered ? bought : null, AcceptedOn: entered, EnteredOn: entered, DocumentId: documentId,
            DocumentNumber: Cut(documentNumber, 256), KsefNumber: document?.KsefNumber, Place: Cut(row["MIEJSCE"], 200), Notes: Cut(string.Join(Environment.NewLine, notes.Where(x => !string.IsNullOrWhiteSpace(x))), 2000),
            Items: value == 0 ? [] : [new($"Cena {FromOld}", value, documentId, Cut(documentNumber, 256))]);
        if (value == 0) remarks.Add("W starym programie brak ceny.");
        return Finish(source, key, row, new(data, [], new Dictionary<int, int>()), Half(row.Values.Select(x => $"{x.Key}={x.Value}").Append(name ?? "")), waits, remarks, moved, startYear, 0, value, null, (entered?.Year) ?? 0);
    }

    private static LegacyAssetPlan Finish(Source source, string key, DbfRecord row, LegacyAssetCard card, string content, List<string> waits, List<string> remarks, LegacyMovedAsset? moved, int? startYear, decimal net,
        decimal value, decimal? rate, int lastYear)
    {
        var (data, openings) = (card.Data, card.Data.Openings ?? []);
        var ended = row.Date("DATA_LIK");
        if (row.Has("DATA_LIK") && ended is null) waits.Add("Nieczytelna data likwidacji — popraw ją w starym programie.");
        if (ended < data.EnteredOn) waits.Add("Data likwidacji jest przed wprowadzeniem środka do ewidencji.");
        if (ended is { } end && openings.Any(x => x.Period > TablePeriods.Of(end))) waits.Add("W starym programie są odpisy wykonane po miesiącu likwidacji — popraw to tam.");
        if (waits.Count == 0 && data.Validate().Values.FirstOrDefault() is { } error) waits.Add(error[0]);
        if (ended is not null && net > 0) remarks.Add($"Niezamortyzowana część ({Zl(net)}) nie będzie kosztem w Vatowcu. Jeśli była kosztem, jest w księdze starego programu.");

        var writeOffs = WriteOffsHash(openings);
        var needsEnd = ended is not null && moved?.EndKind is null;
        LegacyAssetPlan Result(string state, bool onlyWriteOffs = false, bool canUseOld = true, params string[] texts) => new(
            new(key, state, data.Status, data.InventoryNumber ?? "", data.Name ?? "", data.Symbol, data.EnteredOn, value, rate, openings.Length, openings.Sum(x => x.Amount), openings.Sum(x => x.Cost),
                openings.Length == 0 ? null : openings.Max(x => x.Period), ended, Cut(row["PRZYCZ_LIK"], 100), texts.Concat(remarks).Distinct().ToArray() is { Length: > 0 } all ? string.Join(" ", all) : null,
                moved is { IsDeleted: false } ? moved.AssetId : null)
            { ValueChange = card.Events.Sum(x => x.Kind == AssetEventKinds.ValueCorrection ? x.Amount ?? 0 : 0), NeedsEndKind = needsEnd, CanUseOld = canUseOld && waits.Count == 0 },
            waits.Count == 0 ? card : null, content + writeOffs, onlyWriteOffs, moved);
        const string End = "Wybierz rodzaj wykreślenia pod tabelą i kliknij „Weź ze starego”.";

        if (moved is { IsDeleted: true }) return Result(LegacyLedgerStates.Withdrawn, texts: needsEnd ? ["Kartę usunięto w Vatowcu po przeniesieniu.", End] : ["Kartę usunięto w Vatowcu po przeniesieniu."]);
        if (moved is null)
        {
            // Środek rozliczony przed pierwszym przenoszonym rokiem nie jest już potrzebny.
            if ((ended?.Year ?? (net <= 0 ? lastYear : int.MaxValue)) < startYear) return Result(LegacyLedgerStates.Outside, canUseOld: false);
            if (source.Setup.Numbers.Contains(data.InventoryNumber ?? "")) return Result(LegacyLedgerStates.Existing, canUseOld: false, texts: "Karta o tym numerze inwentarzowym jest już w Vatowcu — zostaje.");
            if (waits.Count > 0) return Result(LegacyLedgerStates.Waiting, texts: [.. waits]);
            return needsEnd ? Result(LegacyLedgerStates.Waiting, texts: End) : Result(LegacyLedgerStates.Ready);
        }
        if (waits.Count > 0) return Result(LegacyLedgerStates.Moved, texts: [.. waits]);
        var (sameCard, sameWriteOffs) = (moved.Hash.Length == 64 && moved.Hash[..32] == content, moved.Hash.Length == 64 && moved.Hash[32..] == writeOffs);
        if (sameCard && sameWriteOffs) return Result(LegacyLedgerStates.Moved, canUseOld: false);
        if (moved.IsLocked) return Result(LegacyLedgerStates.Changed, canUseOld: false, texts: "Środek zmieniono w starym programie, a w Vatowcu ma już zatwierdzone odpisy. Wpisz zmianę na karcie i kliknij „Zostaw z Vatowca”.");
        if (sameCard)
            return WriteOffsHash(moved.Openings) == moved.Hash[32..] ? Result(LegacyLedgerStates.Ready, onlyWriteOffs: true, texts: "Nowe odpisy w starym programie — dopiszą się do karty. Jej pozostałe dane zostają.")
                : Result(LegacyLedgerStates.Changed, onlyWriteOffs: true, texts: "Dotychczasowe odpisy zmieniono w starym programie i w Vatowcu. Wybierz, które zostają.");
        if (moved.IsChanged) return Result(LegacyLedgerStates.Changed, texts: "Kartę zmieniono w starym programie i w Vatowcu. Wersja ze starego programu zastąpi całą kartę.");
        return needsEnd ? Result(LegacyLedgerStates.Waiting, texts: ["Środek wykreślono w starym programie.", End]) : Result(LegacyLedgerStates.Ready, texts: "Zmienione dane w starym programie — karta zostanie odświeżona.");
    }

    // Metoda liniowa jest pewna, gdy każdy miesiąc od następnego po przyjęciu ma odpis równy wartości razy stawka (ostatni — resztę). Zmiana stawki to kolejne zasady.
    private static AssetTerms[]? Linear((int Period, decimal Amount, decimal Base, decimal Rate)[] rows, int entry, Func<int, decimal> valueAt)
    {
        if (rows.Length == 0) return null;
        var terms = new List<AssetTerms>();
        var total = 0m;
        for (var i = 0; i < rows.Length; i++)
        {
            var x = rows[i];
            var value = valueAt(x.Period);
            if (x.Period != TablePeriods.Shift(entry, i + 1) || x.Base != value || x.Rate is <= 0 or > 100) return null;
            total += x.Amount;
            var due = Round(value * x.Rate / 1200);
            if (Math.Abs(x.Amount - due) > 0.01m && !(i == rows.Length - 1 && total == value && x.Amount < due + 1)) return null;
            if (terms.Count == 0 || terms[^1].Rate != x.Rate) terms.Add(new(terms.Count == 0 ? entry : x.Period, DepreciationMethods.Linear, x.Rate));
        }
        return [.. terms];
    }

    private static string WriteOffsHash(IEnumerable<AssetOpening> openings) =>
        Half(openings.OrderBy(x => x.Period).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Period}:{x.Amount:0.00}:{x.Cost:0.00}")));

    private static string Half(IEnumerable<string> parts) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts))))[..32];
}
