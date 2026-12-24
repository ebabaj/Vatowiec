namespace Vatowiec.SharedContracts;

// ADR-082 §8: spis z natury (remanent) do księgi przychodów i rozchodów. Źródła: rozporządzenie MF z 23.12.2019
// (Dz.U. 2019 poz. 2544) §24–26 — do 31.12.2025; rozporządzenie MFiG z 6.09.2025 (Dz.U. 2025 poz. 1299) §20–22 — od 1.01.2026.

// Okazja spisu (§20 ust. 1 i 3 rozporządzenia 2025; §24 ust. 1 i 3 rozporządzenia 2019 — ten sam katalog).
public static class KpirInventoryReasons
{
    public const string YearStart = "YearStart";
    public const string YearEnd = "YearEnd";
    public const string BusinessStart = "BusinessStart";
    public const string LumpSumLoss = "LumpSumLoss";
    public const string PartnerChange = "PartnerChange";
    public const string ShareChange = "ShareChange";
    public const string Liquidation = "Liquidation";
    public const string Monthly = "Monthly";
    public const string TaxOffice = "TaxOffice";
    public static readonly string[] All = [YearStart, YearEnd, BusinessStart, LumpSumLoss, PartnerChange, ShareChange, Liquidation, Monthly, TaxOffice];

    public static string Label(string? reason) => reason switch
    {
        YearStart => "na 1 stycznia",
        YearEnd => "na koniec roku podatkowego",
        BusinessStart => "na dzień rozpoczęcia działalności",
        LumpSumLoss => "utrata prawa do ryczałtu",
        PartnerChange => "zmiana wspólnika",
        ShareChange => "zmiana proporcji udziałów wspólników",
        Liquidation => "likwidacja działalności",
        Monthly => "spis miesięczny",
        TaxOffice => "zarządzony przez naczelnika urzędu skarbowego",
        _ => reason ?? ""
    };
}

// Rodzaj składnika (§20 ust. 1: towary handlowe, materiały, półwyroby, produkcja w toku, wyroby gotowe, braki i odpady;
// ust. 2 pkt 2–3 (2019: §25 ust. 2 pkt 2–3): wartości dewizowe w kantorze, zwierzęta w działach specjalnych).
public static class KpirInventoryKinds
{
    public const string TradeGoods = "TradeGoods";
    public const string Materials = "Materials";
    public const string SemiFinished = "SemiFinished";
    public const string WorkInProgress = "WorkInProgress";
    public const string FinishedGoods = "FinishedGoods";
    public const string Rejects = "Rejects";
    public const string Waste = "Waste";
    public const string Currency = "Currency";
    public const string Animals = "Animals";
    public static readonly string[] All = [TradeGoods, Materials, SemiFinished, WorkInProgress, FinishedGoods, Rejects, Waste, Currency, Animals];

    public static string Label(string? kind) => kind switch
    {
        TradeGoods => "towary handlowe",
        Materials => "materiały (surowce)",
        SemiFinished => "półwyroby",
        WorkInProgress => "produkcja w toku",
        FinishedGoods => "wyroby gotowe",
        Rejects => "braki",
        Waste => "odpady",
        Currency => "wartości dewizowe",
        Animals => "zwierzęta",
        _ => kind ?? ""
    };

    public static string? Code(string? label)
    {
        var text = (label ?? "").Trim();
        return All.FirstOrDefault(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase) || string.Equals(Label(x), text, StringComparison.OrdinalIgnoreCase));
    }
}

// Pozycja arkusza spisu: rodzaj, szczegółowe określenie, jednostka miary, ilość stwierdzona, cena w złotych i groszach.
// Wartość = ilość × cena (zaokrąglona do grosza) — liczy program, nie zapisuje. Towar obcy (§21 ust. 3) — tylko ilość
// i właściciel, bez wyceny. OriginalUnitPrice — cena zakupu (nabycia) albo koszt wytworzenia przy wycenie niższej (§22 ust. 8).
public sealed record KpirInventoryItemDraft(string? Kind = KpirInventoryKinds.TradeGoods, string? Name = null, string? Unit = null,
    decimal? Quantity = null, decimal? UnitPrice = null, decimal? OriginalUnitPrice = null, bool IsForeign = false, string? ForeignOwner = null,
    string? Notes = null)
{
    public decimal? Value => IsForeign || Quantity is not { } q || UnitPrice is not { } p ? null : decimal.Round(q * p, 2, MidpointRounding.AwayFromZero);
}

// Spis z natury: data sporządzenia, okazja, właściciel (imię i nazwisko albo firma — kopia z chwili spisu), osoby
// sporządzające spis, pomniejszenia z §22 ust. 5 i pozycje. Łączna wartość = suma wartości pozycji − pomniejszenia.
public sealed record KpirInventoryDraft(DateOnly? Date, string? Reason, string? OwnerName = null, string? Participants = null,
    decimal? Reduction22p = null, decimal? ReductionUnpaid = null, string? Notes = null, KpirInventoryItemDraft[]? Items = null)
{
    public const int MaxItems = 20_000;

    public decimal ItemsValue => (Items ?? []).Sum(x => x.Value ?? 0);
    public decimal Reductions => (Reduction22p ?? 0) + (ReductionUnpaid ?? 0);
    public decimal Total => ItemsValue - Reductions;
    // Pozycje własne bez ceny albo ilości — w wartości spisu liczą się jako 0 zł.
    public int Unpriced => (Items ?? []).Count(x => !x.IsForeign && x.Value is null);

    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (Date is not { } date) errors["Date"] = ["Podaj datę sporządzenia spisu z natury."];
        else if (date.Year is < 2000 or > 9999) errors["Date"] = ["Data spisu poza obsługiwanym zakresem lat."];
        if (Reason is null || !KpirInventoryReasons.All.Contains(Reason)) errors["Reason"] = ["Wybierz okazję spisu z natury."];
        else if (Date is { } d && Reason == KpirInventoryReasons.YearStart && (d.Month, d.Day) != (1, 1))
            errors["Date"] = ["Spis na początek roku sporządza się na dzień 1 stycznia."];
        else if (Date is { } e && Reason == KpirInventoryReasons.YearEnd && (e.Month, e.Day) != (12, 31))
            errors["Date"] = ["Spis na koniec roku podatkowego sporządza się na dzień 31 grudnia."];
        foreach (var (name, value, max) in new[] { ("OwnerName", OwnerName, 512), ("Participants", Participants, 1000), ("Notes", Notes, 2000) })
            if (value?.Length > max) errors[name] = [$"Najwyżej {max} znaków."];
        foreach (var (name, value) in new[] { ("Reduction22p", Reduction22p), ("ReductionUnpaid", ReductionUnpaid) })
            if (value is { } v && (v < 0 || decimal.Round(v, 2) != v || v >= 10_000_000_000_000m)) errors[name] = ["Kwota nieujemna z dokładnością do grosza."];
        // §22 ust. 5 pkt 2 rozporządzenia 2025 — pomniejszenie o nieuregulowane koszty (art. 22 ust. 4a–4b) dopiero od 2026 r.
        if (ReductionUnpaid is { } unpaid && unpaid != 0 && Date is { } f && f < KpirInventoryRules.Regulation2025From)
            errors["ReductionUnpaid"] = ["Pomniejszenie o nieuregulowane koszty (§22 ust. 5 pkt 2) dotyczy spisów od 1 stycznia 2026 r."];
        var items = Items ?? [];
        if (items.Length > MaxItems) errors["Items"] = [$"Najwyżej {MaxItems} pozycji w jednym spisie."];
        for (var i = 0; i < items.Length && i < MaxItems; i++)
        {
            var item = items[i];
            var prefix = $"Items[{i}].";
            if (item is null) { errors[prefix.TrimEnd('.')] = ["Brak pozycji."]; continue; }
            if (item.Kind is null || !KpirInventoryKinds.All.Contains(item.Kind)) errors[prefix + "Kind"] = [$"Pozycja {i + 1}: wybierz rodzaj składnika."];
            if (string.IsNullOrWhiteSpace(item.Name)) errors[prefix + "Name"] = [$"Pozycja {i + 1}: podaj szczegółowe określenie składnika."];
            foreach (var (name, value, max) in new[] { ("Name", item.Name, 1000), ("Unit", item.Unit, 32), ("ForeignOwner", item.ForeignOwner, 512), ("Notes", item.Notes, 1000) })
                if (value?.Length > max) errors[prefix + name] = [$"Pozycja {i + 1}: najwyżej {max} znaków."];
            if (item.Quantity is { } q && (decimal.Round(q, 4) != q || Math.Abs(q) >= 1_000_000_000_000m))
                errors[prefix + "Quantity"] = [$"Pozycja {i + 1}: ilość z dokładnością do 4 miejsc po przecinku."];
            foreach (var (name, value) in new[] { ("UnitPrice", item.UnitPrice), ("OriginalUnitPrice", item.OriginalUnitPrice) })
                if (value is { } p && (p < 0 || decimal.Round(p, 2) != p || p >= 10_000_000_000_000m))
                    errors[prefix + name] = [$"Pozycja {i + 1}: cena nieujemna w złotych i groszach."];
            if (item.IsForeign && (item.UnitPrice is not null || item.OriginalUnitPrice is not null))
                errors[prefix + "UnitPrice"] = [$"Pozycja {i + 1}: towary obce nie podlegają wycenie — podaj tylko ilość i właściciela."];
        }
        return errors;
    }

    // Braki wobec minimalnej treści spisu (§21 ust. 2 i 3; 2019: §25 ust. 2 i 3) — przypomnienie, nie blokada zapisu:
    // spis można zapisywać w trakcie liczenia (decyzja właściciela 2026-11-29: wymagalność pól do absolutnego minimum).
    public string[] Gaps()
    {
        var gaps = new List<string>();
        if (string.IsNullOrWhiteSpace(OwnerName)) gaps.Add("brak imienia i nazwiska właściciela (firmy)");
        var items = Items ?? [];
        if (items.Length == 0) gaps.Add("spis nie ma pozycji");
        void Add(string text, IEnumerable<int> positions)
        {
            var list = positions.ToList();
            if (list.Count > 0) gaps.Add(text + ": " + string.Join(", ", list.Take(10)) + (list.Count > 10 ? $" i {list.Count - 10} innych" : ""));
        }
        Add("pozycje bez jednostki miary", items.Select((x, i) => (x, i)).Where(p => string.IsNullOrWhiteSpace(p.x.Unit)).Select(p => p.i + 1));
        Add("pozycje bez ilości", items.Select((x, i) => (x, i)).Where(p => p.x.Quantity is null).Select(p => p.i + 1));
        Add("pozycje bez ceny", items.Select((x, i) => (x, i)).Where(p => !p.x.IsForeign && p.x.UnitPrice is null).Select(p => p.i + 1));
        Add("towary obce bez właściciela", items.Select((x, i) => (x, i)).Where(p => p.x.IsForeign && string.IsNullOrWhiteSpace(p.x.ForeignOwner)).Select(p => p.i + 1));
        return [.. gaps];
    }
}

public sealed record KpirInventoryResponse(int Id, KpirInventoryDraft Inventory, string RowVersion);

// Lista spisów: bez pozycji (spis może mieć tysiące pozycji), z liczbą pozycji i wartościami.
public sealed record KpirInventorySummary(int Id, DateOnly Date, string Reason, string? OwnerName, int ItemCount, decimal ItemsValue,
    decimal Reductions, decimal Total, string? Notes, string RowVersion, int Unpriced = 0);

public sealed record KpirInventoryDeleted(int Deleted);

public sealed record KpirInventoryWriteRequest(Guid? OperationId, string? RowVersion, KpirInventoryDraft? Inventory);

// Objaśnienia do wzoru księgi pkt 21: wskaźnik kosztów ubocznych zakupu = koszty uboczne (kol. 13; 2020–2025 kol. 11)
// × 100 / zakup towarów i materiałów (kol. 12; 2020–2025 kol. 10) — od początku roku do dnia spisu. Program go pokazuje;
// czy podwyższyć ceny o wskaźnik, decyduje podatnik (wycena także według cen zakupu bez wskaźnika).
public sealed record KpirIncidentalIndex(int Year, int ToPeriod, decimal PurchaseGoods, decimal IncidentalCosts, decimal? Rate);

public static class KpirInventoryRules
{
    public static readonly DateOnly Regulation2025From = new(2026, 1, 1);

    public static string Regulation(DateOnly date) => date >= Regulation2025From
        ? "rozporządzenie MFiG z 6 września 2025 r. (Dz.U. 2025 poz. 1299), §20–22"
        : "rozporządzenie MF z 23 grudnia 2019 r. (Dz.U. 2019 poz. 2544), §24–26";

    // Decyzja właściciela 2026-12-24: niepełny spis tylko ostrzega, zaliczka i plik JPK liczą się dalej.
    public static string? UnpricedText(KpirInventorySummary x) => x.Unpriced == 0 ? null
        : $"Spis z natury z {x.Date:dd.MM.yyyy}: pozycje bez ceny albo ilości: {x.Unpriced}. Liczą się jako 0 zł — uzupełnij je, żeby dochód był prawidłowy.";

    public static decimal? Rate(decimal purchaseGoods, decimal incidentalCosts) =>
        purchaseGoods == 0 ? null : decimal.Round(incidentalCosts * 100 / purchaseGoods, 2, MidpointRounding.AwayFromZero);

    // Spis na początek roku (§20 ust. 2): spis na 1 stycznia, a bez niego — spis na koniec poprzedniego roku (31 grudnia).
    public static KpirInventorySummary? Opening(int year, IEnumerable<KpirInventorySummary> inventories)
    {
        var list = inventories.ToList();
        return list.Where(x => x.Reason == KpirInventoryReasons.YearStart && x.Date == new DateOnly(year, 1, 1)).OrderBy(x => x.Id).LastOrDefault()
            ?? list.Where(x => x.Reason == KpirInventoryReasons.YearEnd && x.Date == new DateOnly(year - 1, 12, 31)).OrderBy(x => x.Id).LastOrDefault();
    }

    public static KpirInventorySummary? Closing(int year, IEnumerable<KpirInventorySummary> inventories) =>
        inventories.Where(x => x.Reason == KpirInventoryReasons.YearEnd && x.Date == new DateOnly(year, 12, 31)).OrderBy(x => x.Id).LastOrDefault();
}
