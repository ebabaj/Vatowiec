using System.Text.Json.Nodes;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

public sealed record JpkLedgerPrintData(PrintCompany Company, JpkLedgerPreview Preview, string? CaseNumber, DateTimeOffset PrintedAt);

// ADR-088 §8: podsumowanie pliku JPK_PKPIR, JPK_EWP albo JPK_ST do akt. Liczby pochodzą wprost z podglądu pliku.
public static class JpkLedgerPrintModel
{
    public static PrintModel Build(JpkLedgerPrintData data)
    {
        var x = data.Preview;
        return new(new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(data.Company),
            ["plik"] = new JsonObject
            {
                ["rodzaj"] = x.Kind,
                ["nazwa"] = x.Name ?? JpkLedgerKinds.Label(x.Kind),
                ["wzor"] = x.FormLabel,
                ["na_zadanie"] = x.OnDemand,
                ["okres_od"] = KpirPrintModel.Date(x.From),
                ["okres_do"] = KpirPrintModel.Date(x.To),
                ["cel"] = JpkLedgerText.Purpose(x.Purpose),
                ["koryguje"] = x.CorrectsDocumentNumber,
                ["znak_sprawy"] = data.CaseNumber,
                ["forma"] = IncomeTaxForms.Label(x.IncomeTaxForm),
                ["wiersze"] = x.Rows,
                ["suma"] = x.Total,
                ["odpisy_roku"] = x.YearWriteOffs,
                ["bez_kontrahenta"] = x.Placeholders,
                ["gotowy"] = x.CanGenerate,
                ["liczba_zmian"] = x.ChangeCount
            },
            ["dochod"] = x.Income is not { } i ? null : new JsonObject
            {
                ["przychod"] = i.Revenue,
                ["spis_poczatkowy"] = i.Opening,
                ["zrodlo_spisu_poczatkowego"] = i.OpeningSource,
                ["zakup_towarow"] = i.PurchaseGoods,
                ["koszty_uboczne"] = i.IncidentalCosts,
                ["spis_koncowy"] = i.Closing,
                ["zrodlo_spisu_koncowego"] = i.ClosingSource,
                ["pozostale_wydatki"] = i.Expenses,
                ["wynagrodzenia_w_naturze"] = i.InKindWages,
                ["koszty"] = i.Costs,
                ["dochod"] = i.Income,
                ["dochod_z_zaliczek"] = i.Advances,
                ["miesiac_zaliczek"] = i.AdvancesPeriod is { } period ? ClosedPeriodAreas.Month(period) : null
            },
            ["uwagi"] = new JsonArray([.. x.Remarks.Select(r => (JsonNode)new JsonObject
            {
                ["rodzaj"] = JpkLedgerRemarkKinds.Label(r.Kind),
                ["wstrzymuje"] = r.IsBlocking,
                ["pozycja"] = r.Subject,
                ["tekst"] = r.Text
            })]),
            ["zmiany"] = new JsonArray([.. x.Changes.Select(c => (JsonNode)new JsonObject { ["zmiana"] = c.Change, ["tekst"] = c.Text })]),
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        });
    }
}
