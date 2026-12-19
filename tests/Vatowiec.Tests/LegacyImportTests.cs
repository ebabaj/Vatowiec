using Vatowiec.Core.Application.Legacy;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080 krok 1: czytnik dBase, paczka i rozpoznanie danych starego programu — na fikcyjnej firmie.
public sealed class LegacyImportTests
{
    private static LegacyScan Scan(LegacyFixture fixture) => LegacyScanner.Scan(LegacyPackage.Read(fixture.Zip()), "FIKCYJNA");
    private static string[] Texts(LegacyScan scan, string kind) => [.. scan.Findings.Where(x => x.Kind == kind).Select(x => x.Text)];

    [Theory]
    [InlineData(0x64, 852)]
    [InlineData(0xC8, 1250)]
    public void Reader_DecodesPolishLettersNumbersDatesAndDeletedRows(byte mark, int page)
    {
        var fixture = LegacyFixture.Company(); fixture.CodePage = mark;
        fixture.Add("DK", true, ("DST_KLI", "0003"), ("NAZWA", "Usunięty"));
        var table = DbfReader.Read(fixture.Table("DK"), "DK.DBF");
        Assert.Equal((page, 4, 3), (table.CodePage, table.Records.Count, table.Active.Count()));
        Assert.Equal(("Żółta Łódź", "ŁÓDŹ"), (table.Records[1]["NAZWA"], table.Records[1]["NAZWA_SKR"]));
        Assert.Equal("", table.Records[1]["POLE_INNEJ_WERSJI"]);
        var sale = DbfReader.Read(fixture.Table("KD"), "KD.DBF").Records[0];
        Assert.Equal((1000.00m, new DateOnly(2023, 5, 10), 1), (sale.Amount("KWOTA"), sale.Date("DATA"), sale.Number));
        Assert.Null(sale.Amount("KURS"));
        Assert.Throws<DbfException>(() => sale.Amount("NDK"));
    }

    [Fact]
    public void Reader_RejectsForeignTruncatedAndUnsupportedFiles()
    {
        var file = LegacyFixture.Company().Table("KD");
        Assert.Throws<DbfException>(() => DbfReader.Read([1, 2, 3], "KD.DBF"));
        Assert.Contains("niepełny", Assert.Throws<DbfException>(() => DbfReader.Read(file[..^40], "KD.DBF")).Message, StringComparison.Ordinal);
        var page = (byte[])file.Clone(); page[29] = 0x01;
        Assert.Contains("stronę kodową", Assert.Throws<DbfException>(() => DbfReader.Read(page, "KD.DBF")).Message, StringComparison.Ordinal);
        var count = (byte[])file.Clone(); count[4] = count[5] = count[6] = count[7] = 0xFF;
        Assert.Throws<DbfException>(() => DbfReader.Read(count, "KD.DBF"));
        var length = (byte[])file.Clone(); length[10]++;
        Assert.Throws<DbfException>(() => DbfReader.Read(length, "KD.DBF"));
    }

    [Theory]
    [InlineData("2023.05.10", "2023-05-10", null)]
    [InlineData("2023.02.30", null, null)]
    [InlineData("9999.99", null, null)]
    [InlineData("2023.05", null, 202305)]
    [InlineData("2023.13", null, null)]
    [InlineData("", null, null)]
    public void Text_DatesAndPeriods(string text, string? date, int? period)
    {
        Assert.Equal(date, LegacyText.Date(text)?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(period, LegacyText.Period(text));
    }

    [Fact]
    public void Package_AcceptsOnlyListedTables_AndHashDependsOnContentOnly()
    {
        var fixture = LegacyFixture.Company();
        var (dk, kd) = (fixture.Table("DK"), fixture.Table("KD"));
        Assert.Equal(LegacyPackage.Read(LegacyFixture.Zip(("DK.DBF", dk), ("KD.DBF", kd))).ContentSha256, LegacyPackage.Read(LegacyFixture.Zip(("kd.dbf", kd), ("dk.dbf", dk))).ContentSha256);
        Assert.NotEqual(LegacyPackage.Read(fixture.Zip()).ContentSha256, LegacyPackage.Read(LegacyFixture.Company().Set("KD", 0, "KWOTA", "1.00").Zip()).ContentSha256);
        foreach (var name in new[] { "PRAC.DBF", "PLACE/DK.DBF", "../DK.DBF", "DK.TXT" })
            Assert.Throws<DbfException>(() => LegacyPackage.Read(LegacyFixture.Zip((name, dk))));
        Assert.Throws<DbfException>(() => LegacyPackage.Read(LegacyFixture.Zip(("DK.DBF", dk), ("dk.dbf", dk))));
        Assert.Throws<DbfException>(() => LegacyPackage.Read(LegacyFixture.Zip()));
        Assert.Throws<DbfException>(() => LegacyPackage.Read([1, 2, 3, 4]));
    }

    [Fact]
    public void Scan_DescribesTablesYearsAndForms()
    {
        var fixture = LegacyFixture.Company();
        fixture.Add("KD", ("NR_DOK", "~SUMA"), ("DATA", "9999.99"), ("KWOTA", "1200.00"));
        fixture.Add("KD", true, ("NR_DOK", "S00002"), ("DATA", "2022.01.01"), ("DST_KLI", "0001"), ("NDK", "X"));
        var scan = Scan(fixture);
        Assert.False(scan.IsBlocked);
        Assert.Equal((2, 2, 2023, 2023), scan.Tables.Where(x => x.Name == "KD").Select(x => (x.Records, x.Skipped, x.FirstYear!.Value, x.LastYear!.Value)).Single());
        Assert.Equal(new LegacyYearScan(2023, 2, 2, IncomeTaxForms.Scale, IncomeTaxForms.Label(IncomeTaxForms.Scale)), Assert.Single(scan.Years));
        Assert.Empty(Texts(scan, LegacyFindingKinds.Reminder));
        Assert.Contains("W księdze i w rejestrze VAT: 2, tylko w księdze: 0, tylko w rejestrze VAT: 0.", Texts(scan, LegacyFindingKinds.Info));
        Assert.Contains("Pomijamy wiersze sum: 1 i rekordy usunięte w starym programie: 1.", Texts(scan, LegacyFindingKinds.Info));
    }

    [Fact]
    public void Scan_ReportsWhatHasToBeExplained()
    {
        var fixture = LegacyFixture.Company();
        fixture.Set("KP", 0, "KWOTA", "999.99").Set("RVV", 1, "VAT", "45.99");
        fixture.Add("DK", ("DST_KLI", "0003"), ("NAZWA", "Inna łódź"), ("NAZWA_SKR", "łódź"), ("NIP", "111-111-11-11"));
        fixture.Document("S00003", "2023.06.01", "FS", "FS/3", "0099", "S", "S1", "N", 10m, 2.30m);
        fixture.Add("KD", ("NR_DOK", "S00004"), ("DATA", "2023.06.31"), ("NDK", "FS/4"), ("DST_KLI", "0001"), ("KWOTA", "5.00"));
        fixture.Add("KP", ("NR_DOK", "S00003"), ("KAT_KP", "S1"), ("KWOTA", "1,50"), ("RMD", "2023.06"));
        fixture.Set("PD", 5, "FD", "??");
        var reminders = Texts(Scan(fixture), LegacyFindingKinds.Reminder);
        Assert.Contains(reminders, x => x.Contains("suma kategorii różni się", StringComparison.Ordinal) && x.EndsWith(": 1.", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.Contains("suma stawek różni się", StringComparison.Ordinal) && x.EndsWith(": 1.", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.Contains("powtórzoną nazwą skróconą: 2", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.Contains("tym samym numerem podatkowym: 2", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.Contains("nie ma w kartotece: 1", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.Contains("nieczytelną datą: 1", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.Contains("nieczytelną liczbą: 1", StringComparison.Ordinal));
        Assert.Contains(reminders, x => x.StartsWith("Forma nieustalona", StringComparison.Ordinal) && x.Contains("2023", StringComparison.Ordinal));
    }

    [Fact]
    public void Scan_BlocksIncompleteCatalogue()
    {
        Assert.Contains("Brak pliku RV.DBF", Texts(Scan(LegacyFixture.Company().Without("RV")), LegacyFindingKinds.Blocking)[0], StringComparison.Ordinal);
        Assert.Contains("nie ma pól: KWOTA", Texts(Scan(LegacyFixture.Company().WithoutField("KD", "KWOTA")), LegacyFindingKinds.Blocking)[0], StringComparison.Ordinal);
        Assert.Contains(Texts(Scan(LegacyFixture.Company().Set("DK", 0, "DST_KLI", "0009")), LegacyFindingKinds.Blocking), x => x.Contains("0000", StringComparison.Ordinal));
    }

    // Próba na katalogach właściciela (tylko odczyt, poza repozytorium): VATOWIEC_LEGACY_SAMPLE — katalogi rozdzielone średnikiem.
    [LocalSampleFact("VATOWIEC_LEGACY_SAMPLE")]
    public void Scan_OwnerCatalogues()
    {
        foreach (var directory in Environment.GetEnvironmentVariable("VATOWIEC_LEGACY_SAMPLE")!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var files = Directory.GetFiles(directory).Where(x => LegacyTables.ByFileName(Path.GetFileName(x)) is not null).Select(x => (Path.GetFileName(x), File.ReadAllBytes(x))).ToArray();
            var scan = LegacyScanner.Scan(LegacyPackage.Read(LegacyFixture.Zip(files)), "próba");
            Assert.True(!scan.IsBlocked, string.Join(Environment.NewLine, Texts(scan, LegacyFindingKinds.Blocking)));
            Assert.NotEmpty(scan.Years);
            if (Environment.GetEnvironmentVariable("VATOWIEC_LEGACY_REPORT") is { Length: > 0 } report)
                File.AppendAllLines(report, [$"=== {scan.Tables.Sum(x => x.Records)} rekordów", .. scan.Years.Select(x => x.ToString()), .. scan.Findings.Select(x => $"{x.Kind} {x.Subject}: {x.Text}")]);
        }
    }
}
