using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Wiersze starego programu wspólne dla wszystkich kroków importu. Wiersze sum cząstkowych (data inna niż RRRR.MM.DD) pomijamy razem z ich kwotami.
public static class LegacyRows
{
    public const string OwnCompany = "0000";

    public static bool IsTotal(DbfRecord x) => x.Date("DATA") is null;

    // Wiersz bez pełnej daty, ale z numerem dowodu i kwotą, to nie suma, tylko dokument z nieczytelną datą — nie wolno go pominąć po cichu.
    public static bool IsUnreadable(DbfRecord x, params string[] amounts) =>
        IsTotal(x) && x.Has("NDK") && x.Has("DST_KLI") && amounts.Any(a => Value(x, a) != 0);

    public static IEnumerable<DbfRecord> Dated(DbfTable table) => table.Active.Where(x => !IsTotal(x));

    // Kwota do porównań; nieczytelną liczbę wykazuje osobna uwaga rozpoznania.
    public static decimal Value(DbfRecord x, string field)
    {
        try { return x.Amount(field) ?? 0; }
        catch (DbfException) { return 0; }
    }
}

// ADR-080 §4.1: rozpoznanie bazy starego programu — co w niej jest i co trzeba wyjaśnić. Niczego nie zapisuje i niczego nie poprawia.
public static class LegacyScanner
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    public static LegacyScan Scan(LegacyPackage package, string sourceName)
    {
        var findings = new List<LegacyFinding>();
        void Add(string kind, string subject, string text) => findings.Add(new(kind, subject, text));
        foreach (var problem in package.Problems) Add(LegacyFindingKinds.Blocking, "Pliki", problem);
        foreach (var table in LegacyTables.All.Where(x => x.Required && !package.Has(x.Name) && !package.Problems.Any(p => p.Contains($" {x.Name}{LegacyTables.Extension} ", StringComparison.Ordinal))))
            Add(LegacyFindingKinds.Blocking, "Pliki", $"Brak pliku {table.Name}{LegacyTables.Extension} ({table.Label}). Wskaż katalog jednej firmy starego programu.");
        foreach (var table in LegacyTables.All.Where(x => package.Has(x.Name)))
            if (table.Fields.Where(f => !package[table.Name].HasField(f)).ToArray() is { Length: > 0 } missing)
                Add(LegacyFindingKinds.Blocking, "Pliki", $"Plik {table.Name}{LegacyTables.Extension} ({table.Label}) nie ma pól: {string.Join(", ", missing)}. To inna wersja starego programu niż 4,20.");
        Numbers(package, Add);

        var ledger = LegacyRows.Dated(package["KD"]).ToArray();
        var vat = LegacyRows.Dated(package["RV"]).ToArray();
        Documents(package, ledger, vat, Add);
        Contractors(package, ledger, vat, Add);
        Features(package, ledger, vat, Add);
        var years = Years(package, ledger, vat, Add);
        return new(sourceName, Convert.ToHexString(package.ContentSha256),
            [.. LegacyTables.All.Where(x => package.Has(x.Name)).Select(x => Table(x, package[x.Name]))], years,
            [.. findings.OrderBy(x => x.Kind == LegacyFindingKinds.Blocking ? 0 : x.Kind == LegacyFindingKinds.Reminder ? 1 : 2)]);
    }

    private static string Count(int count) => count.ToString("N0", Pl);

    private static LegacyTableScan Table(LegacyTable definition, DbfTable table)
    {
        var rows = (definition.Name is "KD" or "RV" ? LegacyRows.Dated(table) : table.Active).ToArray();
        var years = definition.DateField is { } field ? rows.Select(x => LegacyText.Year(x[field])).OfType<int>().ToArray() : [];
        return new(definition.Name, definition.Label, definition.IsData, rows.Length, table.Records.Count - rows.Length,
            years.Length == 0 ? null : years.Min(), years.Length == 0 ? null : years.Max());
    }

    // Każda liczba z pól używanych przez import musi dać się odczytać.
    private static void Numbers(LegacyPackage package, Action<string, string, string> add)
    {
        foreach (var definition in LegacyTables.All.Where(x => x.IsData && package.Has(x.Name)))
        {
            var table = package[definition.Name];
            var fields = table.Fields.Where(x => x.Type is 'N' or 'F' && definition.Fields.Contains(x.Name)).ToArray();
            var bad = table.Active.Count(row => fields.Any(f => row.Has(f.Name) && !decimal.TryParse(row[f.Name], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)));
            if (bad > 0) add(LegacyFindingKinds.Reminder, definition.Label, $"Rekordy z nieczytelną liczbą: {Count(bad)}. Nie zostaną przeniesione, dopóki nie poprawisz ich w starym programie.");
        }
    }

    private static void Documents(LegacyPackage package, DbfRecord[] ledger, DbfRecord[] vat, Action<string, string, string> add)
    {
        void Report(int count, string subject, string text) { if (count > 0) add(LegacyFindingKinds.Reminder, subject, $"{text}: {Count(count)}."); }
        Report(package["KD"].Active.Count(x => LegacyRows.IsUnreadable(x, "KWOTA")), "Księga dokumentów", "Dokumenty z nieczytelną datą");
        Report(package["RV"].Active.Count(x => LegacyRows.IsUnreadable(x, "NETTO", "VAT")), "Rejestr VAT", "Dokumenty z nieczytelną datą");
        Report(Repeated(ledger, x => x["NR_DOK"]), "Księga dokumentów", "Dokumenty z powtórzonym numerem wewnętrznym");
        Report(Repeated(vat, x => x["NR_DOK"] + x["ZRV"]), "Rejestr VAT", "Dokumenty z powtórzonym numerem wewnętrznym");

        var totals = package["KP"].Active.GroupBy(x => x["NR_DOK"]).ToDictionary(g => g.Key, g => g.Sum(x => LegacyRows.Value(x, "KWOTA")));
        Report(ledger.Count(x => totals.GetValueOrDefault(x["NR_DOK"]) != LegacyRows.Value(x, "KWOTA")), "Księga dokumentów",
            "Dokumenty, w których suma kategorii różni się od kwoty dokumentu (przeniesiemy je bez zmian)");
        var footers = package["RVV"].Active.GroupBy(x => x["NR_DOK"] + x["ZRV"]).ToDictionary(g => g.Key, g => (Net: g.Sum(x => LegacyRows.Value(x, "NETTO")), Vat: g.Sum(x => LegacyRows.Value(x, "VAT"))));
        Report(vat.Count(x => footers.GetValueOrDefault(x["NR_DOK"] + x["ZRV"]) != (LegacyRows.Value(x, "NETTO"), LegacyRows.Value(x, "VAT"))), "Rejestr VAT",
            "Dokumenty, w których suma stawek różni się od kwot dokumentu (przeniesiemy je bez zmian)");

        var booked = ledger.Select(x => x["NR_DOK"]).ToHashSet(StringComparer.Ordinal);
        var taxed = vat.Select(x => x["NR_DOK"]).ToHashSet(StringComparer.Ordinal);
        add(LegacyFindingKinds.Info, "Dokumenty", $"W księdze i w rejestrze VAT: {Count(booked.Count(taxed.Contains))}, tylko w księdze: {Count(booked.Count(x => !taxed.Contains(x)))}, tylko w rejestrze VAT: {Count(taxed.Count(x => !booked.Contains(x)))}.");
        var months = ledger.Where(x => taxed.Contains(x["NR_DOK"])).Join(vat, x => x["NR_DOK"], x => x["NR_DOK"], (a, b) => a["DATA"][..7] != b["DATA"][..7]).Count(x => x);
        if (months > 0) add(LegacyFindingKinds.Info, "Dokumenty", $"Dokumenty ujęte w innym miesiącu w księdze, a w innym w VAT: {Count(months)}. Przeniesiemy oba miesiące.");
        var skipped = package["KD"].Active.Count(LegacyRows.IsTotal) + package["RV"].Active.Count(LegacyRows.IsTotal);
        var deleted = LegacyTables.All.Where(x => x.IsData && package.Has(x.Name)).Sum(x => package[x.Name].Records.Count(r => r.IsDeleted));
        add(LegacyFindingKinds.Info, "Dokumenty", $"Pomijamy wiersze sum: {Count(skipped)} i rekordy usunięte w starym programie: {Count(deleted)}.");
    }

    private static int Repeated(IEnumerable<DbfRecord> rows, Func<DbfRecord, string> key) => rows.GroupBy(key).Where(g => g.Count() > 1).Sum(g => g.Count());

    private static void Contractors(LegacyPackage package, DbfRecord[] ledger, DbfRecord[] vat, Action<string, string, string> add)
    {
        if (!package.Has("DK")) return;
        var rows = package["DK"].Active.ToArray();
        var known = rows.Select(x => x["DST_KLI"]).ToHashSet(StringComparer.Ordinal);
        if (!known.Contains(LegacyRows.OwnCompany)) add(LegacyFindingKinds.Blocking, "Kontrahenci", "Brak własnej firmy (kontrahent 0000) — nie wiadomo, czyje to dane.");
        var repeated = rows.Where(x => x.Has("NAZWA_SKR")).GroupBy(x => x["NAZWA_SKR"].ToUpper(Pl)).Where(g => g.Count() > 1).Sum(g => g.Count());
        if (repeated > 0) add(LegacyFindingKinds.Reminder, "Kontrahenci", $"Kontrahenci z powtórzoną nazwą skróconą: {Count(repeated)}. Przy przenoszeniu wybierzesz, który dostanie ją jako kod.");
        var numbers = rows.Where(x => x["DST_KLI"] != LegacyRows.OwnCompany).Select(TaxId).Where(x => x.Length > 0).GroupBy(x => x).Where(g => g.Count() > 1).Sum(g => g.Count());
        if (numbers > 0) add(LegacyFindingKinds.Reminder, "Kontrahenci", $"Kontrahenci z tym samym numerem podatkowym: {Count(numbers)}.");
        var lost = ledger.Concat(vat).Where(x => x.Has("DST_KLI") && !known.Contains(x["DST_KLI"])).Select(x => x["NR_DOK"]).Distinct().Count();
        if (lost > 0) add(LegacyFindingKinds.Reminder, "Kontrahenci", $"Dokumenty z kontrahentem, którego nie ma w kartotece: {Count(lost)}.");
    }

    // Numer podatkowy bez kresek i spacji (NIPBK, a gdy pusty — NIP).
    public static string TaxId(DbfRecord x) => new([.. (x.Has("NIPBK") ? x["NIPBK"] : x["NIP"]).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    private static void Features(LegacyPackage package, DbfRecord[] ledger, DbfRecord[] vat, Action<string, string, string> add)
    {
        void Used(int count, string text) { if (count > 0) add(LegacyFindingKinds.Info, "Zawartość", $"{text}: {Count(count)}."); }
        var currencies = ledger.Where(x => x.Has("WALUTA") && x["WALUTA"] != "PLN").GroupBy(x => x["WALUTA"]).OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
        if (currencies.Length > 0) add(LegacyFindingKinds.Info, "Zawartość", $"Dokumenty w walutach obcych: {string.Join(", ", currencies.Select(g => $"{g.Key} {Count(g.Count())}"))}.");
        Used(ledger.Count(x => x.Has("NR_DOKZ")), "Dokumenty powiązane z innym dokumentem (np. korekty)");
        Used(vat.Count(x => x.Has("VPRC")), "Dokumenty z częściowym odliczeniem VAT");
        Used(vat.Count(x => x.Has("NR_DOKF") || x.Has("NR_DOKW")), "Faktury wewnętrzne i dokumenty, których dotyczą");
        Used(vat.Count(x => x.IsTrue("MARZA")), "Dokumenty w procedurze marży");
        Used(vat.Count(x => x.IsTrue("ZVAT") || x.IsTrue("MP")), "Dokumenty rozliczane metodą kasową");
        Used(package["ST"].Active.Count(), "Środki trwałe");
        Used(package["WYPOSAZ"].Active.Count(), "Wyposażenie");
    }

    private static LegacyYearScan[] Years(LegacyPackage package, DbfRecord[] ledger, DbfRecord[] vat, Action<string, string, string> add)
    {
        var booked = ledger.GroupBy(x => x.Date("DATA")!.Value.Year).ToDictionary(g => g.Key, g => g.Count());
        var taxed = vat.GroupBy(x => x.Date("DATA")!.Value.Year).ToDictionary(g => g.Key, g => g.Count());
        var result = booked.Keys.Union(taxed.Keys).Order().Select(year =>
        {
            var forms = package["PD"].Active.Where(x => LegacyText.Year(x["ROK"]) == year && x["MSC"] is not ("" or "00")).OrderBy(x => x["MSC"], StringComparer.Ordinal)
                .Select(Form).Distinct().ToArray();
            var known = forms.Where(x => x.Code is not null).ToArray();
            return new LegacyYearScan(year, booked.GetValueOrDefault(year), taxed.GetValueOrDefault(year), forms.Length == 1 ? forms[0].Code : null,
                known.Length == 0 ? forms.Where(x => x.Text.Length > 0).Select(x => $"nieznana: {x.Text}").FirstOrDefault() ?? "nie podano" : string.Join(", ", forms.Where(x => x.Text.Length > 0).Select(x => x.Code is null ? $"nieznana: {x.Text}" : x.Text)) + (forms.Any(x => x.Text.Length == 0) ? ", w części miesięcy nie podano" : ""));
        }).ToArray();
        if (result.Where(x => x.FormCode == IncomeTaxForms.Accounts).Select(x => x.Year).ToArray() is { Length: > 0 } accounts)
            add(LegacyFindingKinds.Reminder, "Forma opodatkowania", $"Pełna księgowość w latach: {string.Join(", ", accounts)}. Vatowiec jej nie prowadzi — przeniesiemy dokumenty i VAT, bez kont księgowych.");
        if (result.Where(x => x.FormCode is null && x.LedgerDocuments > 0).Select(x => x.Year).ToArray() is { Length: > 0 } unknown)
            add(LegacyFindingKinds.Reminder, "Forma opodatkowania", $"Forma nieustalona albo zmieniona w ciągu roku: {string.Join(", ", unknown)}. Przed przeniesieniem księgi podasz ją w Ustawieniach firmy → Podatki.");
        return result;
    }

    // PD.FD: RE — ryczałt; OF, SC — osoby fizyczne (skala albo liniowy według PDLIN); pełna księgowość — PELNARACH. Innych kodów nie tłumaczymy.
    private static (string? Code, string Text) Form(DbfRecord x)
    {
        var code = x.IsTrue("PELNARACH") ? IncomeTaxForms.Accounts : x["FD"] switch
        {
            "RE" => IncomeTaxForms.LumpSum,
            "OF" or "SC" => x.IsTrue("PDLIN") ? IncomeTaxForms.Linear : IncomeTaxForms.Scale,
            _ => null
        };
        return (code, code is null ? x["FD"] : IncomeTaxForms.Label(code));
    }
}
