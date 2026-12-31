using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-089: dane programu pod nazwami z JpkDataCatalog — wejście dla JpkDefinitionWriter. Wartości są gotowymi wynikami programu; tu niczego się nie liczy
// ponad złożenie kolumn „razem”.
public static class JpkLedgerData
{
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
    private static decimal? Sum(decimal? a, decimal? b) => a is null && b is null ? null : (a ?? 0) + (b ?? 0);

    public static JpkFileData Create(params IEnumerable<KeyValuePair<string, object?>>[] values) =>
        new(values.SelectMany(x => x).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), new Dictionary<string, JpkDataRow[]>(StringComparer.Ordinal));

    public static JpkFileData With(this JpkFileData data, string source, IEnumerable<JpkDataRow> rows) =>
        data with { Rows = new Dictionary<string, JpkDataRow[]>(data.Rows, StringComparer.Ordinal) { [source] = [.. rows] } };

    public static JpkFileData With(this JpkFileData data, IEnumerable<KeyValuePair<string, object?>> values)
    {
        var all = new Dictionary<string, object?>(data.Values, StringComparer.Ordinal);
        foreach (var (name, value) in values) all[name] = value;
        return data with { Values = all };
    }

    // --- Firma i okres ---

    public static Dictionary<string, object?> Common(JpkV7Subject subject, byte purpose, DateOnly from, DateOnly to, DateTimeOffset createdAt, string? incomeTaxOffice = null,
        string? vatOffice = null, bool onDemand = false, bool lumpSum = false, bool cashMethod = false, bool acceptPlaceholders = false, string? systemName = null, JpkCompanyAddress? address = null) =>
        new(StringComparer.Ordinal)
        {
            ["plik.cel"] = (decimal)purpose,
            ["plik.wytworzono"] = createdAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["plik.system"] = Clean(systemName),
            ["plik.na_zadanie"] = onDemand,
            ["plik.zgoda_na_brak"] = acceptPlaceholders,
            ["okres.od"] = from,
            ["okres.do"] = to,
            ["okres.rok"] = (decimal)to.Year,
            ["okres.miesiac"] = (decimal)to.Month,
            ["okres.kwartal"] = (decimal)((to.Month - 1) / 3 + 1),
            ["firma.nip"] = subject.TaxId is { Length: 10 } nip && nip.All(char.IsAsciiDigit) ? nip : null,
            ["firma.nazwa"] = Clean(subject.FullName),
            ["firma.osoba_fizyczna"] = subject.IsNaturalPerson,
            ["firma.imie"] = JpkLedgerXml.Collapse(subject.FirstName).Split(' ')[0] is { Length: > 0 } first ? first : null,
            ["firma.nazwisko"] = Clean(subject.LastName),
            ["firma.data_urodzenia"] = subject.BirthDate,
            ["firma.email"] = Clean(subject.Email),
            ["firma.telefon"] = Clean(subject.Phone),
            ["firma.urzad_vat"] = Clean(vatOffice),
            ["firma.urzad_dochodowy"] = Clean(incomeTaxOffice),
            ["firma.kraj"] = address is null ? null : Clean(address.CountryCode) ?? "PL",
            ["firma.wojewodztwo"] = Clean(address?.Region),
            ["firma.ulica"] = Clean(address?.Street),
            ["firma.nr_domu"] = Clean(address?.BuildingNo),
            ["firma.nr_lokalu"] = Clean(address?.ApartmentNo),
            ["firma.miejscowosc"] = Clean(address?.City),
            ["firma.kod_pocztowy"] = Clean(address?.PostalCode),
            ["podatek.ryczalt"] = lumpSum,
            ["podatek.metoda_kasowa"] = cashMethod
        };

    // --- Księga ---

    public static Dictionary<string, object?> Year(JpkLedgerIncome x) => new(StringComparer.Ordinal)
    {
        ["rok.przychod"] = x.Revenue,
        ["rok.spis_poczatkowy"] = x.Opening,
        ["rok.spis_koncowy"] = x.Closing,
        ["rok.zakup_towarow"] = x.PurchaseGoods,
        ["rok.koszty_uboczne"] = x.IncidentalCosts,
        ["rok.wydatki"] = x.Expenses,
        ["rok.wynagrodzenia_w_naturze"] = x.InKindWages,
        ["rok.koszty"] = x.Costs,
        ["rok.dochod"] = x.Income
    };

    private static Dictionary<string, object?> Entry(int lp, DateOnly? date, string? proof, string? ksef, string? country, string? taxId, string? name, string? address, string? notes) =>
        new(StringComparer.Ordinal)
        {
            ["wpis.lp"] = (decimal)lp,
            ["wpis.data"] = date,
            ["wpis.numer_dowodu"] = Clean(proof),
            ["wpis.numer_ksef"] = Clean(ksef),
            ["wpis.kraj"] = Clean(country),
            ["wpis.nip"] = Clean(taxId) is { } number ? Clean(JpkLedgerXml.TaxNumber(Clean(country), number)) : null,
            ["wpis.kontrahent"] = Clean(name),
            ["wpis.adres"] = Clean(address),
            ["wpis.bez_kontrahenta"] = Clean(taxId) is null && Clean(name) is null && Clean(address) is null,
            ["wpis.uwagi"] = Clean(notes)
        };

    internal static void Add(Dictionary<string, object?> values, IReadOnlyDictionary<string, object?>? own)
    {
        foreach (var (name, value) in own ?? new Dictionary<string, object?>()) values[name] = value;
    }

    // Own — wartości pól własnych wpisu i kontrahenta pod nazwami z JpkDataCatalog.OwnName.
    public static IEnumerable<JpkDataRow> Kpir(IEnumerable<JpkKpirRow> rows, Func<int, IReadOnlyDictionary<string, object?>?>? own = null) => rows.Select(x =>
    {
        var values = Entry(x.Lp, x.Date, x.ProofNumber, x.KsefNumber, x.CountryCode, x.TaxId, x.Name, x.Address, x.Notes);
        values["wpis.opis"] = Clean(x.Description);
        values["wpis.przychod_sprzedaz"] = x.Sales;
        values["wpis.przychod_pozostaly"] = x.OtherRevenue;
        values["wpis.przychod"] = Sum(x.Sales, x.OtherRevenue);
        values["wpis.zakup_towarow"] = x.PurchaseGoods;
        values["wpis.koszty_uboczne"] = x.IncidentalCosts;
        values["wpis.wynagrodzenia"] = x.Salaries;
        values["wpis.pozostale_wydatki"] = x.OtherExpenses;
        values["wpis.wydatki"] = Sum(x.Salaries, x.OtherExpenses);
        values["wpis.wolna_kwota"] = x.FreeAmount;
        values["wpis.wolny_tekst"] = Clean(x.FreeText);
        values["wpis.badania_opis"] = Clean(x.ResearchDescription);
        values["wpis.badania_kwota"] = x.ResearchAmount;
        Add(values, own?.Invoke(x.EntryId));
        return new JpkDataRow(values, JpkLedgerXml.Subject(x.Lp, x.ProofNumber), x.EntryId, x.DocumentId);
    });

    public static IEnumerable<JpkDataRow> Inventories(IEnumerable<(DateOnly Date, decimal Value)> rows) => rows.OrderBy(x => x.Date).Select(x =>
        new JpkDataRow(new Dictionary<string, object?>(StringComparer.Ordinal) { ["spis.data"] = x.Date, ["spis.wartosc"] = x.Value }, $"Spis z {x.Date:dd.MM.yyyy}"));

    // --- Ewidencja przychodów: wpis z kilkoma stawkami to kilka wierszy z tą samą Lp. (odpowiedź MF nr 144) ---

    public static IEnumerable<JpkDataRow> Revenue(IEnumerable<JpkRevenueRow> rows, Func<int, IReadOnlyDictionary<string, object?>?>? own = null) =>
        rows.SelectMany(x => LumpSumAmount.Sum(x.Amounts).Select(amount =>
        {
            var values = Entry(x.Lp, x.RevenueDate, x.ProofNumber, x.KsefNumber, x.CountryCode, x.TaxId, x.Name, x.Address, x.Notes);
            values["wpis.data_wpisu"] = x.EntryDate;
            values["wpis.kwota"] = amount.Amount;
            values["wpis.stawka"] = amount.Rate;
            Add(values, own?.Invoke(x.EntryId));
            return new JpkDataRow(values, JpkLedgerXml.Subject(x.Lp, x.ProofNumber), x.EntryId, x.DocumentId);
        }));

    // --- Środki trwałe ---

    public static IEnumerable<JpkDataRow> Assets(IEnumerable<JpkAssetRow> rows, Func<int, IReadOnlyDictionary<string, object?>?>? own = null) => rows.Select(x =>
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["srodek.lp"] = (decimal)x.Lp,
            ["srodek.numer"] = Clean(x.InventoryNumber),
            ["srodek.niematerialny"] = x.IsIntangible,
            ["srodek.nazwa"] = Clean(x.Name),
            ["srodek.symbol"] = Clean(x.Symbol),
            ["srodek.data_nabycia"] = x.AcquiredOn,
            ["srodek.data_przyjecia"] = x.AcceptedOn,
            ["srodek.numer_przyjecia"] = Clean(x.AcceptanceNumber),
            ["srodek.rodzaj_nabycia"] = Clean(x.AcquisitionKind),
            ["srodek.dokument_nabycia"] = Clean(x.DocumentNumber),
            ["srodek.metoda"] = x.Method,
            ["srodek.stawka"] = x.BasicRate,
            ["srodek.stawka_po_korekcie"] = x.CorrectedRate,
            ["srodek.wartosc_poczatkowa"] = x.InitialValue,
            ["srodek.wartosc_zaktualizowana"] = x.UpdatedValue,
            ["srodek.zmiana_wartosci"] = x.ValueChange,
            ["srodek.odpisy_roku"] = x.YearWriteOffs,
            ["srodek.odpisy"] = x.WriteOffs,
            ["srodek.odpisy_zaktualizowane"] = x.UpdatedWriteOffs,
            ["srodek.wykreslony"] = x.End is not null,
            ["srodek.data_wykreslenia"] = x.End?.Date,
            ["srodek.przyczyna_wykreslenia"] = x.End?.Reason,
            ["srodek.dokument_wykreslenia"] = Clean(x.End?.DocumentNumber),
            ["srodek.reklasyfikacja"] = x.Reclassified
        };
        Add(values, own?.Invoke(x.AssetId));
        var invoices = (x.End?.KsefNumbers ?? []).Select(k => new JpkDataRow(new Dictionary<string, object?>(StringComparer.Ordinal) { ["faktura.numer_ksef"] = Clean(k) },
            $"{x.InventoryNumber} {x.Name}".Trim(), AssetId: x.AssetId)).ToArray();
        return new JpkDataRow(values, $"{x.InventoryNumber} {x.Name}".Trim(), AssetId: x.AssetId,
            Nested: new Dictionary<string, JpkDataRow[]>(StringComparer.Ordinal) { ["faktury_sprzedazy"] = invoices });
    });
}

// Dane JPK_V7: wiersze złożone przez JpkV7Rows i deklaracja z JpkV7DeclarationCalculator.
public static class JpkVatData
{
    // Own — wartości pól własnych kontrahenta wiersza.
    public static JpkFileData Create(JpkV7File file, Func<int, IReadOnlyDictionary<string, object?>?>? own = null)
    {
        JpkDataRow WithOwn(JpkV7Row x, bool sale) => Row(x, sale, x.ContractorId is { } id ? own?.Invoke(id) : null);
        var first = new DateOnly(file.Year, file.Month, 1);
        var (sales, purchases) = (file.Sales ?? [], file.Purchases ?? []);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ewidencja.jest"] = file.HasRecords,
            ["ewidencja.podatek_nalezny"] = JpkV7Writer.OutputTax(sales),
            ["ewidencja.podatek_naliczony"] = JpkV7Writer.InputTax(purchases),
            ["deklaracja.jest"] = file.Declaration is not null,
            ["deklaracja.p_61"] = file.Declaration?.OffsetTaxKind,
            ["deklaracja.p_ordzu"] = file.Declaration?.Justification
        };
        foreach (var field in JpkVatNames.Amounts) values["deklaracja." + field.ToLowerInvariant()] = file.Declaration?.Amounts.TryGetValue(field, out var amount) == true ? (decimal)amount : null;
        foreach (var flag in JpkVatNames.Flags) values["deklaracja." + flag.ToLowerInvariant()] = file.Declaration?.Flags.Contains(flag) == true;
        return JpkLedgerData.Create(JpkLedgerData.Common(file.Subject, file.Purpose, first, first.AddMonths(1).AddDays(-1), file.CreatedAt, vatOffice: file.TaxOfficeCode, systemName: file.SystemName), values)
            .With("sprzedaz_vat", sales.Select(x => WithOwn(x, sale: true))).With("zakup_vat", purchases.Select(x => WithOwn(x, sale: false)));
    }

    // Wiersze ewidencji VAT w pliku innym niż JPK_V7 — bez części deklaracyjnej.
    public static JpkFileData Add(JpkFileData data, IReadOnlyList<JpkV7Row> sales, IReadOnlyList<JpkV7Row> purchases, Func<int, IReadOnlyDictionary<string, object?>?>? own = null)
    {
        IEnumerable<JpkDataRow> Rows(IReadOnlyList<JpkV7Row> rows, bool sale) => rows.Select(x => Row(x, sale, x.ContractorId is { } id ? own?.Invoke(id) : null));
        return data.With(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ewidencja.jest"] = true,
            ["ewidencja.podatek_nalezny"] = JpkV7Writer.OutputTax(sales),
            ["ewidencja.podatek_naliczony"] = JpkV7Writer.InputTax(purchases),
            ["deklaracja.jest"] = false
        }).With("sprzedaz_vat", Rows(sales, true)).With("zakup_vat", Rows(purchases, false));
    }

    private static JpkDataRow Row(JpkV7Row x, bool sale, IReadOnlyDictionary<string, object?>? own)
    {
        var ksef = JpkV7Fields.KsefMarkers.Contains(x.KsefMarker);
        var second = x.SecondDate is { } date && date != x.IssueDate ? x.SecondDate : null;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["wiersz.lp"] = (decimal)x.Lp,
            ["wiersz.kraj"] = x.CountryCode,
            ["wiersz.nip"] = x.Number,
            ["wiersz.kontrahent"] = x.Name,
            ["wiersz.numer_dowodu"] = x.DocumentNumber,
            ["wiersz.data_wystawienia"] = x.IssueDate,
            [sale ? "wiersz.data_sprzedazy" : "wiersz.data_wplywu"] = second,
            ["wiersz.numer_ksef"] = ksef || x.KsefMarker.Length == 0 ? null : x.KsefMarker,
            ["wiersz.off"] = x.KsefMarker == JpkV7Fields.KsefOffline,
            ["wiersz.bfk"] = x.KsefMarker == JpkV7Fields.KsefIssuedOutside,
            ["wiersz.di"] = x.KsefMarker == JpkV7Fields.KsefPending,
            ["wiersz.typ_dokumentu"] = (sale ? JpkV7Fields.SaleDocumentTypes : JpkV7Fields.PurchaseDocumentTypes).FirstOrDefault(x.Markers.Contains)
        };
        foreach (var flag in sale ? [.. JpkV7Fields.Gtu, .. JpkV7Fields.SaleProcedures] : new[] { JpkV7Fields.Import }) values["wiersz." + flag.ToLowerInvariant()] = x.Markers.Contains(flag);
        if (sale)
        {
            var relief = x.Markers.Contains(JpkV7Fields.BasisCorrection);
            values["wiersz.korekta_podstawy"] = relief;
            values["wiersz.termin_platnosci"] = relief && x.PaidDate is null ? x.PaymentDueDate : null;
            values["wiersz.data_zaplaty"] = relief ? x.PaidDate : null;
        }
        // Pola netto i VAT występują we wzorze parami: obie kwoty albo żadna.
        var paired = JpkV7Fields.RowPairs.Where(p => x.Amounts.ContainsKey(p.Net) || x.Amounts.ContainsKey(p.Vat)).SelectMany(p => new[] { p.Net, p.Vat }).ToHashSet(StringComparer.Ordinal);
        foreach (var field in sale ? JpkV7Fields.SaleAmounts : JpkV7Fields.PurchaseAmounts)
            values[field is JpkV7Fields.SaleMargin or JpkV7Fields.PurchaseMargin ? "wiersz.marza" : "wiersz." + field.ToLowerInvariant()] =
                x.Amounts.GetValueOrDefault(field) is var amount && (amount != 0 || paired.Contains(field)) ? amount : null;
        JpkLedgerData.Add(values, own);
        return new(values, $"Lp. {x.Lp}, {(sale ? "sprzedaż" : "zakup")}{(string.IsNullOrWhiteSpace(x.DocumentNumber) ? "" : $", {x.DocumentNumber}")}", x.EntryIds.Count > 0 ? x.EntryIds[0] : null);
    }
}
