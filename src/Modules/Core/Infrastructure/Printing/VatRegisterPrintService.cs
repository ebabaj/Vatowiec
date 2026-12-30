using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083 §3.3: dane wydruku ewidencji VAT — wiersze jak na ekranie „Rejestry VAT” (strona, rejestr, miesiące, „tylko
// do JPK”, filtry i sortowanie użytkownika; bez sortowania — kolejność pliku JPK) z tego samego zapytania
// (VatEntryTableQuery), dane firmy (kontrahent 0) na ostatni dzień okresu.
public sealed class VatRegisterPrintService(CompanyDbContext db, TimeProvider clock)
{
    public const int MaxRows = 50_000;

    public async Task<PrintModel> Register(VatEntrySearchRequest value, OwnField[]? own, CancellationToken ct)
    {
        var rows = await new VatEntryTableQuery(db, own).Page(value with { Offset = 0, Limit = MaxRows + 1 }, ct);
        if (rows.Length > MaxRows)
            throw new VatEntryException(400, "vat_print_too_large",
                $"Wydruk obejmuje ponad {MaxRows:N0} wierszy ewidencji. Zawęź okres, rejestr albo filtry i drukuj częściami.");
        var name = value.VatRegisterId is { } id
            ? await db.VatRegisters.AsNoTracking().Where(x => x.Id == id).Select(x => x.Name ?? x.Code).SingleOrDefaultAsync(ct)
            : null;
        var to = value.Period.To;
        var company = await KpirPrintService.Company(db, new DateOnly(to / 100, to % 100, 1).AddMonths(1).AddDays(-1), ct);
        return VatRegisterPrintModel.Build(new VatRegisterPrintData(company, value.Register, name, value.Period.From, to, value.OnlyJpk,
            value.Filters is { Length: > 0 }, rows, clock.GetUtcNow()));
    }
}
