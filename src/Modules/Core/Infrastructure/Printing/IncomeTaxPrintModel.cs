using System.Text.Json.Nodes;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

public sealed record IncomeTaxPrintData(PrintCompany Company, string Taxpayer, string? TaxOfficeCode, string? TaxOfficeName, IncomeTaxYearResponse Year, DateTimeOffset PrintedAt);

// ADR-084 §7, ADR-083: model szablonu „Zaliczki na podatek dochodowy” — rok podatnika z obliczeniem każdego okresu. Okres
// zapisany drukuje się z obowiązującej wersji, niezapisany z bieżącego obliczenia (pole „zapisano” mówi, który to przypadek).
public static class IncomeTaxPrintModel
{
    public static PrintModel Build(IncomeTaxPrintData data)
    {
        var year = data.Year;
        var quarterly = year.Mode == AdvancePaymentModes.Quarterly;
        var periods = new JsonArray([.. year.Periods.Select(row =>
        {
            var x = row.Saved?.Values ?? row.Values;
            var paid = row.Values.Paid; // wpłaty zawsze bieżące — zapisuje się je zwykle po rozliczeniu
            return (JsonNode)new JsonObject
            {
                ["okres"] = quarterly ? $"{(x.Period % 100 + 2) / 3}. kwartał {x.Period / 100}" : ClosedPeriodAreas.Month(x.Period),
                ["przychody"] = x.Revenue,
                ["koszty"] = x.Costs,
                ["inne_przychody"] = x.OtherRevenue,
                ["inne_koszty"] = x.OtherCosts,
                ["roznica_remanentow"] = x.InventoryDifference,
                ["spis_na_31_grudnia"] = x.YearEndInventory,
                ["dochod"] = x.Income,
                ["strata_z_lat_ubieglych"] = x.LossDeduction,
                ["skladki_spoleczne"] = x.SocialDeduction,
                ["skladka_zdrowotna"] = x.HealthDeduction,
                ["inne_odliczenia"] = x.OtherDeduction,
                ["niezaplacone_zobowiazania"] = x.UnpaidIncrease,
                ["nieotrzymane_naleznosci"] = x.UnpaidDecrease,
                ["podstawa"] = x.TaxBase,
                ["odliczono_od_podatku"] = x.TaxDeduction,
                ["kroki"] = LumpSumPrintModel.Steps(x.Steps),
                ["podatek"] = x.Tax,
                ["dochod_z_zeznania"] = x.SimplifiedIncome,
                ["rok_zeznania"] = x.SimplifiedReturnYear,
                ["zaliczki_wczesniejsze"] = x.DueEarlier,
                ["zaliczka_nalezna"] = x.Due,
                ["wplacono_wczesniej"] = x.PaidEarlier,
                ["do_wplaty"] = x.ToPay,
                ["termin"] = KpirPrintModel.Date(x.DueDate),
                ["wplacono"] = paid,
                ["pozostaje"] = x.ToPay is { } toPay ? Math.Max(0, toPay - paid) : null,
                ["zapisano"] = row.Saved is not null,
                ["wersja"] = row.Saved?.Version,
                ["zapisal"] = row.Saved?.ActorName,
                ["data_zapisu"] = row.Saved is { } saved ? KpirPrintModel.Date(PolishTime.Date(saved.SavedAtUtc)) : null,
                ["zmienione_po_zapisie"] = row.ChangedAfterSave,
                ["uwagi"] = new JsonArray([.. (row.Saved is null ? row.Values.Blocking : []).Select(text => (JsonNode)text)])
            };
        })]);
        return new(new JsonObject
        {
            ["firma"] = KpirPrintModel.Company(data.Company),
            ["podatnik"] = new JsonObject { ["nazwa"] = data.Taxpayer, ["kod_urzedu"] = data.TaxOfficeCode, ["urzad"] = data.TaxOfficeName },
            ["rozliczenie"] = new JsonObject
            {
                ["rok"] = year.Year,
                ["forma"] = year.Form is { } form ? IncomeTaxForms.Label(form) : null,
                ["kod_formy"] = year.Form,
                ["zaliczki"] = year.Mode is { } mode ? AdvancePaymentModes.Label(mode) : null,
                ["kod_zaliczek"] = year.Mode,
                ["reguly"] = year.RulesVersion,
                ["podstawa_prawna"] = year.RulesSource,
                ["okresy"] = periods,
                ["zaliczki_razem"] = year.Periods.Sum(row => (row.Saved?.Values ?? row.Values).Due ?? 0),
                ["wplaty_razem"] = year.Payments.Sum(x => x.Value.Amount ?? 0)
            },
            ["wplaty"] = new JsonArray([.. year.Payments.Select(x => (JsonNode)new JsonObject
            {
                ["okres"] = ClosedPeriodAreas.Month(x.Value.Period),
                ["data"] = KpirPrintModel.Date(x.Value.PaidOn),
                ["kwota"] = x.Value.Amount,
                ["uwagi"] = x.Value.Notes
            })]),
            ["korekty"] = new JsonArray([.. year.Adjustments.Select(x => (JsonNode)new JsonObject
            {
                ["okres"] = ClosedPeriodAreas.Month(x.Value.Period),
                ["rodzaj"] = TaxAdjustmentKinds.Label(x.Value.Kind),
                ["kod_rodzaju"] = x.Value.Kind,
                ["kwota"] = x.Value.Amount,
                ["opis"] = x.Value.Description,
                ["dokument"] = x.DocumentNumber,
                ["uwagi"] = x.Value.Notes
            })]),
            ["wydruk"] = KpirPrintModel.Printed(data.PrintedAt)
        });
    }
}
