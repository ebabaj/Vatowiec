using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

public sealed record LegacyClosedMonth(string Area, int Period, string? Notes, string ActorName);

// ADR-080 §9 pkt 7: które miesiące starego programu można zamknąć. Niczego nie zamyka; opiera się wyłącznie na uzgodnieniu VAT i podatku dochodowego.
public static class LegacyClosing
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    public static LegacyClosingRow[] Plan(LegacyVatCheckRow[] vat, LegacyTaxCheckRow[] tax, LegacyClosedMonth[] closed, int currentPeriod)
    {
        var known = closed.ToDictionary(x => (x.Area, x.Period));
        LegacyClosingRow Row(string area, int period, IEnumerable<(string Name, decimal Amount)> differences, IEnumerable<string?> remarks)
        {
            var difference = string.Join(", ", differences.Where(x => x.Amount != 0).Select(x => $"{x.Name} {x.Amount.ToString("+#,0.00;-#,0.00", Pl)}"));
            var remark = string.Join(" ", remarks.Where(x => !string.IsNullOrEmpty(x)));
            var done = known.GetValueOrDefault((area, period));
            var state = done is not null ? LegacyClosingStates.Closed : period >= currentPeriod ? LegacyClosingStates.Current
                : difference.Length == 0 && remark.Length == 0 ? LegacyClosingStates.Proposed : LegacyClosingStates.Differs;
            return new(area, period, state, difference.Length == 0 ? null : difference, remark.Length == 0 ? null : remark, done?.Notes, done?.ActorName);
        }

        static string Side(string register) => register == VatRegisterSides.Sale ? "sprzedaż" : "zakup";
        return [.. vat.GroupBy(x => x.Period).Select(g => Row(ClosedPeriodAreas.Vat, g.Key,
                g.SelectMany(x => new[] { ($"{Side(x.Register)} netto", x.NetDifference), ($"{Side(x.Register)} VAT", x.VatDifference) }),
                g.Select(x => x.Remark is null ? null : $"{(x.Register == VatRegisterSides.Sale ? "Sprzedaż" : "Zakup")}: {x.Remark}")))
            .Concat(tax.Select(x => Row(ClosedPeriodAreas.Pit, x.Period, [("przychód", x.RevenueDifference), ("koszt", x.CostDifference)], [x.Remark])))
            .OrderBy(x => x.Period).ThenBy(x => x.Area == ClosedPeriodAreas.Vat ? 0 : 1)];
    }
}
