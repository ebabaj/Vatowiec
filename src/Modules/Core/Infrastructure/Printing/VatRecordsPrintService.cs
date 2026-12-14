using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083 §3.4: dane wydruku całej ewidencji VAT — obie strony, wszystkie rejestry, kolejność pliku JPK (to samo
// zapytanie co ekran „Rejestry VAT”), dane firmy (kontrahent 0) na ostatni dzień okresu.
public sealed class VatRecordsPrintService(CompanyDbContext db, TimeProvider clock)
{
    public async Task<PrintModel> Records(int from, int to, CancellationToken ct)
    {
        var period = new TablePeriod(TablePeriods.VatPeriod, from, to);
        if (!TablePeriods.ValidVat(period))
            throw new VatEntryException(400, "validation_failed", "Wybierz miesiące ewidencji (RRRRMM–RRRRMM).",
                new() { ["Period"] = ["Miesiące ewidencji."] });
        var query = new VatEntryTableQuery(db);
        var sales = await query.Page(new(VatRegisterSides.Sale, null, period, Limit: VatRegisterPrintService.MaxRows + 1), ct);
        var purchases = await query.Page(new(VatRegisterSides.Purchase, null, period, Limit: VatRegisterPrintService.MaxRows + 1), ct);
        if (sales.Length + purchases.Length > VatRegisterPrintService.MaxRows)
            throw new VatEntryException(400, "vat_print_too_large",
                $"Wydruk obejmuje ponad {VatRegisterPrintService.MaxRows:N0} wierszy ewidencji. Wybierz mniej miesięcy i drukuj częściami.");
        var company = await KpirPrintService.Company(db, new DateOnly(to / 100, to % 100, 1).AddMonths(1).AddDays(-1), ct);
        return VatRecordsPrintModel.Build(new(company, from, to, sales, purchases, clock.GetUtcNow()));
    }
}
