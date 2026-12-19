using System.Text.Json.Nodes;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-087 §8, ADR-083: modele szablonów środków trwałych i wyposażenia. Środek ma na wszystkich wydrukach te same zmienne (Card); kwoty
// odpisów pochodzą z zapisanych odpisów, a miesiące jeszcze niezatwierdzone — z planu i są oznaczone.
public static class AssetPrintModel
{
    private static PrintModel Model(PrintCompany company, DateTimeOffset printedAt, params (string Name, JsonNode? Value)[] parts)
    {
        var data = new JsonObject { ["firma"] = KpirPrintModel.Company(company) };
        foreach (var (name, value) in parts) data[name] = value;
        data["wydruk"] = KpirPrintModel.Printed(printedAt);
        return new(data);
    }

    private static JsonArray Array<T>(IEnumerable<T> rows, Func<T, int, JsonNode> node) => new([.. rows.Select(node)]);

    private static int EndOf(int year) => year * 100 + 12;

    // Ewidencja (wykaz) roku: środki wpisane do końca roku i niewykreślone przed jego początkiem.
    public static PrintModel Register(PrintCompany company, int year, AssetDetails[] assets, DateTimeOffset printedAt)
    {
        var rows = AssetOrder.Sort(assets.Where(x => x.Data.IsDepreciated && x.Data.EntryPeriod <= EndOf(year) && !(Ended(x)?.Date?.Year < year))).ToArray();
        var cards = rows.Select((x, i) => Card(x, EndOf(year), i + 1)).ToArray();
        return Model(company, printedAt, ("ewidencja", new JsonObject
        {
            ["rok"] = year,
            ["srodki"] = new JsonArray([.. cards]),
            ["wartosc_poczatkowa"] = Sum(cards, "wartosc"),
            ["odpisy_roku"] = Sum(cards, "odpisy_roku"),
            ["odpisy_roku_koszt"] = Sum(cards, "odpisy_roku_koszt"),
            ["umorzenie"] = Sum(cards, "umorzenie"),
            ["netto"] = Sum(cards, "netto")
        }));
    }

    public static PrintModel Equipment(PrintCompany company, AssetDetails[] assets, int today, DateTimeOffset printedAt)
    {
        var cards = AssetOrder.Sort(assets.Where(x => !x.Data.IsDepreciated)).Select((x, i) => Card(x, today, i + 1)).ToArray();
        return Model(company, printedAt, ("ewidencja", new JsonObject
        {
            ["srodki"] = new JsonArray([.. cards]),
            ["wartosc_poczatkowa"] = Sum(cards, "wartosc")
        }));
    }

    // Tabela odpisów roku: miesiące w kolumnach; odpis z planu (niezatwierdzony) ma zatwierdzony = fałsz.
    public static PrintModel Year(PrintCompany company, int year, AssetDetails[] assets, DateTimeOffset printedAt)
    {
        var rows = AssetOrder.Sort(assets.Where(x => x.Plan.Rows.Any(r => r.Period / 100 == year))).ToArray();
        var cells = new List<(int Month, decimal Amount, decimal Cost)>();
        var cards = rows.Select((x, i) =>
        {
            var card = Card(x, EndOf(year), i + 1);
            var own = x.Plan.Rows.Where(r => r.Period / 100 == year).ToArray();
            card["miesiace"] = Array(Enumerable.Range(1, 12), (month, _) =>
            {
                var part = own.Where(r => r.Period % 100 == month).ToArray();
                cells.Add((month, part.Sum(r => r.Amount), part.Sum(r => r.Cost)));
                return new JsonObject
                {
                    ["miesiac"] = month,
                    ["kwota"] = part.Length == 0 ? null : part.Sum(r => r.Amount),
                    ["koszt"] = part.Length == 0 ? null : part.Sum(r => r.Cost),
                    ["zatwierdzony"] = part.All(r => r.Booked)
                };
            });
            card["razem"] = own.Sum(r => r.Amount);
            card["razem_koszt"] = own.Sum(r => r.Cost);
            card["umorzenie_na_koniec"] = own[^1].Total;
            card["netto_na_koniec"] = own[^1].Net;
            return card;
        }).ToArray();
        return Model(company, printedAt, ("tabela", new JsonObject
        {
            ["rok"] = year,
            ["srodki"] = new JsonArray([.. cards]),
            ["miesiace"] = Array(Enumerable.Range(1, 12), (month, _) => new JsonObject
            {
                ["miesiac"] = month,
                ["kwota"] = cells.Where(x => x.Month == month).Sum(x => x.Amount),
                ["koszt"] = cells.Where(x => x.Month == month).Sum(x => x.Cost)
            }),
            ["razem"] = cells.Sum(x => x.Amount),
            ["razem_koszt"] = cells.Sum(x => x.Cost),
            ["sa_niezatwierdzone"] = rows.Any(x => x.Plan.Rows.Any(r => r.Period / 100 == year && !r.Booked))
        }));
    }

    public static PrintModel Plan(PrintCompany company, AssetDetails asset, int today, DateTimeOffset printedAt) => Model(company, printedAt,
        ("srodek", Card(asset, today)),
        ("plan", new JsonObject
        {
            ["lata"] = Array(asset.Plan.Rows.GroupBy(x => x.Period / 100), (year, _) => new JsonObject
            {
                ["rok"] = year.Key,
                ["odpis"] = year.Sum(x => x.Amount),
                ["koszt"] = year.Sum(x => x.Cost),
                ["wiersze"] = Array(year, (x, _) => new JsonObject
                {
                    ["okres"] = ClosedPeriodAreas.Month(x.Period),
                    ["rodzaj"] = AssetWriteOffKinds.Label(x.Kind),
                    ["kod_rodzaju"] = x.Kind,
                    ["odpis"] = x.Amount,
                    ["koszt"] = x.Cost,
                    ["nie_koszt"] = x.NotCost,
                    ["wartosc"] = x.Value,
                    ["umorzenie"] = x.Total,
                    ["netto"] = x.Net,
                    ["zatwierdzony"] = x.Booked,
                    ["uwagi"] = x.Notes
                })
            }),
            ["razem"] = asset.Plan.Rows.Sum(x => x.Amount),
            ["razem_koszt"] = asset.Plan.Rows.Sum(x => x.Cost),
            ["uwagi"] = new JsonArray([.. asset.Plan.Blocking.Select(x => (JsonNode)x)])
        }));

    public static PrintModel Statement(PrintCompany company, AssetStatementItem x, DateTimeOffset printedAt) => Model(company, printedAt, ("zestawienie", new JsonObject
    {
        ["numer"] = x.Number,
        ["data"] = KpirPrintModel.Date(TablePeriods.Next(x.Period).AddDays(-1)),
        ["okres"] = ClosedPeriodAreas.Month(x.Period),
        ["rodzaj"] = AssetStatementKinds.Label(x.Kind),
        ["korekta"] = x.Kind == AssetStatementKinds.Correction,
        ["w_ksiedze"] = x.InLedger,
        ["odpis"] = x.Amount,
        ["koszt"] = x.Cost,
        ["nie_koszt"] = x.Amount - x.Cost,
        ["uwagi"] = x.Notes,
        ["zatwierdzil"] = x.ActorName,
        ["pozycje"] = Array(x.Rows, (r, i) => new JsonObject
        {
            ["lp"] = i + 1,
            ["nr_inwentarzowy"] = r.InventoryNumber,
            ["nazwa"] = r.Name,
            ["rodzaj"] = AssetWriteOffKinds.Label(r.Kind),
            ["kod_rodzaju"] = r.Kind,
            ["odpis"] = r.Amount,
            ["koszt"] = r.Cost,
            ["nie_koszt"] = r.Amount - r.Cost
        })
    }));

    public static PrintModel Acceptance(PrintCompany company, AssetDetails asset, DateTimeOffset printedAt) =>
        Model(company, printedAt, ("srodek", Card(asset, asset.Data.EntryPeriod ?? TablePeriods.Of(PolishTime.Date(printedAt)))));

    public static PrintModel Disposal(PrintCompany company, AssetDetails asset, DateTimeOffset printedAt)
    {
        var end = Ended(asset) ?? throw new InvalidOperationException("Środek nie jest wykreślony.");
        var residual = asset.Plan.Rows.Where(x => x.Kind == AssetWriteOffKinds.Residual).ToArray();
        var net = residual.Sum(x => x.Amount) + (asset.Plan.Rows.LastOrDefault()?.Net ?? 0);
        return Model(company, printedAt, ("srodek", Card(asset, end.Effective)), ("wykreslenie", new JsonObject
        {
            ["data"] = KpirPrintModel.Date(end.Date),
            ["przyczyna"] = AssetEventKinds.Label(end.Kind),
            ["kod_przyczyny"] = end.Kind,
            ["dokument"] = end.DocumentNumber,
            ["uwagi"] = end.Notes,
            ["niezamortyzowane"] = asset.Data.IsDepreciated ? net : null,
            ["niezamortyzowane_koszt"] = asset.Data.IsDepreciated ? residual.Sum(x => x.Cost) : null
        }));
    }

    private static AssetEventDraft? Ended(AssetDetails x) => AssetCard.End(AssetCard.Active(x.Events));

    private static decimal Sum(JsonObject[] cards, string field) => cards.Sum(x => (decimal?)x[field] ?? 0);

    // Środek na koniec miesiąca `period`; „odpisy_roku” to odpisy zapisane w roku tego miesiąca.
    private static JsonObject Card(AssetDetails x, int period, int? number = null)
    {
        var (data, events) = (x.Data, AssetCard.Active(x.Events));
        var terms = AssetCard.TermsAt(data, period);
        var value = AssetCard.Value(data, events, period);
        var end = AssetCard.End(events) is { } found && found.Effective <= period ? found : null;
        var booked = x.WriteOffs.Where(w => w.Period <= period).ToArray();
        var year = booked.Where(w => w.Period / 100 == period / 100).ToArray();
        var depreciated = data.IsDepreciated;
        decimal? Written(decimal amount) => depreciated ? amount : null;
        return new JsonObject
        {
            ["lp"] = number,
            ["nr_inwentarzowy"] = data.InventoryNumber,
            ["nazwa"] = data.Name,
            ["status"] = AssetStatuses.Label(data.Status),
            ["kod_statusu"] = data.Status,
            ["kst"] = data.Symbol,
            ["kst_nazwa"] = FixedAssetClasses.Find(data.Symbol)?.Name,
            ["rodzaj_wartosci_niematerialnej"] = data.IntangibleKind is null ? null : IntangibleKinds.Label(data.IntangibleKind),
            ["data_nabycia"] = KpirPrintModel.Date(data.AcquiredOn),
            ["data_przyjecia"] = KpirPrintModel.Date(data.AcceptedOn),
            ["data_ewidencji"] = KpirPrintModel.Date(data.EnteredOn),
            ["rodzaj_dokumentu"] = data.AcquisitionKind is null ? null : AssetAcquisitions.Label(data.AcquisitionKind),
            ["dokument"] = data.DocumentNumber,
            ["numer_ksef"] = data.KsefNumber,
            ["numer_ot"] = data.AcceptanceNumber,
            ["miejsce"] = data.Place,
            ["osoba"] = data.Person,
            ["udzial"] = data.OwnershipShare,
            ["samochod"] = data.CarKind is null ? null : AssetCarKinds.Label(data.CarKind),
            ["vat_odliczony"] = data.DeductedVat,
            ["uwagi"] = data.Notes,
            ["skladniki"] = Array(data.Items ?? [], (i, _) => new JsonObject { ["nazwa"] = i.Name, ["kwota"] = i.Amount, ["dokument"] = i.DocumentNumber }),
            ["wartosc_poczatkowa"] = data.InitialValue,
            ["wartosc"] = value,
            ["zmiana_wartosci"] = value - data.InitialValue,
            ["metoda"] = terms is null ? null : DepreciationMethods.Label(terms.Method),
            ["kod_metody"] = terms?.Method,
            ["stawka"] = terms?.YearlyRate,
            ["stawka_podstawowa"] = terms?.Rate,
            ["wspolczynnik"] = terms?.Factor,
            ["liczba_miesiecy"] = terms?.Months,
            ["odpisy_roku"] = Written(year.Sum(w => w.Amount)),
            ["odpisy_roku_koszt"] = Written(year.Sum(w => w.Cost)),
            ["umorzenie"] = Written(booked.Sum(w => w.Amount)),
            ["umorzenie_koszt"] = Written(booked.Sum(w => w.Cost)),
            ["netto"] = Written(value - booked.Sum(w => w.Amount)),
            ["niezatwierdzone_od"] = x.Plan.Rows.FirstOrDefault(r => !r.Booked && r.Period <= period) is { } missing ? ClosedPeriodAreas.Month(missing.Period) : null,
            ["data_wykreslenia"] = KpirPrintModel.Date(end?.Date),
            ["przyczyna_wykreslenia"] = end is null ? null : AssetEventKinds.Label(end.Kind),
            ["dokument_wykreslenia"] = end?.DocumentNumber
        };
    }
}
