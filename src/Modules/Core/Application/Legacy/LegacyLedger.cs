using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Forma opodatkowania ustalona w Vatowcu i miesiąc, od którego obowiązuje jej wpis.
public sealed record LegacyFormSetting(string Form, int From);

// Zatwierdzone odpowiedniki i ustawienia firmy. Categories — klucz kategorii starego programu → kategoria Vatowca (null — bez ujęcia w księdze);
// FormFor — forma opodatkowania w miesiącu (null — nie ustalono).
public sealed record LegacyLedgerSetup(IReadOnlyDictionary<string, KpirCategory?> Categories, Func<int, LegacyFormSetting?> FormFor, TaxRuleBook Rules, IReadOnlySet<int> ClosedPeriods,
    IReadOnlyDictionary<string, int> Documents, IReadOnlyDictionary<string, int> Contractors, IReadOnlyDictionary<int, string> ExistingDocuments, IReadOnlySet<DateOnly> ExistingInventories)
{
    // Dokumenty z decyzją „nie przenoś”.
    public IReadOnlySet<string> SkippedDocuments { get; init; } = new HashSet<string>();
}

// Wpis przeniesiony wcześniej. IsDeleted — wycofano go w Vatowcu, IsChanged — zmieniono.
public sealed record LegacyMovedEntry(string Key, string Target, int TargetId, string Hash, bool IsDeleted, bool IsChanged);

// Wpis gotowy do zapisu. Danych kontrahenta tu nie ma: dopisuje je usługa z kartoteki na dzień dokumentu.
public sealed record LegacyLedgerEntry(string Target, int Period, DateOnly Date, int Number, string? ProofNumber, string? Description, int? ContractorId, DateOnly PartyDate,
    KpirEntryDraft? Kpir, LumpSumAmount[]? Amounts, decimal InventoryValue);

public sealed record LegacyLedgerPlan(string Key, string State, LegacyLedgerEntry? Entry, string Target, int Period, int? Number, DateOnly Date, string Kind, string ProofNumber, string Contractor,
    decimal Revenue, decimal Cost, string? Remark, int? DocumentId, string Hash, LegacyMovedEntry? Moved);

// ADR-080 §4.6: kwoty dokumentu w kategoriach księgi (KD + KP) → wpis księgi, ewidencji przychodów albo spis z natury. Bez EF. O tym, gdzie trafia
// dokument, decyduje forma opodatkowania miesiąca ustalona w Vatowcu i zatwierdzona kategoria; program niczego nie zgaduje.
public static class LegacyLedger
{
    public const string InventorySuffix = "|S";

    public static int Period(DbfRecord document, DbfRecord? amount) => amount?.Period("RMD") ?? Month(document.Date("DATA")!.Value);
    private static int Month(DateOnly x) => x.Year * 100 + x.Month;

    // Remanent: kategoria rodzaju R albo opisana jako remanent (początkowy nie ma w starym programie rodzaju).
    private static bool IsInventory(DbfRecord? category) => category is not null && (category["KP"] == "R" || LegacyDictionaries.Fold(category["OPIS"]).Contains("REMANENT", StringComparison.Ordinal));

    public static LegacyLedgerPlan[] Plan(LegacyPackage package, LegacyLedgerSetup setup, LegacyMovedEntry[] moved, int? startYear)
    {
        var amounts = package["KP"].Active.ToLookup(x => x["NR_DOK"], StringComparer.Ordinal);
        var names = package["DK"].Active.GroupBy(x => x["DST_KLI"], StringComparer.Ordinal).ToDictionary(g => g.Key, g => LegacyContractors.Name(g.First()), StringComparer.Ordinal);
        var earlier = moved.ToDictionary(x => x.Key, StringComparer.Ordinal);
        var FormFor = FormResolver(package, setup.FormFor);
        var result = new List<LegacyLedgerPlan>();
        foreach (var group in LegacyRows.Dated(package["KD"]).GroupBy(x => x["NR_DOK"], StringComparer.Ordinal))
        {
            var rows = amounts[group.Key].Select(x =>
            {
                var period = Period(group.First(), x);
                return (Row: x, Period: period, Category: LegacyDictionaries.CategoryRow(package, x["KAT_KP"], period), Key: LegacyDictionaries.CategoryKey(package, x["KAT_KP"], period));
            }).ToArray();
            var books = rows.Where(x => !IsInventory(x.Category)).ToArray();
            var inventories = rows.Where(x => IsInventory(x.Category)).ToArray();
            var head = new Head(group.Key, group.First(), group.Count() > 1, names.GetValueOrDefault(group.First()["DST_KLI"]) ?? group.First()["DST_KLI"]);
            if (books.Length > 0 || inventories.Length == 0) result.Add(Book(head, books, setup, FormFor, earlier.GetValueOrDefault(group.Key), startYear));
            if (inventories.Length > 0) result.Add(Inventory(head, inventories, setup, FormFor, earlier.GetValueOrDefault(group.Key + InventorySuffix), startYear));
        }
        var keys = result.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        return [.. result.OrderBy(x => x.Period).ThenBy(x => x.Number is > 0 ? x.Number : int.MaxValue).ThenBy(x => x.Date).ThenBy(x => x.Key, StringComparer.Ordinal),
            .. moved.Where(x => !keys.Contains(x.Key) && !x.IsDeleted).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new LegacyLedgerPlan(x.Key, LegacyLedgerStates.Missing, null, x.Target, 0, null,
                default, "", "", "", 0, 0, "Dokumentu nie ma już w starym programie. Import niczego nie usuwa — sprawdź wpis w Vatowcu.", null, x.Hash, x))];
    }

    private sealed record Head(string Key, DbfRecord Row, bool IsRepeated, string Contractor)
    {
        public DateOnly Date => Row.Date("DATA")!.Value;
        // Lp. starego programu liczy się od nowa w każdym miesiącu; brak — 0.
        public int Number => int.TryParse(Row["LP"], NumberStyles.None, CultureInfo.InvariantCulture, out var lp) ? lp : 0;
        public string? Proof => Row.Has("NDK") ? Row["NDK"] : null;
        public string? Description => Row.Has("OPIS_ZG") ? Row["OPIS_ZG"] : null;
    }

    private static LegacyLedgerPlan Book(Head head, (DbfRecord Row, int Period, DbfRecord? Category, string Key)[] rows, LegacyLedgerSetup setup, Func<int, (string? Form, string? Problem)> formFor,
        LegacyMovedEntry? moved, int? startYear)
    {
        List<string> waits = [], remarks = [];
        var period = rows.Length == 0 ? Month(head.Date) : rows[0].Period;
        var (form, formProblem) = formFor(period);
        var amounts = new List<(KpirCategory Category, bool IsIncome, decimal Amount)>();
        foreach (var (row, _, category, key) in rows)
        {
            decimal amount;
            try { amount = row.Amount("KWOTA") ?? 0; }
            catch (DbfException) { waits.Add("Nieczytelna kwota — popraw ją w starym programie."); continue; }
            if (!setup.Categories.TryGetValue(key, out var mapped)) { waits.Add("Najpierw zatwierdź kategorię księgi tego dokumentu w zakładce „Słowniki”."); continue; }
            if (mapped is not null && amount != 0) amounts.Add((mapped, category?["KP"] == "P", amount));
        }
        if (head.IsRepeated) waits.Add("W starym programie kilka dokumentów ma ten sam numer wewnętrzny — popraw to tam i wskaż katalog jeszcze raz.");
        if (rows.Any(x => x.Period != period)) waits.Add("Kwoty dokumentu są w kilku miesiącach podatku dochodowego — import tego nie obsługuje. Wpisz dokument do księgi ręcznie.");

        // W starym programie przychód ma znak plus, a koszt minus.
        var lumpSum = amounts.Where(x => x.Category.LumpSumRate is not null).GroupBy(x => x.Category.LumpSumRate!.Value).Select(g => new LumpSumAmount(g.Key, g.Sum(x => x.Amount))).ToArray();
        var fields = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var research = 0m;
        foreach (var (category, isIncome, amount) in amounts.Where(x => IncomeTaxRules.IsKpirField(x.Category.KpirField)))
        {
            var isRevenue = IncomeTaxRules.RevenueFields.Contains(category.KpirField) || (!IncomeTaxRules.IsCostField(category.KpirField!) && isIncome);
            var value = isRevenue ? amount : -amount;
            fields[category.KpirField!] = fields.GetValueOrDefault(category.KpirField!) + value;
            if (category.ResearchCost) research += value;
        }
        var revenue = fields.Where(x => IncomeTaxRules.RevenueFields.Contains(x.Key)).Sum(x => x.Value);
        var cost = fields.Where(x => IncomeTaxRules.IsCostField(x.Key)).Sum(x => x.Value);

        var target = "";
        LegacyLedgerEntry? entry = null;
        string? skipped = null;
        int? contractorId = head.Row.Has("DST_KLI") && head.Row["DST_KLI"] != LegacyRows.OwnCompany && setup.Contractors.TryGetValue(head.Row["DST_KLI"], out var id) ? id : null;
        var partyDate = head.Row.Date("D_WYST") ?? head.Date;
        LegacyLedgerEntry Entry(KpirEntryDraft? kpir, LumpSumAmount[]? rates) =>
            new(target, period, head.Date, head.Number, head.Proof, head.Description, contractorId, partyDate, kpir, rates, 0);

        if (amounts.Count == 0) skipped = rows.Length == 0 ? "Dokument bez kwot w księdze starego programu." : "Kategorie tego dokumentu są bez ujęcia w księdze.";
        else if (form is null) waits.Add(formProblem!);
        else if (IncomeTaxForms.KeepsKpir(form))
        {
            target = LegacyLedgerTargets.Kpir;
            if (amounts.Any(x => x.Category.KpirField is null && x.Category.LumpSumRate is not null)) waits.Add($"Kategoria ze stawką ryczałtu, a w {ClosedPeriodAreas.Month(period)} firma prowadzi księgę. Sprawdź formę opodatkowania albo wpisz dokument do księgi ręcznie.");
            else if (fields.Count == 0) skipped = "Kategorie tego dokumentu nie mają kolumny księgi.";
            else
            {
                var draft = new KpirEntryDraft(period, head.Date, ProofNumber: KpirEntryCalculator.Text(head.Proof, 256), Description: KpirEntryCalculator.Text(head.Description, 1000), ResearchAmount: research == 0 ? null : research);
                foreach (var (field, value) in fields) draft = draft.WithAmount(field, value);
                foreach (var error in draft.Validate().Values) waits.Add(error[0]);
                entry = Entry(draft, null);
            }
        }
        else if (RevenueRecordRules.KeepsRecords(form))
        {
            target = LegacyLedgerTargets.Revenue;
            (revenue, cost) = (lumpSum.Sum(x => x.Amount), 0);
            if (amounts.Any(x => x.Category.LumpSumRate is null && IncomeTaxRules.RevenueFields.Contains(x.Category.KpirField))) waits.Add($"Przychód bez stawki ryczałtu, a w {ClosedPeriodAreas.Month(period)} firma rozlicza się ryczałtem. Sprawdź formę opodatkowania albo wpisz przychód ręcznie.");
            else if (lumpSum.Length == 0) skipped = "Koszt. Na ryczałcie nie ma go w ewidencji przychodów.";
            else
            {
                if (period < RevenueRecordRules.FirstPeriod) waits.Add($"Program prowadzi ewidencję przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}.");
                else if (RevenueRecordRules.Problem(setup.Rules, period, lumpSum) is { } problem) waits.Add(problem);
                entry = Entry(null, [.. LumpSumAmount.Sum(lumpSum).Where(x => x.Amount != 0)]);
            }
        }
        else skipped = $"Forma opodatkowania w {ClosedPeriodAreas.Month(period)}: {IncomeTaxForms.Label(form)}. Nie ma wtedy księgi ani ewidencji przychodów.";
        if (entry is not null && head.Proof is null) remarks.Add("W starym programie brak numeru dowodu.");
        if (entry is not null && head.Number == 0) remarks.Add("W starym programie brak Lp.");

        return Finish(head, head.Key, period, target, entry, skipped, revenue, cost, waits, remarks, setup, moved, startYear);
    }

    private static LegacyLedgerPlan Inventory(Head head, (DbfRecord Row, int Period, DbfRecord? Category, string Key)[] rows, LegacyLedgerSetup setup, Func<int, (string? Form, string? Problem)> formFor,
        LegacyMovedEntry? moved, int? startYear)
    {
        List<string> waits = [], remarks = [];
        var period = Month(head.Date);
        var (form, formProblem) = formFor(period);
        var value = rows.Sum(x => LegacyRows.Value(x.Row, "KWOTA"));
        string? skipped = null;
        LegacyLedgerEntry? entry = null;
        if (head.IsRepeated) waits.Add("W starym programie kilka dokumentów ma ten sam numer wewnętrzny — popraw to tam i wskaż katalog jeszcze raz.");
        if (form is null) waits.Add(formProblem!);
        else if (!IncomeTaxForms.KeepsKpir(form)) skipped = $"Forma opodatkowania w {ClosedPeriodAreas.Month(period)}: {IncomeTaxForms.Label(form)}. Spisu do księgi nie ma.";
        else if ((head.Date.Month, head.Date.Day) is not ((12, 31) or (1, 1))) waits.Add("Remanent z inną datą niż 1 stycznia i 31 grudnia — dodaj spis w księdze ręcznie.");
        else if (setup.ExistingInventories.Contains(head.Date) && moved is null) return Finish(head, head.Key + InventorySuffix, period, LegacyLedgerTargets.Inventory, null, null, 0, 0, waits, remarks, setup, null, startYear,
            "Spis z tą datą jest już w Vatowcu — zostaje.");
        else
        {
            entry = new(LegacyLedgerTargets.Inventory, period, head.Date, 0, null, null, null, head.Date, null, null, Math.Abs(value));
            remarks.Add("Stary program ma tylko wartość remanentu, bez pozycji.");
        }
        return Finish(head, head.Key + InventorySuffix, period, LegacyLedgerTargets.Inventory, entry, skipped, 0, 0, waits, remarks, setup, moved, startYear);
    }

    private static LegacyLedgerPlan Finish(Head head, string key, int period, string target, LegacyLedgerEntry? entry, string? skipped, decimal revenue, decimal cost, List<string> waits, List<string> remarks,
        LegacyLedgerSetup setup, LegacyMovedEntry? moved, int? startYear, string? existing = null)
    {
        var isInventory = target == LegacyLedgerTargets.Inventory;
        int? documentId = setup.Documents.TryGetValue(head.Key, out var id) ? id : null;
        var hash = entry is null || waits.Count > 0 ? "" : Hash(entry);
        LegacyLedgerPlan Result(string state, params string[] texts) => new(key, state, waits.Count == 0 ? entry : null, target, period, head.Number > 0 && !isInventory ? head.Number : null, head.Date,
            head.Row["RD"], head.Row["NDK"], head.Contractor, revenue, cost, texts.Length + remarks.Count == 0 ? null : string.Join(" ", texts.Concat(remarks).Distinct()), documentId, hash, moved);

        if (moved is { IsDeleted: true }) return Result(LegacyLedgerStates.Withdrawn, "Wpis wycofano w Vatowcu po przeniesieniu.");
        if (moved is null)
        {
            if (period / 100 < startYear) return Result(LegacyLedgerStates.Outside);
            if (existing is not null) return Result(LegacyLedgerStates.Existing, existing);
            if (skipped is null && setup.SkippedDocuments.Contains(head.Key)) return Result(LegacyLedgerStates.Omitted, "Dokument ma w zakładce „Dokumenty” decyzję „nie przenoś”.");
            if (waits.Count > 0) return Result(LegacyLedgerStates.Waiting, [.. waits]);
            if (skipped is not null) return Result(LegacyLedgerStates.Skipped, skipped);
            if (!isInventory && documentId is null) return Result(LegacyLedgerStates.Waiting, "Najpierw przenieś ten dokument w zakładce „Dokumenty”.");
            if (!isInventory && setup.ExistingDocuments.TryGetValue(documentId!.Value, out var where)) return Result(LegacyLedgerStates.Existing, $"Dokument ma już wpis w Vatowcu ({where}) — zostaje.");
        }
        else
        {
            if (waits.Count > 0) return Result(LegacyLedgerStates.Moved, [.. waits]);
            if (moved.Hash == hash) return Result(LegacyLedgerStates.Moved);
            if (skipped is not null) return Result(LegacyLedgerStates.Changed, skipped, "Wpis jest w Vatowcu — zostaw go albo wycofaj w księdze.");
            if (moved.IsChanged) return Result(LegacyLedgerStates.Changed, "Wpis zmieniono w starym programie i w Vatowcu. Wybierz, która wersja zostaje.");
            remarks.Add("Zmienione dane albo odpowiednik kategorii — wpis zostanie odświeżony.");
        }
        if (setup.ClosedPeriods.Contains(period)) return Result(LegacyLedgerStates.Waiting, $"Miesiąc podatku dochodowego {period % 100:00}.{period / 100} jest zamknięty — otwórz go na czas importu.");
        return Result(LegacyLedgerStates.Ready);
    }

    // Skrót treści wpisu po przekształceniu: zmienia go zarówno poprawka w starym programie, jak i inna kategoria w zakładce „Słowniki”.
    private static string Hash(LegacyLedgerEntry x)
    {
        static string N(decimal? v) => v?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        var text = string.Join('\u001f', new[] { x.Target, x.Period.ToString(CultureInfo.InvariantCulture), x.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), x.Number.ToString(CultureInfo.InvariantCulture),
                x.ProofNumber ?? "", x.Description ?? "", N(x.InventoryValue) }
            .Concat(x.Kpir is null ? [] : IncomeTaxRules.KpirFields.Append(IncomeTaxRules.Research).Select(f => N(x.Kpir.Amount(f))))
            .Concat((x.Amounts ?? []).Select(a => $"{a.Rate.ToString("0.##", CultureInfo.InvariantCulture)}:{N(a.Amount)}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    // --- Forma opodatkowania ---

    // Wpis formy w Vatowcu obowiązuje aż do następnego, więc zmiany w starym programie, której w Vatowcu nie ustalono, nie wolno nim przykryć.
    private static (string? Form, string? Problem) EffectiveForm(int period, LegacyFormSetting? setting, (int Period, string? Form, string Source) change)
    {
        if (setting is null) return (null, $"Nie ustalono formy opodatkowania na {ClosedPeriodAreas.Month(period)}. Kliknij „Przyjmij formy podatku” albo podaj ją w Ustawieniach firmy → Podatki.");
        static string Books(string? form) => IncomeTaxForms.KeepsKpir(form) ? LegacyLedgerTargets.Kpir : RevenueRecordRules.KeepsRecords(form) ? LegacyLedgerTargets.Revenue : form ?? "?";
        return change.Period > setting.From && Books(change.Form) != Books(setting.Form)
            ? (null, $"Od {ClosedPeriodAreas.Month(change.Period)} stary program ma inną formę opodatkowania („{change.Source}”), a w Vatowcu nadal jest „{IncomeTaxForms.Label(setting.Form)}”. Ustal formę od tego miesiąca w Ustawieniach firmy → Podatki.")
            : (setting.Form, null);
    }

    // Forma miesiąca z Vatowca albo powód, dla którego trzeba ją najpierw ustalić.
    public static Func<int, (string? Form, string? Problem)> FormResolver(LegacyPackage package, Func<int, LegacyFormSetting?> formFor)
    {
        var changes = FormChanges(package);
        return period => EffectiveForm(period, formFor(period), changes.LastOrDefault(x => x.Period <= period));
    }

    private static (int Period, string? Form, string Source)[] FormChanges(LegacyPackage package)
    {
        var result = new List<(int Period, string? Form, string Source)>();
        foreach (var x in package["PD"].Active.Select(x => (Row: x, Period: SettlementPeriod(x))).Where(x => x.Period is not null).OrderBy(x => x.Period))
        {
            var (code, text) = Form(x.Row);
            if ((code is null && text.Length == 0) || (result.Count > 0 && result[^1].Form == code && result[^1].Source == text)) continue;
            result.Add((x.Period!.Value, code, text));
        }
        return [.. result];
    }

    // Miesiące, od których w starym programie obowiązywała inna forma. Miesiące bez dokumentów, bez kodu i sprzed danych pomijamy.
    public static LegacyTaxForm[] Forms(LegacyPackage package, int? startYear, Func<int, LegacyFormSetting?> formFor)
    {
        var used = LegacyRows.Dated(package["KD"]).Select(x => Month(x.Date("DATA")!.Value)).Where(x => startYear is null || x / 100 >= startYear).ToArray();
        if (used.Length == 0) return [];
        var (first, last) = (used.Min() / 100 * 100 + 1, used.Max());
        var result = new List<LegacyTaxForm>();
        foreach (var x in package["PD"].Active.Select(x => (Row: x, Period: SettlementPeriod(x))).Where(x => x.Period is { } p && p >= first && p <= last).OrderBy(x => x.Period))
        {
            var (code, text) = Form(x.Row);
            if (code is null && text.Length == 0) continue;
            var current = formFor(x.Period!.Value)?.Form;
            if (result.Count == 0 || result[^1].Form != code || result[^1].Source != text || (result[^1].Current is null) != (current is null)) result.Add(new(x.Period.Value, code, text, current));
        }
        return [.. result];
    }

    // PD.FD: RE — ryczałt; OF, SC — osoby fizyczne (skala albo liniowy według PDLIN); pełna księgowość — PELNARACH. Innych kodów nie tłumaczymy.
    internal static (string? Code, string Text) Form(DbfRecord x)
    {
        var code = x.IsTrue("PELNARACH") ? IncomeTaxForms.Accounts : x["FD"] switch
        {
            "RE" => IncomeTaxForms.LumpSum,
            "OF" or "SC" => x.IsTrue("PDLIN") ? IncomeTaxForms.Linear : IncomeTaxForms.Scale,
            _ => null
        };
        return (code, code is null ? x["FD"] : IncomeTaxForms.Label(code));
    }

    private static int? SettlementPeriod(DbfRecord x) =>
        LegacyText.Year(x["ROK"]) is { } year && int.TryParse(x["MSC"], NumberStyles.None, CultureInfo.InvariantCulture, out var month) && month is >= 1 and <= 12 ? year * 100 + month : null;

    // --- Uzgodnienie ---

    public static Dictionary<int, LegacyTaxSettlement> Settlements(LegacyPackage package) =>
        package["PD"].Active.Select(x => (Row: x, Period: SettlementPeriod(x))).Where(x => x.Period is not null).GroupBy(x => x.Period!.Value).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g =>
        {
            var x = g.First().Row;
            decimal V(string field) => LegacyRows.Value(x, field);
            return new LegacyTaxSettlement(g.Key, Form(x).Text, V("PRZYCHOD"), V("KOSZT"), V("DOCHOD") - V("STRATA"), V("STRATAPOP"), V("ZUS"), V("PDST_POD"), V("PODATEK"), V("ZALICZKA"), V("ZAPLATA"), x.Date("D_ZAPLATY"));
        });

    // current — wpisy Vatowca: miesiąc, dokument, przychód, koszt.
    public static LegacyTaxCheckRow[] Compare(LegacyPackage package, LegacyLedgerPlan[] plans, (int Period, int? DocumentId, decimal Revenue, decimal Cost)[] current, Func<int, LegacyFormSetting?> formFor)
    {
        var old = plans.Where(x => x.Target is LegacyLedgerTargets.Kpir or LegacyLedgerTargets.Revenue && x.State is not (LegacyLedgerStates.Outside or LegacyLedgerStates.Missing or LegacyLedgerStates.Skipped)).ToArray();
        // Dokumenty, których miejsca jeszcze nie ustalono (brak formy opodatkowania) — sama liczba.
        var unknown = plans.Where(x => x.Target.Length == 0 && x.State is LegacyLedgerStates.Waiting or LegacyLedgerStates.Omitted).ToLookup(x => x.Period);
        var settlements = Settlements(package);
        var mine = current.ToLookup(x => x.Period);
        var oldDocuments = old.Select(x => x.DocumentId).OfType<int>().ToHashSet();
        return [.. old.Select(x => x.Period).Concat(unknown.Select(g => g.Key)).Distinct().Order().Select(period =>
        {
            var source = old.Where(x => x.Period == period).ToArray();
            var own = mine[period].ToArray();
            var year = current.Where(x => x.Period / 100 == period / 100 && x.Period <= period).ToArray();
            List<string> remarks = [];
            var waiting = source.Count(x => x.State is LegacyLedgerStates.Waiting or LegacyLedgerStates.Ready or LegacyLedgerStates.Withdrawn) + unknown[period].Count(x => x.State == LegacyLedgerStates.Waiting);
            if (waiting > 0) remarks.Add($"Nieprzeniesione dokumenty: {waiting}.");
            if (source.Concat(unknown[period]).Count(x => x.State == LegacyLedgerStates.Omitted) is > 0 and var omitted) remarks.Add($"Dokumenty z decyzją „nie przenoś”: {omitted}.");
            if (own.Count(x => x.DocumentId is not { } id || !oldDocuments.Contains(id)) is > 0 and var strange) remarks.Add($"Wpisy tylko w Vatowcu: {strange}.");
            var byDocument = own.Where(x => x.DocumentId is not null).ToLookup(x => x.DocumentId!.Value);
            var different = source.Where(x => x.State is LegacyLedgerStates.Moved or LegacyLedgerStates.Existing or LegacyLedgerStates.Changed && x.DocumentId is { } id
                && (byDocument[id].Sum(e => e.Revenue) != x.Revenue || byDocument[id].Sum(e => e.Cost) != x.Cost)).Select(x => x.ProofNumber.Length > 0 ? x.ProofNumber : x.Key).ToArray();
            if (different.Length > 0) remarks.Add($"Inna kwota albo inny miesiąc: {string.Join(", ", different.Take(5))}{(different.Length > 5 ? $" i jeszcze {different.Length - 5}" : "")}.");
            var settlement = settlements.GetValueOrDefault(period);
            var row = new LegacyTaxCheckRow(period, formFor(period)?.Form, source.Sum(x => x.Revenue), own.Sum(x => x.Revenue), source.Sum(x => x.Cost), own.Sum(x => x.Cost), year.Sum(x => x.Revenue), year.Sum(x => x.Cost), settlement, null);
            // Rozliczenie porównujemy z księgą starego programu, a nie z tym, co już przeniesiono. Dokumenty bez ustalonego miejsca nie dają pełnej sumy.
            var sourceYear = old.Where(x => x.Period / 100 == period / 100 && x.Period <= period).ToArray();
            if (settlement is not null && !unknown.Any(g => g.Key / 100 == period / 100 && g.Key <= period)
                && (Math.Abs(settlement.Revenue - sourceYear.Sum(x => x.Revenue)) >= 1 || (IncomeTaxForms.KeepsKpir(row.Form) && Math.Abs(settlement.Cost - sourceYear.Sum(x => x.Cost)) >= 1)))
                remarks.Add("Rozliczenie w starym programie ma inny przychód albo koszt od początku roku niż jego księga.");
            return row with { Remark = remarks.Count == 0 ? null : string.Join(" ", remarks) };
        })];
    }
}
