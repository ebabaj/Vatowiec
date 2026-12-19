using System.Reflection;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083: rodzaj wydruku — szablon domyślny i opis zmiennych wbudowane w program (Printing/Templates), dane przykładowe
// (fikcyjne) do podglądu i sprawdzenia szablonu przed zapisem. Nowy wydruk programu dopisujemy tutaj.
public sealed record PrintKind(string Code, string Name, string Description, Func<DateTimeOffset, PrintModel> Sample)
{
    public string DefaultTemplate => PrintKinds.Resource(Code + ".liquid");
    public string Variables => PrintKinds.Resource(Code + ".zmienne.txt");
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
