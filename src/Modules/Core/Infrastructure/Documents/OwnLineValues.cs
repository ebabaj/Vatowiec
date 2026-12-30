using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-089 §12: zapis dokumentu zakłada pozycje od nowa, więc wartości ich pól własnych trzeba przenieść na nowe wiersze. Zapis z formularza i z tabeli
// wskazuje pozycję źródłową (DocumentLineData.SourceId); ponowny import dopasowuje tylko jednoznacznie: UUID pozycji, a bez niego numer pozycji
// z tą samą nazwą. Niczego nie zgaduje — wartości bez pozycji zostają w historii dokumentu, a wywołujący dostaje ich opis.
public sealed class OwnLineValues
{
    private sealed record Kept(int Id, int DocumentId, int Ordinal, int? Number, string? Uid, string? Name, OwnValue[] Values);

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private readonly List<Kept> kept = [];
    // Pozycje dokumentów, których wartości nie miały dokąd trafić: opis do pola „Wymaga uwagi” i wpis historii.
    public List<(int DocumentId, string Text, string Json)> Lost { get; } = [];

    public static async Task<OwnLineValues> Keep(CompanyDbContext db, int[] documents, CancellationToken ct)
    {
        var result = new OwnLineValues();
        if (documents.Length == 0) return result;
        var values = await (from v in db.OwnFieldValues.AsNoTracking()
                            join l in db.DocumentLines.AsNoTracking() on v.DocumentLineId equals l.Id
                            where documents.Contains(l.DocumentId)
                            select new { l.Id, l.DocumentId, l.LineNumber, l.LineUid, l.Name, Field = v.Name, v.Amount, v.Text, v.Date }).ToListAsync(ct);
        if (values.Count == 0) return result;
        var ids = values.Select(x => x.DocumentId).Distinct().ToArray();
        var order = (await db.DocumentLines.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).OrderBy(x => x.LineNumber).ThenBy(x => x.Id).Select(x => new { x.Id, x.DocumentId }).ToListAsync(ct))
            .GroupBy(x => x.DocumentId).SelectMany(x => x.Select((line, i) => (line.Id, Ordinal: i + 1))).ToDictionary(x => x.Id, x => x.Ordinal);
        result.kept.AddRange(values.GroupBy(x => x.Id).Select(x => new Kept(x.Key, x.First().DocumentId, order[x.Key], x.First().LineNumber, x.First().LineUid, x.First().Name,
            [.. x.OrderBy(v => v.Field, StringComparer.Ordinal).Select(v => new OwnValue(v.Field, v.Amount, v.Text, v.Date))])));
        return result;
    }

    // Po zapisie nowych pozycji (mają już identyfikatory, w kolejności data): dopisuje wartości; zapis kończy SaveChanges wywołującego.
    public void Attach(CompanyDbContext db, int document, IReadOnlyList<DocumentLineData> data, IReadOnlyList<DocumentLine> lines)
    {
        var mine = kept.Where(x => x.DocumentId == document).ToList();
        if (mine.Count == 0) return;
        // SourceId podany choć raz (0 — nowa pozycja): pozycje wskazał użytkownik, więc brakującą usunął świadomie.
        var known = data.Any(x => x.SourceId is not null);
        foreach (var old in mine)
        {
            var index = known ? Single(x => x.SourceId == old.Id)
                : old.Uid is { Length: > 0 } uid && Single(x => x.LineUid == uid) is { } same ? same
                : old.Number is { } number ? Single(x => x.LineNumber == number && string.Equals(x.Name?.Trim(), old.Name, StringComparison.Ordinal)) : null;
            if (index is { } i)
                db.OwnFieldValues.AddRange(old.Values.Select(v => new OwnFieldValue { Name = v.Name, DocumentLineId = lines[i].Id, Amount = v.Amount, Text = v.Text, Date = v.Date }));
            else
                Lost.Add((document, $"pozycja {old.Ordinal}: {string.Join(", ", old.Values.Select(v => $"{v.Name} = {Shown(v)}"))}",
                    JsonSerializer.Serialize(new { Line = old.Ordinal, old.Values })));
        }

        static string? Shown(OwnValue v) => v.Text ?? v.Date?.ToString("dd.MM.yyyy", Polish) ?? (v.Amount is { } amount ? string.Create(Polish, $"{amount:0.########}") : null);
        int? Single(Func<DocumentLineData, bool> match)
        {
            var found = data.Select((x, i) => (x, i)).Where(x => match(x.x)).Take(2).ToArray();
            return found.Length == 1 ? found[0].i : null;
        }
    }

    // Ślad w historii dokumentu: wartości, które zniknęły razem z pozycją.
    public void Audit(CompanyDbContext db, Func<string, int, string?, string?, DocumentChange> change)
    {
        foreach (var (document, _, json) in Lost) db.DocumentChanges.Add(change(OwnFieldService.AuditType(OwnFieldPlaces.DocumentLine), document, json, null));
    }

    // Ponowny import: nowa treść faktury ma inne pozycje, więc wartości wpisane przez użytkownika trafiają do „Wymaga uwagi”, a nie znikają po cichu.
    public string? Attention(int document, string? current)
    {
        var lost = Lost.Where(x => x.DocumentId == document).Select(x => x.Text).ToArray();
        if (lost.Length == 0) return current;
        var text = $"{(string.IsNullOrWhiteSpace(current) ? "" : current.TrimEnd().TrimEnd('.') + ". ")}Pola własne pozycji, których nie ma w nowej treści dokumentu — {string.Join("; ", lost)}.";
        return text.Length <= DocumentValidation.AttentionLength ? text : text[..(DocumentValidation.AttentionLength - 1)] + "…";
    }
}
