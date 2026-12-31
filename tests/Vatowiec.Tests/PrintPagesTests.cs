using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.PrintPdfTests;

namespace Vatowiec.Tests;

// ADR-111 §7–§8: strona liczona przez program mieści się na jednej kartce, a napis „Wydruk z programu…” da się wyłączyć. Dane fikcyjne.
public sealed partial class PrintPagesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);
    private static readonly PrintCompany Company = new("Przedsiębiorstwo Produkcyjno-Handlowo-Usługowe PRZYKŁAD Anna Przykładowa-Zmyślona", "ul. Generała Przykładowego 123/45, 00-001 Przykładowo Dolne", "0000000000");
    private static readonly string[] Names =
    [
        "Dostawca Przykładowy", "PRZEDSIĘBIORSTWO WIELOBRANŻOWE „PRZYKŁAD” SPÓŁKA Z OGRANICZONĄ ODPOWIEDZIALNOŚCIĄ SPÓŁKA KOMANDYTOWA",
        "Jan Fikcyjny", "Zakład Remontowo-Budowlany i Handel Artykułami Przemysłowymi Zmyślony Sp. z o.o.", "WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW"
    ];

    [GeneratedRegex("<div class=\"(strona|tytul)[ \"]")]
    private static partial Regex Sheet();

    // Księga i ewidencje z krótkimi i bardzo długimi tekstami oraz dużymi kwotami: kartek jest dokładnie tyle, ile stron liczy program.
    [PdfBrowserFact]
    public async Task EveryProgramPage_FitsOneSheet()
    {
        var shots = Environment.GetEnvironmentVariable("VATOWIEC_PDF_SHOTS");
        await Parallel.ForEachAsync(Cases(), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (test, ct) =>
        {
            var html = await PrintEngine.Render(PrintKinds.Find(test.Kind)!.DefaultTemplate, test.Model, ct);
            var result = await PdfPrinter.Render(html);
            Assert.Null(result.Problem);
            if (shots is not null)
            {
                await File.WriteAllTextAsync(Path.Combine(shots, test.Name + ".html"), html, ct);
                await File.WriteAllBytesAsync(Path.Combine(shots, test.Name + ".pdf"), result.Content!, ct);
            }
            var expected = Sheet().Count(html) + (html.Contains("class=\"zestawienie osobno\"", StringComparison.Ordinal) ? 1 : 0);
            Assert.True(expected == Pages(result.Content!).Length, $"{test.Name}: stron {expected}, kartek {Pages(result.Content!).Length}");
        });
    }

    private static IEnumerable<(string Name, string Kind, PrintModel Model)> Cases()
    {
        foreach (var kind in new[] { PrintKindCodes.Kpir, PrintKindCodes.VatRegister, PrintKindCodes.VatRecords, PrintKindCodes.RevenueRecords })
            yield return ("proba-" + kind, kind, PrintKinds.Find(kind)!.Sample(Now));
        foreach (var year in new[] { 2025, 2026 })
            foreach (var (label, size) in new[] { ("krotkie", 1), ("mieszane", 5) })
                yield return ($"kpir-{year}-{label}", PrintKindCodes.Kpir, Kpir(year, size));
        yield return ("vat-male", PrintKindCodes.VatRegister, Vat(["K_19", "K_20"], 5));
        yield return ("vat-krotkie", PrintKindCodes.VatRegister, Vat(["K_19", "K_20"], 1));
        yield return ("vat-szerokie", PrintKindCodes.VatRegister, Vat(["K_10", "K_13", "K_15", "K_16", "K_17", "K_18", "K_19", "K_20"], 5));
        yield return ("ryczalt", PrintKindCodes.RevenueRecords, Revenue());
    }

    private static PrintModel Kpir(int year, int names)
    {
        var entries = Enumerable.Range(0, 180).Select(i =>
        {
            var sale = i % 3 != 0;
            return new KpirEntryItem(i + 1, 0, new KpirEntryDraft(year * 100 + 10 + i / 90, new DateOnly(year, 10 + i / 90, i % 28 + 1),
                KsefNumber: sale && year > 2025 ? $"0000000000-{year}1101-0000000000{i % 90 + 10}-{i % 90 + 10}" : null, ProofNumber: names == 1 ? $"FV {i}" : $"FV/{i + 1:0000}/{year}/ODDZIAŁ-{i % 7}",
                CounterpartyTaxId: i % 5 == 1 ? "DE000000000" : "0000000000", CounterpartyName: Names[i % names], CounterpartyAddress: names == 1 ? "Przykładowo" : "ul. Świętego Przykładowego 123/45, 00-001 Przykładowo Dolne",
                Description: names == 1 ? "Towar" : i % 11 == 0 ? "Zakup materiałów biurowych i eksploatacyjnych dla biura oraz magazynu — rozliczenie kwartalne" : "Sprzedaż usług",
                SalesRevenue: sale ? 98_765.43m : null, PurchaseGoods: sale ? null : 45_678.90m, OtherExpenses: i % 9 == 0 ? 12_345.67m : null,
                Notes: names > 1 && i % 13 == 0 ? "korekta do faktury z poprzedniego miesiąca" : null), "", i + 1, "FV");
        }).ToArray();
        return KpirPrintModel.Build(new(Company, year * 100 + 10, year * 100 + 11, entries, KpirTotals.Of([]), "Księga zawiera miesiące bez wpisów.", Now));
    }

    private static PrintModel Vat(string[] fields, int names)
    {
        var rows = Enumerable.Range(0, 150).Select(i =>
        {
            var amounts = fields.Select((f, n) => new VatRegisterAmountItem(f, 1_234_567.89m - n * 1000 - i)).ToArray();
            string[] markers = i % 6 == 0 ? ["GTU_01", "GTU_12", "TP", "MPP"] : [];
            return new VatEntryTableItem(i + 1, i + 1, VatRegisterSides.Sale, 1, "Sprzedaż krajowa", 202611 + i / 75, i % 75 + 1, null, "FS", names == 1 ? $"FS {i}" : $"FS/{i + 1:0000}/2026/ODDZIAŁ-{i % 7}",
                new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 2), null, Names[i % names], "0000000000", i % 8 == 0 ? VatEntryEventKinds.Correction : VatEntryEventKinds.Regular, i % 10 != 0,
                null, false, names > 1 && i % 12 == 0 ? "uwaga do wiersza, która ma kilka słów" : null, "", amounts, markers, VatEntryTableQuery.TaxOf(VatRegisterSides.Sale, amounts))
            { KsefNumber = $"0000000000-20261102-0000000000{i % 90 + 10}-{i % 90 + 10}" };
        }).ToArray();
        return VatRegisterPrintModel.Build(new(Company, VatRegisterSides.Sale, null, 202611, 202612, false, false, rows, Now));
    }

    private static PrintModel Revenue()
    {
        decimal[] rates = [17m, 15m, 14m, 12.5m, 12m, 10m, 8.5m, 5.5m, 3m];
        var entries = Enumerable.Range(0, 120).Select(i => new RevenueEntryItem(i + 1, 0, new(202611, new DateOnly(2026, 11, i % 28 + 1), [new(rates[i % rates.Length], 45_678.90m)],
            new DateOnly(2026, 11, i % 28 + 1), KpirEntryKinds.Regular, $"0000000000-20261102-0000000000{i % 90 + 10}-{i % 90 + 10}", $"FS/{i + 1:0000}/2026/ODDZIAŁ PRZYKŁADOWY", "0000000000",
            i % 7 == 0 ? "korekta do faktury z poprzedniego miesiąca" : null), "", i + 1, "FS")).ToArray();
        return RevenuePrintModel.Build(new(Company, 202611, 202611, entries, [], "Uwaga przykładowa.", Now));
    }
}
