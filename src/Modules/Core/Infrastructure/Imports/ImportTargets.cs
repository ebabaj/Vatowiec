using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-092 §11.30: czy import może zastąpić treść dokumentu, który już jest. Dokument bez pozycji (np. z JPK_V7) uzupełnia się od razu, także ujęty w ewidencji;
// treść, którą ktoś mógł już sprawdzić, poprawić albo ująć, zastępuje się dopiero po zgodzie użytkownika. Odmowa jest tylko przy fakturze wysłanej albo
// wysyłanej do KSeF z VATowca. Wpisów w ewidencjach import nie zmienia. Plan jest sprawdzany ponownie po uzyskaniu blokad zapisu.
public static class ImportTargets
{
    public const string Sent = "Faktura została wysłana (albo jest wysyłana) do KSeF z VATowca — nie zmieniono jej.";

    /// <summary>Manual — ostatnie słowo miał użytkownik; Reasons — dlaczego trzeba zapytać (puste: nie trzeba); HasLines — dokument ma pozycje.</summary>
    public sealed record Target(int Id, bool HasLines, bool IsSent, bool Manual, string[] Reasons, string Version)
    {
        // Zgoda dotyczy dokładnie tego stanu dokumentu i tych powodów.
        public ImportQuestion Ask(string? otherwise = null)
        {
            var text = Reasons.Length > 0 ? string.Join(", ", Reasons) : otherwise ?? "ma już pozycje";
            return new(text, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Id}|{Version}|{text}"))));
        }
    }

    public static async Task<Dictionary<int, Target>> Load(CompanyDbContext db, IReadOnlyCollection<int> documents, bool fromKsef, CancellationToken ct)
    {
        int[] ids = [.. documents.Distinct()];
        if (ids.Length == 0) return [];
        var rows = await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.RowVersion, Lines = db.DocumentLines.Any(l => l.DocumentId == x.Id) }).ToListAsync(ct);
        var sent = await KsefSubmissions.Locked(db, ids, ct);
        var history = await DocumentOrigin.History(db, ids, ct);
        var vat = (await db.VatRegisterEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => new { x.DocumentId, x.Period }).ToListAsync(ct)).ToLookup(x => x.DocumentId, x => x.Period);
        var kpir = (await db.KpirEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => new { x.DocumentId, x.Period }).ToListAsync(ct)).ToLookup(x => x.DocumentId, x => x.Period);
        var revenue = (await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).Select(x => new { Id = x.DocumentId!.Value, x.Period }).ToListAsync(ct))
            .ToLookup(x => x.Id, x => x.Period);
        static string Months(IEnumerable<int> periods) => string.Join(", ", periods.Distinct().Order().Select(ClosedPeriodAreas.Month));
        return rows.ToDictionary(x => x.Id, x =>
        {
            var changes = history[x.Id].ToArray();
            var last = Array.FindLastIndex(changes, c => c.Import);
            List<string> reasons = [];
            if (changes.Length == 0) reasons.Add("nie wiadomo, skąd pochodzi jego treść");
            else if (changes.Any(c => c is { Creation: true, Import: false })) reasons.Add("wpisany w VATowcu");
            else if (changes.Any(c => !c.Import)) reasons.Add("zmieniony w VATowcu");
            // Samo powiązanie ze skrzynką (ADR-055 §11) nie oznacza, że treść jest z KSeF — świadczy o tym historia dokumentu.
            if (!fromKsef && changes.Any(c => c.Correlation.StartsWith("ksef-", StringComparison.Ordinal))) reasons.Add("ma treść z KSeF");
            if (x.Lines)
            {
                if (vat[x.Id].Any()) reasons.Add($"jest w rejestrze VAT ({Months(vat[x.Id])})");
                if (kpir[x.Id].Any()) reasons.Add($"jest w księdze ({Months(kpir[x.Id])})");
                if (revenue[x.Id].Any()) reasons.Add($"jest w ewidencji przychodów ({Months(revenue[x.Id])})");
            }
            return new Target(x.Id, x.Lines, sent.Contains(x.Id), last < changes.Length - 1, [.. reasons], Convert.ToBase64String(x.RowVersion));
        });
    }
}

// Towar i kategoria księgowa przypisane pozycjom w VATowcu: źródło faktury ich nie zna, więc po zastąpieniu treści wracają do tej samej pozycji (ten sam numer i nazwa).
public sealed class KeptAssignments
{
    private readonly Dictionary<(int? Number, string Name, bool Before), (int? Product, int? Category)> kept;
    private KeptAssignments(Dictionary<(int?, string, bool), (int?, int?)> kept) => this.kept = kept;

    public static async Task<KeptAssignments> Load(CompanyDbContext db, int document, CancellationToken ct) => new(
        (await db.DocumentLines.AsNoTracking().Where(x => x.DocumentId == document && (x.ProductId != null || x.AccountingCategoryId != null))
            .Select(x => new { x.LineNumber, x.Name, x.IsBeforeCorrection, x.ProductId, x.AccountingCategoryId }).ToListAsync(ct))
        .GroupBy(x => (x.LineNumber, (x.Name ?? "").Trim(), x.IsBeforeCorrection)).Where(x => x.Count() == 1)
        .ToDictionary(x => x.Key, x => (x.Single().ProductId, x.Single().AccountingCategoryId)));

    public (int? Product, int? Category) Of(int? number, string? name, bool before = false) => kept.GetValueOrDefault((number, (name ?? "").Trim(), before));

    public DocumentData Apply(DocumentData data) => kept.Count == 0 || data.Lines is not { Length: > 0 } lines ? data : data with
    {
        Lines = [.. lines.Select(x => Of(x.LineNumber, x.Name, x.IsBeforeCorrection) is var (product, category)
            ? x with { ProductId = x.ProductId ?? product, AccountingCategoryId = x.AccountingCategoryId ?? category } : x)]
    };
}
