using System.Text;
using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-075 §13: wzór JPK_V7 według miesiąca pliku — (2) za okresy 01.2022–01.2026, (3) od lutego 2026. I kwartał 2026, pliki miesięczne
// i kwartalne oraz korekty starszych plików; każdy plik sprawdza oficjalny schemat swojego miesiąca. Dane fikcyjne.
public sealed class JpkV7SecondVersionTests
{
    private const string Ksef = "1234563218-20260110-ABCDEF123456-01";
    // Pliki powstają dziś, także za dawne miesiące: o wzorze decyduje okres.
    private static readonly DateTimeOffset Created = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
    private static readonly JpkV7Subject Company = new("1234563218", false, "Firma Testowa sp. z o.o.", null, null, null, "biuro@example.com", null);
    private static readonly JpkV7Subject Person = new("1234563218", true, null, "Jan", "Testowy", new DateOnly(1980, 5, 1), "jan@example.com", null);

    private static JpkV7Entry Entry(int id, string register, int period, Dictionary<string, decimal> amounts, string? ksef = null, string[]? markers = null)
    {
        var day = new DateOnly(period / 100, period % 100, 10);
        return new(id, id, register, period, VatEntryEventKind.Regular, day, day, day.AddDays(2), "PL", "6666666666", null, "Kontrahent", $"FV {id}", null, ksef, null, markers ?? [], amounts, null, null);
    }

    private static JpkV7Entry Sale(int id, int period, decimal net, string? ksef = null, params string[] markers) =>
        Entry(id, VatRegisterKind.Sale, period, new() { ["K_19"] = net, ["K_20"] = net * 0.23m }, ksef, markers);

    private static JpkV7Entry Purchase(int id, int period, decimal net, string? ksef = null) =>
        Entry(id, VatRegisterKind.Purchase, period, new() { ["K_42"] = net, ["K_43"] = net * 0.23m }, ksef);

    private static JpkV7File File(string form, int period, IReadOnlyCollection<JpkV7Entry> entries, bool declaration, bool records = true, byte purpose = 1,
        JpkV7DeclarationInput? input = null, JpkV7Subject? subject = null)
    {
        JpkV7RowsResult Side(string register) => JpkV7Rows.Build(entries.Where(x => x.Register == register && x.Period == period), mergeParts: false);
        var (sales, purchases) = (Side(VatRegisterKind.Sale), Side(VatRegisterKind.Purchase));
        Assert.Equal([], sales.Errors.Concat(purchases.Errors));
        var all = JpkV7Rows.ForDeclaration(entries);
        var calculated = JpkV7DeclarationCalculator.Calculate(all.Where(x => x.Register == VatRegisterKind.Sale), all.Where(x => x.Register == VatRegisterKind.Purchase), input ?? new());
        Assert.Equal([], calculated.Errors);
        return new(form, purpose, "1210", period / 100, period % 100, Created, "VATowiec 1.0", subject ?? Company, declaration ? calculated.Declaration : null,
            records ? sales.Rows : null, records ? purchases.Rows : null);
    }

    private static XDocument Valid(JpkV7File file)
    {
        var build = JpkV7Writer.Build(file);
        Assert.True(build.Errors.Count == 0, string.Join(Environment.NewLine, build.Errors));
        var xml = XDocument.Parse(Encoding.UTF8.GetString(build.Content!));
        Assert.Equal([], JpkV7Schema.Validate(xml, file.Form, file.Year * 100 + file.Month));
        return xml;
    }

    private static string? Value(XDocument xml, string name) => xml.Descendants().FirstOrDefault(x => x.Name.LocalName == name)?.Value;
    private static string System(XDocument xml, string name = "KodFormularza") => xml.Descendants().First(x => x.Name.LocalName == name).Attribute("kodSystemowy")!.Value;

    [Theory]
    [InlineData(202112, null)]
    [InlineData(202201, 2)]
    [InlineData(202512, 2)]
    [InlineData(202601, 2)]
    [InlineData(202602, 3)]
    [InlineData(202603, 3)]
    [InlineData(202712, 3)]
    public void Definition_FollowsTheMonthOfTheFile(int period, int? variant)
    {
        foreach (var form in new[] { JpkV7Forms.Monthly, JpkV7Forms.Quarterly })
        {
            var definition = JpkDefinitionBook.BuiltIn.For(form, period)?.Definition;
            Assert.Equal(variant is null ? null : $"{form} ({variant})", definition?.SystemCode);
            if (definition is not null) Assert.Equal(JpkV7Schema.Namespace(form, period), definition.Namespace);
            // W każdym miesiącu obowiązuje najwyżej jedna definicja programu.
            Assert.Equal(variant is null ? 0 : 1, JpkDefinitionDefaults.All.Count(x => x.Definition.Kind == form && x.Definition.Covers(period)));
        }
    }

    // Różnice definicji są dokładnie różnicami schematów MF: nic nie znika po cichu i nic nie jest dopisane na zapas.
    [Theory]
    [InlineData(JpkV7Forms.Monthly)]
    [InlineData(JpkV7Forms.Quarterly)]
    public void Definitions_DifferExactlyLikeOfficialSchemas(string form)
    {
        JpkReadyDefinition Of(int period) => JpkDefinitionBook.Program(form, period)!.File;
        var (old, current) = (Of(202601), Of(202602));
        Assert.Equal((202201, 202601, 202602), (old.Definition.FromPeriod, old.Definition.ToPeriod, current.Definition.FromPeriod));
        static string[] Only(IEnumerable<string> a, IEnumerable<string> b) => [.. a.Except(b).Order(StringComparer.Ordinal)];
        string[] Paths(JpkReadyDefinition x) => [.. x.Definition.Fields.Select(f => f.Path)];
        const string sale = "Ewidencja/SprzedazWiersz/", purchase = "Ewidencja/ZakupWiersz/", positions = "Deklaracja/PozycjeSzczegolowe/";
        string[] ksef = ["NrKSeF", "OFF", "BFK", "DI"];
        string[] added = [.. ksef.Select(x => sale + x).Concat(ksef.Select(x => purchase + x)).Append(sale + "K_360").Append(positions + "P_360").Order(StringComparer.Ordinal)];
        Assert.Equal(added, Only(Paths(current), Paths(old)));
        Assert.Equal([positions + "P_57"], Only(Paths(old), Paths(current)));
        string[] Schema(JpkReadyDefinition x) => [.. x.Schema.Info.Fields.Select(f => f.Path)];
        Assert.Equal(added, Only(Schema(current), Schema(old)));
        Assert.Equal([positions + "P_57"], Only(Schema(old), Schema(current)));
    }

    // Rozliczenie miesięczne: styczeń (2), luty i marzec (3); wszystkie pola kwot i oznaczenia, jakie ma wzór danego miesiąca.
    [Theory]
    [InlineData(202601, "2", "VAT-7 (22)")]
    [InlineData(202602, "3", "VAT-7 (23)")]
    [InlineData(202603, "3", "VAT-7 (23)")]
    public void Monthly_FirstQuarterOf2026_UsesSchemaOfItsMonth(int period, string variant, string declaration)
    {
        var ksef = JpkV7Fields.HasKsefMarkers(period);
        string[] saleFields = [.. JpkV7Fields.SaleAmounts.Where(x => JpkV7Fields.MissingField(x, period) is null)];
        JpkV7Entry[] entries =
        [
            Entry(1, VatRegisterKind.Sale, period, saleFields.ToDictionary(x => x, _ => 100m), ksef ? Ksef : null, [.. JpkV7Fields.Gtu, .. JpkV7Fields.SaleProcedures, "RO"]),
            Entry(2, VatRegisterKind.Purchase, period, JpkV7Fields.PurchaseAmounts.ToDictionary(x => x, x => x == JpkV7Fields.DebtorReduction ? -200m : 200m), ksef ? Ksef : null, ["MK", JpkV7Fields.Import])
        ];
        var xml = Valid(File(JpkV7Forms.Monthly, period, entries, declaration: true, subject: Person));
        Assert.Equal(($"JPK_V7M ({variant})", declaration, variant), (System(xml), System(xml, "KodFormularzaDekl"), Value(xml, "WariantFormularza")));
        Assert.Equal(("2026", (period % 100).ToString(global::System.Globalization.CultureInfo.InvariantCulture)), (Value(xml, "Rok"), Value(xml, "Miesiac")));
        foreach (var field in saleFields.Concat(JpkV7Fields.PurchaseAmounts)) Assert.NotNull(Value(xml, field));
        Assert.Equal((ksef ? Ksef : null, ksef ? "100.00" : null, ksef ? "100" : null), (Value(xml, "NrKSeF"), Value(xml, "K_360"), Value(xml, "P_360")));
        var types = ksef ? JpkV7Schema.TypesNamespace : JpkV7Schema.TypesNamespace2;
        Assert.Equal(types, xml.Descendants().First(x => x.Name.LocalName == "DataUrodzenia").Name.NamespaceName);
    }

    // Rozliczenie kwartalne: styczeń (2) i luty (3) to same ewidencje, marzec (3) ma deklarację za cały kwartał — także ze sprzedażą stycznia.
    [Fact]
    public void Quarterly_FirstQuarterOf2026_JanuaryInOldSchema_DeclarationFromThreeMonths()
    {
        JpkV7Entry[] quarter =
        [
            Sale(1, 202601, 1000m), Purchase(2, 202601, 100m), Sale(3, 202602, 2000m, Ksef), Purchase(4, 202602, 200m, Ksef), Sale(5, 202603, 3000m, Ksef), Purchase(6, 202603, 300m, Ksef)
        ];
        JpkV7Entry[] Until(int period) => [.. quarter.Where(x => x.Period <= period)];
        foreach (var (period, variant) in new[] { (202601, "2"), (202602, "3") })
        {
            var month = Valid(File(JpkV7Forms.Quarterly, period, Until(period), declaration: false));
            Assert.Equal(($"JPK_V7K ({variant})", (string?)null, "1"), (System(month), Value(month, "Deklaracja"), Value(month, "LiczbaWierszySprzedazy")));
        }
        var march = Valid(File(JpkV7Forms.Quarterly, 202603, quarter, declaration: true));
        Assert.Equal(("JPK_V7K (3)", "VAT-7K (17)", "1"), (System(march), System(march, "KodFormularzaDekl"), Value(march, "Kwartal")));
        Assert.Equal(("6000", "1380", "138", "1242"), (Value(march, "P_19"), Value(march, "P_38"), Value(march, "P_48"), Value(march, "P_51")));
        Assert.Equal(("1", "690.00"), (Value(march, "LiczbaWierszySprzedazy"), Value(march, "PodatekNalezny"))); // ewidencja tylko marca
        foreach (var period in new[] { 202601, 202602 })
            Assert.Contains(JpkV7Writer.Check(File(JpkV7Forms.Quarterly, period, Until(period), declaration: true)), x => x.Contains("trzeci miesiąc", StringComparison.Ordinal));
    }

    // Korekta złożona dziś za dawny miesiąc powstaje według wzoru tego miesiąca.
    [Theory]
    [InlineData(JpkV7Forms.Monthly, 202201, "VAT-7 (22)")]
    [InlineData(JpkV7Forms.Monthly, 202405, "VAT-7 (22)")]
    [InlineData(JpkV7Forms.Monthly, 202601, "VAT-7 (22)")]
    [InlineData(JpkV7Forms.Monthly, 202602, "VAT-7 (23)")]
    [InlineData(JpkV7Forms.Quarterly, 202203, "VAT-7K (16)")]
    [InlineData(JpkV7Forms.Quarterly, 202512, "VAT-7K (16)")]
    [InlineData(JpkV7Forms.Quarterly, 202603, "VAT-7K (17)")]
    public void Corrections_OfOlderFiles_KeepSchemaOfTheirPeriod(string form, int period, string declaration)
    {
        var ksef = JpkV7Fields.HasKsefMarkers(period) ? Ksef : null;
        JpkV7Entry[] entries = [Sale(1, period, 1000m, ksef), Purchase(2, period, 400m, ksef)];
        var records = Valid(File(form, period, entries, declaration: false, purpose: 2));
        Assert.Equal(("2", (string?)null), (Value(records, "CelZlozenia"), Value(records, "Deklaracja")));
        var only = Valid(File(form, period, entries, declaration: true, records: false, purpose: 2, input: new(Justification: "Korekta kwot.")));
        Assert.Equal((declaration, "138", "Korekta kwot.", (string?)null), (System(only, "KodFormularzaDekl"), Value(only, "P_51"), Value(only, "P_ORDZU"), Value(only, "Ewidencja")));
        // Program odczyta własny plik i rozpozna, że nic się w nim nie zmieniło.
        var again = Valid(File(form, period, entries, declaration: false, purpose: 2));
        Assert.Equal(JpkV7Compare.Records(records), JpkV7Compare.Records(again));
        var info = JpkDeclarationReader.Read(Encoding.UTF8.GetBytes(records.ToString())).Info!;
        Assert.Equal((form, (int?)period, (byte?)2), (info.FormCode, info.Period, info.Purpose));
    }

    [Fact]
    public void BeforeJanuary2022_FileIsNotMade()
    {
        var file = File(JpkV7Forms.Monthly, 202112, [Sale(1, 202112, 100m)], declaration: true);
        Assert.Contains("od stycznia 2022", Assert.Single(JpkV7Writer.Check(file)), StringComparison.Ordinal);
        Assert.Null(JpkV7Writer.Build(file).Content);
    }

    // Termin 60 dni (P_57) był tylko we wzorze (2); w (3) wybór wstrzymuje plik, zamiast zniknąć.
    [Fact]
    public void RefundIn60Days_OnlyUntilJanuary2026()
    {
        var input = new JpkV7DeclarationInput(Refund: 100, RefundTerm: "P_57");
        var january = Valid(File(JpkV7Forms.Monthly, 202601, [Purchase(1, 202601, 1000m)], declaration: true, input: input));
        Assert.Equal(("1", "100"), (Value(january, "P_57"), Value(january, "P_54")));
        Assert.Equal("P_57", JpkV7Compare.Input(january)!.RefundTerm);
        var february = File(JpkV7Forms.Monthly, 202602, [Purchase(1, 202602, 1000m, Ksef)], declaration: true, input: input);
        Assert.Contains("P_57", Assert.Single(JpkV7Writer.Check(february)), StringComparison.Ordinal);
        Assert.Null(JpkV7Writer.Build(february).Content);
        Assert.Contains("P_57", JpkVatDeclarationFields.RefundTermsFor(202601));
        Assert.Equal(["P_540", "P_55", "P_56", "P_560", "P_58"], JpkVatDeclarationFields.RefundTermsFor(202602));
    }

    [Fact]
    public void DepositTax_IsNeverDroppedFromJanuary()
    {
        var entry = Entry(1, VatRegisterKind.Sale, 202601, new() { ["K_360"] = 5m });
        var errors = JpkV7Writer.Check(File(JpkV7Forms.Monthly, 202601, [entry], declaration: true));
        Assert.Contains(errors, x => x.StartsWith("Wiersz 1 (sprzedaż) — Pola K_360", StringComparison.Ordinal));
        Assert.Contains(errors, x => x.StartsWith("Pola P_360", StringComparison.Ordinal));
        Assert.Null(JpkV7Writer.Build(File(JpkV7Forms.Monthly, 202601, [entry], declaration: false)).Content);
    }

    [Fact]
    public void KsefMarker_IsRequiredFromFebruary2026Only()
    {
        Assert.Empty(JpkV7Rows.Build([Sale(1, 202601, 10m)], false).Errors);
        Assert.Contains("brak numeru KSeF", Assert.Single(JpkV7Rows.Build([Sale(1, 202602, 10m)], false).Errors), StringComparison.Ordinal);
        // Numer KSeF dokumentu ze stycznia nie ma we wzorze (2) swojego pola i nie psuje pliku.
        Assert.Null(Value(Valid(File(JpkV7Forms.Monthly, 202601, [Sale(1, 202601, 10m, Ksef)], declaration: false)), "NrKSeF"));
    }

    [Fact]
    public void CounterpartyName_HasLimitOfItsSchema()
    {
        JpkV7File Named(int period, int length) => File(JpkV7Forms.Monthly, period, [Sale(1, period, 10m, Ksef) with { Name = new string('A', length) }], declaration: false);
        Valid(Named(202601, 256));
        Valid(Named(202602, 512));
        Assert.Contains("256", Assert.Single(JpkV7Writer.Check(Named(202601, 257))), StringComparison.Ordinal);
        Assert.Contains("512", Assert.Single(JpkV7Writer.Check(Named(202602, 513))), StringComparison.Ordinal);
    }
}
