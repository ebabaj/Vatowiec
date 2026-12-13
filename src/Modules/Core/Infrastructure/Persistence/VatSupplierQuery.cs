using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed record VatSupplierRow(Contractor Contractor, int Entries, string? Operation, string? Note, ExternalVerification? LastCheck);

// Uwaga właściciela 2026-12-13: dostawcy okresu JPK do sprawdzenia statusu VAT. Sprzedawcy dokumentów z wierszami rejestru
// zakupu w miesiącach from–to (bez kontrahenta 0 — własnej firmy). Rodzaj sprawdzenia według tych samych warunków, które
// stawia zapis sprawdzenia (VerificationEndpoints): MF — PL i NIP z 10 cyfr, VIES — numer VAT UE z prefiksem państwa UE.
public sealed class VatSupplierQuery(CompanyDbContext db)
{
    public const string MfStatus = "MfStatus", Vies = "Vies";

    public async Task<VatSupplierRow[]> List(int first, int last, CancellationToken ct)
    {
        var counts = await (
            from e in db.VatRegisterEntries.AsNoTracking()
            where e.Register == VatRegisterKind.Purchase && e.Period >= first && e.Period <= last
            join p in db.DocumentParties.AsNoTracking() on e.DocumentId equals p.DocumentId
            join role in db.DocumentPartyRoles.AsNoTracking() on p.PartyRoleId equals role.Id
            where role.Code == "Seller" && p.ContractorId != 0
            group e by p.ContractorId into g
            select new { ContractorId = g.Key, Entries = g.Select(x => x.Id).Distinct().Count() }).ToListAsync(ct);
        var ids = counts.Select(x => x.ContractorId).ToList();
        if (ids.Count == 0) return [];
        var contractors = await db.Contractors.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        var checks = await db.ExternalVerifications.AsNoTracking()
            .Where(v => ids.Contains(v.ContractorId) && (v.Operation == MfStatus || v.Operation == Vies))
            .ToListAsync(ct);
        return [.. contractors.Select(c =>
        {
            var (operation, note) = Operation(c);
            var latest = operation is null ? null : checks.Where(v => v.ContractorId == c.Id && v.Operation == operation)
                .OrderByDescending(v => v.StartedAtUtc).FirstOrDefault();
            return new VatSupplierRow(c, counts.First(x => x.ContractorId == c.Id).Entries, operation, note, latest);
        }).OrderBy(x => x.Contractor.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Contractor.Id)];
    }

    public static (string? Operation, string? Note) Operation(Contractor c)
    {
        var nip = Clean(c.TaxId);
        var vat = Clean(c.VatEuId);
        if (c.CountryCode == "PL")
            return nip is not null && Regex.IsMatch(nip, "^[0-9]{10}$") ? (MfStatus, null) : (null, "Brak polskiego NIP z 10 cyfr — nie można sprawdzić w wykazie MF.");
        if (vat is not null && Regex.IsMatch(vat, "^[A-Z]{2}[A-Z0-9+*.]{2,12}$") && TaxSchemeSeed.VatEuPrefixes.Contains(vat[..2]))
            return (Vies, null);
        return (null, "Kontrahent spoza Polski bez numeru VAT UE — nie można sprawdzić w VIES.");
    }

    private static string? Clean(string? text)
    {
        var clean = Regex.Replace(text ?? "", @"[\s\-.]", "").ToUpperInvariant();
        return clean.Length == 0 ? null : clean;
    }
}
