using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-088: pliki JPK_PKPIR, JPK_EWP i JPK_ST — zgodność z oficjalnymi schematami MF, obliczenie dochodu roku i sprawdzenia. Dane fikcyjne.
public sealed class JpkLedgerTests
{
    private const string Ksef = "1111111111-20260115-0123456789AB-CD";
    private static readonly DateTimeOffset Now = new(2027, 2, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly JpkV7Subject Person = new("1111111111", true, "Firma Testowa Jan Testowy", "Jan Adam", "Testowy", new(1980, 5, 1), "jpk@example.pl", "123456789");
    private static readonly JpkV7Subject Partnership = new("1111111111", false, "Testowi s.c.", null, null, null, null, null);
    private static readonly JpkCompanyAddress Address = new("PL", "MAŁOPOLSKIE", "Kraków", "Kraków", "Prosta", "1", "2", "Kraków", "30-001", "Kraków");

    // Wzory sprzed 2026 r. buduje kod programu, późniejsze — definicja (ADR-089).
    private static JpkLedgerHead Head(string kind, int year) =>
        new(JpkLedgerForms.For(kind, year)!, 1, new(year, 1, 1), new(year, 12, 31), "1210", Now, Person, Address);

    private static JpkLedgerBuild New(string kind, Func<JpkFileData, JpkFileData> rows, byte purpose = 1, JpkV7Subject? subject = null, bool cash = false, bool accept = true, bool lumpSum = false,
        DateOnly? from = null, DateTimeOffset? at = null) =>
        JpkDefinitionBook.Program(kind, 202612)!.File.Build(rows(JpkLedgerData.Create(
            JpkLedgerData.Common(subject ?? Person, purpose, from ?? new(2026, 1, 1), new(2026, 12, 31), at ?? Now, "1210", null, purpose == 0, lumpSum, cash, accept, "VATowiec", Address))));

    private static JpkFileData With(JpkFileData data, JpkKpirRow[] rows) => data.With(JpkLedgerData.Year(KpirYearIncome.Calculate(rows, 100, 50, 0)))
        .With("spisy", JpkLedgerData.Inventories([(new(2026, 6, 30), 75.5m)])).With("ksiega", JpkLedgerData.Kpir(rows));

    private static JpkLedgerBuild NewKpir(params JpkKpirRow[] rows) => New(JpkLedgerKinds.Kpir, x => With(x, rows));
    private static JpkLedgerBuild NewRevenue(params JpkRevenueRow[] rows) => New(JpkLedgerKinds.Revenue, x => x.With("przychody", JpkLedgerData.Revenue(rows)));
    private static JpkLedgerBuild NewAssets(bool lumpSum, params JpkAssetRow[] rows) => New(JpkLedgerKinds.Assets, x => x.With("srodki", JpkLedgerData.Assets(rows)), lumpSum: lumpSum);

    private static JpkKpirRow Row(int lp, decimal? sales = null, decimal? goods = null, decimal? other = null) => new(lp, 100 + lp, lp, new(2026, 1, 15), $"FV {lp}/2026", null, "PL", "1111111111",
        "Kontrahent Sp. z o.o.", "ul. Długa 1, 00-001 Warszawa", "Towary", sales, null, goods, null, null, other, null, null, null, null);

    private static JpkKpirFile Kpir(JpkLedgerHead head, params JpkKpirRow[] rows) =>
        new(head, KpirYearIncome.Calculate(rows, 100, 50, 0), [(new(2026, 6, 30), 75.5m)], rows, true);

    private static string[] Blocking(JpkLedgerBuild build) => [.. build.Remarks.Where(x => x.IsBlocking).Select(x => x.Text)];
    // Wartości elementu we wszystkich wierszach, rozdzielone kreską.
    private static string Values(JpkLedgerBuild build, string name) => string.Join("|", build.Document!.Descendants().Where(x => x.Name.LocalName == name).Select(x => x.Value));

    // Objaśnienia do wzoru księgi pkt 22, przykład liczbowy (Dz.U. 2025 poz. 1299).
    [Fact]
    public void YearIncome_MatchesExampleFromRegulation()
    {
        JpkKpirRow[] rows = [Row(1, 455_600.75m), Row(2, goods: 289_288.56m) with { IncidentalCosts = 10_320.40m }, Row(3, other: 78_328.09m)];
        var x = KpirYearIncome.Calculate(rows, 58_678.28m, 46_524.32m, 4_826m);
        Assert.Equal((455_600.75m, 385_265.01m, 70_335.74m), (x.Revenue, x.Costs, x.Income));
    }

    [Theory]
    [InlineData(2026, 3)]
    [InlineData(2025, 2)]
    [InlineData(2019, 2)]
    public void Kpir_MatchesSchemaOfYear(int year, int variant)
    {
        var old = year < 2026;
        JpkKpirRow[] rows =
        [
            Row(1, 1000) with { KsefNumber = Ksef, Notes = "uwaga" },
            Row(2, goods: 200, other: 30.5m) with { Salaries = 10, FreeAmount = 1, ResearchAmount = 5, ResearchDescription = "badania" },
            Row(3, 20) with { TaxId = null, Name = null, Address = null, CountryCode = null }
        ];
        var build = old ? JpkKpirWriter.Build(Kpir(Head(JpkLedgerKinds.Kpir, year), rows)) : NewKpir(rows);
        Assert.Empty(Blocking(build));
        Assert.Equal($"JPK_PKPIR ({variant})", build.Document!.Descendants().First(x => x.Name.LocalName == "KodFormularza").Attribute("kodSystemowy")!.Value);
        Assert.Equal("brak", Values(build, old ? "K_4" : "K_5A").Split('|')[2]);
        Assert.Equal("3", Values(build, "LiczbaWierszy"));
        Assert.Equal("1020.00", Values(build, "SumaPrzychodow"));
        // Koszty: 100 + 200 − 50 + (10 + 30,50) = 290,50.
        Assert.Equal(("290.50", "729.50"), (Values(build, "P_3"), Values(build, "P_4")));
        Assert.Equal(old ? "" : Ksef, Values(build, "K_3B"));
        Assert.Equal(old ? "0.00|40.50|0.00" : "40.50", Values(build, "K_14"));
        Assert.Equal(old ? "" : "1980-05-01", Values(build, "DataUrodzenia"));
        // Tabela deklaracji odczytuje nagłówek własnego pliku.
        var info = JpkDeclarationReader.Read(build.Content!).Info!;
        Assert.Equal((JpkLedgerKinds.Kpir, $"{variant}", new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)), (info.FormCode, info.FormVariant, info.From!.Value, info.To!.Value));
    }

    [Fact]
    public void Kpir_PartnershipOnDemandAndCashMethod()
    {
        var build = New(JpkLedgerKinds.Kpir, x => With(x, [Row(7, 1)]), purpose: 0, subject: Partnership, cash: true);
        Assert.Empty(Blocking(build));
        Assert.Equal(("0", "1", "7", "Testowi s.c."), (Values(build, "CelZlozenia"), Values(build, "Kasowy_PIT"), Values(build, "K_1"), Values(build, "PelnaNazwa")));
    }

    // Kraj: EL w numerze, GR w kodzie kraju; numer spoza UE bez dopisanego przez księgę kodu kraju (odpowiedzi MF nr 152 i 153).
    [Theory]
    [InlineData("PL", "PL 111-111-11-11", "1111111111")]
    [InlineData("DE", "DE123456789", "DE123456789")]
    [InlineData("GR", "EL123456789", "EL123456789")]
    [InlineData("US", "US12-3456789", "12-3456789")]
    [InlineData("US", "12-3456789", "12-3456789")]
    public void Counterparty_CountryAndNumber(string country, string number, string expected)
    {
        var build = NewKpir(Row(1, 1) with { CountryCode = country, TaxId = number });
        Assert.Empty(Blocking(build));
        Assert.Equal((country, expected), (Values(build, "K_4A"), Values(build, "K_4B")));
    }

    [Fact]
    public void Kpir_MissingDataBlocksAndNamesTheEntry()
    {
        JpkKpirRow[] rows = [Row(1, 1) with { CountryCode = null }, Row(2, 1) with { Address = " " }, Row(3, 1) with { Description = null, ProofNumber = null },
            Row(4, 1) with { KsefNumber = "123" }, Row(5, 1) with { TaxId = null, CountryCode = null, Name = null, Address = null }, Row(6, 1) with { Description = new string('x', 300) }];
        var build = New(JpkLedgerKinds.Kpir, x => With(x, rows), accept: false);
        Assert.Null(build.Content);
        var text = string.Join("\n", Blocking(build));
        foreach (var part in new[] { "Brak kraju", "Brak adresu kontrahenta", "Brak opisu", "Brak numeru dowodu", "nie przyjmuje wartości „123”", "Wpisy bez kontrahenta: 1" }) Assert.Contains(part, text);
        Assert.Equal((2, 102), (build.Remarks.Single(x => x.Text.StartsWith("Brak adresu")).EntryId, build.Remarks.Single(x => x.Text.StartsWith("Brak adresu")).DocumentId));
        var cut = Assert.Single(build.Remarks, x => !x.IsBlocking);
        Assert.Contains("Opis zdarzenia", cut.Text);
        Assert.Equal("Lp. 6, FV 6/2026", cut.Subject);

        var empty = NewKpir();
        Assert.Contains("nie ma żadnego wpisu", Blocking(empty)[0]);
        Assert.Contains("jednym roku", string.Join(" ", Blocking(New(JpkLedgerKinds.Kpir, x => With(x, [Row(1, 1)]), from: new(2025, 12, 1)))));
    }

    private static JpkRevenueRow Revenue(int lp, params LumpSumAmount[] amounts) => new(lp, 200 + lp, lp, new(2026, 2, 5), new(2026, 2, 3), $"R {lp}", null, null, null, amounts, null);

    private static JpkAssetRow Asset(int lp = 1) => new(lp, lp, $"ST/{lp}", false, new(2022, 3, 1), new(2022, 3, 2), "OT 1", "F", "FV 9", "Tokarka", "411", "L", 14, null, 10_000, null, 1_400, 5_000, null, null, null, false);

    [Fact]
    public void Revenue_SeveralRatesRepeatTheSameNumber()
    {
        var build = NewRevenue(Revenue(1, new(8.5m, 100), new(3, 20.55m)) with { KsefNumber = Ksef, CountryCode = "PL", TaxId = "1111111111", Notes = "x" }, Revenue(2, new LumpSumAmount(12.5m, -10)));
        Assert.Empty(Blocking(build));
        Assert.Equal("1|1|2", Values(build, "K_1"));
        Assert.Equal("8.5|3|12.5", Values(build, "K_9"));
        Assert.Equal(("3", "110.55"), (Values(build, "LiczbaWierszy"), Values(build, "SumaPrzychodow")));
        Assert.Contains("nie przyjmuje wartości „2”. Dozwolone: 17, 15", Assert.Single(Blocking(NewRevenue(Revenue(1, new LumpSumAmount(2, 1))))));
    }

    [Fact]
    public void Revenue_OldFormsHaveColumnPerRate()
    {
        JpkRevenueRow[] rows = [Revenue(1, new(17, 100), new(3, 20)) with { Notes = "uwaga" }, Revenue(2, new LumpSumAmount(10, 7))];
        var y2022 = JpkRevenueWriter.Build(new(Head(JpkLedgerKinds.Revenue, 2022), rows, [Asset(), Asset(2) with { End = new(new(2022, 5, 1), "S", "FV 1", []) },
            Asset(3) with { End = new(new(2022, 6, 1), "K", "P 1", []), IsIntangible = true, Symbol = null, UpdatedValue = 12_000 }]));
        Assert.Empty(Blocking(y2022));
        Assert.Equal(("100.00|0.00", "20.00|0.00", "120.00|7.00", "uwaga"), (Values(y2022, "K_5"), Values(y2022, "K_13"), Values(y2022, "K_14"), Values(y2022, "K_15")));
        Assert.Equal(("30000.00", "10000.00|10000.00|12000.00", "2022-05-01", "Kradzież"), (Values(y2022, "SumaWartosci"), Values(y2022, "KW_9"), Values(y2022, "KW_10C"), Values(y2022, "KW_10B")));

        var y2021 = JpkRevenueWriter.Build(new(Head(JpkLedgerKinds.Revenue, 2021), rows, []));
        Assert.Empty(Blocking(y2021));
        Assert.Equal(("0.00|7.00", "20.00|0.00", "120.00|7.00"), (Values(y2021, "K_8"), Values(y2021, "K_11"), Values(y2021, "K_12")));

        // Wzór (1): 10% stoi za sumą i do niej nie wchodzi.
        var y2020 = JpkRevenueWriter.Build(new(Head(JpkLedgerKinds.Revenue, 2020), rows, []));
        Assert.Empty(Blocking(y2020));
        Assert.Equal(("100.00|0.00", "120.00|0.00", "0.00|7.00", "120.00"), (Values(y2020, "K_6"), Values(y2020, "K_10"), Values(y2020, "K_11"), Values(y2020, "SumaPrzychodow")));
        Assert.Contains("województwa", Assert.Single(Blocking(JpkRevenueWriter.Build(new(Head(JpkLedgerKinds.Revenue, 2021) with { Address = Address with { District = null } }, rows, [])))));
    }

    [Fact]
    public void Assets_RegisterListAndEmptyFile()
    {
        JpkAssetRow[] rows = [Asset() with { CorrectedRate = 28, UpdatedValue = 12_000, ValueChange = 2_000, UpdatedWriteOffs = 5_000, Reclassified = true },
            Asset(2) with { IsIntangible = true, Symbol = null, AcceptanceNumber = null, End = new(new(2026, 5, 1), "S", "FV 7", [Ksef, Ksef]) }, Asset(3) with { Method = "X", BasicRate = 0 }];
        var register = NewAssets(false, rows);
        Assert.Empty(Blocking(register));
        Assert.Equal(("2", "14|14|0", "28", "12000.00", "1|2|2"), (Values(register, "ZnacznikST"), Values(register, "G_10"), Values(register, "G_11"), Values(register, "G_13"), Values(register, "G_22")));
        Assert.Equal(("2022-03-01", Ksef + "|" + Ksef), (Values(register, "G_3"), Values(register, "G_21")));
        Assert.Contains(register.Remarks, x => x.Text.StartsWith("Brak numeru dokumentu przyjęcia"));

        var list = NewAssets(true, rows);
        Assert.Empty(Blocking(list));
        Assert.Equal(("1", "12000.00", "S"), (Values(list, "ZnacznikST"), Values(list, "F_11"), Values(list, "F_13")));
        foreach (var lumpSum in new[] { true, false }) Assert.Empty(Blocking(NewAssets(lumpSum)));

        var bad = string.Join("\n", Blocking(NewAssets(false, Asset() with { AcquiredOn = null, AcquisitionKind = null, End = new(new(2026, 5, 1), "I", null, []) },
            Asset(2) with { AcceptedOn = new(2026, 2, 1), AcceptanceNumber = null })));
        foreach (var part in new[] { "daty nabycia", "rodzaju dokumentu", "dokumentu wykreślenia", "od 2026 r." }) Assert.Contains(part, bad);
    }

    private static AssetDetails Card(int id, AssetData data, AssetWriteOffItem[]? written = null, params AssetEventItem[] events)
    {
        var context = new AssetContext(TaxRuleBook.BuiltIn, _ => IncomeTaxForms.Linear, (_, _) => 0);
        var booked = (written ?? []).Select(x => new DepreciationBooked(x.Period, x.Kind, x.Amount, x.Cost)).ToArray();
        return new(id, data, AssetCard.Plan(data, AssetCard.Active(events), booked, context), [], [], events, written ?? [], false, "", "");
    }

    private static AssetData Machine(DateOnly day, params AssetTerms[] terms) => new("1", "Tokarka", Symbol: "411", AcquiredOn: day, AcceptedOn: day, EnteredOn: day, AcquisitionKind: "F",
        DocumentNumber: "F 1", AcceptanceNumber: "OT 1", Items: [new("Cena", 12_000)], Terms: terms);

    private static AssetWriteOffItem Written(int period, decimal amount, string kind = AssetWriteOffKinds.Regular) => new(0, period, kind, amount, amount, null, null, null);

    private static (JpkAssetRow[] Rows, string[] Blocking) Rows(params AssetDetails[] assets)
    {
        var (rows, remarks) = JpkAssetRows.Build(assets, new(2026, 1, 1), new(2026, 12, 31), TaxRuleBook.BuiltIn, id => id == 5 ? Ksef : null);
        return (rows, [.. remarks.Where(x => x.IsBlocking).Select(x => x.Text)]);
    }

    [Fact]
    public void AssetRows_SelectAssetsAndSplitWriteOffs()
    {
        var linear = new AssetTerms(202501, DepreciationMethods.Linear, 10);
        var months = Enumerable.Range(1, 12).Select(m => Written(202600 + m, 100)).ToArray();
        var sale = new AssetEventItem(1, new(AssetEventKinds.Sale, new(2025, 6, 1), DocumentNumber: "S 1"), null, null, "", default);
        var (rows, blocking) = Rows(
            Card(1, Machine(new(2025, 1, 10), linear), [Written(202512, 1_100, AssetWriteOffKinds.Opening), .. months]),
            Card(2, Machine(new(2027, 1, 10), linear)),                                                     // przyjęty po okresie
            Card(3, Machine(new(2025, 1, 10), linear), [], sale),                                           // wykreślony w 2025 r.
            Card(4, new("W", "Krzesło", AssetStatuses.Equipment, EnteredOn: new(2026, 1, 1))));              // wyposażenie
        Assert.Empty(blocking);
        var x = Assert.Single(rows);
        Assert.Equal((1, 1, 1_200m, 2_300m, "L", 10m, (decimal?)null), (x.AssetId, x.Lp, x.YearWriteOffs, x.WriteOffs, x.Method, x.BasicRate, x.CorrectedRate));

        // Suma początkowa z środka roku obejmująca lata wcześniejsze i niezatwierdzone odpisy wstrzymują plik.
        var mixed = Rows(Card(1, Machine(new(2025, 1, 10), linear), [Written(202606, 1_700, AssetWriteOffKinds.Opening)])).Blocking;
        Assert.Contains(mixed, t => t.Contains("wcześniejsze lata"));
        Assert.Contains(mixed, t => t.Contains("Niezatwierdzone odpisy do końca okresu: 6"));
    }

    [Fact]
    public void AssetRows_MethodsRatesAndSale()
    {
        var day = new DateOnly(2026, 12, 10);
        JpkAssetRow One(AssetTerms terms, params AssetEventItem[] events) => Assert.Single(Rows(Card(1, Machine(day, terms), [], events)).Rows);
        AssetTerms terms = new(202612, DepreciationMethods.Linear, 10, 2);
        Assert.Equal(("L", 10m, 20m), (One(terms).Method, One(terms).BasicRate, One(terms).CorrectedRate));
        Assert.Equal("D", One(terms with { Method = DepreciationMethods.Declining }).Method);
        Assert.Equal(("X", 0m), (One(new(202612, DepreciationMethods.None)).Method, One(new(202612, DepreciationMethods.None)).BasicRate));
        Assert.Equal(("J", 0m), (One(new(202612, DepreciationMethods.OneOff)).Method, One(new(202612, DepreciationMethods.OneOff)).BasicRate));
        var individual = One(new(202612, DepreciationMethods.Individual, Months: 24));
        Assert.Equal(("L", 50m), (individual.Method, individual.CorrectedRate ?? individual.BasicRate));
        var sold = One(terms, new AssetEventItem(1, new(AssetEventKinds.Sale, new(2026, 12, 20), DocumentId: 5, DocumentNumber: "FV 5"), null, null, "", default)).End!;
        Assert.Equal((new DateOnly(2026, 12, 20), "S", "FV 5", Ksef), (sold.Date, sold.Reason, sold.DocumentNumber, sold.KsefNumbers.Single()));
    }

    [Fact]
    public void Compare_ListsChangedRowsAndFingerprintIgnoresTime()
    {
        XDocument Make(DateTimeOffset at, params JpkKpirRow[] rows) => New(JpkLedgerKinds.Kpir, x => With(x, rows), at: at).Document!;
        var definition = JpkDefinitionBook.Program(JpkLedgerKinds.Kpir, 202612)!.Definition;
        var before = Make(Now, Row(1, 1), Row(2, 2), Row(3, 3));
        var same = Make(Now.AddDays(1), Row(1, 1), Row(2, 2), Row(3, 3));
        Assert.Empty(JpkFileCompare.Changes(definition, before, same));
        Assert.Equal(JpkFileCompare.Fingerprint(before), JpkFileCompare.Fingerprint(same));
        // Wstawiony wpis przesuwa Lp. następnych — to nie jest ich zmiana.
        var after = Make(Now, Row(1, 1), Row(9, 2) with { Lp = 2 }, Row(2, 5) with { Lp = 3 });
        Assert.NotEqual(JpkFileCompare.Fingerprint(before), JpkFileCompare.Fingerprint(after));
        Assert.Equal(["dodany 2026-01-15, FV 9/2026", "usunięty 2026-01-15, FV 3/2026", "zmieniony 2026-01-15, FV 2/2026", "zmieniony dane firmy, okres albo podsumowanie roku"],
            JpkFileCompare.Changes(definition, before, after).Select(x => $"{x.Change} {x.Text}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Forms_FollowPeriod()
    {
        Assert.Null(JpkLedgerForms.For(JpkLedgerKinds.Assets, 2025));
        Assert.Null(JpkLedgerForms.For(JpkLedgerKinds.Revenue, 2026));
        Assert.Equal([1, 2, 3, 3], new[] { 2020, 2021, 2022, 2025 }.Select(x => JpkLedgerForms.For(JpkLedgerKinds.Revenue, x)!.Variant));
        Assert.Equal(["JPK_EWP (2)", "JPK_EWP (1)"], JpkLedgerForms.All.Where(x => !x.AuthData).Select(x => x.SystemCode));
        Assert.Null(JpkDefinitionBook.Program(JpkLedgerKinds.Assets, 202512));
        Assert.Equal(["JPK_PKPIR (3)", "JPK_EWP (4)", "JPK_ST (1)"], JpkLedgerKinds.All.Select(x => JpkDefinitionBook.Program(x, 202601)!.Definition.SystemCode));
        Assert.False(JpkDefinitionBook.Program(JpkLedgerKinds.Assets, 202601)!.Definition.AuthData);
    }
}
