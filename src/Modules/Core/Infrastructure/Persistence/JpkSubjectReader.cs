using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Persistence;

// Podmiot1 plików JPK (ADR-067 §3.4, ADR-075 §4, ADR-088 §4): kontrahent 0 — NIP, nazwa na ostatni dzień okresu, forma działalności;
// osoba fizyczna — imię, nazwisko, data urodzenia z kontaktu „Właściciel”; e-mail i telefon z kontaktu „Dla JPK”.
internal static class JpkSubjectReader
{
    public static async Task<JpkV7Subject> Read(CompanyDbContext db, DateOnly lastDay, CancellationToken ct)
    {
        var company = await db.Contractors.AsNoTracking().Where(x => x.Id == 0)
            .Select(x => new { x.TaxId, x.LegalFormId, Name = CompanyDbContext.ContractorNameOn(x.Id, lastDay) }).SingleOrDefaultAsync(ct);
        var contacts = await db.ContractorContacts.AsNoTracking()
            .Where(x => x.ContractorId == 0 && (x.PositionId == ContactPosition.OwnerId || x.PositionId == ContactPosition.JpkContactId))
            .OrderBy(x => x.Id).ToListAsync(ct);
        var owner = contacts.FirstOrDefault(x => x.PositionId == ContactPosition.OwnerId);
        var jpk = contacts.FirstOrDefault(x => x.PositionId == ContactPosition.JpkContactId);
        var taxId = company?.TaxId is { } tax ? new string([.. tax.Where(char.IsAsciiDigit)]) : null;
        return new(taxId, company?.LegalFormId == LegalForm.NaturalPersonId, company?.Name, owner?.FirstName, owner?.Name, owner?.BirthDate, jpk?.Email, jpk?.Phone);
    }
}
