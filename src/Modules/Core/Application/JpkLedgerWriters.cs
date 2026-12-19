using System.Xml.Linq;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Application.JpkLedgerXml;
using static Vatowiec.Core.Application.JpkSubject;

namespace Vatowiec.Core.Application;

// ADR-088 §4.1: dochód roku według objaśnień do wzoru księgi pkt 22 (Dz.U. 2025 poz. 1299; wcześniej Dz.U. 2019 poz. 2544). Jedyne miejsce
// tego obliczenia. Wynagrodzenia w naturze ujęte też w innych kolumnach odejmuje się, żeby nie liczyć ich dwa razy.
public static class KpirYearIncome
{
    public static JpkLedgerIncome Calculate(IReadOnlyCollection<JpkKpirRow> rows, decimal opening, decimal closing, decimal inKindWages, string? openingSource = null, string? closingSource = null)
    {
        var revenue = rows.Sum(x => x.Revenue);
        var goods = rows.Sum(x => x.PurchaseGoods ?? 0);
        var incidental = rows.Sum(x => x.IncidentalCosts ?? 0);
        var expenses = rows.Sum(x => (x.Salaries ?? 0) + (x.OtherExpenses ?? 0));
        var costs = opening + goods + incidental - closing + expenses - inKindWages;
        return new(revenue, opening, goods, incidental, closing, expenses, inKindWages, costs, revenue - costs, openingSource, closingSource);
    }
}

// Sprawdzenia wspólne wpisów księgi i ewidencji przychodów.
internal sealed class JpkLedgerCheck(JpkLedgerForm form)
{
    public List<JpkLedgerRemark> Remarks { get; } = [];

    public void Block(string text, string? subject = null, int? entryId = null, int? documentId = null, int? assetId = null) =>
        Remarks.Add(new(JpkLedgerRemarkKinds.Blocking, text, subject, entryId, documentId, assetId));
    public void Remind(string text, string? subject = null, int? entryId = null, int? documentId = null, int? assetId = null) =>
        Remarks.Add(new(JpkLedgerRemarkKinds.Reminder, text, subject, entryId, documentId, assetId));

    public static string Subject(int lp, string? proof) => string.IsNullOrWhiteSpace(proof) ? $"Lp. {lp}" : $"Lp. {lp}, {Collapse(proof)}";

    // Numer dowodu, numer KSeF, kraj i numer podatkowy, znaki niedozwolone w XML.
    public void Entry(int lp, int entryId, int? documentId, string? proof, string? ksef, string? country, string? taxId, params (string Label, string? Text)[] texts)
    {
        var subject = Subject(lp, proof);
        if (string.IsNullOrWhiteSpace(proof)) Block("Brak numeru dowodu.", subject, entryId, documentId);
        if (!form.OnDemandOnly)
        {
            if (!string.IsNullOrWhiteSpace(ksef) && !IsKsefNumber(ksef)) Block($"Numer KSeF „{Collapse(ksef)}” ma złą postać.", subject, entryId, documentId);
            if (!string.IsNullOrWhiteSpace(taxId) && string.IsNullOrWhiteSpace(country)) Block("Brak kraju przy numerze podatkowym kontrahenta.", subject, entryId, documentId);
            if (!string.IsNullOrWhiteSpace(taxId) && !string.IsNullOrWhiteSpace(country) && TaxNumber(country, taxId).Length is 0 or > 50) Block("Numer podatkowy kontrahenta jest pusty albo ma więcej niż 50 znaków.", subject, entryId, documentId);
        }
        if (HasForbiddenCharacter([proof, taxId, .. texts.Select(x => x.Text)])) Block("Wpis zawiera znak niedozwolony w pliku XML — popraw tekst.", subject, entryId, documentId);
        foreach (var (label, text) in texts.Prepend(("numer dowodu", proof)).Where(x => IsCut(x.Item2)))
            Remind($"Dłuższy niż {MaxText} znaków: {label} — w pliku będzie skrócony.", subject, entryId, documentId);
    }

    public bool IsBlocked => Remarks.Any(x => x.IsBlocking);
}

public static class JpkKpirWriter
{
    public static JpkLedgerBuild Build(JpkKpirFile file)
    {
        var form = file.Head.Form;
        var check = new JpkLedgerCheck(form);
        foreach (var error in Errors(file.Head)) check.Block(error);
        if (file.Rows.Count == 0) check.Block("W tym okresie księga nie ma żadnego wpisu. Wzór MF wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć — co zrobić, ustal z urzędem skarbowym.");
        foreach (var x in file.Rows)
        {
            var subject = JpkLedgerCheck.Subject(x.Lp, x.ProofNumber);
            check.Entry(x.Lp, x.EntryId, x.DocumentId, x.ProofNumber, x.KsefNumber, x.CountryCode, x.TaxId, ("nazwa kontrahenta", x.Name), ("adres kontrahenta", x.Address),
                ("opis zdarzenia", x.Description), ("opis kosztu badań i rozwoju", x.ResearchDescription), ("uwagi", x.Notes));
            if (x.Date is null) check.Block("Brak daty zdarzenia.", subject, x.EntryId, x.DocumentId);
            if (string.IsNullOrWhiteSpace(x.Description)) check.Block("Brak opisu zdarzenia.", subject, x.EntryId, x.DocumentId);
            if (!x.HasNoCounterparty && (string.IsNullOrWhiteSpace(x.Name) || string.IsNullOrWhiteSpace(x.Address)))
                check.Block($"Brak {(string.IsNullOrWhiteSpace(x.Name) ? string.IsNullOrWhiteSpace(x.Address) ? "nazwy i adresu" : "nazwy" : "adresu")} kontrahenta — wzór MF wymaga obu.", subject, x.EntryId, x.DocumentId);
            if (x.ResearchAmount is not null && string.IsNullOrWhiteSpace(x.ResearchDescription)) check.Block("Koszt badań i rozwoju nie ma opisu.", subject, x.EntryId, x.DocumentId);
        }
        if (!file.AcceptPlaceholders && file.Rows.Count(x => x.HasNoCounterparty) is > 0 and var empty)
            check.Block($"Wpisy bez kontrahenta: {empty} (np. raport fiskalny, lista płac, odpisy). Wzór MF wymaga tu tekstu — potwierdź, że w pliku ma być słowo „{Placeholder}”.");
        if (check.IsBlocked) return new(null, null, check.Remarks);

        var t = JpkLedgerSchema.Namespace(form);
        var root = Root(file.Head);
        root.Add(new XElement(t + "PKPIRInfo", new XElement(t + "P_1", Money(file.Income.Opening)), new XElement(t + "P_2", Money(file.Income.Closing)),
            new XElement(t + "P_3", Money(file.Income.Costs)), new XElement(t + "P_4", Money(file.Income.Income))));
        var type = form.OnDemandOnly ? new XAttribute("typ", "G") : null;
        foreach (var (date, value) in file.Inventories.OrderBy(x => x.Date))
            root.Add(new XElement(t + "PKPIRSpis", type, new XElement(t + "P_5A", Date(date)), new XElement(t + "P_5B", Money(value))));
        foreach (var x in file.Rows) root.Add(form.OnDemandOnly ? OldRow(t, type!, x) : Row(t, x));
        root.Add(new XElement(t + "PKPIRCtrl", new XElement(t + "LiczbaWierszy", file.Rows.Count), new XElement(t + "SumaPrzychodow", Money(file.Rows.Sum(x => x.Revenue)))));
        return Finish(form, root, check.Remarks);
    }

    private static string Filled(string? text) => string.IsNullOrWhiteSpace(text) ? Placeholder : Text(text);
    private static XElement? Optional(XNamespace t, string name, decimal? value) => value is { } x ? new XElement(t + name, Money(x)) : null;

    private static XElement Row(XNamespace t, JpkKpirRow x)
    {
        var expenses = x.Salaries is null && x.OtherExpenses is null ? (decimal?)null : (x.Salaries ?? 0) + (x.OtherExpenses ?? 0);
        return new XElement(t + "PKPIRWiersz", new XElement(t + "K_1", x.Lp), new XElement(t + "K_2", Date(x.Date!.Value)), new XElement(t + "K_3A", Text(x.ProofNumber)),
            string.IsNullOrWhiteSpace(x.KsefNumber) ? null : new XElement(t + "K_3B", x.KsefNumber.Trim()),
            string.IsNullOrWhiteSpace(x.TaxId) ? null : new[] { new XElement(t + "K_4A", x.CountryCode), new XElement(t + "K_4B", TaxNumber(x.CountryCode, x.TaxId)) },
            new XElement(t + "K_5A", Filled(x.Name)), new XElement(t + "K_5B", Filled(x.Address)), new XElement(t + "K_6", Text(x.Description)),
            Optional(t, "K_7", x.Sales), Optional(t, "K_8", x.OtherRevenue), Optional(t, "K_9", x.Sales is null && x.OtherRevenue is null ? null : x.Revenue),
            Optional(t, "K_10", x.PurchaseGoods), Optional(t, "K_11", x.IncidentalCosts), Optional(t, "K_12", x.Salaries), Optional(t, "K_13", x.OtherExpenses),
            Optional(t, "K_14", expenses), Optional(t, "K_15", x.FreeAmount), Research(t, x), Notes(t, x));
    }

    // Wzór (2) wymaga wszystkich kwot — puste kolumny księgi to 0,00; numeru KSeF i kraju kontrahenta nie zna.
    private static XElement OldRow(XNamespace t, XAttribute type, JpkKpirRow x) =>
        new(t + "PKPIRWiersz", type, new XElement(t + "K_1", x.Lp), new XElement(t + "K_2", Date(x.Date!.Value)), new XElement(t + "K_3", Text(x.ProofNumber)),
            new XElement(t + "K_4", Filled(x.Name)), new XElement(t + "K_5", Filled(x.Address)), new XElement(t + "K_6", Text(x.Description)),
            new XElement(t + "K_7", Money(x.Sales ?? 0)), new XElement(t + "K_8", Money(x.OtherRevenue ?? 0)), new XElement(t + "K_9", Money(x.Revenue)),
            new XElement(t + "K_10", Money(x.PurchaseGoods ?? 0)), new XElement(t + "K_11", Money(x.IncidentalCosts ?? 0)), new XElement(t + "K_12", Money(x.Salaries ?? 0)),
            new XElement(t + "K_13", Money(x.OtherExpenses ?? 0)), new XElement(t + "K_14", Money((x.Salaries ?? 0) + (x.OtherExpenses ?? 0))), new XElement(t + "K_15", Money(x.FreeAmount ?? 0)),
            Research(t, x), Notes(t, x));

    private static XElement[]? Research(XNamespace t, JpkKpirRow x) =>
        x.ResearchAmount is { } amount ? [new XElement(t + "K_16A", Text(x.ResearchDescription)), new XElement(t + "K_16B", Money(amount))] : null;
    private static XElement? Notes(XNamespace t, JpkKpirRow x) => string.IsNullOrWhiteSpace(x.Notes) ? null : new XElement(t + "K_17", Text(x.Notes));
}

public static class JpkRevenueWriter
{
    public static JpkLedgerBuild Build(JpkRevenueFile file)
    {
        var form = file.Head.Form;
        var check = new JpkLedgerCheck(form);
        foreach (var error in Errors(file.Head)) check.Block(error);
        if (file.Rows.All(x => x.Amounts.Count == 0)) check.Block("W tym okresie ewidencja przychodów nie ma żadnego wpisu. Wzór MF wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć — co zrobić, ustal z urzędem skarbowym.");
        foreach (var x in file.Rows)
        {
            var subject = JpkLedgerCheck.Subject(x.Lp, x.ProofNumber);
            check.Entry(x.Lp, x.EntryId, x.DocumentId, x.ProofNumber, x.KsefNumber, x.CountryCode, x.TaxId, ("uwagi", x.Notes));
            if (x.EntryDate is null) check.Block("Brak daty wpisu.", subject, x.EntryId, x.DocumentId);
            if (x.RevenueDate is null) check.Block("Brak daty uzyskania przychodu.", subject, x.EntryId, x.DocumentId);
            if (x.Amounts.Where(a => !form.Rates.Contains(a.Rate)).Select(a => $"{a.Rate:0.##}%").ToArray() is { Length: > 0 } unknown)
                check.Block($"Wzór {form.SystemCode} nie zna stawki {string.Join(", ", unknown)}.", subject, x.EntryId, x.DocumentId);
        }
        foreach (var asset in file.Assets) JpkAssetWriter.Check(check, asset, lumpSum: true, toJpkSt: false);
        if (check.IsBlocked) return new(null, null, check.Remarks);

        var t = JpkLedgerSchema.Namespace(form);
        var types = JpkLedgerSchema.Types(form);
        var root = Root(file.Head);
        if (form.OnDemandOnly) OldRows(t, root, file);
        else
        {
            // Wpis z kilkoma stawkami to kilka wierszy z tą samą Lp. (odpowiedź MF nr 144).
            var rows = file.Rows.SelectMany(x => LumpSumAmount.Sum(x.Amounts).Select(a => (Row: x, Amount: a))).ToArray();
            foreach (var (x, amount) in rows)
                root.Add(new XElement(t + "EWPWiersz", new XElement(t + "K_1", x.Lp), new XElement(t + "K_2", Date(x.EntryDate!.Value)), new XElement(t + "K_3", Date(x.RevenueDate!.Value)),
                    new XElement(t + "K_4", Text(x.ProofNumber)), string.IsNullOrWhiteSpace(x.KsefNumber) ? null : new XElement(t + "K_5", x.KsefNumber.Trim()),
                    string.IsNullOrWhiteSpace(x.TaxId) ? null : new[] { new XElement(t + "K_6", x.CountryCode), new XElement(t + "K_7", TaxNumber(x.CountryCode, x.TaxId)) },
                    new XElement(t + "K_8", Money(amount.Amount)), new XElement(t + "K_9", Percent(amount.Rate)), string.IsNullOrWhiteSpace(x.Notes) ? null : new XElement(t + "K_10", Text(x.Notes))));
            root.Add(new XElement(t + "EWPCtrl", new XElement(t + "LiczbaWierszy", rows.Length), new XElement(t + "SumaPrzychodow", Money(rows.Sum(x => x.Amount.Amount)))));
        }
        if (form.HasAssetList && file.Assets.Count > 0)
        {
            foreach (var x in file.Assets)
                root.Add(new XElement(t + "Wykaz", new XElement(t + "KW_1", x.Lp), new XElement(t + "KW_2", Date(x.AcquiredOn!.Value)), new XElement(t + "KW_3", Date(x.AcceptedOn!.Value)),
                    new XElement(t + "KW_4", Text(string.IsNullOrWhiteSpace(x.DocumentNumber) ? AssetAcquisitions.Label(x.AcquisitionKind) : x.DocumentNumber)), new XElement(t + "KW_5", Text(x.Name)),
                    new XElement(t + "KW_6", string.IsNullOrWhiteSpace(x.Symbol) ? Placeholder : Text(x.Symbol)), new XElement(t + "KW_7", Money(x.InitialValue)),
                    new XElement(t + "KW_8", Percent(x.BasicRate ?? 0)), new XElement(t + "KW_9", Money(x.UpdatedValue ?? x.InitialValue)),
                    x.End is not { } end ? null : end.Reason == "S" ? new[] { new XElement(t + "KW_10C", Date(end.Date)) }
                        : [new XElement(t + "KW_10A", Date(end.Date)), new XElement(t + "KW_10B", Text(JpkAssetReasons.Label(end.Reason)))]));
            root.Add(new XElement(t + "WykazCtrl", new XElement(t + "LiczbaWierszy", file.Assets.Count), new XElement(t + "SumaWartosci", Money(file.Assets.Sum(x => x.InitialValue)))));
        }
        return Finish(form, root, check.Remarks);
    }

    // Wzory (1)–(3): jeden wiersz na wpis, osobna kolumna każdej stawki. Wzór (1) ma 10% za sumą „Ogółem” i jej nie wlicza.
    private static void OldRows(XNamespace t, XElement root, JpkRevenueFile file)
    {
        var form = file.Head.Form;
        var first = form.Variant == 1;
        var rates = first ? form.Rates[..^1] : form.Rates;
        decimal Total(JpkRevenueRow x) => x.Amounts.Where(a => rates.Contains(a.Rate)).Sum(a => a.Amount);
        foreach (var x in file.Rows)
        {
            var column = 5;
            var row = new XElement(t + "EWPWiersz", first ? new XAttribute("typ", "G") : null, new XElement(t + "K_1", x.Lp), new XElement(t + "K_2", Date(x.EntryDate!.Value)), new XElement(t + "K_3", Date(x.RevenueDate!.Value)),
                new XElement(t + "K_4", Text(x.ProofNumber)));
            foreach (var rate in rates) row.Add(new XElement(t + $"K_{column++}", Money(x.Amounts.Where(a => a.Rate == rate).Sum(a => a.Amount))));
            row.Add(new XElement(t + $"K_{column++}", Money(Total(x))));
            if (first) row.Add(new XElement(t + $"K_{column}", Money(x.Amounts.Where(a => a.Rate == form.Rates[^1]).Sum(a => a.Amount))));
            // Kolumna uwag we wzorze (1) jest datą (zapłata należności przy rozliczeniu kwartalnym) — tekstu nie przyjmuje.
            else if (!string.IsNullOrWhiteSpace(x.Notes)) row.Add(new XElement(t + $"K_{column}", Text(x.Notes)));
            root.Add(row);
        }
        root.Add(new XElement(t + "EWPCtrl", new XElement(t + "LiczbaWierszy", file.Rows.Count), new XElement(t + "SumaPrzychodow", Money(file.Rows.Sum(Total)))));
    }
}

public static class JpkAssetReasons
{
    public static string Label(string? x) => x switch { "S" => "Sprzedaż", "X" => "Niedobór", "K" => "Kradzież", "D" => "Darowizna", "N" => "Wkład niepieniężny", "I" => "Inna", _ => x ?? "" };
}

public static class JpkAssetWriter
{
    public static JpkLedgerBuild Build(JpkAssetFile file)
    {
        var form = file.Head.Form;
        var check = new JpkLedgerCheck(form);
        foreach (var error in Errors(file.Head)) check.Block(error);
        foreach (var x in file.Rows) Check(check, x, file.LumpSum, toJpkSt: true);
        if (check.IsBlocked) return new(null, null, check.Remarks);

        var t = JpkLedgerSchema.Namespace(form);
        var root = Root(file.Head);
        root.Element(t + "Podmiot1")!.Add(new XElement(t + "ZnacznikST", file.LumpSum ? 1 : 2));
        root.Add(new XElement(t + (file.LumpSum ? "EWP" : "PKPIR"), file.Rows.Select(x => file.LumpSum ? ListRow(t, x) : RegisterRow(t, x))));
        return Finish(form, root, check.Remarks);
    }

    internal static void Check(JpkLedgerCheck check, JpkAssetRow x, bool lumpSum, bool toJpkSt)
    {
        var subject = $"{x.InventoryNumber} {x.Name}".Trim();
        void Block(string text) => check.Block(text, subject, assetId: x.AssetId);
        void Remind(string text) => check.Remind(text, subject, assetId: x.AssetId);
        if (x.AcquiredOn is null) Block(x.IsIntangible ? "Brak daty nabycia wartości niematerialnej." : "Brak daty nabycia.");
        if (x.AcceptedOn is null) Block("Brak daty przyjęcia do używania.");
        if (string.IsNullOrWhiteSpace(x.AcquisitionKind) && (toJpkSt || string.IsNullOrWhiteSpace(x.DocumentNumber))) Block("Brak rodzaju dokumentu nabycia.");
        if (string.IsNullOrWhiteSpace(x.Name)) Block("Brak nazwy.");
        if (x.BasicRate is null) Block("Brak stawki amortyzacyjnej — uzupełnij zasady odpisów albo symbol KŚT.");
        if (x.BasicRate is < 0 or > 100 || x.CorrectedRate is < 0 or > 100) Block("Stawka amortyzacyjna po korekcie jest większa niż 100% — wzór MF jej nie przyjmie.");
        if (HasForbiddenCharacter(x.Name, x.AcceptanceNumber, x.Symbol, x.DocumentNumber, x.End?.DocumentNumber)) Block("Karta zawiera znak niedozwolony w pliku XML — popraw tekst.");
        if (!x.IsIntangible && string.IsNullOrWhiteSpace(x.Symbol)) Remind("Brak symbolu KŚT.");
        if (IsCut(x.Name)) Remind($"Nazwa dłuższa niż {MaxText} znaków — w pliku będzie skrócona.");
        if (!toJpkSt) return;
        if (string.IsNullOrWhiteSpace(x.AcceptanceNumber))
        {
            // Numer dokumentu przyjęcia można pominąć tylko przy środkach wpisanych przed 2026 r. (Dz.U. 2025 poz. 1311 § 5, poz. 1294 § 10).
            if (x.AcceptedOn is { Year: >= 2026 }) Block("Brak numeru dokumentu przyjęcia do używania — pole wymagane dla składników wpisanych od 2026 r.");
            else Remind("Brak numeru dokumentu przyjęcia do używania (składnik sprzed 2026 r. — można pominąć).");
        }
        if (x.End is not { } end) return;
        if (string.IsNullOrWhiteSpace(end.DocumentNumber)) Block("Brak numeru dokumentu wykreślenia z ewidencji — uzupełnij zdarzenie.");
        foreach (var number in end.KsefNumbers.Where(k => !IsKsefNumber(k))) Block($"Numer KSeF faktury sprzedaży „{number}” ma złą postać.");
    }

    private static XElement? Amount(XNamespace t, string name, decimal? value) => value is { } x ? new XElement(t + name, Money(x)) : null;
    private static XElement? Optional(XNamespace t, string name, string? value) => string.IsNullOrWhiteSpace(value) ? null : new XElement(t + name, Text(value));

    private static object?[] Start(XNamespace t, string prefix, JpkAssetRow x) =>
    [
        new XElement(t + $"{prefix}_1", x.Lp), new XElement(t + $"{prefix}_{(x.IsIntangible ? 3 : 2)}", Date(x.AcquiredOn!.Value)), new XElement(t + $"{prefix}_4", Date(x.AcceptedOn!.Value)),
        Optional(t, $"{prefix}_5", x.AcceptanceNumber), new XElement(t + $"{prefix}_6", x.AcquisitionKind), new XElement(t + $"{prefix}_7", Text(x.Name)), Optional(t, $"{prefix}_8", x.Symbol)
    ];

    private static object?[] End(XNamespace t, string prefix, int field, JpkAssetRow x) => x.End is not { } end ? [] :
    [
        new XElement(t + $"{prefix}_{field}", Date(end.Date)), new XElement(t + $"{prefix}_{field + 1}", end.Reason), new XElement(t + $"{prefix}_{field + 2}", Text(end.DocumentNumber)),
        end.KsefNumbers.Count == 0 ? null : new XElement(t + "KSeF", end.KsefNumbers.Select(k => new XElement(t + $"{prefix}_{field + 3}", k.Trim())))
    ];

    private static XElement ListRow(XNamespace t, JpkAssetRow x) => new(t + "Wiersz", Start(t, "F", x), new XElement(t + "F_9", Percent(x.BasicRate!.Value)),
        new XElement(t + "F_10", Money(x.InitialValue)), Amount(t, "F_11", x.UpdatedValue), End(t, "F", 12, x), new XElement(t + "F_16", x.Reclassified ? 1 : 2));

    private static XElement RegisterRow(XNamespace t, JpkAssetRow x) => new(t + "Wiersz", Start(t, "G", x), new XElement(t + "G_9", x.Method), new XElement(t + "G_10", Percent(x.BasicRate!.Value)),
        x.CorrectedRate is { } corrected ? new XElement(t + "G_11", Percent(corrected)) : null, new XElement(t + "G_12", Money(x.InitialValue)), Amount(t, "G_13", x.UpdatedValue),
        new XElement(t + "G_14", Money(x.YearWriteOffs)), new XElement(t + "G_15", Money(x.WriteOffs)), Amount(t, "G_16", x.UpdatedWriteOffs), Amount(t, "G_17", x.ValueChange),
        End(t, "G", 18, x), new XElement(t + "G_22", x.Reclassified ? 1 : 2));
}

// ADR-088 §6: karty środków → wiersze pliku. Wartości wyłącznie z AssetCard i zapisanych odpisów.
public static class JpkAssetRows
{
    public static (JpkAssetRow[] Rows, JpkLedgerRemark[] Remarks) Build(IEnumerable<AssetDetails> assets, DateOnly from, DateOnly to, TaxRuleBook book, Func<int, string?> ksefOf)
    {
        var remarks = new List<JpkLedgerRemark>();
        var rows = new List<JpkAssetRow>();
        var last = TablePeriods.Of(to);
        var yearStart = to.Year * 100 + 1;
        var lp = 0;
        foreach (var asset in AssetOrder.Sort(assets.Where(x => x.Data.IsDepreciated && !((x.Data.EnteredOn ?? x.Data.AcceptedOn) > to))))
        {
            var data = asset.Data;
            var events = AssetCard.Active(asset.Events);
            var end = AssetCard.End(events);
            if (end?.Date is { } ended && ended.Year < from.Year) continue;
            if (end?.Date > to) end = null;
            var subject = $"{data.InventoryNumber} {data.Name}".Trim();
            void Add(string kind, string text) => remarks.Add(new(kind, text, subject, AssetId: asset.Id));

            foreach (var text in asset.Plan.Blocking) Add(JpkLedgerRemarkKinds.Blocking, text);
            var waiting = asset.Plan.Rows.Where(x => !x.Booked && x.Period <= last && x.Kind != AssetWriteOffKinds.Residual).Select(x => x.Period).Distinct().ToArray();
            if (waiting.Length > 0) Add(JpkLedgerRemarkKinds.Blocking, $"Niezatwierdzone odpisy do końca okresu: {waiting.Length} (pierwszy: {ClosedPeriodAreas.Month(waiting[0])}) — zatwierdź „Odpisy miesiąca”.");
            if (asset.Plan.Difference != 0) Add(JpkLedgerRemarkKinds.Reminder, $"Zatwierdzone odpisy różnią się od wyliczonych o {AssetCard.Zl(asset.Plan.Difference)} — sprawdź, czy potrzebna jest korekta.");

            // Część niezamortyzowana przy wykreśleniu jest kosztem, ale nie odpisem.
            var booked = asset.WriteOffs.Where(x => x.Period <= last && x.Kind != AssetWriteOffKinds.Residual).ToArray();
            var year = booked.Where(x => x.Period >= yearStart && x.Kind != AssetWriteOffKinds.Opening).Sum(x => x.Amount);
            var opening = booked.Where(x => x.Kind == AssetWriteOffKinds.Opening).OrderBy(x => x.Period).ToArray();
            foreach (var x in opening.Where(x => x.Period >= yearStart))
            {
                // Suma początkowa jest odpisem tego roku tylko wtedy, gdy nie obejmuje lat wcześniejszych.
                if (data.EntryPeriod >= yearStart || opening.Any(o => o.Period == yearStart - 89)) year += x.Amount;
                else Add(JpkLedgerRemarkKinds.Blocking, $"Dotychczasowe odpisy do {ClosedPeriodAreas.Month(x.Period)} obejmują też wcześniejsze lata — na karcie wpisz osobno sumę do grudnia {to.Year - 1} r.");
            }

            var value = AssetCard.Value(data, events, last);
            var changed = value != data.InitialValue;
            var total = booked.Sum(x => x.Amount);
            var (method, basic, corrected) = Rate(data, AssetCard.TermsAt(data, last), book, value, text => Add(JpkLedgerRemarkKinds.Reminder, text));
            rows.Add(new(asset.Id, ++lp, data.InventoryNumber, data.Status == AssetStatuses.Intangible, data.AcquiredOn, data.AcceptedOn, data.AcceptanceNumber, data.AcquisitionKind,
                data.DocumentNumber, data.Name, data.Symbol, method, basic, corrected, data.InitialValue, changed ? value : null, year, total,
                booked.Any(x => x.Kind == AssetWriteOffKinds.Correction) ? total : null, changed ? value - data.InitialValue : null,
                end is null ? null : new(end.Date!.Value, AssetEventKinds.JpkReason(end.Kind) ?? "I", end.DocumentNumber,
                    end.DocumentId is { } id && ksefOf(id) is { Length: > 0 } number ? [number] : []), data.Reclassified));
        }
        return ([.. rows], [.. remarks]);
    }

    // Metoda i stawki według oznaczeń wzoru. Stawka indywidualna to liniowa ze stawką po korekcie; jednorazowa tylko wtedy, gdy obejmuje całość.
    private static (string Method, decimal? Basic, decimal? Corrected) Rate(AssetData data, AssetTerms? terms, TaxRuleBook book, decimal value, Action<string> remind)
    {
        static decimal? Round(decimal? x) => x is { } v ? decimal.Round(v, 2, MidpointRounding.AwayFromZero) : null;
        if (terms is null) return ("I", null, null);
        if (terms.Method == DepreciationMethods.None) return ("X", 0, null);
        if (terms.Method == DepreciationMethods.OneOff && (terms.OneOffAmount is null || terms.OneOffAmount >= value)) return ("J", 0, null);
        var method = terms.Method switch { DepreciationMethods.Declining => "D", DepreciationMethods.OneOff => "I", _ => "L" };
        var yearly = Round(terms.YearlyRate);
        if (terms.Method != DepreciationMethods.Individual) return (method, Round(terms.Rate), yearly == Round(terms.Rate) ? null : yearly);
        var rates = data.Status == AssetStatuses.FixedAsset && data.EntryPeriod is { } entry
            ? FixedAssetClasses.Rates(book.For(AssetRules.Form, entry), data.Symbol).Select(x => x.Rate).Distinct().ToArray() : [];
        if (rates.Length == 1) return (method, Round(rates[0]), yearly == Round(rates[0]) ? null : yearly);
        if (rates.Length > 1) remind("Wykaz ma dla tego symbolu kilka stawek — w pliku jako podstawowa jest stawka indywidualna.");
        return (method, yearly, null);
    }
}

// ADR-088 §8: różnice korekty od ostatniego złożonego pliku. Wiersze porównujemy bez Lp.; zmieniony — ta sama data i dowód (albo środek), inna treść.
public static class JpkLedgerCompare
{
    private static readonly string[] RowNames = ["PKPIRWiersz", "EWPWiersz", "Wiersz", "Wykaz"];
    private static readonly string[] SummaryNames = ["PKPIRInfo", "PKPIRSpis"];
    private static readonly string[] Numbers = ["K_1", "F_1", "G_1", "KW_1"];

    private static string Content(XElement row) =>
        string.Join("|", row.Descendants().Where(x => !x.HasElements && !Numbers.Contains(x.Name.LocalName)).Select(x => $"{x.Name.LocalName}={Collapse(x.Value)}"));

    private static string Key(XElement row)
    {
        string? Value(string name) => MfXml.Text(row, name);
        return row.Name.LocalName switch
        {
            "PKPIRWiersz" => $"{Value("K_2")}, {Value("K_3A") ?? Value("K_3")}",
            "EWPWiersz" => $"{Value("K_3")}, {Value("K_4")}{(Value("K_9") is { } rate && row.Elements().Any(x => x.Name.LocalName == "K_8") && Value("K_11") is null ? $", {rate}%" : "")}",
            "Wiersz" => Value("F_7") ?? Value("G_7") ?? "",
            _ => Value("KW_5") ?? ""
        };
    }

    public static JpkLedgerChange[] Changes(XDocument before, XDocument after)
    {
        static List<XElement> Rows(XDocument x) => [.. x.Root!.Descendants().Where(e => RowNames.Contains(e.Name.LocalName))];
        var left = Rows(before).GroupBy(Content).ToDictionary(x => x.Key, x => new Queue<XElement>(x));
        var added = new List<XElement>();
        foreach (var row in Rows(after))
            if (left.TryGetValue(Content(row), out var same) && same.Count > 0) same.Dequeue();
            else added.Add(row);
        var removed = left.Values.SelectMany(x => x).ToList();
        var changes = new List<JpkLedgerChange>();
        foreach (var row in added)
        {
            var key = Key(row);
            var old = removed.FirstOrDefault(x => Key(x) == key);
            if (old is not null) removed.Remove(old);
            changes.Add(new(old is null ? "dodany" : "zmieniony", key));
        }
        changes.AddRange(removed.Select(x => new JpkLedgerChange("usunięty", Key(x))));
        static string Head(XDocument x) => string.Join("\n", x.Root!.Elements().Where(e => SummaryNames.Contains(e.Name.LocalName)).Select(Content)
            .Append(string.Join("|", x.Root.Descendants().Where(e => e.Name.LocalName is "DataOd" or "DataDo" or "KodUrzedu" or "Kasowy_PIT" or "ZnacznikST" or "NIP" or "PelnaNazwa"
                or "ImiePierwsze" or "Nazwisko" or "DataUrodzenia").Select(e => $"{e.Name.LocalName}={Collapse(e.Value)}"))));
        if (Head(before) != Head(after)) changes.Add(new("zmieniony", "dane firmy, okres albo podsumowanie roku"));
        return [.. changes];
    }

    // Odcisk treści pliku bez chwili wytworzenia: podgląd i wytworzenie muszą dotyczyć tych samych danych.
    public static string Fingerprint(XDocument document)
    {
        var copy = new XDocument(document);
        copy.Descendants().Where(x => x.Name.LocalName == "DataWytworzeniaJPK").Remove();
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JpkPackageBuilder.Serialize(copy)));
    }
}
