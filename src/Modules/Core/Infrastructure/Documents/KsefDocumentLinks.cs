using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-055 §11: faktura w skrzynce KSeF i dokument w Vatowcu, które są tą samą fakturą, mają być powiązane. Jedyne miejsce tej reguły.
// Ten sam numer KSeF — program wiąże sam (treści dokumentu nie zmienia). Dokument bez numeru KSeF, z tym samym wystawcą, numerem, datą
// i kwotą — tylko propozycja: numer dopisuje DocumentWriter.AssignKsef po zgodzie użytkownika. Różnica albo kilka możliwości — Problem.
public static class KsefDocumentLinks
{
    public sealed record Match(int InvoiceId, string KsefNumber, string? Number, string Role, string? Counterparty, DateTimeOffset? AcquiredAt,
        int DocumentId, bool AddsNumber, string? Problem)
    {
        // Dokument nie ma wystawcy, a zgadza się sprzedawca (SameInvoice.Unsigned). AuthorId — kogo wpisze zatwierdzone powiązanie; null przy
        // samofakturowaniu albo gdy KSeF tego nie podał: wystawcę wskazuje wtedy użytkownik.
        public bool MissingAuthor { get; init; }
        public int? AuthorId { get; init; }
    }

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static async Task<List<Match>> Find(CompanyDbContext db, CancellationToken ct, int? documentId = null)
    {
        var open = db.KsefInvoices.AsNoTracking().Where(x => x.DocumentId == null);
        if (documentId is not null)
        {
            var one = await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => new { x.KsefNumber, x.NumberNormalized }).SingleOrDefaultAsync(ct);
            if (one is null) return [];
            open = one.KsefNumber is { } known ? open.Where(x => x.KsefNumber == known)
                : open.Where(x => x.InvoiceNumber != null && x.InvoiceNumber.Replace(" ", "").ToUpper() == one.NumberNormalized);
        }
        var invoices = await open.Select(x => new
        {
            x.Id,
            x.KsefNumber,
            x.InvoiceNumber,
            x.Role,
            x.IssueDate,
            x.GrossAmount,
            x.Currency,
            x.SellerNip,
            x.SellerName,
            x.BuyerName,
            x.AcquisitionAtUtc,
            x.IsSelfInvoicing
        }).ToListAsync(ct);
        if (invoices.Count == 0) return [];
        var ksefs = invoices.Select(x => x.KsefNumber).Distinct().ToList();
        var numbers = invoices.Select(x => FakturaXlMapping.Normalize(x.InvoiceNumber)).Where(x => x.Length > 0).Distinct().ToList();
        var documents = await db.Documents.AsNoTracking()
            .Where(x => (documentId == null || x.Id == documentId) && !db.KsefInvoices.Any(i => i.DocumentId == x.Id) &&
                (x.KsefNumber != null && ksefs.Contains(x.KsefNumber) || x.KsefNumber == null && x.NumberNormalized != null && numbers.Contains(x.NumberNormalized)))
            .Select(x => new
            {
                x.Id,
                x.KsefNumber,
                x.NumberNormalized,
                x.AuthorContractorId,
                x.IssueDate,
                x.TotalAmount,
                x.CurrencyCode,
                SellerId = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == VatRegisterImporter.SellerRole).Select(p => (int?)p.ContractorId).FirstOrDefault(),
                SellerTaxId = db.DocumentParties.Where(p => p.DocumentId == x.Id && p.PartyRoleId == VatRegisterImporter.SellerRole)
                    .Select(p => db.Contractors.Where(c => c.Id == p.ContractorId).Select(c => c.TaxId).FirstOrDefault()).FirstOrDefault(),
                Direction = db.DocumentKinds.Where(k => k.Id == x.DocumentKindId).Select(k => k.Direction).FirstOrDefault(),
                AuthorTaxId = db.Contractors.Where(c => c.Id == x.AuthorContractorId).Select(c => c.TaxId).FirstOrDefault()
            }).ToListAsync(ct);
        var byKsef = documents.Where(x => x.KsefNumber is not null).ToLookup(x => x.KsefNumber!, StringComparer.Ordinal);
        var byNumber = documents.Where(x => x.KsefNumber is null).ToLookup(x => x.NumberNormalized!, StringComparer.Ordinal);

        var matches = new List<Match>();
        foreach (var x in invoices)
        {
            var sale = x.Role == KsefRoles.Seller;
            var nip = Digits(x.SellerNip);
            Match Row(int document, bool adds, string? problem) =>
                new(x.Id, x.KsefNumber, x.InvoiceNumber, x.Role, sale ? x.BuyerName : x.SellerName, x.AcquisitionAtUtc, document, adds, problem);
            if (byKsef[x.KsefNumber].SingleOrDefault() is { } same)
            {
                var author = same.AuthorContractorId;
                var agrees = author is null || (sale ? author == Contractor.OwnCompanyId || x.IsSelfInvoicing == true
                    : author != Contractor.OwnCompanyId && (nip.Length == 0 || Digits(same.AuthorTaxId) is var tax && (tax.Length == 0 || tax == nip)));
                matches.Add(Row(same.Id, false, agrees ? null : "Dokument z tym numerem KSeF ma innego wystawcę niż faktura w KSeF — sprawdź numer KSeF i wystawcę dokumentu."));
                continue;
            }
            var found = byNumber[FakturaXlMapping.Normalize(x.InvoiceNumber)]
                .Select(d => (Document: d, Unsigned: sale ? SameInvoice.Unsigned(d.AuthorContractorId, d.SellerId, d.Direction, Contractor.OwnCompanyId)
                    : d.SellerId != Contractor.OwnCompanyId && nip.Length > 0 && Digits(d.SellerTaxId) == nip && SameInvoice.Unsigned(d.AuthorContractorId, d.SellerId, d.Direction, d.SellerId)))
                .Where(x => x.Unsigned || (sale ? x.Document.AuthorContractorId == Contractor.OwnCompanyId
                    : x.Document.AuthorContractorId is not (null or Contractor.OwnCompanyId) && nip.Length > 0 && Digits(x.Document.AuthorTaxId) == nip)).ToList();
            foreach (var (d, unsigned) in found)
            {
                var different = new List<string>();
                if (d.IssueDate != x.IssueDate) different.Add($"data wystawienia (KSeF {Date(x.IssueDate)}, dokument {Date(d.IssueDate)})");
                if (d.TotalAmount != x.GrossAmount) different.Add($"kwota brutto (KSeF {Amount(x.GrossAmount)}, dokument {Amount(d.TotalAmount)})");
                if (d.CurrencyCode is { } currency && x.Currency is { } invoiced && currency != invoiced) different.Add($"waluta (KSeF {invoiced}, dokument {currency})");
                matches.Add(Row(d.Id, true, found.Count > 1 ? "Kilka dokumentów tego wystawcy ma ten sam numer — wpisz numer KSeF we właściwym dokumencie."
                    : different.Count > 0 ? $"Różni się {string.Join(" i ", different)}. Jeżeli to ta sama faktura, wpisz numer KSeF w dokumencie." : null) with
                { MissingAuthor = unsigned, AuthorId = unsigned && x.IsSelfInvoicing == false ? sale ? Contractor.OwnCompanyId : d.SellerId : null });
            }
        }
        // Dwie faktury pasujące do jednego dokumentu: z tym samym numerem KSeF rozstrzyga rola, inaczej — użytkownik.
        foreach (var group in matches.Where(x => x.Problem is null).GroupBy(x => x.DocumentId).Where(x => x.Count() > 1).ToList())
            foreach (var match in group)
                matches[matches.IndexOf(match)] = match with { Problem = "Do tego dokumentu pasuje kilka faktur z KSeF — wpisz w nim numer KSeF właściwej." };
        return matches;
    }

    // Faktury o numerze KSeF, który dokument już ma. Wywołuje każdy zapis dokumentów i pobranie z KSeF; transakcja i blokada „DocumentCreate” — wywołującego.
    public static async Task<int> LinkByNumber(CompanyDbContext db, CancellationToken ct, int? documentId = null)
    {
        var linked = 0;
        foreach (var match in (await Find(db, ct, documentId)).Where(x => x is { AddsNumber: false, Problem: null })) linked += await Set(db, match.InvoiceId, match.DocumentId, ct);
        return linked;
    }

    internal static Task<int> Set(CompanyDbContext db, int invoiceId, int documentId, CancellationToken ct) =>
        db.KsefInvoices.Where(x => x.Id == invoiceId && x.DocumentId == null).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)documentId), ct);

    // Numer podatkowy do porównania: bez spacji i kresek, polski bez przedrostka PL.
    private static string Digits(string? value)
    {
        var text = string.Concat((value ?? "").Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return text.StartsWith("PL", StringComparison.Ordinal) ? text[2..] : text;
    }

    private static string Date(DateOnly? value) => value?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "brak";
    private static string Amount(decimal? value) => value?.ToString("N2", Polish) ?? "brak";
}
