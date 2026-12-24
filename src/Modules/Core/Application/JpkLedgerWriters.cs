using System.Globalization;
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

// Sprawdzenia wspólne wpisów księgi i ewidencji przychodów we wzorach sprzed 2026 r. (nowsze wzory opisuje JpkDefinitionDefaults).
internal sealed class JpkLedgerCheck
{
    public List<JpkLedgerRemark> Remarks { get; } = [];

    public void Block(string text, string? subject = null, int? entryId = null, int? documentId = null, int? assetId = null) =>
        Remarks.Add(new(JpkLedgerRemarkKinds.Blocking, text, subject, entryId, documentId, assetId));
    public void Remind(string text, string? subject = null, int? entryId = null, int? documentId = null, int? assetId = null) =>
        Remarks.Add(new(JpkLedgerRemarkKinds.Reminder, text, subject, entryId, documentId, assetId));

    // Numer dowodu i znaki niedozwolone w XML. Numeru KSeF i numeru podatkowego kontrahenta te wzory nie mają.
    public void Entry(int lp, int entryId, int? documentId, string? proof, params (string Label, string? Text)[] texts)
    {
        var subject = JpkLedgerXml.Subject(lp, proof);
        if (string.IsNullOrWhiteSpace(proof)) Block("Brak numeru dowodu.", subject, entryId, documentId);
        if (HasForbiddenCharacter([proof, .. texts.Select(x => x.Text)])) Block("Wpis zawiera znak niedozwolony w pliku XML — popraw tekst.", subject, entryId, documentId);
        foreach (var (label, text) in texts.Prepend(("numer dowodu", proof)).Where(x => IsCut(x.Item2)))
            Remind($"Dłuższy niż {MaxText} znaków: {label} — w pliku będzie skrócony.", subject, entryId, documentId);
    }

    public bool IsBlocked => Remarks.Any(x => x.IsBlocking);
}

// JPK_PKPIR (2): okresy do 2025 r., tylko na żądanie.
public static class JpkKpirWriter
{
    public static JpkLedgerBuild Build(JpkKpirFile file)
    {
        var form = file.Head.Form;
        var check = new JpkLedgerCheck();
        foreach (var error in Errors(file.Head)) check.Block(error);
        if (file.Rows.Count == 0) check.Block("W tym okresie księga nie ma żadnego wpisu. Wzór MF wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć — co zrobić, ustal z urzędem skarbowym.");
        foreach (var x in file.Rows)
        {
            var subject = JpkLedgerXml.Subject(x.Lp, x.ProofNumber);
            check.Entry(x.Lp, x.EntryId, x.DocumentId, x.ProofNumber, ("nazwa kontrahenta", x.Name), ("adres kontrahenta", x.Address),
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
        var type = new XAttribute("typ", "G");
        foreach (var (date, value) in file.Inventories.OrderBy(x => x.Date))
            root.Add(new XElement(t + "PKPIRSpis", type, new XElement(t + "P_5A", Date(date)), new XElement(t + "P_5B", Money(value))));
        foreach (var x in file.Rows) root.Add(Row(t, type, x));
        root.Add(new XElement(t + "PKPIRCtrl", new XElement(t + "LiczbaWierszy", file.Rows.Count), new XElement(t + "SumaPrzychodow", Money(file.Rows.Sum(x => x.Revenue)))));
        return Finish(form, root, check.Remarks);
    }

    private static string Filled(string? text) => string.IsNullOrWhiteSpace(text) ? Placeholder : Text(text);

    // Wzór (2) wymaga wszystkich kwot — puste kolumny księgi to 0,00; numeru KSeF i kraju kontrahenta nie zna.
    private static XElement Row(XNamespace t, XAttribute type, JpkKpirRow x) =>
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

// JPK_EWP (1)–(3): okresy do 2025 r., tylko na żądanie.
public static class JpkRevenueWriter
{
    public static JpkLedgerBuild Build(JpkRevenueFile file)
    {
        var form = file.Head.Form;
        var check = new JpkLedgerCheck();
        foreach (var error in Errors(file.Head)) check.Block(error);
        if (file.Rows.All(x => x.Amounts.Count == 0)) check.Block("W tym okresie ewidencja przychodów nie ma żadnego wpisu. Wzór MF wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć — co zrobić, ustal z urzędem skarbowym.");
        foreach (var x in file.Rows)
        {
            var subject = JpkLedgerXml.Subject(x.Lp, x.ProofNumber);
            check.Entry(x.Lp, x.EntryId, x.DocumentId, x.ProofNumber, ("uwagi", x.Notes));
            if (x.EntryDate is null) check.Block("Brak daty wpisu.", subject, x.EntryId, x.DocumentId);
            if (x.RevenueDate is null) check.Block("Brak daty uzyskania przychodu.", subject, x.EntryId, x.DocumentId);
            if (x.Amounts.Where(a => !form.Rates.Contains(a.Rate)).Select(a => string.Create(CultureInfo.GetCultureInfo("pl-PL"), $"{a.Rate:0.##}%")).ToArray() is { Length: > 0 } unknown)
                check.Block($"Wzór {form.SystemCode} nie zna stawki {string.Join(", ", unknown)}.", subject, x.EntryId, x.DocumentId);
        }
        foreach (var asset in file.Assets) Check(check, asset);
        if (check.IsBlocked) return new(null, null, check.Remarks);

        var t = JpkLedgerSchema.Namespace(form);
        var root = Root(file.Head);
        AddRows(t, root, file);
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

    // Wykaz środków we wzorze (3).
    private static void Check(JpkLedgerCheck check, JpkAssetRow x)
    {
        var subject = $"{x.InventoryNumber} {x.Name}".Trim();
        void Block(string text) => check.Block(text, subject, assetId: x.AssetId);
        if (x.AcquiredOn is null) Block(x.IsIntangible ? "Brak daty nabycia wartości niematerialnej." : "Brak daty nabycia.");
        if (x.AcceptedOn is null) Block("Brak daty przyjęcia do używania.");
        if (string.IsNullOrWhiteSpace(x.AcquisitionKind) && string.IsNullOrWhiteSpace(x.DocumentNumber)) Block("Brak rodzaju dokumentu nabycia.");
        if (string.IsNullOrWhiteSpace(x.Name)) Block("Brak nazwy.");
        if (x.BasicRate is null) Block("Brak stawki amortyzacyjnej — uzupełnij zasady odpisów albo symbol KŚT.");
        if (x.BasicRate is < 0 or > 100) Block("Stawka amortyzacyjna jest większa niż 100% — wzór MF jej nie przyjmie.");
        if (HasForbiddenCharacter(x.Name, x.Symbol, x.DocumentNumber)) Block("Karta zawiera znak niedozwolony w pliku XML — popraw tekst.");
        if (!x.IsIntangible && string.IsNullOrWhiteSpace(x.Symbol)) check.Remind("Brak symbolu KŚT.", subject, assetId: x.AssetId);
        if (IsCut(x.Name)) check.Remind($"Nazwa dłuższa niż {MaxText} znaków — w pliku będzie skrócona.", subject, assetId: x.AssetId);
    }

    // Jeden wiersz na wpis, osobna kolumna każdej stawki. Wzór (1) ma 10% za sumą „Ogółem” i jej nie wlicza.
    private static void AddRows(XNamespace t, XElement root, JpkRevenueFile file)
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

// ADR-088 §6: karty środków → wiersze pliku. Wartości wyłącznie z AssetCard i zapisanych odpisów. Uwagi do odpisów wstrzymują tylko plik, który
// podaje ich kwoty (usesWriteOffs); w innym pliku z definicji administratora zostają przypomnieniem (ADR-089).
public static class JpkAssetRows
{
    public static (JpkAssetRow[] Rows, JpkLedgerRemark[] Remarks) Build(IEnumerable<AssetDetails> assets, DateOnly from, DateOnly to, TaxRuleBook book, Func<int, string?> ksefOf,
        bool usesWriteOffs = true)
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

            var planned = usesWriteOffs ? JpkLedgerRemarkKinds.Blocking : JpkLedgerRemarkKinds.Reminder;
            foreach (var text in asset.Plan.Blocking) Add(planned, text);
            var waiting = asset.Plan.Rows.Where(x => !x.Booked && x.Period <= last && x.Kind != AssetWriteOffKinds.Residual).Select(x => x.Period).Distinct().ToArray();
            if (waiting.Length > 0) Add(planned, $"Niezatwierdzone odpisy do końca okresu: {waiting.Length} (pierwszy: {ClosedPeriodAreas.Month(waiting[0])}) — zatwierdź „Odpisy miesiąca”.");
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
