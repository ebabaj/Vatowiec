using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-096: podział ewidencji VAT na części VAT-UE, decyzje, porównanie z JPK, korekta „było/jest” i pliki według wzorów MF. Dane fikcyjne.
public sealed class EuSummaryTests
{
    private const string German = "DE123456789", French = "FR12345678901", Greek = "EL123456789";
    private static readonly JpkV7Subject Company = new("1111111111", false, "Firma testowa", null, null, null, "zły adres", null);

    private static EuSummaryEntry Entry(int id, string? vat, (string Field, decimal Amount)[] amounts, string[]? markers = null, string? problem = null, bool triangular = false, int? contractor = 1) =>
        new(id, "FV/" + id, new DateOnly(2026, 11, id), contractor, "Kontrahent " + (vat ?? "bez numeru"), vat, problem, triangular, markers ?? [], amounts.ToDictionary(x => x.Field, x => x.Amount));

    private static EuSummaryKey Key(string part, string id, bool triangular = false) => new(part, id[..2], id[2..], triangular);
    private static EuSummaryResult Calculate(EuSummaryEntry[] entries, EuSummaryChoice[]? choices = null, Dictionary<EuSummaryKey, long>? filed = null) =>
        EuSummaryCalculator.Calculate(entries, choices ?? [], filed);

    [Fact]
    public void Parts_ComeFromRegisterFields_AndSumIsRoundedOncePerContractor()
    {
        var result = Calculate([
            Entry(1, German, [("K_21", 100.40m)]), Entry(2, "DE 123-456-789", [("K_21", 100.40m)]),
            // Usługa i dostawa trójstronna w jednym wierszu: K_12 jest częścią K_11.
            Entry(3, French, [("K_11", 700m), ("K_12", 200m)], ["TT_D"]),
            Entry(4, German, [("K_23", 50.50m), ("K_24", 11.62m)]), Entry(5, German, [("K_23", 40m)], ["TT_WNT"]),
            Entry(6, German, [("K_21", 999m)], ["FP"]), Entry(7, "PL1111111111", [("K_19", 10m), ("K_20", 2.3m)])]);
        Assert.Empty(result.Errors);
        Assert.Equal(new Dictionary<EuSummaryKey, long>
        {
            [Key("Supply", German)] = 201, // 200,80 — suma, nie 100 + 100
            [Key("Supply", French, true)] = 500,
            [Key("Acquisition", German)] = 51,
            [Key("Acquisition", German, true)] = 40,
            [Key("Service", French)] = 200
        }, result.Positions.ToDictionary());
        Assert.Equal([1, 2], result.Rows[0].Documents.Select(x => x.DocumentId));
        Assert.Equal((200.80m, 201L, EuSummaryStates.InFile), (result.Rows[0].Exact, result.Rows[0].Amount!.Value, result.Rows[0].State));
        Assert.Equal([("K_21", 201L, 201L), ("K_11", 500L, 500L), ("K_23", 91L, 91L), ("K_12", 200L, 200L)], result.Comparison.Select(x => (x.Field, x.Declared, x.Reported)));
    }

    [Theory]
    [InlineData(null, null, "nie ma numeru VAT UE")]
    [InlineData("DE12", "Nieprawidłowy format dla wybranej reguły.", "jest błędny")]
    [InlineData("PL1111111111", null, "polski numer VAT UE")]
    [InlineData("US123", null, "nie jest numerem VAT UE")]
    [InlineData("XI123456789", null, "Irlandii Północnej")]
    public void MissingOrWrongNumber_StopsFile_AndNamesDocument(string? vat, string? problem, string message)
    {
        var result = Calculate([Entry(1, vat, [("K_12", 100m), ("K_11", 100m)], problem: problem)]);
        Assert.Empty(result.Positions);
        var error = Assert.Single(result.Errors);
        Assert.Contains(message, error); Assert.Contains("FV/1", error);
        Assert.Equal(EuSummaryStates.Problem, Assert.Single(result.Rows).State);
        Assert.Contains("do poprawy: FV/1", Assert.Single(result.Comparison).Explanation);

        // Użytkownik może dokument wyłączyć — z powodem, który widać w porównaniu.
        var excluded = Calculate([Entry(1, vat, [("K_12", 100m), ("K_11", 100m)], problem: problem)], [new(1, "Service", false, "Zwolnione w kraju nabywcy", "v")]);
        Assert.Empty(excluded.Errors); Assert.Empty(excluded.Positions);
        Assert.Equal((EuSummaryStates.Excluded, "Zwolnione w kraju nabywcy"), (excluded.Rows[0].State, excluded.Rows[0].Documents[0].Reason));
        Assert.Contains("nie wykazano: FV/1", Assert.Single(excluded.Comparison).Explanation);
    }

    [Fact]
    public void DocumentWithoutContractor_AndNorthernIrelandGoods()
    {
        Assert.Contains("nie ma kontrahenta", Assert.Single(Calculate([Entry(1, null, [("K_21", 5m)], contractor: null)]).Errors));
        Assert.Equal(5, Calculate([Entry(1, "XI123456789", [("K_21", 5m)])]).Positions[Key("Supply", "XI123456789")]);
    }

    [Fact]
    public void LastBuyerInTriangularTransaction_IsDecidedByUser()
    {
        var entry = Entry(1, German, [("K_23", 100m)], triangular: true);
        Assert.Contains("ostatnim nabywcą", Assert.Single(Calculate([entry]).Errors));
        Assert.Equal(100, Calculate([entry], [new(1, "Acquisition", true, null, "v")]).Positions[Key("Acquisition", German)]);
        Assert.Empty(Calculate([entry], [new(1, "Acquisition", false, "ostatni w kolejności", "v")]).Positions);
        // Drugi w kolejności ma oznaczenie TT_WNT — bez pytania.
        Assert.Empty(Calculate([entry with { Markers = ["TT_WNT"] }]).Errors);
    }

    [Fact]
    public void ZeroSum_AndSalesOutsideArticle100_AreReported_NotDroppedSilently()
    {
        var result = Calculate([Entry(1, German, [("K_21", 100m)]), Entry(2, German, [("K_21", -100m)]), Entry(3, French, [("K_11", 300m)]), Entry(4, French, [("K_11", 70m)], triangular: true)]);
        Assert.Empty(result.Positions); Assert.Empty(result.Errors);
        Assert.Equal(EuSummaryStates.Zero, Assert.Single(result.Rows).State);
        Assert.Equal(3, result.Warnings.Count);
        Assert.Contains(result.Warnings, x => x.Contains("to 0", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, x => x.Contains("FV/3", StringComparison.Ordinal) && !x.Contains("FV/4", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, x => x.Contains("FV/4", StringComparison.Ordinal) && x.Contains("TT_D", StringComparison.Ordinal));
    }

    [Fact]
    public void RoundingDifference_IsExplained()
    {
        var comparison = Assert.Single(Calculate([Entry(1, German, [("K_21", 10.40m)]), Entry(2, French, [("K_21", 10.40m)])]).Comparison);
        Assert.Equal((21L, 20L, 1L, "zaokrąglenie każdego kontrahenta osobno"), (comparison.Declared, comparison.Reported, comparison.Difference, comparison.Explanation));
    }

    [Fact]
    public void Summary_IsValidAgainstOfficialSchema_AndReadsBack()
    {
        var now = new Dictionary<EuSummaryKey, long>
        {
            [Key("Supply", German)] = 201,
            [Key("Supply", German, true)] = -5,
            [Key("Acquisition", Greek)] = 51,
            [Key("Service", French)] = 200
        };
        var file = Build(EuSummaryForms.Summary, [.. now.Select(x => new EuSummaryChange(x.Key, null, x.Value))]);
        var positions = file.Root!.Elements().Single(x => x.Name.LocalName == "PozycjeSzczegolowe");
        Assert.Equal(["Grupa1", "Grupa1", "Grupa2", "Grupa3"], positions.Elements().Select(x => x.Name.LocalName));
        Assert.Equal("DE|123456789|-5|2", string.Join('|', positions.Elements().ElementAt(1).Elements().Select(x => x.Value)));
        Assert.Equal(now, EuSummaryCalculator.Filed([("VAT-UE/1", EuSummaryFile.Read(file)!)]).Positions.ToDictionary());

        var info = JpkDeclarationReader.Read(JpkPackageBuilder.Serialize(file)).Info!;
        Assert.Equal(("VAT-UE", "5", (byte?)1, (int?)202611, "1111111111", "1210", false), (info.FormCode, info.FormVariant, info.Purpose, info.Period, info.TaxId, info.TaxOfficeCode, info.HasDeclaration));
    }

    [Fact]
    public void Correction_ShowsWasAndNow_AndNextCorrectionStartsFromIt()
    {
        var filed = new Dictionary<EuSummaryKey, long> { [Key("Supply", German)] = 100, [Key("Service", French)] = 200, [Key("Acquisition", Greek)] = 7 };
        var now = new Dictionary<EuSummaryKey, long> { [Key("Supply", German)] = 150, [Key("Supply", French, true)] = 30, [Key("Acquisition", Greek)] = 7 };
        var changes = EuSummaryCalculator.Changes(filed, now);
        Assert.Equal([(Key("Supply", German), 100L, 150L), (Key("Supply", French, true), null, 30L), (Key("Service", French), 200L, (long?)null)],
            changes.Select(x => (x.Key, x.Was, x.Now)));

        var summary = EuSummaryFile.Read(Build(EuSummaryForms.Summary, [.. filed.Select(x => new EuSummaryChange(x.Key, null, x.Value))]))!;
        var file = Build(EuSummaryForms.Correction, changes);
        var correction = EuSummaryFile.Read(file)!;
        Assert.Equal(now, EuSummaryCalculator.Filed([("VAT-UE/1", summary), ("VAT-UEK/1", correction)]).Positions.ToDictionary());
        Assert.Equal("VAT-UEK", JpkDeclarationReader.Read(JpkPackageBuilder.Serialize(file)).Info!.FormCode);

        // Druga taka sama korekta poprawiałaby pozycję, której stan jest już inny — program nie zgaduje kolejności.
        Assert.Contains("VAT-UEK/2", EuSummaryCalculator.Filed([("VAT-UE/1", summary), ("VAT-UEK/1", correction), ("VAT-UEK/2", correction)]).Error);
    }

    // Korekta z innego programu może poprawiać numer w jednej grupie: „było” i „jest” dotyczą wtedy różnych pozycji.
    [Fact]
    public void Correction_WithChangedNumberInOneGroup_IsRead()
    {
        var file = Build(EuSummaryForms.Correction, [new(Key("Supply", German), 100, 100)]);
        file.Descendants().Single(x => x.Name.LocalName == "P_DJb").Value = "987654321";
        Assert.Equal([(Key("Supply", German), 100L, (long?)null), (Key("Supply", "DE987654321"), null, 100L)], EuSummaryFile.Read(file)!.Changes.Select(x => (x.Key, x.Was, x.Now)));
    }

    [Fact]
    public void Build_NaturalPerson_AndMissingData()
    {
        var owner = Company with { IsNaturalPerson = true, FirstName = "Anna", LastName = "Testowa", BirthDate = new(1980, 1, 2) };
        EuSummaryChange[] one = [new(Key("Service", French), null, 5)];
        Assert.Empty(EuSummaryFile.Build(EuSummaryForms.Summary, 202611, "1210", owner, one).Errors);
        Assert.Contains(EuSummaryFile.Build(EuSummaryForms.Summary, 202611, null, owner, one).Errors, x => x.Contains("urzędu skarbowego", StringComparison.Ordinal));
        Assert.Contains(EuSummaryFile.Build(EuSummaryForms.Summary, 202807, "1210", owner, one).Errors, x => x.Contains("06.2028", StringComparison.Ordinal));
        Assert.Contains(EuSummaryFile.Build(EuSummaryForms.Summary, 202611, "1210", owner, []).Errors, x => x.Contains("Nie ma pozycji", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_RejectsOtherDeclarations_AndReportsCallOffStock()
    {
        Assert.Contains("VAT-UE", Assert.Single(JpkDeclarationReader.Read("<Deklaracja><Naglowek><KodFormularza kodSystemowy=\"PIT-36 (1)\">PIT-36</KodFormularza></Naglowek></Deklaracja>"u8.ToArray()).Errors));
        var file = Build(EuSummaryForms.Summary, [new(Key("Service", French), null, 5)]);
        Assert.False(EuSummaryFile.Read(file)!.HasCallOff);
        var positions = file.Root!.Elements().Single(x => x.Name.LocalName == "PozycjeSzczegolowe");
        XNamespace t = positions.Name.Namespace;
        positions.Add(new XElement(t + "Grupa4", new XElement(t + "P_Ca", "DE"), new XElement(t + "P_Cb", "123456789"), new XElement(t + "P_Cd", 1)));
        Assert.Empty(EuSummaryFile.Validate(EuSummaryForms.Summary, file));
        Assert.True(EuSummaryFile.Read(file)!.HasCallOff);
        positions.Elements().First().Elements().First().Value = "XX";
        Assert.Null(EuSummaryFile.Read(file));
    }

    private static XDocument Build(string form, IReadOnlyList<EuSummaryChange> changes)
    {
        var built = EuSummaryFile.Build(form, 202611, "1210", Company, changes);
        Assert.Empty(built.Errors);
        // Plik po zapisaniu i odczytaniu, jak z bazy plików.
        return JpkV7Compare.Load(built.Content!)!;
    }
}
