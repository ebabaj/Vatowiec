using System.Reflection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083: rodzaj wydruku — szablon domyślny i opis zmiennych wbudowane w program (Printing/Templates), dane przykładowe
// (fikcyjne) do podglądu i sprawdzenia szablonu przed zapisem. Nowy wydruk programu dopisujemy tutaj.
public sealed record PrintKind(string Code, string Name, string Description, Func<DateTimeOffset, PrintModel> Sample, string? SharedVariables = null)
{
    public string DefaultTemplate => PrintKinds.Resource(Code + ".liquid");
    // Wydruki jednego obszaru mają wspólny opis powtarzających się zmiennych (SharedVariables).
    public string Variables => PrintKinds.Resource(Code + ".zmienne.txt") + (SharedVariables is null ? "" : "\n" + PrintKinds.Resource(SharedVariables + ".zmienne.txt"));
}

public static class PrintKinds
{
    private static readonly PrintCompany SampleCompany = new("Jan Przykładowy — Usługi Przykładowe", "ul. Przykładowa 1, 00-001 Przykładowo", "0000000000");

    public static readonly PrintKind[] All =
    [
        new(PrintKindCodes.Kpir, "Księga przychodów i rozchodów",
            "Wydruk podatkowej księgi przychodów i rozchodów według wzoru roku: strona tytułowa, strony z sumą strony, przeniesieniem i razem od początku roku, podsumowania miesięcy.",
            KpirSample),
        new(PrintKindCodes.KpirInventory, "Spis z natury",
            "Arkusz spisu z natury (remanentu) do podpisu: dane właściciela, pozycje z ilością, ceną i wartością, pomniejszenia, łączna wartość, klauzula „Spis zakończono na pozycji …”.",
            InventorySample),
        new(PrintKindCodes.VatRegister, "Rejestr VAT",
            "Wydruk ewidencji sprzedaży albo zakupu VAT z ekranu „Rejestry VAT” (rejestr, miesiące, filtry i kolejność jak na ekranie): kolumny kwot użytych pól, suma strony, przeniesienie, podsumowania miesięcy i zestawienie pól.",
            VatRegisterSample),
        new(PrintKindCodes.VatRecords, "Ewidencja VAT (sprzedaż i zakup)",
            "Wydruk całej ewidencji VAT wybranych miesięcy: ewidencja sprzedaży i zakupu wszystkich rejestrów w kolejności pliku JPK, sumy stron i miesięcy oraz podsumowanie pól części deklaracyjnej JPK_V7 (w pełnych złotych, jak w pliku).",
            VatRecordsSample),
        new(PrintKindCodes.IncomeTax, "Zaliczki na podatek dochodowy",
            "Rozliczenie podatnika (właściciela) za rok: przychody, koszty, odliczenia, podstawa, podatek i zaliczka każdego okresu, z kwotami do wpłaty, terminami i wpłatami.",
            IncomeTaxSample),
        new(PrintKindCodes.RevenueRecords, "Ewidencja przychodów (ryczałt)",
            "Wydruk ewidencji przychodów według wzoru od 2026 r.: strona tytułowa, kwoty według stawek ryczałtu, podsumowanie strony, przeniesienie i suma od początku miesiąca (każdy miesiąc od nowej strony).",
            RevenueSample),
        new(PrintKindCodes.LumpSum, "Ryczałt — rozliczenie roku",
            "Rozliczenie ryczałtu podatnika (właściciela) za rok: okresy z kwotami do wpłaty, zestawienie roczne według stawek do przepisania do PIT-28, najem prywatny, korekty i wpłaty.",
            LumpSumSample),
        new(PrintKindCodes.JpkLedger, "Podsumowanie pliku JPK",
            "Jednostronicowe podsumowanie pliku JPK_PKPIR, JPK_EWP albo JPK_ST: okres, cel, liczby z pliku, obliczenie dochodu, uwagi i różnice korekty.",
            JpkLedgerSample),
        new(PrintKindCodes.AssetRegister, "Ewidencja środków trwałych",
            "Ewidencja (na ryczałcie: wykaz) środków trwałych oraz wartości niematerialnych i prawnych za rok: dane nabycia, wartość, stawka, odpisy roku i od początku, data i przyczyna wykreślenia.",
            now => AssetPrintModel.Register(SampleCompany, 2026, SampleAssets(), now), "asset"),
        new(PrintKindCodes.AssetEquipment, "Ewidencja wyposażenia", "Lista wyposażenia z datami, dokumentami nabycia, wartością i miejscem używania.",
            now => AssetPrintModel.Equipment(SampleCompany, SampleAssets(), 202612, now), "asset"),
        new(PrintKindCodes.AssetYear, "Tabela odpisów amortyzacyjnych roku", "Odpisy każdego środka miesiąc po miesiącu; odpisy z planu, jeszcze niezatwierdzone, są oznaczone.",
            now => AssetPrintModel.Year(SampleCompany, 2026, SampleAssets(), now), "asset"),
        new(PrintKindCodes.AssetPlan, "Plan odpisów środka", "Odpisy jednego środka od przyjęcia do końca amortyzacji, z podsumowaniem lat.",
            now => AssetPrintModel.Plan(SampleCompany, SampleAssets()[0], 202612, now), "asset"),
        new(PrintKindCodes.AssetStatement, "Zestawienie odpisów miesiąca", "Dowód księgowy odpisów amortyzacyjnych miesiąca albo ich korekty — podstawa wpisu w księdze.",
            AssetStatementSample),
        new(PrintKindCodes.AssetAcceptance, "OT — przyjęcie środka", "Dokument przyjęcia środka trwałego albo wyposażenia do używania, do podpisu.",
            now => AssetPrintModel.Acceptance(SampleCompany, SampleAssets()[0], now), "asset"),
        new(PrintKindCodes.AssetDisposal, "LT — likwidacja środka", "Dokument likwidacji, sprzedaży albo innego zakończenia używania środka, do podpisu.",
            now => AssetPrintModel.Disposal(SampleCompany, SampleAssets()[1], now), "asset"),
    ];

    public static PrintKind? Find(string? code) => All.FirstOrDefault(x => x.Code == code);

    internal static string Resource(string name)
    {
        var assembly = typeof(PrintKinds).Assembly;
        var full = assembly.GetManifestResourceNames().Single(x => x.EndsWith(".Printing.Templates." + name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(full)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static PrintModel KpirSample(DateTimeOffset now)
    {
        var entries = new List<KpirEntryItem>();
        var lp = 0;
        for (var month = 1; month <= 2; month++)
            for (var day = 1; day <= 16; day++)
            {
                var sale = day % 3 != 0;
                var draft = new KpirEntryDraft(202600 + month, new DateOnly(2026, month, day),
                    KsefNumber: sale ? $"0000000000-202601{day:00}-0000000000{day:00}-{day:00}" : null,
                    ProofNumber: sale ? $"FS {++lp}/{month:00}/2026" : $"FZ {day}/2026",
                    CounterpartyTaxId: "0000000000", CounterpartyName: sale ? "Odbiorca Przykładowy Sp. z o.o." : "Dostawca Przykładowy",
                    CounterpartyAddress: "ul. Testowa 2, 00-002 Przykładowo", Description: sale ? "Sprzedaż usług" : "Zakup materiałów biurowych",
                    SalesRevenue: sale ? 1000m + day * 10 : null, PurchaseGoods: sale ? null : 150.5m, OtherExpenses: day == 9 ? 89.99m : null,
                    Notes: day == 1 ? "uwaga przykładowa" : null);
                entries.Add(new KpirEntryItem(entries.Count + 1, 0, draft, "", entries.Count + 1, sale ? "FS" : "FZ"));
            }
        var zero = KpirTotals.Of([]);
        return KpirPrintModel.Build(new KpirPrintData(SampleCompany, 202601, 202602, [.. entries], zero, null, now));
    }

    // Ewidencja sprzedaży dwóch miesięcy: stawki 23% i 8%, sprzedaż 0%, faktura do paragonu (FP — poza sumami) i korekta.
    private static PrintModel VatRecordsSample(DateTimeOffset now)
    {
        var purchases = new List<VatEntryTableItem>();
        for (var month = 1; month <= 2; month++)
            for (var day = 2; day <= 20; day += 3)
            {
                var number = 100 + purchases.Count;
                VatRegisterAmountItem[] amounts = day == 11 ? [new("K_40", 5000m), new("K_41", 1150m)] : [new("K_42", 300m + day), new("K_43", (300m + day) * 0.23m)];
                purchases.Add(new VatEntryTableItem(number, number, VatRegisterSides.Purchase, 2, "Zakup", 202600 + month, purchases.Count(x => x.Period == 202600 + month) + 1,
                    null, "FZ", $"FV {day}/{month:00}/2026", new DateOnly(2026, month, day), null, new DateOnly(2026, month, day), "Dostawca Przykładowy", "0000000000",
                    VatEntryEventKinds.Regular, true, null, false, null, "", amounts, [], VatEntryTableQuery.TaxOf(VatRegisterSides.Purchase, amounts)));
            }
        return VatRecordsPrintModel.Build(new(SampleCompany, 202601, 202602, SampleSales(), [.. purchases], now));
    }

    private static PrintModel VatRegisterSample(DateTimeOffset now) =>
        VatRegisterPrintModel.Build(new VatRegisterPrintData(SampleCompany, VatRegisterSides.Sale, "Sprzedaż", 202601, 202602, false, false, SampleSales(), now));

    private static VatEntryTableItem[] SampleSales()
    {
        var rows = new List<VatEntryTableItem>();
        for (var month = 1; month <= 2; month++)
            for (var day = 1; day <= 14; day++)
            {
                var period = 202600 + month;
                var number = rows.Count + 1;
                VatRegisterAmountItem[] amounts = day == 5 ? [new("K_17", 200m), new("K_18", 16m)]
                    : day == 9 ? [new("K_13", 1500m)]
                    : day == 12 ? [new("K_19", -100m), new("K_20", -23m)]
                    : [new("K_19", 1000m + day * 10), new("K_20", (1000m + day * 10) * 0.23m)];
                string[] markers = day == 7 ? ["FP"] : day % 4 == 0 ? ["GTU_12"] : [];
                rows.Add(new VatEntryTableItem(number, number, VatRegisterSides.Sale, 1, "Sprzedaż", period, day, null, day == 12 ? "KOR" : "FS",
                    day == 12 ? $"KOR 1/{month:00}/2026" : $"FS {day}/{month:00}/2026", new DateOnly(2026, month, day), new DateOnly(2026, month, day), null,
                    day % 2 == 0 ? "Odbiorca Przykładowy Sp. z o.o." : "Klient Przykładowy", "0000000000",
                    day == 12 ? VatEntryEventKinds.Correction : VatEntryEventKinds.Regular, true, null, false, day == 1 ? "uwaga przykładowa" : null, "",
                    amounts, markers, VatEntryTableQuery.TaxOf(VatRegisterSides.Sale, amounts))
                { KsefNumber = $"0000000000-2026{month:00}{day:00}-00000000000{day % 10}-{day:00}" });
            }
        return [.. rows];
    }

    // Podatek liniowy, zaliczki miesięczne: styczeń zapisany i wpłacony, luty policzony, jeszcze niezapisany.
    private static PrintModel IncomeTaxSample(DateTimeOffset now)
    {
        var january = new IncomeTaxPeriod(202601, 20000m, 8000m, 0, 0, 0, false, 12000m, 0, 1500m, 0, 0, 0, 0, 10500m, 1995m, 0, 1995m, 0, 1995m, false,
            1995m, new DateOnly(2026, 2, 20), [], []);
        var february = new IncomeTaxPeriod(202602, 45000m, 18000m, 0, 0, 0, false, 27000m, 1000m, 3000m, 0, 0, 2000m, 0, 25000m, 4750m, 1995m, 2755m, 1995m, 2755m, false,
            0, new DateOnly(2026, 3, 20), [], []);
        var saved = new IncomeTaxSaved(1, 1, IncomeTaxForms.Linear, AdvancePaymentModes.Monthly, "PIT-2026", january, "Anna Przykładowa", now);
        var year = new IncomeTaxYearResponse(2026, [], 1, IncomeTaxForms.Linear, AdvancePaymentModes.Monthly, "PIT-2026", "ustawa o podatku dochodowym od osób fizycznych",
            [new(january, "", saved, false, false), new(february, "", null, false, false)], null,
            [new(1, new(1, 202602, TaxAdjustmentKinds.UnpaidLiability, 2000m, "faktura niezapłacona 90 dni po terminie"), "", "FZ 7/2026")],
            [new(1, new(1, 202601, new DateOnly(2026, 2, 18), 1995m), "")], [], []);
        return IncomeTaxPrintModel.Build(new(SampleCompany, "Jan Przykładowy", null, null, year, now));
    }

    private static PrintModel RevenueSample(DateTimeOffset now)
    {
        var entries = new List<RevenueEntryItem>();
        for (var month = 1; month <= 2; month++)
            for (var day = 1; day <= 26; day++)
            {
                var date = new DateOnly(2026, month, day);
                LumpSumAmount[] amounts = day == 9 ? [new(12m, 800m), new(8.5m, 200m)] : day == 20 ? [new(8.5m, -150m)] : [new(day % 3 == 0 ? 5.5m : 8.5m, 1000m + day * 10)];
                entries.Add(new(entries.Count + 1, 0, new(202600 + month, date, amounts, date, day == 20 ? KpirEntryKinds.Correction : KpirEntryKinds.Regular,
                    $"0000000000-2026{month:00}{day:00}-00000000000{day % 10}-{day:00}", (day == 20 ? "KOR " : "FS ") + $"{day}/{month:00}/2026", "0000000000",
                    day == 1 ? "uwaga przykładowa" : null), "", entries.Count + 1, day == 20 ? "KOR" : "FS"));
            }
        return RevenuePrintModel.Build(new(SampleCompany, 202601, 202602, [.. entries], [], null, now));
    }

    // Cały rok: dwie stawki, składki i najem prywatny ponad próg; styczeń zapisany i wpłacony.
    private static PrintModel LumpSumSample(DateTimeOffset now)
    {
        PrivateRentDraft[] rents = [.. Enumerable.Range(1, 12).Select(m => new PrivateRentDraft(1, new DateOnly(2026, m, 10), 9000m, "najem lokalu"))];
        var payment = new IncomeTaxPaymentDraft(1, 202601, new DateOnly(2026, 2, 18), 1700m);
        var input = new LumpSumInput(2026, AdvancePaymentModes.Monthly, 202601, 202612,
            [.. Enumerable.Range(1, 12).Select(m => new LumpSumMonth(202600 + m, [new(12m, 4000m), new(8.5m, 6000m)]))],
            [.. rents.Select(x => new LumpSumRent(x.ReceivedOn!.Value, x.Amount!.Value))], false, [],
            [new(202606, LumpSumAdjustmentKinds.OtherDeduction, 1200m)], [new(payment.Period, payment.Amount!.Value)]);
        var periods = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, input);
        var saved = new LumpSumSaved(1, 1, input.Mode, "RYC-2026-1", periods[0], "Anna Przykładowa", now);
        var year = new LumpSumYearResponse(2026, [], 1, input.Mode, "RYC-2026-1", TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, 202601)!.Source,
            [.. periods.Select((x, i) => new LumpSumPeriodRow(x, "", i == 0 ? saved : null, false, false))], null, null,
            [new(1, new(1, 202606, LumpSumAdjustmentKinds.OtherDeduction, 1200m, Description: "ulga przykładowa"), "")],
            [new(1, payment, "")], [.. rents.Select((x, i) => new PrivateRentItem(i + 1, x, ""))]);
        return LumpSumPrintModel.Build(new(SampleCompany, "Jan Przykładowy", null, null, year, now));
    }

    // Plik roczny księgi ze spisami z natury i jednym przypomnieniem.
    private static PrintModel JpkLedgerSample(DateTimeOffset now) => JpkLedgerPrintModel.Build(new(SampleCompany,
        new(JpkLedgerKinds.Kpir, "JPK_PKPIR (3)", false, new(2026, 1, 1), new(2026, 12, 31), 1, IncomeTaxForms.Linear, 240, 180_000m, null,
            new(180_000m, 10_000m, 60_000m, 1_500m, 8_000m, 40_000m, 0, 103_500m, 76_500m, "spis z 01.01.2026", "spis z 31.12.2026", 76_500m, 202612),
            0, false, new(), null, null, [], 0, 0, [new(JpkLedgerRemarkKinds.Reminder, "Termin złożenia: 30 kwietnia 2027 r.")], "przykład"), null, now));

    // Maszyna z odpisami zatwierdzonymi do października, samochód ponad limit sprzedany w czerwcu i wyposażenie.
    private static AssetDetails[] SampleAssets()
    {
        var context = new AssetContext(TaxRuleBook.BuiltIn, _ => IncomeTaxForms.Linear, (_, _) => 0);
        AssetDetails Asset(int id, AssetData data, int lastBooked, params AssetEventDraft[] events)
        {
            AssetWriteOffItem[] booked = [.. AssetCard.Plan(data, events, [], context).Rows.Where(x => x.Period <= lastBooked)
                .Select((x, i) => new AssetWriteOffItem(i + 1, x.Period, x.Kind, x.Amount, x.Cost, 1, $"AM/{x.Period % 100:00}/{x.Period / 100}", null))];
            var plan = AssetCard.Plan(data, events, [.. booked.Select(x => new DepreciationBooked(x.Period, x.Kind, x.Amount, x.Cost))], context);
            return new(id, data, plan, [], [], [.. events.Select((x, i) => new AssetEventItem(i + 1, x, null, null, "Anna Przykładowa", DateTimeOffset.UnixEpoch))], booked, booked.Length > 0,
                AssetCard.State(events, plan), "");
        }
        return
        [
            Asset(1, new("001", "Tokarka przykładowa", Symbol: "410", AcquiredOn: new(2026, 1, 12), AcceptedOn: new(2026, 1, 15), EnteredOn: new(2026, 1, 15), AcquisitionKind: AssetAcquisitions.Invoice,
                DocumentNumber: "FV 5/01/2026", AcceptanceNumber: "OT 1/2026", Place: "hala nr 1", Person: "Anna Przykładowa", DeductedVat: 8280m,
                Items: [new("Cena zakupu", 35000m, null, "FV 5/01/2026"), new("Transport", 1000m, null, "FV 6/01/2026")], Terms: [new(202601, DepreciationMethods.Linear, 14m)]), 202610),
            Asset(2, new("002", "Samochód osobowy przykładowy", Symbol: "741", AcquiredOn: new(2026, 2, 3), AcceptedOn: new(2026, 2, 4), EnteredOn: new(2026, 2, 4), AcquisitionKind: AssetAcquisitions.Invoice,
                DocumentNumber: "FV 11/02/2026", CarKind: AssetCarKinds.Other, Items: [new("Cena zakupu", 200000m, null, "FV 11/02/2026")], Terms: [new(202602, DepreciationMethods.Linear, 20m)]), 202606,
                new AssetEventDraft(AssetEventKinds.Sale, new(2026, 6, 20), DocumentNumber: "FS 40/06/2026", Notes: "sprzedaż przykładowa")),
            Asset(3, new("003", "Wiertarka przykładowa", AssetStatuses.Equipment, AcquiredOn: new(2026, 3, 2), AcceptedOn: new(2026, 3, 2), AcquisitionKind: AssetAcquisitions.Invoice, DocumentNumber: "FV 21/03/2026",
                Place: "hala nr 1", Items: [new("Cena zakupu", 899.99m)]), 0)
        ];
    }

    private static PrintModel AssetStatementSample(DateTimeOffset now) => AssetPrintModel.Statement(SampleCompany, new(1, 202603, AssetStatementKinds.Monthly, "AM/03/2026", true, 3753.33m, 2086.67m, null, null,
        "Anna Przykładowa", now, "", [new(1, "001", "Tokarka przykładowa", 202603, AssetWriteOffKinds.Regular, 420m, 420m),
            new(2, "002", "Samochód osobowy przykładowy", 202603, AssetWriteOffKinds.Regular, 3333.33m, 1666.67m)]), now);

    private static PrintModel InventorySample(DateTimeOffset now) => KpirInventoryPrintModel.Build(new KpirInventoryDraft(
        new DateOnly(2026, 12, 31), KpirInventoryReasons.YearEnd, SampleCompany.Name, "Jan Przykładowy, Anna Przykładowa", Reduction22p: 12.5m,
        Notes: "Spis przykładowy",
        Items:
        [
            new(KpirInventoryKinds.TradeGoods, "Śruba M6 ocynkowana", "szt.", 1500m, 0.35m),
            new(KpirInventoryKinds.Materials, "Blacha stalowa 1 mm", "kg", 12.5m, 7.99m, 9.10m, Notes: "cena rynkowa niższa"),
            new(KpirInventoryKinds.TradeGoods, "Urządzenie klienta (towar obcy)", "szt.", 1m, IsForeign: true, ForeignOwner: "Klient Przykładowy")
        ]), SampleCompany, now);
}
