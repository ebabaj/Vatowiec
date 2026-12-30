using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §10.15: wartości celu i miejsca ze starego programu w polach własnych (ADR-089 §12). Dotyczy tylko rekordów założonych przez import; wartości, która
// już jest w Vatowcu, nie zastępuje — poza dokumentem, którego treść użytkownik właśnie zastępuje treścią ze starego programu.
internal static class LegacyOwnFields
{
    private const int Batch = 2000;

    public static async Task<Dictionary<string, string?>> Decisions(CompanyDbContext db, CancellationToken ct) =>
        await db.LegacyMappings.AsNoTracking().Where(x => x.Kind == LegacyMappingKinds.OwnField).ToDictionaryAsync(x => x.SourceKey, x => x.OwnFieldName, StringComparer.Ordinal, ct);

    // Dokumenty albo kontrahenci założeni przez import: numer starego programu → rekord Vatowca.
    public static async Task<Dictionary<string, int>> Created(CompanyDbContext db, string table, CancellationToken ct) =>
        await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == table && x.IsCreated).ToDictionaryAsync(x => x.SourceKey, x => x.TargetId, StringComparer.Ordinal, ct);

    // targets — rekordy miejsc tej tabeli (KD — dokumenty, także dla pozycji; DK — kontrahenci). Zwraca liczbę dopisanych wartości; zapis kończy SaveChanges wywołującego.
    public static async Task<int> Fill(CompanyDbContext db, LegacyPackage package, IReadOnlyDictionary<string, string?> decisions, string table, IReadOnlyDictionary<string, int> targets,
        IReadOnlySet<int> replaced, VatEntryActor marked, DateTimeOffset now, CancellationToken ct)
    {
        var count = 0;
        foreach (var source in LegacyOwnValues.Sources.Where(x => (x.Table == LegacyContractorService.SourceTable) == (table == LegacyContractorService.SourceTable)))
        {
            if (decisions.GetValueOrDefault(source.Key) is not { } name) continue;
            var values = LegacyOwnValues.Read(package, source).Where(x => targets.ContainsKey(x.Record)).ToArray();
            var column = OwnFieldRecords.Column(source.Place);
            foreach (var part in values.Chunk(Batch))
            {
                var records = source.Place == OwnFieldPlaces.DocumentLine ? await Lines(db, part, targets, ct) : [.. part.Select(x => (Value: x, Record: targets[x.Record], Line: (int?)null))];
                var ids = records.Select(x => x.Record).Distinct().ToArray();
                var existing = await db.OwnFieldValues.Where(x => x.Name == name && ids.Contains(EF.Property<int?>(x, column)!.Value)).ToDictionaryAsync(x => db.Entry(x).Property<int?>(column).CurrentValue!.Value, ct);
                foreach (var (value, record, line) in records)
                {
                    var target = targets[value.Record];
                    var before = existing.GetValueOrDefault(record);
                    if (before is not null && (!replaced.Contains(target) || before.Text == value.Text)) continue;
                    string Snapshot(string? text)
                    {
                        OwnValue[] own = [new(name, Text: text)];
                        return line is { } number ? JsonSerializer.Serialize(new { Line = number, Values = own }) : JsonSerializer.Serialize(own);
                    }
                    db.DocumentChanges.Add(new DocumentChange(OwnFieldService.AuditType(source.Place), target, marked.Id, marked.Issuer, marked.Name, now, marked.CorrelationId,
                        before is null ? null : Snapshot(before.Text), Snapshot(value.Text)));
                    if (before is null)
                    {
                        before = new OwnFieldValue { Name = name };
                        db.OwnFieldValues.Add(before).Property(column).CurrentValue = record;
                        existing[record] = before;
                    }
                    before.Text = value.Text;
                    count++;
                }
            }
        }
        return count;
    }

    // Pozycja dokumentu tylko jednoznacznie: ten sam numer i ta sama nazwa. Pozycji poprawionej albo usuniętej w Vatowcu nie zgadujemy.
    private static async Task<(LegacyOwnValue Value, int Record, int? Line)[]> Lines(CompanyDbContext db, LegacyOwnValue[] values, IReadOnlyDictionary<string, int> targets, CancellationToken ct)
    {
        var documents = values.Select(x => targets[x.Record]).Distinct().ToArray();
        var lines = (await db.DocumentLines.AsNoTracking().Where(x => documents.Contains(x.DocumentId)).Select(x => new { x.Id, x.DocumentId, x.LineNumber, x.Name }).ToListAsync(ct))
            .ToLookup(x => (x.DocumentId, x.LineNumber, x.Name));
        return [.. values.Select(x => (Value: x, Found: lines[(targets[x.Record], x.Line, x.Name)].ToArray())).Where(x => x.Found.Length == 1).Select(x => (x.Value, x.Found[0].Id, x.Value.Line))];
    }
}
