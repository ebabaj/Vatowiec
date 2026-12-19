using System.Text;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.JpkDefinitionSamples;

namespace Vatowiec.Tests;

// ADR-089: definicje plików JPK — formuły, odczyt schematu, walidator i pliki identyczne z dawnymi generatorami. Dane fikcyjne.
public sealed class JpkDefinitionTests
{
    private static string Golden(string name)
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "Vatowiec.slnx"))) return Path.Combine(at.FullName, "tests", "Vatowiec.Tests", "Golden", "Jpk", name + ".xml");
        throw new DirectoryNotFoundException();
    }

    private static string Remarks(JpkLedgerBuild build) => string.Join(Environment.NewLine, build.Remarks.Where(x => x.IsBlocking).Select(x => $"{x.Subject}: {x.Text}"));

    [Fact]
    public void BuiltInDefinitions_HaveNoProblems() => Assert.All(JpkDefinitionDefaults.All, x =>
        Assert.Equal([], JpkDefinitionValidator.Validate(x.Definition, x.Schema.Info.Fields).Select(p => $"{x.Definition.SystemCode} {p.Path}: {p.Text}")));

    // Pliki wzorcowe powstały z generatorów sprzed definicji (ADR-075, ADR-088) — definicje programu dają te same bajty.
    [Fact]
    public void Definitions_GiveTheSameBytesAsFormerGenerators()
    {
        var count = 0;
        foreach (var (name, definition, data) in FromDefinitions())
        {
            var build = definition.Build(data);
            Assert.True(build.Content is not null, name + ": " + Remarks(build));
            Assert.True(File.ReadAllBytes(Golden(name)).AsSpan().SequenceEqual(build.Content), name);
            count++;
        }
        Assert.Equal(14, count);
    }

    // --- Formuły ---

    private sealed class Data(Dictionary<string, object?> values) : IJpkFormulaValues
    {
        public object? Value(string name) => values.GetValueOrDefault(name);
        public IEnumerable<IJpkFormulaValues> Rows(string source) => [];
        public string? Translate(string dictionary, string value) => dictionary == "kraje" && value == "GR" ? "EL" : null;
    }

    [Theory]
    [InlineData("ZŁĄCZ(firma.imie; \" \"; firma.nazwisko)", "Jan Testowy")]
    [InlineData("ROK(okres.od) * 100 + MIESIĄC(okres.od)", 202603)]
    [InlineData("TEKST(plik.cel)", "1")]
    [InlineData("TEKST(okres.od)", "2026-03-05")]
    [InlineData("JEŻELI(CZY.PUSTE(firma.telefon); \"brak\"; firma.telefon)", "brak")]
    [InlineData("SŁOWNIK(\"kraje\"; firma.kraj)", "EL")]
    [InlineData("LEWY(firma.nazwisko; 4)", "Test")]
    [InlineData("PIERWSZA(firma.telefon; firma.email)", "a@example.pl")]
    [InlineData("ZAOKR(plik.cel / 3; 2)", 0.33)]
    public void Formula_GivesValue(string text, object expected)
    {
        var data = new Data(new(StringComparer.Ordinal) { ["firma.imie"] = "Jan", ["firma.nazwisko"] = "Testowy", ["okres.od"] = new DateOnly(2026, 3, 5), ["plik.cel"] = 1m, ["firma.kraj"] = "GR", ["firma.email"] = "a@example.pl" });
        var value = JpkFormula.Parse(text, new JpkNameScope(["kraje"])).Evaluate(data);
        Assert.Equal(expected is string ? expected : Convert.ToDecimal(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("firma.nieznane")]
    [InlineData("SUMA(ksiega)")]
    [InlineData("SŁOWNIK(\"inny\"; firma.kraj)")]
    [InlineData("firma.nazwa + 1")]
    [InlineData("1 +")]
    [InlineData("SELECT * FROM x")]
    public void Formula_RejectsErrors(string text) => Assert.ThrowsAny<TaxFormulaException>(() => JpkFormula.Parse(text, new JpkNameScope()));

    // --- Schemat wczytany przez administratora ---

    private static readonly Dictionary<string, byte[]> NoFiles = [];

    [Fact]
    public void Schema_NewVersionShowsOnlyDifferences()
    {
        var schema = JpkSchema.Load(JpkSchemaFixture.Ledger(), NoFiles);
        Assert.Equal(("JPK_PKPIR (4)", "4"), (schema.Info.SystemCode, schema.Info.Variant));
        var old = JpkDefinitionBook.Program(JpkLedgerKinds.Kpir, 202601)!.File;
        var changes = JpkSchema.Compare(old.Schema.Info.Fields, schema.Info.Fields);
        Assert.Equal([("PKPIRWiersz/K_17", JpkSchemaChange.Changed), ("PKPIRWiersz/K_18", JpkSchemaChange.Added)], changes.Select(x => (x.Path, x.Kind)));
        // Przeniesione ustawienia wymagają tylko nowego pola; formuła z polem własnym je uzupełnia.
        var definition = old.Definition with { Namespace = schema.Info.Namespace };
        Assert.Equal("PKPIRWiersz/K_18", Assert.Single(JpkDefinitionValidator.Validate(definition, schema.Info.Fields)).Path);
        var filled = definition with { Fields = [.. definition.Fields, new("PKPIRWiersz/K_18", "wpis.pole.premia", JpkMissing.Block, "Uzupełnij premię.")] };
        Assert.Contains("premia", Assert.Single(JpkDefinitionValidator.Validate(filled, schema.Info.Fields)).Text);
        Assert.Empty(JpkDefinitionValidator.Validate(filled, schema.Info.Fields, [JpkSchemaFixture.Bonus]));
    }

    [Fact]
    public void Schema_OwnFieldFillsNewElementOrBlocksTheFile()
    {
        var schema = JpkSchema.Load(JpkSchemaFixture.Ledger(), NoFiles);
        var old = JpkDefinitionBook.Program(JpkLedgerKinds.Kpir, 202601)!.File;
        var file = new JpkReadyDefinition(old.Definition with
        {
            SystemCode = schema.Info.SystemCode,
            Variant = schema.Info.Variant,
            Namespace = schema.Info.Namespace,
            Fields = [.. old.Definition.Fields, new("PKPIRWiersz/K_18", "wpis.pole.premia", JpkMissing.Block, "Uzupełnij premię.")]
        }, schema);
        var rows = Kpir(2);
        JpkLedgerBuild Build(decimal? second) => file.Build(JpkLedgerData.Create(Head(Person, accept: true), JpkLedgerData.Year(KpirYearIncome.Calculate(rows, 0, 0, 0))).With("spisy", [])
            .With("ksiega", JpkLedgerData.Kpir(rows, id => new Dictionary<string, object?> { ["wpis.pole.premia"] = id == 1 ? 12.5m : second })), [JpkSchemaFixture.Bonus]);
        var ready = Build(0);
        Assert.True(ready.Content is not null, Remarks(ready));
        Assert.Equal(["12.50", "0.00"], ready.Document!.Descendants().Where(x => x.Name.LocalName == "K_18").Select(x => x.Value));
        // Brak wartości nie staje się zerem: plik nie powstaje, a uwaga wskazuje wpis.
        var missing = Build(null);
        Assert.Null(missing.Content);
        var remark = Assert.Single(missing.Remarks, x => x.IsBlocking);
        Assert.Equal(("Uzupełnij premię.", (int?)2), (remark.Text, remark.EntryId));
    }

    [Fact]
    public void Schema_WhollyNewFileNeedsReferencedTypes()
    {
        var error = Assert.Throws<JpkSchemaException>(() => JpkSchema.Load(JpkSchemaFixture.Fleet(), NoFiles));
        Assert.Contains("TypyFloty.xsd — http://jpk.example.pl/schematy/TypyFloty.xsd", error.Message);
        var schema = JpkSchema.Load(JpkSchemaFixture.Fleet(), new Dictionary<string, byte[]> { [JpkSchemaFixture.TypesName] = JpkSchemaFixture.Types() });
        Assert.Equal("B benzyna, E energia elektryczna", string.Join(", ", schema.Info.Fields.Single(x => x.Path == "Pojazd/Paliwo").Values!.Select(x => $"{x.Value} {x.Description}")));
        Assert.Equal(["JPK_FLOTA", "1-0"], [schema.Info.SystemCode.Split(' ')[0], schema.Info.SchemaVersion]);
    }

    [Theory]
    [InlineData("<!DOCTYPE x [<!ENTITY a SYSTEM \"file:///c:/windows/win.ini\">]><x>&a;</x>", "nie jest poprawnym XML")]
    [InlineData("<a/>", "nie jest plik schematu XSD")]
    [InlineData("<xsd:schema xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"/>", "przestrzeni nazw")]
    [InlineData("<xsd:schema xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"x\"><xsd:element name=\"Inny\" type=\"xsd:string\"/></xsd:schema>", "elementu JPK")]
    [InlineData("<xsd:schema xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"x\"><xsd:element name=\"JPK\" type=\"brak\"/></xsd:schema>", "niepoprawny")]
    public void Schema_RejectsForeignFiles(string content, string expected) =>
        Assert.Contains(expected, Assert.Throws<JpkSchemaException>(() => JpkSchema.Load(Encoding.UTF8.GetBytes(content), NoFiles)).Message);

    // --- Wybór definicji ---

    [Fact]
    public void Book_OwnDefinitionHasPriorityFromItsMonthAndLaterOneWins()
    {
        var ready = JpkDefinitionBook.Program(JpkLedgerKinds.Kpir, 202601)!.File;
        JpkBookEntry Own(int id, int from, string kind = JpkLedgerKinds.Kpir) => new(ready with { Definition = ready.Definition with { FromPeriod = from, Name = $"Własna {id}", SystemCode = kind + " (4)" } }, id);
        var book = new JpkDefinitionBook([Own(1, 202701), Own(2, 202801), Own(3, 202701, "JPK_FLOTA")], []);
        Assert.Equal([null, 1, 1, 2], new[] { 202612, 202701, 202712, 203001 }.Select(x => book.For(JpkLedgerKinds.Kpir, x)!.Id));
        Assert.Null(book.For("JPK_FLOTA", 202612));
        Assert.Equal([JpkLedgerKinds.Kpir, JpkLedgerKinds.Revenue, JpkLedgerKinds.Assets, "JPK_FLOTA"], book.Choices().Select(x => x.Kind));
        Assert.Equal([2026, 2026, 2029, 2026], book.Choices().Select(x => x.YearlyFrom));
    }

    [Fact]
    public void OwnField_ChecksDefinitionAndValue()
    {
        Assert.Null(JpkSchemaFixture.Fuel.Problem());
        Assert.NotNull((JpkSchemaFixture.Fuel with { Name = "Paliwo auta" }).Problem());
        Assert.NotNull((JpkSchemaFixture.Fuel with { Options = [] }).Problem());
        Assert.NotNull((JpkSchemaFixture.Bonus with { Options = ["a"] }).Problem());
        Assert.Null(JpkSchemaFixture.Fuel.Problem(new OwnValue("paliwo", Text: "prąd")));
        Assert.NotNull(JpkSchemaFixture.Fuel.Problem(new OwnValue("paliwo", Text: "węgiel")));
        Assert.NotNull(JpkSchemaFixture.Bonus.Problem(new OwnValue("premia", Text: "12")));
    }
}
