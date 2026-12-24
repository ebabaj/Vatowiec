using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Dokument z ujętą ulgą na złe długi albo korektą za niezapłaconą fakturę: wszystkie jego wiersze ewidencji, ze wszystkich miesięcy.
public sealed record VatImportReliefDocument(int DocumentId, bool Purchase, IReadOnlyList<VatAdjustmentEntry> Entries);

// ADR-069 §7.11 i §9: import nie może obniżyć podstawy poniżej ulgi, która zostaje w ewidencji — tak samo jak nie może tego zrobić ręczna
// zmiana wiersza (VatBadDebtCalculator.BasisProblem). Jeżeli po przyjęciu pliku tak by się stało, faktura po tej stronie ewidencji zostaje
// w wersji z Vatowca (KeepRelief). Ulga zastępowana razem z podstawą przez plik niczego nie wstrzymuje.
public static class VatImportReliefs
{
    private const string Added = "Added"; // Wiersze pliku bez zastanych odpowiedników — tylko na czas liczenia.
    private static readonly string[] Reductions = [VatEntryEventKind.BadDebt, VatEntryEventKind.DebtorCorr];

    public static IReadOnlyList<VatImportGroup> Protect(IReadOnlyList<VatImportGroup> groups, IReadOnlyList<VatImportFileEntry> file,
        IReadOnlyList<VatImportReliefDocument> documents)
    {
        var result = groups.ToDictionary(x => x.Key, StringComparer.Ordinal);
        foreach (var document in documents)
            foreach (var side in Sides(document))
                foreach (var group in Protect(document, side, [.. groups.Where(x => x.DocumentId == document.DocumentId && x.Register == side)],
                             [.. file.Where(x => x.DocumentId == document.DocumentId && x.Register == side)]))
                    result[group.Key] = group;
        return [.. result.Values.OrderBy(x => x.Key, StringComparer.Ordinal)];
    }

    /// <summary>Dokumenty, w których wybrane decyzje obniżyłyby podstawę poniżej ulgi pozostającej w ewidencji.</summary>
    public static IReadOnlyList<int> Problems(IReadOnlyList<VatImportGroup> groups, IReadOnlyList<VatImportFileEntry> file,
        IReadOnlyList<VatImportReliefDocument> documents, IReadOnlyDictionary<string, bool> replace) =>
        [.. documents.Where(d => Sides(d).Any(side => Endangered(d, side,
            [.. groups.Where(x => x.DocumentId == d.DocumentId && x.Register == side)],
            [.. file.Where(x => x.DocumentId == d.DocumentId && x.Register == side)],
            x => x.Action == VatImportConflicts.Replace || x.Action == VatImportConflicts.Conflict && replace.GetValueOrDefault(x.Key))))
            .Select(x => x.DocumentId)];

    // Zwraca grupy, które mają zostać w wersji z Vatowca.
    private static IEnumerable<VatImportGroup> Protect(VatImportReliefDocument document, string side, List<VatImportGroup> groups, List<VatImportFileEntry> file)
    {
        var known = groups.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        groups = [.. groups, .. file.GroupBy(Key).Where(x => !known.Contains(x.Key)).Select(x => new VatImportGroup(x.Key, document.DocumentId, x.First().Period, side,
            VatImportConflicts.Kind(x.First().EventKind), Added, [], x.Count(), null, [],
            VatImportConflicts.Sum(x.SelectMany(r => r.Amounts).Select(a => new VatRegisterAmountItem(a.Key, a.Value)))))];
        var conflicts = groups.Where(x => x.Action == VatImportConflicts.Conflict).ToList();
        bool Fails(int choice) => Endangered(document, side, groups, file, x => x.Action is VatImportConflicts.Replace or Added ||
            x.Action == VatImportConflicts.Conflict && (choice >> conflicts.IndexOf(x) & 1) == 1);
        // Konfliktów jednego dokumentu jest najwyżej tyle, ile rodzajów zdarzeń w miesiącu, więc sprawdzamy każdy układ decyzji.
        var allowed = Enumerable.Range(0, 1 << conflicts.Count).Where(x => !Fails(x)).ToList();
        var held = groups.Where(x => x.Kind is VatEntryEventKind.Regular or VatEntryEventKind.Imported)
            .Where(x => x.Action is VatImportConflicts.Replace or Added ? allowed.Count == 0
                : x.Action == VatImportConflicts.Conflict && allowed.All(c => (c >> conflicts.IndexOf(x) & 1) == 0));
        var relief = document.Entries.First(x => x.Register == side && Reductions.Contains(x.EventKind)).Id;
        return held.Select(x => x with { Action = VatImportConflicts.KeepRelief, LinkedEntryId = relief });
    }

    private static bool Endangered(VatImportReliefDocument document, string side, IReadOnlyList<VatImportGroup> groups, IReadOnlyList<VatImportFileEntry> file,
        Func<VatImportGroup, bool> replaced)
    {
        var before = document.Entries.Where(x => x.Register == side).ToList();
        var taken = groups.Where(replaced).ToList();
        var removed = taken.SelectMany(x => x.EntryIds).ToHashSet();
        var kept = before.Where(x => !removed.Contains(x.Id)).ToList();
        if (!kept.Any(x => Reductions.Contains(x.EventKind))) return false;
        var omitted = groups.Except(taken).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var incoming = file.Where(x => !omitted.Contains(Key(x))).Select(x => new VatAdjustmentEntry(0, side, x.EventKind, 0, x.Period, null,
            [.. x.Amounts.Select(a => new VatRegisterAmountItem(a.Key, a.Value))], side == VatRegisterKind.Sale && document.Purchase));
        return VatBadDebtCalculator.BasisProblem(before, [.. kept, .. incoming]) is not null;
    }

    private static IEnumerable<string> Sides(VatImportReliefDocument document) =>
        document.Entries.Where(x => Reductions.Contains(x.EventKind)).Select(x => x.Register).Distinct();

    private static string Key(VatImportFileEntry x) => VatImportConflicts.Key(x.DocumentId, x.Period, x.Register, x.EventKind);
}
