using System.Text.Json.Nodes;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-083: szablony wydruków (Liquid) — szablony domyślne na danych przykładowych, filtry programu, kodowanie HTML,
// błędy składni i limity, podział księgi na strony z przeniesieniem (wzór 2020–2025 i od 2026). Dane fikcyjne.
public sealed class PrintTemplateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task DefaultTemplatesRenderSampleData()
    {
        foreach (var kind in PrintKinds.All)
        {
            Assert.Null(PrintEngine.SyntaxError(kind.DefaultTemplate));
            Assert.Contains("ZMIENNE", kind.Variables);
            var html = await PrintEngine.Render(kind.DefaultTemplate, kind.Sample(Now), CancellationToken.None);
            Assert.StartsWith("<!DOCTYPE html>", html.TrimStart());
            Assert.Contains("Jan Przykładowy", html);
        }
        var kpir = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.Kpir)!.DefaultTemplate, PrintKinds.Find(PrintKindCodes.Kpir)!.Sample(Now), CancellationToken.None);
        Assert.Contains("PODATKOWA KSIĘGA PRZYCHODÓW I ROZCHODÓW", kpir);
        Assert.Matches("Strona 1 z [2-9]<", kpir);
        Assert.Contains("Przeniesienie z poprzedniej strony", kpir);
        Assert.Contains("Podsumowanie miesiąca: styczeń 2026 (wpisów: 16)", kpir);
        Assert.Contains("numer identyfikujący fakturę", kpir);
        Assert.Contains("razem przychód (9+10)", kpir);
        Assert.Contains("1 010,00", kpir);
        Assert.Contains("14.12.2026 11:30", kpir);
        var inventory = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.KpirInventory)!.DefaultTemplate,
            PrintKinds.Find(PrintKindCodes.KpirInventory)!.Sample(Now), CancellationToken.None);
        Assert.Contains("Spis zakończono na pozycji 3.", inventory);
        Assert.Contains("towar obcy — własność: Klient Przykładowy", inventory);
        Assert.Contains("cena zakupu (koszt wytworzenia): 9,10; cena rynkowa niższa", inventory);
        Assert.Contains("612,38", inventory); // 525 + 99,88 − 12,50
        Assert.DoesNotContain("osób uczestniczących", inventory);
        var tax = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.IncomeTax)!.DefaultTemplate,
            PrintKinds.Find(PrintKindCodes.IncomeTax)!.Sample(Now), CancellationToken.None);
        Assert.Contains("Zaliczki na podatek dochodowy — 2026 r.", tax);
        Assert.Contains("niezapłacone zobowiązania: + 2 000,00", tax.Replace('\u00a0', ' ').Replace('\u202f', ' '));
        Assert.Contains("2 755,00", tax.Replace('\u00a0', ' ').Replace('\u202f', ' '));
        Assert.Contains("zapisane 14.12.2026, wersja 1, Anna Przykładowa", tax);
        Assert.Contains("niezapisane", tax);
        Assert.DoesNotContain("Urząd skarbowy", tax);
    }

    // ADR-085 §6: wzór ewidencji sumuje przychody od początku miesiąca, więc przeniesienie nie przechodzi między miesiącami.
    [Fact]
    public async Task RevenueRecords_PagesCarryWithinMonthOnly()
    {
        static RevenueEntryItem E(int lp, int period, params LumpSumAmount[] amounts) =>
            new(lp, null, new(period, new DateOnly(period / 100, period % 100, 3), amounts, ProofNumber: $"D{lp}"), "", lp);
        var model = RevenuePrintModel.Build(new(new("Firma <Fikcyjna>", null, "0000000000"), 202602, 202604,
            [E(4, 202602, new LumpSumAmount(8.5m, 100)), E(5, 202602, new LumpSumAmount(8.5m, 50), new LumpSumAmount(12, 10)), E(6, 202602, new LumpSumAmount(3, 5)), E(7, 202603, new LumpSumAmount(8.5m, -20))],
            [new(8.5m, 1_000)], null, Now));
        var pages = model.Pages!(new(2));
        Assert.Equal(4, pages.Count); // luty 2 strony, marzec 1, kwiecień bez wpisów 1
        static decimal Total(JsonNode? page, string sum) => (decimal)page![sum]!["ogolem"]!;
        Assert.Equal((160m, 0m, 160m), (Total(pages[0], "suma_strony"), Total(pages[0], "przeniesienie"), Total(pages[0], "od_poczatku_miesiaca")));
        Assert.Equal((5m, 160m, 165m), (Total(pages[1], "suma_strony"), Total(pages[1], "przeniesienie"), Total(pages[1], "od_poczatku_miesiaca")));
        Assert.Equal((false, true, 1_165m), ((bool)pages[0]!["koniec_miesiaca"]!, (bool)pages[1]!["koniec_miesiaca"]!, Total(pages[1], "od_poczatku_roku")));
        Assert.Equal((0m, -20m, 1_145m), (Total(pages[2], "przeniesienie"), Total(pages[2], "od_poczatku_miesiaca"), Total(pages[2], "od_poczatku_roku")));
        Assert.Equal((0, true), ((int)pages[3]!["liczba_wpisow"]!, (bool)pages[3]!["ostatnia"]!));
        Assert.Equal(1_130m, (decimal)model.Data["ewidencja"]!["od_poczatku_roku"]!["kwoty"]!["stawka_8_5"]!);
        Assert.Equal((13, "8,5%"), model.Data["ewidencja"]!["kolumny"]!.AsArray().Where(x => (string)x!["klucz"]! == "stawka_8_5").Select(x => ((int)x!["numer"]!, (string)x["stawka"]!)).Single());

        var html = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.RevenueRecords)!.DefaultTemplate, model, CancellationToken.None);
        Assert.Contains("EWIDENCJA PRZYCHODÓW", html);
        Assert.Contains("Firma &lt;Fikcyjna&gt;", html);
        Assert.Contains("Brak przychodów w tym miesiącu.", html);
        Assert.Contains("<th>16</th><th>17</th>", html);
        Assert.Throws<PrintTemplateException>(() => RevenuePrintModel.Build(new(new(null, null, null), 201712, 201712, [], [], null, Now)));
    }

    [Fact]
    public async Task LumpSum_YearSummaryFollowsLastPeriod()
    {
        var kind = PrintKinds.Find(PrintKindCodes.LumpSum)!;
        var model = kind.Sample(Now);
        var summary = model.Data["zestawienie"]!;
        // Najem 108 000 zł: do 100 000 zł 8,5%, nadwyżka 12,5%; działalność 12% i 8,5%.
        Assert.Equal((true, "12.2026", 120_000m, 108_000m, 4), ((bool)summary["caly_rok"]!, (string)summary["do_miesiaca"]!, (decimal)summary["przychody_z_dzialalnosci"]!,
            (decimal)summary["najem"]!, summary["stawki"]!.AsArray().Count));
        Assert.Equal((decimal)summary["ryczalt"]!, (decimal)model.Data["rozliczenie"]!["ryczalt_razem"]!);
        var html = await PrintEngine.Render(kind.DefaultTemplate, model, CancellationToken.None);
        Assert.Contains("Zestawienie roczne do PIT-28 za 2026 r.", html);
        Assert.Contains("zapisane 14.12.2026, wersja 1, Anna Przykładowa", html);
        Assert.Contains("inne odliczenia: 1 200,00", html);

        var empty = LumpSumPrintModel.Build(new(new(null, null, null), "Jan Fikcyjny", null, null,
            new(2026, [], 1, AdvancePaymentModes.Monthly, "RYC-2026-1", "źródło", [], null, null, [], [], []), Now));
        Assert.DoesNotContain("PIT-28", await PrintEngine.Render(kind.DefaultTemplate, empty, CancellationToken.None));
    }

    // ADR-087 §8: siedem wydruków środków trwałych na danych przykładowych (maszyna, samochód ponad limit sprzedany w czerwcu, wyposażenie).
    [Fact]
    public async Task Assets_RegisterYearPlanAndDocuments()
    {
        static async Task<(JsonObject Data, string Html)> Render(string code)
        {
            var kind = PrintKinds.Find(code)!;
            var model = kind.Sample(Now);
            return (model.Data, await PrintEngine.Render(kind.DefaultTemplate, model, CancellationToken.None));
        }
        static decimal Money(JsonNode? x) => (decimal)x!;

        var (data, html) = await Render(PrintKindCodes.AssetRegister);
        var register = data["ewidencja"]!;
        var rows = register["srodki"]!.AsArray();
        Assert.Equal(["001", "002"], rows.Select(x => (string)x!["nr_inwentarzowy"]!)); // wyposażenie jest osobno
        Assert.Equal((420m * 9, 36_000m - 420 * 9, "11.2026"), (Money(rows[0]!["odpisy_roku"]), Money(rows[0]!["netto"]), (string)rows[0]!["niezatwierdzone_od"]!));
        Assert.Equal((200_000m, "20.06.2026", "Sprzedaż"), (Money(rows[1]!["umorzenie"]), (string)rows[1]!["data_wykreslenia"]!, (string)rows[1]!["przyczyna_wykreslenia"]!));
        Assert.Equal(200_000m + 420 * 9, Money(register["umorzenie"]));
        Assert.Contains("odpisy niezatwierdzone od 11.2026", html);

        (data, html) = await Render(PrintKindCodes.AssetYear);
        var table = data["tabela"]!;
        Assert.Equal(12, table["miesiace"]!.AsArray().Count);
        Assert.Equal((420m * 11, true), (Money(table["srodki"]![0]!["razem"]), (bool)table["sa_niezatwierdzone"]!));
        Assert.Equal((420m + 3_333.33m, 420m + 1_666.67m), (Money(table["miesiace"]![2]!["kwota"]), Money(table["miesiace"]![2]!["koszt"])));
        Assert.Equal(table["miesiace"]!.AsArray().Sum(x => Money(x!["kwota"])), Money(table["razem"]));
        Assert.Contains("<i>420,00*</i>", html);

        (data, html) = await Render(PrintKindCodes.AssetPlan);
        Assert.Equal(36_000m, Money(data["plan"]!["razem"]));
        Assert.Contains("Razem 2026 r.", html);
        (data, html) = await Render(PrintKindCodes.AssetEquipment);
        Assert.Equal(("003", 899.99m), ((string)Assert.Single(data["ewidencja"]!["srodki"]!.AsArray())!["nr_inwentarzowy"]!, Money(data["ewidencja"]!["wartosc_poczatkowa"])));
        Assert.Contains("Wiertarka przykładowa", html);
        (_, html) = await Render(PrintKindCodes.AssetStatement);
        Assert.Contains("Do księgi przychodów i rozchodów: 2 086,67 zł.", html);
        (_, html) = await Render(PrintKindCodes.AssetAcceptance);
        Assert.Contains("OT — przyjęcie środka do używania nr OT 1/2026", html);
        Assert.Contains("Transport", html);
        (data, html) = await Render(PrintKindCodes.AssetDisposal);
        // Odpisy od marca do czerwca po 3 333,33 zł; reszta niezamortyzowana, z niej koszt tylko do limitu samochodu (razem dokładnie 100 000 zł).
        Assert.Equal((200_000m - 4 * 3_333.33m, 100_000m - 6_666.66m), (Money(data["wykreslenie"]!["niezamortyzowane"]), Money(data["wykreslenie"]!["niezamortyzowane_koszt"])));
        Assert.Contains("LT — sprzedaż środka", html);
        Assert.All(PrintKinds.All.Where(x => x.Code.StartsWith("asset-", StringComparison.Ordinal)), x => Assert.Contains("firma.nazwa", x.Variables));
    }

    // ADR-088 §8: liczby podsumowania pochodzą wprost z podglądu pliku; korekta i uwagi wstrzymujące są widoczne.
    [Fact]
    public async Task JpkLedgerSummary_ShowsIncomeRemarksAndCorrection()
    {
        var kind = PrintKinds.Find(PrintKindCodes.JpkLedger)!;
        var html = await PrintEngine.Render(kind.DefaultTemplate, kind.Sample(Now), CancellationToken.None);
        Assert.Contains("Podsumowanie pliku JPK_PKPIR", html);
        Assert.Contains("76 500,00", html);
        Assert.Contains("zaliczek za 12.2026", html);
        Assert.DoesNotContain("Plik jeszcze nie może powstać", html);
        Assert.DoesNotContain("Zmiany w stosunku", html);
        var assets = new JpkLedgerPreview(JpkLedgerKinds.Assets, "JPK_ST (1)", true, new(2026, 3, 1), new(2026, 5, 31), 0, IncomeTaxForms.Linear, 2, 5_000m, 120m, null, 0, false, new(),
            null, null, [new("dodany", "nr <1>")], 1, 0, [new(JpkLedgerRemarkKinds.Blocking, "Brak symbolu.", "001")], null);
        html = await PrintEngine.Render(kind.DefaultTemplate, JpkLedgerPrintModel.Build(new(new("Firma Fikcyjna", null, null), assets, "ABC.1", Now)), CancellationToken.None);
        foreach (var text in new[] { "na żądanie urzędu", "ABC.1", "01.03.2026 – 31.05.2026", "120,00", "nr &lt;1&gt;", "do poprawy", "Plik jeszcze nie może powstać" }) Assert.Contains(text, html);
        Assert.DoesNotContain("Obliczenie dochodu", html);
    }

    // ADR-111 §9: nazwa programu oraz data i godzina znikają niezależnie od siebie, numery stron zostają — we wszystkich szablonach programu.
    [Fact]
    public async Task Footer_HasTwoIndependentPartsInEveryPrint()
    {
        foreach (var kind in PrintKinds.All)
        {
            Assert.Contains("wydruk.stopka", kind.Variables);
            var sample = kind.Sample(Now);
            var at = $"{sample.Data["wydruk"]!["data"]} {sample.Data["wydruk"]!["godzina"]}";
            var shown = await PrintEngine.Render(kind.DefaultTemplate, sample, CancellationToken.None);
            Assert.Contains("Wydruk z programu VATowiec, " + at, shown);
            foreach (var (program, date) in new[] { (true, false), (false, true), (false, false) })
            {
                PrintFooter.Set(sample.Data["wydruk"]!, new(program, date));
                var html = await PrintEngine.Render(kind.DefaultTemplate, sample, CancellationToken.None);
                Assert.Equal(program, html.Contains("Wydruk z programu VATowiec"));
                Assert.Equal(date, html.Contains(at));
                Assert.Equal(date && !program, html.Contains("Data wydruku: " + at));
                Assert.Equal(shown.Contains("Strona 1 z"), html.Contains("Strona 1 z"));
            }
        }
    }

    // Własny szablon ma zdanie wpisane wprost: sprzed ustawienia — bez warunku, z 0.2.7 — z warunkiem wydruk.stopka. Pełna stopka nie zmienia go wcale.
    [Theory]
    [InlineData("<p>Strona 1. Wydruk z programu {{ wydruk.program }}, {{ wydruk.data }} {{ wydruk.godzina }}.</p>", "DATA GODZ.", ".")]
    [InlineData("<p>Strona 1. Wydruk z programu VATowiec, {{wydruk.data}}</p>", "DATA", "")]
    [InlineData("<p>Strona 1. {% if wydruk.stopka %}Wydruk z programu {{ wydruk.program }}, {{ wydruk.data }} {{ wydruk.godzina }}{% endif %}</p>", "DATA GODZ", "")]
    [InlineData("<p>Strona 1. {% if wydruk.stopka %}{{ wydruk.napis }}{% endif %}</p>", "DATA GODZ", "")]
    public async Task Footer_OfOwnTemplate_FollowsSettings(string own, string full, string dot)
    {
        var model = PrintKinds.Find(PrintKindCodes.Kpir)!.Sample(Now);
        var print = model.Data["wydruk"]!;
        string At(string text) => text.Replace("DATA", (string)print["data"]!).Replace("GODZ", (string)print["godzina"]!);
        async Task<string> With(bool program, bool date) { PrintFooter.Set(print, new(program, date)); return await PrintEngine.Render(own, model, CancellationToken.None); }
        Assert.Equal(At($"<p>Strona 1. Wydruk z programu VATowiec, {full}</p>"), await With(true, true));
        Assert.Equal($"<p>Strona 1. Wydruk z programu VATowiec{dot}</p>", await With(true, false));
        Assert.Equal(At($"<p>Strona 1. Data wydruku: DATA GODZ{dot}</p>"), await With(false, true));
        Assert.Equal("<p>Strona 1. </p>", await With(false, false));
    }

    [Fact]
    public void Footer_SettingIsReadBack_AndOldValueHidesBoth()
    {
        foreach (var parts in new PrintFooterParts[] { new(true, true), new(true, false), new(false, true), new(false, false) }) Assert.Equal(parts, PrintFooter.Parse(PrintFooter.Text(parts)));
        Assert.Equal(new(false, false), PrintFooter.Parse("nie")); // zapis z 0.2.7
        Assert.Null(PrintFooter.Text(PrintFooterParts.All));
    }

    // ADR-111 §7: szacowanie wysokości wierszy i opis kolumn w szablonie.
    [Fact]
    public async Task PageLayout_EstimatesLinesAndStartsNewPageInTime()
    {
        Assert.Equal(0, PageColumn.TextLines(" ", 10));
        Assert.Equal(1, PageColumn.TextLines("Jan Przykładowy", 10));
        Assert.Equal(2, PageColumn.TextLines("Jan Przykładowy", 6));
        Assert.Equal(2, PageColumn.TextLines("a\nb", 10));
        Assert.True(PageColumn.TextLines(new string('W', 40), 10) >= 4);

        var columns = PageLayout.ParseColumns("nr_dowodu+nr_ksef:6=42.5; opis=20");
        Assert.Equal(2, columns.Length);
        Assert.Equal(42.5m, columns[0].Width);
        Assert.Equal([("nr_dowodu", null), ("nr_ksef", 6m)], columns[0].Parts);
        foreach (var wrong in new[] { "opis", "opis=x", "opis=0", "=20", "opis:y=20" })
            Assert.Contains("nie rozumiem opisu kolumny", Assert.Throws<PrintTemplateException>(() => PageLayout.ParseColumns(wrong)).Message);

        // 100 mm miejsca: wiersze jednoliniowe według liczby i wysokości; wiersz wyższy od kartki dostaje własną stronę.
        var layout = new PageLayout(1000, false, 100, 7, PageLayout.ParseColumns("opis=20"));
        var row = new JsonObject { ["opis"] = "krótki" };
        var space = new PageSpace(layout);
        var count = 0;
        while (space.Fits(row)) { space.Add(row); count++; }
        Assert.Equal((int)(100 / layout.RowHeight(row)), count);
        Assert.False(space.FitsSummary(1) && space.Left < layout.Lines(1));
        space.NewPage();
        Assert.True(space.Fits(new JsonObject { ["opis"] = string.Join(' ', Enumerable.Repeat("długi", 500)) }));
        Assert.Null(new PageSpace(new PageLayout(5)).Left);

        // Własny szablon bez wysokości dzieli się jak dawniej, a błąd w opisie kolumn jest pokazany po polsku.
        var sample = PrintKinds.Find(PrintKindCodes.Kpir)!.Sample(Now);
        Assert.Equal("5", await PrintEngine.Render("{% assign s = ksiega | strony: 5 %}{{ s[0].liczba_wpisow }}", sample, CancellationToken.None));
        Assert.Contains("nie rozumiem opisu kolumny „opis”", (await Assert.ThrowsAsync<PrintTemplateException>(() =>
            PrintEngine.Render("{% assign s = ksiega | strony: 5, wysokosc: 100, kolumny: 'opis' %}", sample, CancellationToken.None))).Message);
    }

    [Fact]
    public async Task FiltersEncodingErrorsAndLimits()
    {
        var model = new PrintModel(new JsonObject { ["a"] = 1234.5m, ["b"] = null, ["q"] = 12.5m, ["t"] = "<b>Fikcyjna & Spółka</b>" });
        Assert.Equal("1 234,50||12,5|1 234,500|&lt;b&gt;Fikcyjna &amp; Spółka&lt;/b&gt;",
            await PrintEngine.Render("{{ a | kwota }}|{{ b | kwota }}|{{ q | ilosc }}|{{ a | liczba: 3 }}|{{ t }}", model, CancellationToken.None));
        Assert.Equal("<b>x</b>", await PrintEngine.Render("<b>x</b>", model, CancellationToken.None));
        Assert.Contains("Błąd składni", PrintEngine.SyntaxError("{% for x in a %}"));
        Assert.Equal("Szablon jest pusty.", PrintEngine.SyntaxError(" "));
        Assert.Contains("za długi", PrintEngine.SyntaxError(new string('x', PrintEngine.MaxTemplateLength + 1)));
        await Assert.ThrowsAsync<PrintTemplateException>(() => PrintEngine.Render("{% for x in a %}", model, CancellationToken.None));
        // Nieskończona pętla kończy się limitem silnika, nie zawieszeniem serwera.
        await Assert.ThrowsAsync<PrintTemplateException>(() => PrintEngine.Render(
            "{% for i in (1..100000000) %}{% for j in (1..100000000) %}x{% endfor %}{% endfor %}", model, CancellationToken.None));
        // Filtr stron bez danych stron (inny wydruk) — pusta lista.
        Assert.Equal("0", await PrintEngine.Render("{% assign s = a | strony: 5 %}{{ s.size }}", model, CancellationToken.None));
    }

    [Fact]
    public async Task KpirPagesCarryOverAndLayouts()
    {
        KpirEntryItem E(int lp, int period, decimal sale, decimal cost) =>
            new(lp, lp, new KpirEntryDraft(period, new DateOnly(period / 100, period % 100, 1), ProofNumber: $"D{lp}",
                SalesRevenue: sale, OtherExpenses: cost), "", lp, "FS");
        var before = KpirTotals.Of([new KpirEntryDraft(202501, null, SalesRevenue: 100m, OtherExpenses: 10m)]);
        var entries = new[] { E(5, 202503, 10m, 1m), E(6, 202503, 20m, 2m), E(7, 202503, 30m, 3m), E(8, 202504, 40m, 4m) };
        var model = KpirPrintModel.Build(new(new PrintCompany("Firma Fikcyjna", "ul. Fikcyjna 1", null), 202503, 202505, entries, before, null, Now));
        var book = model.Data["ksiega"]!;
        Assert.Equal((17, false, 7, (int?)null), ((int)book["wzor"]!["liczba_kolumn"]!, (bool)book["wzor"]!["ksef"]!,
            (int)book["kolumny"]!["sprzedaz"]!, (int?)book["kolumny"]!["ksef"]));
        Assert.Equal(200m, (decimal)book["od_poczatku_roku"]!["sprzedaz"]!);
        Assert.Equal(3, book["miesiace"]!.AsArray().Count);

        var pages = model.Pages!(new(2));
        Assert.Equal(2, pages.Count);
        var first = pages[0]!;
        Assert.Equal((2, 30m, 100m, 130m), ((int)first["liczba_wpisow"]!, (decimal)first["suma_strony"]!["sprzedaz"]!,
            (decimal)first["przeniesienie"]!["sprzedaz"]!, (decimal)first["razem_od_poczatku_roku"]!["sprzedaz"]!));
        var second = pages[1]!;
        Assert.Equal((130m, 200m, true), ((decimal)second["przeniesienie"]!["sprzedaz"]!, (decimal)second["razem_od_poczatku_roku"]!["sprzedaz"]!,
            (bool)second["ostatnia"]!));
        // Druga strona: wpis 7, podsumowanie marca, wpis 8, podsumowanie kwietnia, podsumowanie maja (bez wpisów).
        Assert.Equal(["wpis", "miesiac", "wpis", "miesiac", "miesiac"], second["wiersze"]!.AsArray().Select(x => (string)x!["rodzaj_wiersza"]!));
        var march = second["wiersze"]![1]!;
        Assert.Equal((60m, 160m, 100m), ((decimal)march["suma"]!["sprzedaz"]!, (decimal)march["od_poczatku_roku"]!["sprzedaz"]!,
            (decimal)march["od_poczatku_roku_poprzednio"]!["sprzedaz"]!));
        Assert.Equal(3, model.Pages!(new(100, true)).Count); // każdy miesiąc od nowej strony
        Assert.Single(model.Pages!(new(0)));

        var layout2026 = KpirPrintModel.Build(new(new PrintCompany(null, null, null), 202601, 202601, [], KpirTotals.Of([]), "uwaga", Now));
        Assert.Equal((19, true, 9, 3), ((int)layout2026.Data["ksiega"]!["wzor"]!["liczba_kolumn"]!, (bool)layout2026.Data["ksiega"]!["wzor"]!["ksef"]!,
            (int)layout2026.Data["ksiega"]!["kolumny"]!["sprzedaz"]!, (int)layout2026.Data["ksiega"]!["kolumny"]!["ksef"]!));
        var html = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.Kpir)!.DefaultTemplate, model, CancellationToken.None);
        Assert.DoesNotContain("Krajowego Systemu e-Faktur", html);
        Assert.Contains("razem przychód (7+8)", html);
        Assert.Contains("Podsumowanie miesiąca: maj 2025 (wpisów: 0)", html);
        Assert.Throws<PrintTemplateException>(() => KpirPrintModel.Build(new(new PrintCompany(null, null, null), 201912, 201912, [], KpirTotals.Of([]), null, Now)));
    }

    [Fact]
    public async Task VatRegisterPagesSumsWithoutFpAndUsedColumns()
    {
        VatEntryTableItem E(int id, int period, int? lp, VatRegisterAmountItem[] amounts, params string[] markers) =>
            new(id, id, VatRegisterSides.Sale, 1, "Sprzedaż", period, lp, null, "FS", $"FS {id}", new DateOnly(period / 100, period % 100, 2),
                new DateOnly(period / 100, period % 100, 1), null, "Odbiorca <Fikcyjny>", "0000000000", VatEntryEventKinds.Regular, lp is not null, null,
                false, null, "", amounts, markers, VatEntryTableQuery.TaxOf(VatRegisterSides.Sale, amounts));
        var rows = new[]
        {
            E(1, 202601, 1, [new("K_19", 100m), new("K_20", 23m)]),
            E(2, 202601, 2, [new("K_19", 50m), new("K_20", 11.5m)], "FP"),
            E(3, 202601, 3, [new("K_17", 10m), new("K_18", 0.8m)], "GTU_12"),
            E(4, 202602, 1, [new("K_19", 200m), new("K_20", 46m)]),
        };
        var model = VatRegisterPrintModel.Build(new(new PrintCompany("Firma Fikcyjna", null, "0000000000"), VatRegisterSides.Sale, null, 202601, 202602,
            false, false, rows, Now));
        var register = model.Data["ewidencja"]!;
        // Kolumny: tylko użyte pola, w kolejności JPK; sumy bez wiersza FP.
        Assert.Equal(["K_17", "K_18", "K_19", "K_20"], register["kolumny"]!.AsArray().Select(x => (string)x!["pole"]!));
        Assert.Equal((300m, 69.8m, 310m, 4), ((decimal)register["suma"]!["kwoty"]!["K_19"]!, (decimal)register["suma"]!["podatek"]!,
            (decimal)register["suma"]!["netto"]!, (int)register["liczba_wierszy"]!));
        Assert.Null(register["suma"]!["kwoty"]!["K_15"]);
        Assert.Equal(2, register["miesiace"]!.AsArray().Count);

        var pages = model.Pages!(new(2));
        Assert.Equal(2, pages.Count);
        Assert.Equal(["wpis", "wpis"], pages[0]!["wiersze"]!.AsArray().Select(x => (string)x!["rodzaj_wiersza"]!));
        Assert.Equal((100m, 0m), ((decimal)pages[0]!["suma_strony"]!["kwoty"]!["K_19"]!, (decimal)pages[0]!["przeniesienie"]!["podatek"]!));
        // Druga strona: wiersz 3, podsumowanie stycznia, wiersz 4, podsumowanie lutego; przeniesienie bez FP.
        Assert.Equal(["wpis", "miesiac", "wpis", "miesiac"], pages[1]!["wiersze"]!.AsArray().Select(x => (string)x!["rodzaj_wiersza"]!));
        Assert.Equal((23m, 69.8m, 23.8m), ((decimal)pages[1]!["przeniesienie"]!["podatek"]!, (decimal)pages[1]!["razem"]!["podatek"]!,
            (decimal)pages[1]!["wiersze"]![1]!["suma"]!["podatek"]!));
        Assert.Equal(2, model.Pages!(new(100, true)).Count); // każdy miesiąc od nowej strony

        // Inna kolejność (miesiące przemieszane) — bez podsumowań miesięcy na stronach.
        var mixed = VatRegisterPrintModel.Build(new(new PrintCompany(null, null, null), VatRegisterSides.Sale, "Sprzedaż", 202601, 202602, true, true,
            [rows[0], rows[3], rows[2]], Now));
        Assert.False((bool)mixed.Data["ewidencja"]!["miesiace_w_blokach"]!);
        Assert.All(mixed.Pages!(new(10))[0]!["wiersze"]!.AsArray(), x => Assert.Equal("wpis", (string)x!["rodzaj_wiersza"]!));

        var html = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.VatRegister)!.DefaultTemplate, model, CancellationToken.None);
        Assert.Contains("Ewidencja sprzedaży VAT — styczeń 2026 – luty 2026", html);
        Assert.Contains("Netto 23%", html);
        Assert.Contains("Odbiorca &lt;Fikcyjny&gt;", html);
        Assert.Contains("(poza sumami)", html);
        Assert.Contains("Razem styczeń 2026 (wierszy: 3)", html);
        Assert.Contains("Zestawienie pól ewidencji", html);
        Assert.Contains("69,80", html);
        Assert.DoesNotContain("Netto 5%", html);
        Assert.DoesNotContain("według stawek", html);

        // Miesiące sprzed JPK_V7 (import historii, ADR-080): zamiast pól JPK kwoty według stawek.
        var archive = VatRegisterPrintModel.Build(new(new PrintCompany(null, null, null), VatRegisterSides.Sale, null, 201905, 201905, false, false,
            [E(5, 201905, null, []) with { RateNet = 1000m, RateVat = 230m }, E(6, 201905, null, []) with { RateNet = 50m, RateVat = 4m }], Now));
        Assert.Equal((true, 1050m, 234m), ((bool)archive.Data["ewidencja"]!["wedlug_stawek"]!, (decimal)archive.Data["ewidencja"]!["suma"]!["netto_wedlug_stawek"]!,
            (decimal)archive.Data["ewidencja"]!["suma"]!["vat_wedlug_stawek"]!));
        var old = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.VatRegister)!.DefaultTemplate, archive, CancellationToken.None);
        Assert.Contains("według stawek", old);
        Assert.Contains("234,00", old);

        var purchase = VatRegisterPrintModel.Build(new(new PrintCompany(null, null, null), VatRegisterSides.Purchase, "Zakup", 202601, 202601, false, false, [], Now));
        var empty = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.VatRegister)!.DefaultTemplate, purchase, CancellationToken.None);
        Assert.Contains("Ewidencja zakupu VAT", empty);
        Assert.Contains("Brak wierszy ewidencji", empty);
        Assert.Contains("VAT naliczony razem", empty);
    }

    [Fact]
    public async Task VatRecordsBothSidesAndDeclarationLikeJpk()
    {
        VatEntryTableItem E(int id, string side, bool jpk, VatRegisterAmountItem[] amounts, params string[] markers) =>
            new(id, id, side, 1, side == VatRegisterSides.Sale ? "Sprzedaż" : "Zakup 0%", 202603, jpk ? id : null, null, "FV", $"FV {id}", new DateOnly(2026, 3, 2),
                new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 3), "Kontrahent Fikcyjny", "0000000000", VatEntryEventKinds.Regular, jpk, null, false, null, "",
                amounts, markers, VatEntryTableQuery.TaxOf(side, amounts));
        VatEntryTableItem[] sales =
        [
            E(1, VatRegisterSides.Sale, true, [new("K_19", 100.40m), new("K_20", 23.09m)]),
            E(2, VatRegisterSides.Sale, true, [new("K_19", 50m), new("K_20", 11.5m)], "FP"),
            E(3, VatRegisterSides.Sale, true, [new("K_17", 10m), new("K_18", 0.8m)]),
        ];
        VatEntryTableItem[] purchases =
        [
            E(4, VatRegisterSides.Purchase, true, [new("K_42", 200.5m), new("K_43", 46.12m)]),
            E(5, VatRegisterSides.Purchase, false, [new("K_42", 1000m), new("K_43", 230m)]),
        ];
        var model = VatRecordsPrintModel.Build(new(new PrintCompany("Firma Fikcyjna", null, "0000000000"), 202603, 202603, sales, purchases, Now));
        // Pola deklaracji jak w generatorze JPK: bez FP i wierszy poza JPK, każde pole zaokrąglone do pełnych złotych.
        var declaration = model.Data["deklaracja"]!;
        long P(string field) => (long)declaration["kwoty"]![field]!;
        Assert.Equal((10L, 1L, 100L, 23L, 110L, 24L), (P("P_17"), P("P_18"), P("P_19"), P("P_20"), P("P_37"), P("P_38")));
        Assert.Equal((201L, 46L, 46L, -22L), (P("P_42"), P("P_43"), P("P_48"), (long)declaration["roznica"]!));
        Assert.Null(declaration["kwoty"]!["P_39"]);
        Assert.Null(declaration["kwoty"]!["P_51"]);
        Assert.Equal((3, 1, 1), ((int)declaration["wiersze_sprzedazy"]!, (int)declaration["wiersze_zakupu"]!, (int)declaration["wiersze_poza_jpk"]!));
        Assert.Equal(VatRecordsPrintModel.Declaration(sales, purchases)["P_38"], P("P_38"));
        // Sumy części: bez FP, z wierszem poza JPK (jak sumy ekranu).
        Assert.Equal(276.12m, (decimal)model.Data["zakup"]!["suma"]!["kwoty"]!["K_43"]!);

        var html = await PrintEngine.Render(PrintKinds.Find(PrintKindCodes.VatRecords)!.DefaultTemplate, model, CancellationToken.None);
        Assert.Contains("Ewidencja sprzedaży VAT — marzec 2026", html);
        Assert.Contains("Ewidencja zakupu VAT — marzec 2026", html);
        Assert.Contains("Ewidencja zakupu VAT — strona 1 z 1", html);
        Assert.Contains("Podsumowanie ewidencji VAT — marzec 2026", html);
        Assert.Contains("(poza JPK — rejestr Zakup 0%)", html);
        Assert.Contains("<td class=\"n\">-22</td>", html);
        // Podział na strony osobno dla każdej części; filtr bez danych stron — pusta lista.
        Assert.Equal("2|1", await PrintEngine.Render("{% assign a = sprzedaz | strony: 2 %}{% assign b = zakup | strony: 2 %}{{ a.size }}|{{ b.size }}",
            model, CancellationToken.None));
        Assert.Equal("0", await PrintEngine.Render("{% assign a = firma | strony: 2 %}{{ a.size }}", model, CancellationToken.None));
    }
}
