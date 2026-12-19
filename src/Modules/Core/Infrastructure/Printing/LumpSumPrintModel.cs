using System.Text.Json.Nodes;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

public sealed record LumpSumPrintData(PrintCompany Company, string Taxpayer, string? TaxOfficeCode, string? TaxOfficeName, LumpSumYearResponse Year, DateTimeOffset PrintedAt);

// ADR-085 §6, ADR-083: model szablonu „Ryczałt” — okresy roku właściciela i zestawienie roczne według stawek (do PIT-28). Okres
// zapisany drukuje się z obowiązującej wersji, niezapisany z bieżącego obliczenia — jak w zaliczkach.
public static class LumpSumPrintModel
{
    public static PrintModel Build(LumpSumPrintData data)
    {
        var year = data.Year;
        var quarterly = year.Mode == AdvancePaymentModes.Quarterly;
        string Name(int period) => quarterly ? $"{(period % 100 + 2) / 3}. kwartał {period / 100}" : ClosedPeriodAreas.Month(period);
        static LumpSumPeriod Values(LumpSumPeriodRow row) => row.Saved?.Values ?? row.Values;

        JsonObject Period(LumpSumPeriodRow row, LumpSumPeriod? annual = null)
        {
            var x = annual ?? Values(row);
            var paid = row.Values.Paid; // wpłaty zawsze bieżące — zapisuje się je zwykle po rozliczeniu
            return new JsonObject
            {
                ["okres"] = Name(x.Period),
                ["przychody_z_dzialalnosci"] = x.BusinessRevenue,
                ["najem"] = x.RentRevenue,
                ["przychody"] = x.Revenue,
                ["strata_z_lat_ubieglych"] = x.LossDeduction,
                ["skladki_spoleczne"] = x.SocialDeduction,
                ["inne_odliczenia"] = x.OtherDeduction,
                ["skladka_zdrowotna"] = x.HealthDeduction,
                ["niezaplacone_zobowiazania"] = x.UnpaidIncrease,
                ["nieotrzymane_naleznosci"] = x.UnpaidDecrease,
                ["podstawa"] = x.TaxBase,
                ["ryczalt_przed_odliczeniem"] = x.GrossTax,
                ["odliczono_od_ryczaltu"] = x.TaxDeduction,
                ["kroki"] = Steps(x.Steps),
                ["ryczalt"] = x.Tax,
                ["ryczalt_wczesniejszy"] = x.DueEarlier,
                ["ryczalt_nalezny"] = x.Due,
                ["wplacono_wczesniej"] = x.PaidEarlier,
                ["do_wplaty"] = x.ToPay,
                ["termin"] = KpirPrintModel.Date(x.DueDate),
                ["wplacono"] = paid,
                ["pozostaje"] = x.ToPay is { } toPay ? Math.Max(0, toPay - paid) : null,
                ["stawki"] = new JsonArray([.. x.Rows.Select(rate => (JsonNode)new JsonObject
                {
                    ["zrodlo"] = LumpSumSources.Label(rate.Source),
                    ["kod_zrodla"] = rate.Source,
                    ["stawka"] = RevenueRecordRules.RateText(rate.Rate),
                    ["przychod"] = rate.Revenue,
                    ["procent_przychodow"] = rate.Percent,
                    ["strata_z_lat_ubieglych"] = rate.Loss,
                    ["skladki_spoleczne"] = rate.Social,
                    ["inne_odliczenia"] = rate.Other,
                    ["skladka_zdrowotna"] = rate.Health,
                    ["niezaplacone_faktury"] = rate.Unpaid,
                    ["podstawa"] = rate.TaxBase,
                    ["ryczalt"] = rate.Tax
                })]),
                ["zapisano"] = row.Saved is not null,
                ["wersja"] = row.Saved?.Version,
                ["zapisal"] = row.Saved?.ActorName,
                ["data_zapisu"] = row.Saved is { } saved ? KpirPrintModel.Date(PolishTime.Date(saved.SavedAtUtc)) : null,
                ["zmienione_po_zapisie"] = row.ChangedAfterSave,
                ["uwagi"] = new JsonArray([.. (row.Saved is null ? row.Values.Blocking : []).Select(text => (JsonNode)text)])
            };
        }

        // Ostatni okres liczony od początku roku jest zestawieniem rocznym; przed końcem roku — stanem do tego okresu. Gdy okresy liczy się
        // każdy osobno, zestawienie roczne jest oddzielnym obliczeniem.
        JsonObject? summary = null;
        if (year.Periods is [.., var last])
        {
            summary = Period(last, year.Annual);
            summary["caly_rok"] = Values(last).Period % 100 == 12;
            summary["do_miesiaca"] = ClosedPeriodAreas.Month(Values(last).Period);
            summary["wplaty_razem"] = year.Payments.Sum(x => x.Value.Amount ?? 0);
            summary["ryczalt_za_okresy"] = year.Periods.Sum(x => Values(x).Due ?? 0);
        }
        return new(new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(data.Company),
            ["podatnik"] = new JsonObject { ["nazwa"] = data.Taxpayer, ["kod_urzedu"] = data.TaxOfficeCode, ["urzad"] = data.TaxOfficeName },
            ["rozliczenie"] = new JsonObject
            {
                ["rok"] = year.Year,
                ["wplaty"] = year.Mode is { } mode ? AdvancePaymentModes.Label(mode) : null,
                ["kod_wplat"] = year.Mode,
                ["sposob_liczenia"] = LumpSumMethods.Label(year.Method),
                ["kod_sposobu"] = year.Method ?? LumpSumMethods.YearToDate,
                ["najem_malzenstwa"] = year.Choice?.Value.JointRent == true,
                ["reguly"] = year.RulesVersion,
                ["podstawa_prawna"] = year.RulesSource,
                ["okresy"] = new JsonArray([.. year.Periods.Select(x => (JsonNode)Period(x))]),
                ["ryczalt_razem"] = year.Periods.Sum(x => Values(x).Due ?? 0),
                ["wplaty_razem"] = year.Payments.Sum(x => x.Value.Amount ?? 0)
            },
            ["zestawienie"] = summary,
            ["najem"] = new JsonArray([.. year.Rents.Select(x => (JsonNode)new JsonObject
            {
                ["data"] = KpirPrintModel.Date(x.Value.ReceivedOn),
                ["kwota"] = x.Value.Amount,
                ["opis"] = x.Value.Description,
                ["powiazany"] = x.Value.RelatedParty,
                ["uwagi"] = x.Value.Notes
            })]),
            ["korekty"] = new JsonArray([.. year.Adjustments.Select(x => (JsonNode)new JsonObject
            {
                ["okres"] = ClosedPeriodAreas.Month(x.Value.Period),
                ["rodzaj"] = LumpSumAdjustmentKinds.Label(x.Value.Kind),
                ["kod_rodzaju"] = x.Value.Kind,
                ["stawka"] = x.Value.Rate is { } rate ? RevenueRecordRules.RateText(rate) : null,
                ["kwota"] = x.Value.Amount,
                ["opis"] = x.Value.Description,
                ["dokument"] = x.DocumentNumber,
                ["uwagi"] = x.Value.Notes
            })]),
            ["wplaty"] = new JsonArray([.. year.Payments.Select(x => (JsonNode)new JsonObject
            {
                ["okres"] = ClosedPeriodAreas.Month(x.Value.Period),
                ["data"] = KpirPrintModel.Date(x.Value.PaidOn),
                ["kwota"] = x.Value.Amount,
                ["uwagi"] = x.Value.Notes
            })]),
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        });
    }

    // Kroki z reguł podatkowych (ADR-086): co i ile odjęto albo dodano.
    internal static JsonArray Steps(TaxStepResult[]? steps) => new([.. (steps ?? []).Select(x => (JsonNode)new JsonObject
    {
        ["nazwa"] = x.Name,
        ["od_podatku"] = x.Place == TaxRulePlaces.Tax,
        ["kwota"] = x.Amount,
        ["limit"] = x.Limit,
        ["uwzgledniono"] = x.Used
    })]);
}
