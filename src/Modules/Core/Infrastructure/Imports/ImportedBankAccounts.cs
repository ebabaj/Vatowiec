using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-066 §8 (decyzja właściciela 2026-12-13): rachunek sprzedawcy podany w importowanej fakturze (FakturaXL, KSeF) jest
// treścią faktury — trafia do kartoteki sprzedawcy (gdy go tam nie ma) i jako rachunek dokumentu. Numer sprawdza wcześniej
// wspólny walidator (IBankAccountValidator); niepoprawnego importy nie zapisują. Nowy wpis kartoteki nie jest domyślny.
public static class ImportedBankAccounts
{
    // Ten sam numer w kartotece — NRB z „PL” albo bez, bez spacji i myślników.
    public static string Key(string number)
    {
        var n = BankAccountPreparation.Normalize(number);
        return n.Length == 28 && n.StartsWith("PL", StringComparison.Ordinal) && n[2..].All(char.IsAsciiDigit) ? n[2..] : n;
    }

    public static async Task<int> Resolve(CompanyDbContext db, int contractorId, string number, string? bankName, string? currency,
        Guid actor, Guid issuer, string actorName, string correlation, DateTimeOffset now, CancellationToken ct)
    {
        var key = Key(number);
        var existing = await db.ContractorBankAccounts.Where(x => x.ContractorId == contractorId).Select(x => new { x.Id, x.AccountNumber }).ToListAsync(ct);
        if (existing.FirstOrDefault(x => Key(x.AccountNumber) == key) is { } found) return found.Id;
        var known = currency is not null && await db.Currencies.AnyAsync(x => x.Code == currency, ct);
        var row = new ContractorBankAccount(contractorId, number, known ? currency : null)
        {
            BankName = string.IsNullOrWhiteSpace(bankName) ? null : bankName.Trim()[..Math.Min(bankName.Trim().Length, 200)]
        };
        db.ContractorBankAccounts.Add(row);
        await db.SaveChangesAsync(ct);
        db.ContractorChanges.Add(new ContractorChange(row.ContractorId, actor, issuer, actorName, now, correlation, null,
            ContractorDetailMapping.Snapshot(row), "ContractorBankAccount", row.Id));
        await db.SaveChangesAsync(ct);
        return row.Id;
    }
}
