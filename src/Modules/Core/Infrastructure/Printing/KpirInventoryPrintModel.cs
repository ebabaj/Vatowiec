using System.Text.Json.Nodes;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083 §3.2, ADR-082 §8: model szablonu „Spis z natury” — arkusz spisu ze stanu formularza (także niezapisanego).
public static class KpirInventoryPrintModel
{
    public static PrintModel Build(KpirInventoryDraft draft, PrintCompany company, DateTimeOffset printedAt)
    {
        var items = draft.Items ?? [];
        var inventory = new JsonObject
        {
            ["data"] = KpirPrintModel.Date(draft.Date),
            ["okazja"] = KpirInventoryReasons.Label(draft.Reason),
            ["kod_okazji"] = draft.Reason,
            ["wlasciciel"] = draft.OwnerName ?? company.Name,
            ["sporzadzili"] = draft.Participants,
            ["uwagi"] = draft.Notes,
            ["pomniejszenie_22p"] = draft.Reduction22p is { } r1 && r1 != 0 ? r1 : null,
            ["pomniejszenie_nieuregulowane"] = draft.ReductionUnpaid is { } r2 && r2 != 0 ? r2 : null,
            ["wartosc_pozycji"] = draft.ItemsValue,
            ["pomniejszenia"] = draft.Reductions,
            ["wartosc"] = draft.Total,
            ["liczba_pozycji"] = items.Length,
            // Do 2025 r. (§25 rozporządzenia 2019) arkusz podpisują także osoby sporządzające spis; od 2026 r. — właściciel.
            ["przed_2026"] = draft.Date is { } d && d < KpirInventoryRules.Regulation2025From,
            ["podstawa"] = draft.Date is { } p ? KpirInventoryRules.Regulation(p) : null
        };
        var positions = new JsonArray([.. items.Select((x, i) => (JsonNode)new JsonObject
        {
            ["lp"] = i + 1,
            ["rodzaj"] = KpirInventoryKinds.Label(x.Kind),
            ["nazwa"] = x.Name,
            ["jm"] = x.Unit,
            ["ilosc"] = x.Quantity,
            ["cena"] = x.IsForeign ? null : x.UnitPrice,
            ["wartosc"] = x.Value,
            ["cena_pierwotna"] = x.OriginalUnitPrice,
            ["obcy"] = x.IsForeign,
            ["wlasciciel_obcego"] = x.ForeignOwner,
            ["uwagi"] = x.Notes
        })]);
        return new(new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(company),
            ["spis"] = inventory,
            ["pozycje"] = positions,
            ["wydruk"] = KpirPrintModel.Printed(printedAt)
        });
    }
}
