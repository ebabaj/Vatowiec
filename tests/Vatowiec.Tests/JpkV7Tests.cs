using System.Text;
using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Xunit;

namespace Vatowiec.Tests;

// ADR-075: plik JPK_V7M(3) / JPK_V7K(3) — budowa, oficjalny XSD, wzory deklaracji, wiersze pliku. Dane fikcyjne.
public sealed class JpkV7Tests
{
    private const string Ksef = "1234563218-20260310-ABCDEF123456-01";
    private static readonly DateTimeOffset Created = new(2026, 4, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly JpkV7Subject Company = new("1234563218", false, "Firma Testowa sp. z o.o.", null, null, null, "biuro@example.com", "+48601000000");

    private static JpkV7Row Row(string register, int lp, Dictionary<string, decimal> amounts, string[]? markers = null, string ksef = Ksef,
        DateOnly? issued = null, DateOnly? second = null, DateOnly? due = null, DateOnly? paid = null, string? country = null, string number = "5260250995") =>
        new(register, lp, country, number, "Kontrahent", $"FV {lp}/03/2026", issued ?? new DateOnly(2026, 3, 10), second, ksef,
            new HashSet<string>(markers ?? [], StringComparer.Ordinal), amounts, due, paid, [lp]);

    private static JpkV7Row Sale(int lp, decimal net, decimal vat, params string[] markers) =>
        Row(VatRegisterKind.Sale, lp, new() { ["K_19"] = net, ["K_20"] = vat }, markers);

    private static JpkV7Row Purchase(int lp, decimal net, decimal vat) =>
        Row(VatRegisterKind.Purchase, lp, new() { ["K_42"] = net, ["K_43"] = vat }, second: new DateOnly(2026, 3, 12));

    private static JpkV7File File(string form, int month, JpkV7Declaration? declaration, IReadOnlyList<JpkV7Row>? sales, IReadOnlyList<JpkV7Row>? purchases,
        byte purpose = 1, JpkV7Subject? subject = null) =>
        new(form, purpose, "1210", 2026, month, Created, "VATowiec 1.0", subject ?? Company, declaration, sales, purchases);

    private static XDocument Valid(JpkV7File file)
    {
        var build = JpkV7Writer.Build(file);
        Assert.True(build.Errors.Count == 0, string.Join(Environment.NewLine, build.Errors));
        return XDocument.Parse(Encoding.UTF8.GetString(build.Content!));
    }

    private static string? Value(XDocument document, string name) => document.Descendants().FirstOrDefault(x => x.Name.LocalName == name)?.Value;

    [Fact]
    public void MonthlyFileWithDeclarationMatchesOfficialSchema()
    {
        var sales = new[] { Sale(1, 1000m, 230m), Sale(2, 500.40m, 115.09m, "GTU_13", "TP") };
        var purchases = new[] { Purchase(1, 800m, 184m) };
        var declaration = JpkV7DeclarationCalculator.Calculate(sales, purchases, new()).Declaration;
        var xml = Valid(File(JpkV7Forms.Monthly, 3, declaration, sales, purchases));
        Assert.Equal("JPK_V7M (3)", xml.Descendants().First(x => x.Name.LocalName == "KodFormularza").Attribute("kodSystemowy")!.Value);
        Assert.Equal("1500", Value(xml, "P_19")); // 1500.40 → 1500
        Assert.Equal("345", Value(xml, "P_20")); // 345.09 → 345
        Assert.Equal("161", Value(xml, "P_51")); // 345 − 184
        Assert.Equal("2", Value(xml, "LiczbaWierszySprzedazy"));
        Assert.Equal("345.09", Value(xml, "PodatekNalezny"));
        Assert.Equal("184.00", Value(xml, "PodatekNaliczony"));
        Assert.Null(Value(xml, "P_10")); // pola bez danych pozostają puste
        Assert.Equal("2026-03-12", Value(xml, "DataWplywu"));
    }

    private static string Text(JpkV7File file)
    {
        var build = JpkV7Writer.Build(file);
        Assert.True(build.Errors.Count == 0, string.Join(Environment.NewLine, build.Errors));
        return Encoding.UTF8.GetString(build.Content!);
    }

    [Theory]
    [InlineData(JpkV7Forms.Monthly, 3)]
    [InlineData(JpkV7Forms.Quarterly, 6)]
    public void WzorNamespaceIsDefault_WithoutTnsPrefix(string form, int month)
    {
        var sales = new[] { Sale(1, 1000m, 230m) };
        var purchases = new[] { Purchase(1, 800m, 184m) };
        var text = Text(File(form, month, JpkV7DeclarationCalculator.Calculate(sales, purchases, new()).Declaration, sales, purchases));
        var target = JpkV7Schema.Namespace(form);
        Assert.Contains($"<JPK xmlns=\"{target}\"", text, StringComparison.Ordinal);
        Assert.Contains("<Naglowek>", text, StringComparison.Ordinal);
        Assert.Contains("<WariantFormularza>3</WariantFormularza>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tns", text, StringComparison.Ordinal);
        var xml = XDocument.Parse(text);
        // Wszystkie elementy osoby niefizycznej i ewidencji należą do przestrzeni wzoru właściwej dla formy.
        Assert.All(xml.Descendants(), x => Assert.Equal(target, x.Name.NamespaceName));
        // Atrybuty pozostają bez przestrzeni nazw (jak w XSD: attributeFormDefault="unqualified").
        Assert.All(xml.Descendants().Attributes().Where(x => !x.IsNamespaceDeclaration), x => Assert.Equal("", x.Name.NamespaceName));
    }

    [Fact]
    public void NaturalPersonKeepsEtdPrefix_EmailInWzorNamespace()
    {
        var person = new JpkV7Subject("1234563218", true, null, "Jan", "Kowalski", new DateOnly(1980, 5, 1), "jan@example.com", "+48601000000");
        var text = Text(File(JpkV7Forms.Monthly, 3, null, [Sale(1, 100m, 23m)], [], subject: person));
        Assert.Contains($"xmlns:etd=\"{JpkV7Schema.TypesNamespace}\"", text, StringComparison.Ordinal);
        foreach (var name in new[] { "NIP", "ImiePierwsze", "Nazwisko", "DataUrodzenia" })
            Assert.Contains($"<etd:{name}>", text, StringComparison.Ordinal);
        Assert.Contains("<Email>jan@example.com</Email>", text, StringComparison.Ordinal);
        Assert.Contains("<Telefon>+48601000000</Telefon>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tns", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultNamespaceKeepsContentRules()
    {
        var domestic = Row(VatRegisterKind.Sale, 1, new() { ["K_19"] = 100m, ["K_20"] = 23m }, second: new DateOnly(2026, 3, 10)); // data sprzedaży = wystawienia
        var later = Row(VatRegisterKind.Sale, 2, new() { ["K_19"] = 200m, ["K_20"] = 46m }, second: new DateOnly(2026, 3, 2));
        var declaration = JpkV7DeclarationCalculator.Calculate([domestic, later], [], new()).Declaration;
        var text = Text(File(JpkV7Forms.Monthly, 3, declaration, [domestic, later], []));
        var xml = XDocument.Parse(text);
        XNamespace t = JpkV7Schema.MonthlyNamespace;
        var rows = xml.Descendants(t + "SprzedazWiersz").ToList();
        Assert.Equal(2, rows.Count);
        Assert.Empty(xml.Descendants(t + "KodKrajuNadaniaTIN")); // polski NIP bez kodu kraju
        Assert.Null(rows[0].Element(t + "DataSprzedazy"));
        Assert.Equal("2026-03-02", rows[1].Element(t + "DataSprzedazy")!.Value);
        Assert.Equal(["LpSprzedazy", "NrKontrahenta", "NazwaKontrahenta", "DowodSprzedazy", "DataWystawienia", "NrKSeF", "K_19", "K_20"],
            rows[0].Elements().Select(x => x.Name.LocalName));
        var positions = xml.Descendants(t + "PozycjeSzczegolowe").Single();
        Assert.Null(positions.Element(t + "P_10")); // opcjonalne pole zerowe pominięte
        Assert.Equal("300", positions.Element(t + "P_19")!.Value);
        Assert.Equal("69", positions.Element(t + "P_38")!.Value);
        Assert.Equal("69", positions.Element(t + "P_51")!.Value);
        Assert.Null(positions.Element(t + "P_48")); // bez zakupów — pole opcjonalne pominięte
        Assert.Null(positions.Element(t + "P_62"));
        var zero = XDocument.Parse(Text(File(JpkV7Forms.Monthly, 3, JpkV7DeclarationCalculator.Calculate([], [], new()).Declaration, [], [])));
        Assert.Equal("0", zero.Descendants(t + "P_38").Single().Value); // wymagane pola zerowe obecne
        Assert.Equal("0", zero.Descendants(t + "P_51").Single().Value);
        Assert.Equal("0", zero.Descendants(t + "LiczbaWierszySprzedazy").Single().Value);
        // Plik z domyślną przestrzenią nazw czyta program (tabela deklaracji).
        var info = Assert.IsType<JpkDeclarationInfo>(JpkDeclarationReader.Read(Encoding.UTF8.GetBytes(text)).Info);
        Assert.Equal(("JPK_V7M", (int?)202603, "1234563218", (decimal?)69m), (info.FormCode, info.Period, info.TaxId, info.TaxDue));
    }

    [Fact]
    public void QuarterlyFirstMonthHasOnlyRecords_ThirdMonthHasQuarterDeclaration()
    {
        var first = Valid(File(JpkV7Forms.Quarterly, 4, null, [Sale(1, 100m, 23m)], []));
        Assert.Null(Value(first, "Deklaracja"));
        var declaration = JpkV7DeclarationCalculator.Calculate([Sale(1, 100m, 23m), Sale(2, 200m, 46m)], [], new()).Declaration;
        var third = Valid(File(JpkV7Forms.Quarterly, 6, declaration, [Sale(1, 200m, 46m)], []));
        Assert.Equal("2", Value(third, "Kwartal"));
        Assert.Equal("VAT-7K (17)", third.Descendants().First(x => x.Name.LocalName == "KodFormularzaDekl").Attribute("kodSystemowy")!.Value);
        Assert.Equal("69", Value(third, "P_38"));
        Assert.Contains(JpkV7Writer.Check(File(JpkV7Forms.Quarterly, 5, declaration, [], [])), x => x.Contains("trzeci miesiąc", StringComparison.Ordinal));
    }

    [Fact]
    public void CorrectionsOfOnePartAndZeroFileMatchSchema()
    {
        var records = Valid(File(JpkV7Forms.Monthly, 3, null, [Sale(1, 100m, 23m)], [], purpose: 2));
        Assert.Equal("2", Value(records, "CelZlozenia"));
        Assert.Null(Value(records, "Deklaracja"));
        var declaration = JpkV7DeclarationCalculator.Calculate([], [], new(Justification: "Korekta nadwyżki z poprzedniej deklaracji.")).Declaration;
        var onlyDeclaration = Valid(File(JpkV7Forms.Monthly, 3, declaration, null, null, purpose: 2));
        Assert.Null(Value(onlyDeclaration, "Ewidencja"));
        Assert.Equal("Korekta nadwyżki z poprzedniej deklaracji.", Value(onlyDeclaration, "P_ORDZU"));
        var zero = Valid(File(JpkV7Forms.Monthly, 3, JpkV7DeclarationCalculator.Calculate([], [], new()).Declaration, [], []));
        Assert.Equal("0", Value(zero, "P_38"));
        Assert.Equal("0", Value(zero, "P_51"));
        Assert.Equal("0", Value(zero, "LiczbaWierszyZakupow"));
        Assert.Equal("0.00", Value(zero, "PodatekNaliczony"));
    }

    [Fact]
    public void PairFieldWithOneAmountGetsZeroCompanion_InRowAndDeclaration()
    {
        var sale = Row(VatRegisterKind.Sale, 1, new() { ["K_31"] = 1000m });
        var declaration = JpkV7DeclarationCalculator.Calculate([sale], [], new()).Declaration;
        var xml = Valid(File(JpkV7Forms.Monthly, 3, declaration, [sale], []));
        Assert.Equal("0.00", Value(xml, "K_32"));
        Assert.Equal("0", Value(xml, "P_32"));
        Assert.Equal("1000", Value(xml, "P_37"));
    }

    [Fact]
    public void InvoiceToReceiptCountsAsRowButNotInSumsOrDeclaration()
    {
        var sales = new[] { Sale(1, 100m, 23m), Sale(2, 50m, 11.50m, "FP") };
        var declaration = JpkV7DeclarationCalculator.Calculate(sales, [], new()).Declaration;
        var xml = Valid(File(JpkV7Forms.Monthly, 3, declaration, sales, []));
        Assert.Equal("2", Value(xml, "LiczbaWierszySprzedazy"));
        Assert.Equal("23.00", Value(xml, "PodatekNalezny"));
        Assert.Equal("100", Value(xml, "P_19"));
        Assert.Equal("FP", Value(xml, "TypDokumentu"));
    }

    [Fact]
    public void BadDebtRowsHaveCorrectionMarkerAndFillP68P69()
    {
        var relief = Row(VatRegisterKind.Sale, 1, new() { ["K_19"] = -1000m, ["K_20"] = -230m }, ["KorektaPodstawyOpodt"], due: new DateOnly(2025, 12, 1));
        var paid = Row(VatRegisterKind.Sale, 2, new() { ["K_19"] = 400m, ["K_20"] = 92m }, ["KorektaPodstawyOpodt"], paid: new DateOnly(2026, 3, 5));
        var declaration = JpkV7DeclarationCalculator.Calculate([relief, paid], [], new()).Declaration;
        var xml = Valid(File(JpkV7Forms.Monthly, 3, declaration, [relief, paid], []));
        Assert.Equal("2025-12-01", Value(xml, "TerminPlatnosci"));
        Assert.Equal("2026-03-05", Value(xml, "DataZaplaty"));
        Assert.Equal("-1000", Value(xml, "P_68"));
        Assert.Equal("-230", Value(xml, "P_69"));
        Assert.Equal("-600", Value(xml, "P_19"));
    }

    [Fact]
    public void DeclarationFormulas_SurplusRefundAndCarryForward()
    {
        var sales = new[] { Sale(1, 1000m, 230m) };
        var purchases = new[] { Purchase(1, 2000m, 460m) };
        var result = JpkV7DeclarationCalculator.Calculate(sales, purchases, new(PreviousSurplus: 100, Refund: 200, RefundTerm: "P_560", Flags: ["P_67"]));
        Assert.Empty(result.Errors);
        var p = result.Declaration.Amounts;
        Assert.Equal(560, p["P_48"]); // 100 + 460
        Assert.Equal(0, p["P_51"]);
        Assert.Equal(330, p["P_53"]); // 560 − 230
        Assert.Equal(200, p["P_54"]);
        Assert.Equal(130, p["P_62"]);
        var xml = Valid(File(JpkV7Forms.Monthly, 3, result.Declaration, sales, purchases));
        Assert.Equal("1", Value(xml, "P_560"));
        Assert.Equal("1", Value(xml, "P_67"));
        Assert.NotEmpty(JpkV7DeclarationCalculator.Calculate(sales, purchases, new(Refund: 400, RefundTerm: "P_560")).Errors); // zwrot > nadwyżki
        Assert.NotEmpty(JpkV7DeclarationCalculator.Calculate(sales, purchases, new(Refund: 100)).Errors); // bez terminu
    }

    [Fact]
    public void DeclarationFormulas_CashRegisterReliefAndAbandonedTax()
    {
        var sales = new[] { Sale(1, 1000m, 230m) };
        var purchases = new[] { Purchase(1, 400m, 92m) };
        var partial = JpkV7DeclarationCalculator.Calculate(sales, purchases, new(CashRegisterRelief: 200)).Declaration.Amounts;
        Assert.Equal(138, partial["P_49"]); // do wysokości nadwyżki należnego 230 − 92
        Assert.Equal(62, partial["P_52"]);
        Assert.Equal(0, partial["P_51"]);
        Assert.Equal(62, partial["P_53"]);
        var small = JpkV7DeclarationCalculator.Calculate(sales, purchases, new(CashRegisterRelief: 38, Abandoned: 50)).Declaration.Amounts;
        Assert.Equal(38, small["P_49"]);
        Assert.Equal(50, small["P_51"]); // 230 − 92 − 38 − 50
        Assert.False(small.ContainsKey("P_53"));
        Assert.NotEmpty(JpkV7DeclarationCalculator.Calculate(sales, purchases, new(Abandoned: 200)).Errors);
        Valid(File(JpkV7Forms.Monthly, 3, JpkV7DeclarationCalculator.Calculate(sales, purchases, new(CashRegisterRelief: 200)).Declaration, sales, purchases));
    }

    [Fact]
    public void RoundingToFullZlotyHalfAwayFromZero()
    {
        Assert.Equal(1, JpkV7DeclarationCalculator.Round(0.50m));
        Assert.Equal(0, JpkV7DeclarationCalculator.Round(0.49m));
        Assert.Equal(-1, JpkV7DeclarationCalculator.Round(-0.50m));
        Assert.Equal(-12, JpkV7DeclarationCalculator.Round(-12.49m));
    }

    [Fact]
    public void NaturalPersonSubjectAndMissingDataAreReported()
    {
        var person = new JpkV7Subject("1234563218", true, null, "Jan Maria", "Kowalski", new DateOnly(1980, 5, 1), "jan@example.com", null);
        var xml = Valid(File(JpkV7Forms.Monthly, 3, null, [], [], subject: person));
        Assert.Equal("Jan", Value(xml, "ImiePierwsze"));
        Assert.Null(Value(xml, "Telefon"));
        var errors = JpkV7Writer.Check(File(JpkV7Forms.Monthly, 3, null, [], [], subject: person with { Email = null, BirthDate = null }) with { TaxOfficeCode = null });
        Assert.Equal(3, errors.Count);
        Assert.Contains(JpkV7Writer.Check(new(JpkV7Forms.Monthly, 1, "1210", 2026, 1, Created, null, Company, null, [], [])), x => x.Contains("lutego 2026", StringComparison.Ordinal));
    }

    [Fact]
    public void CounterpartyNumbersFollowBrochure()
    {
        Assert.Equal((null, "5260250995"), JpkV7Rows.Counterparty("PL", "526-025-09-95", null));
        Assert.Equal(("DE", "123456789"), JpkV7Rows.Counterparty("DE", null, "DE123456789"));
        Assert.Equal(("EL", "094014201"), JpkV7Rows.Counterparty("GR", null, "EL094014201"));
        Assert.Equal(("US", "123456"), JpkV7Rows.Counterparty("US", "12-3456", null));
        Assert.Equal((null, "BRAK"), JpkV7Rows.Counterparty("PL", null, null));
        var foreign = Row(VatRegisterKind.Sale, 1, new() { ["K_11"] = 100m }, country: "DE", number: "123456789", ksef: "BFK");
        var xml = Valid(File(JpkV7Forms.Monthly, 3, null, [foreign], []));
        Assert.Equal("DE", Value(xml, "KodKrajuNadaniaTIN"));
        Assert.Equal("1", Value(xml, "BFK"));
    }

    [Fact]
    public void KsefMarkerRules()
    {
        Assert.Equal(Ksef, JpkV7Rows.KsefMarker(null, Ksef, [], "DI"));
        Assert.Equal("BFK", JpkV7Rows.KsefMarker(null, Ksef, ["BFK"], null)); // faktura wystawiona poza KSeF
        Assert.Equal("OFF", JpkV7Rows.KsefMarker(null, null, ["OFF"], "BFK"));
        Assert.Equal("DI", JpkV7Rows.KsefMarker(null, null, [], "DI"));
        Assert.Null(JpkV7Rows.KsefMarker(null, null, [], null));
        Assert.Equal(Ksef, JpkV7Rows.KsefMarker("DI", Ksef, [], null)); // utrwalone DI → numer KSeF
        Assert.Equal("OFF", JpkV7Rows.KsefMarker("OFF", Ksef, [], null)); // utrwalone OFF zostaje
    }

    private static JpkV7Entry Entry(int id, int document, int day, decimal net, string[]? markers = null, string kind = VatEntryEventKind.Regular) =>
        new(id, document, VatRegisterKind.Sale, 202603, kind, new DateOnly(2026, 3, 31), new DateOnly(2026, 3, day), null, "PL", "5260250995", null,
            "Kontrahent", $"FV {document}", null, Ksef, null, markers ?? [], new Dictionary<string, decimal> { ["K_19"] = net, ["K_20"] = net * 0.23m }, null, null);

    [Fact]
    public void PartsOfOneDocumentMergeWhenSettingIsOn()
    {
        var entries = new[] { Entry(1, 10, 5, 100m, ["GTU_12"]), Entry(2, 10, 20, 200m, ["GTU_13"]), Entry(3, 11, 10, 50m) };
        var merged = JpkV7Rows.Build(entries, mergeParts: true);
        Assert.Empty(merged.Errors);
        Assert.Equal(2, merged.Rows.Count);
        var row = merged.Rows.Single(x => x.EntryIds.Count == 2);
        Assert.Equal(300m, row.Amounts["K_19"]);
        Assert.Equal(new DateOnly(2026, 3, 20), row.SecondDate); // najpóźniejsza data części
        Assert.Contains("GTU_12", row.Markers);
        Assert.Contains("GTU_13", row.Markers);
        Assert.Equal([1, 2], merged.Rows.Select(x => x.Lp));
        Assert.Equal(3, JpkV7Rows.Build(entries, mergeParts: false).Rows.Count);
        var missing = JpkV7Rows.Build([Entry(4, 12, 1, 10m) with { DocumentKsefNumber = null }], mergeParts: true);
        Assert.Single(missing.Errors);
    }

    [Theory]
    [InlineData(JpkV7Forms.Monthly)]
    [InlineData(JpkV7Forms.Quarterly)]
    public void Stability_RejectsLossAndIncompleteRelief(string form)
    {
        var sale = Sale(1, -100, -23, "KorektaPodstawyOpodt");
        foreach (var row in new[] { sale, sale with { PaymentDueDate = new(2026, 2, 1), PaidDate = new(2026, 3, 1) },
            sale with { PaidDate = new(2026, 3, 1) }, Sale(1, 100, 23) with { DocumentNumber = " " },
            Sale(1, 100, 23) with { Name = new string('A', 513) }, Purchase(1, 100, 23) with { Number = new string('1', 257) } })
        {
            var purchase = row.Register == VatRegisterKind.Purchase;
            var file = File(form, 3, null, purchase ? [] : [row], purchase ? [row] : [], purpose: 2);
            Assert.Null(JpkV7Writer.Build(file).Content);
        }
    }

    [Fact]
    public void Stability_ReliefCheckedBeforeMergingAndForDeclarationOnly()
    {
        var reduction = Entry(1, 1, 2, -100m, ["KorektaPodstawyOpodt"], VatEntryEventKind.BadDebt);
        Assert.NotEmpty(JpkV7Rows.Build([reduction], true).Errors);
        Assert.NotEmpty(JpkV7Rows.ReliefErrors([reduction]));
        var valid = reduction with { PaymentDueDate = new(2025, 12, 4) };
        Assert.Empty(JpkV7Rows.ReliefErrors([valid]));
        Assert.NotEmpty(JpkV7Rows.ReliefErrors([valid with { Markers = [] }]));
    }
}
