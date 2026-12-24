using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-069 §9 „konflikt” (krok 5): plan ponownego importu okresu według grup dokument + okres + strona + rodzaj zdarzenia.
public sealed class VatImportConflictsTests
{
    private const int Period = 209910;

    private static VatImportExistingEntry Row(int id, int document, bool manual, decimal net, string kind = "Regular", int period = Period,
        string register = "Sale", params int[] referencedBy) =>
        new(id, document, period, register, kind, manual, $"v{id}", [new("K_19", net), new("K_20", net * 0.23m)], referencedBy);

    private static VatImportFileEntry File(int document, decimal net, string kind = "Regular", string register = "Sale") =>
        new(document, Period, register, kind, new Dictionary<string, decimal> { ["K_19"] = net, ["K_20"] = net * 0.23m });

    [Fact]
    public void Plan_GroupsPartsOfOneDocument_ManualRowsConflictOnlyWhenFileHasThem()
    {
        var existing = new[]
        {
            Row(1, 10, false, 100),                // poprzedni import, bez zmian → zastąpiony
            Row(2, 20, true, 100), Row(3, 20, false, 200), // części dokumentu 20 (jedna ręczna) → jedna grupa, konflikt
            Row(4, 30, true, 50),                  // ręczny, plik go nie ma → zostaje
            Row(5, 20, true, -10, "BadDebt")       // ulga — osobna grupa; plik jej nie ma → zostaje
        };
        var file = new[] { File(10, 120), File(20, 300), File(40, 70) };
        var groups = VatImportConflicts.Plan(existing, file);

        Assert.Equal(new[] { (10, "Replace"), (20, "Conflict"), (20, "KeepManual"), (30, "KeepManual") },
            groups.Select(x => (x.DocumentId, x.Action)).OrderBy(x => x.DocumentId).ThenBy(x => x.Action, StringComparer.Ordinal));
        var conflict = groups.Single(x => x.Action == VatImportConflicts.Conflict);
        Assert.Equal(new[] { 2, 3 }, conflict.EntryIds);
        Assert.Equal(new[] { ("K_19", 300m), ("K_20", 69m) }, conflict.ExistingAmounts.Select(x => (x.Field, x.Amount)));
        Assert.Equal(new[] { ("K_19", 300m), ("K_20", 69m) }, conflict.FileAmounts.Select(x => (x.Field, x.Amount)));

        // „Zostaw”: usuwamy tylko wiersze grupy zastępowanej, wiersze pliku konfliktu pominięte.
        var keep = new Dictionary<string, bool> { [conflict.Key] = false };
        Assert.Equal(new[] { 1 }, VatImportConflicts.Removed(groups, keep).Order());
        Assert.Equal(new[] { conflict.Key }, VatImportConflicts.Skipped(groups, keep));
        // „Zastąp”: obie części dokumentu 20 usunięte, wiersze pliku przyjęte; ulga i wiersz ręczny dokumentu 30 zostają.
        var replace = new Dictionary<string, bool> { [conflict.Key] = true };
        Assert.Equal(new[] { 1, 2, 3 }, VatImportConflicts.Removed(groups, replace).Order());
        Assert.Empty(VatImportConflicts.Skipped(groups, replace));
    }

    [Fact]
    public void Plan_CorrectionJoinsRegularGroup_LinkedRowIsKept_MovedRowIsSeparate()
    {
        // Korekta z Vatowca i zwykły wiersz pliku — ta sama grupa (plik ich nie rozróżnia).
        var correction = VatImportConflicts.Plan([Row(1, 10, true, -20, "Correction")], [File(10, -20)]);
        Assert.Equal(VatImportConflicts.Conflict, Assert.Single(correction).Action);

        // Wiersz z poprzedniego importu wskazywany przez wiersz spoza grupy → zostaje mimo braku zmian ręcznych.
        var linked = VatImportConflicts.Plan([Row(1, 10, false, 100, referencedBy: 99)], [File(10, 100)]);
        var group = Assert.Single(linked);
        Assert.Equal((VatImportConflicts.KeepLinked, 1), (group.Action, group.LinkedEntryId!.Value));
        Assert.Empty(VatImportConflicts.Removed(linked, new Dictionary<string, bool>()));
        Assert.Contains(group.Key, VatImportConflicts.Skipped(linked, new Dictionary<string, bool>()));
        // Wskazanie z tej samej grupy nie blokuje.
        Assert.Equal(VatImportConflicts.Replace, Assert.Single(VatImportConflicts.Plan([Row(1, 10, false, 100), Row(2, 10, false, 5, referencedBy: 1)], [])).Action);

        // Wiersz importu przeniesiony do innego miesiąca jest osobną grupą — nie koliduje z plikiem tego okresu.
        var moved = VatImportConflicts.Plan([Row(1, 10, true, 100, period: 209911)], [File(10, 100)]);
        Assert.Equal((VatImportConflicts.KeepManual, 209911), (Assert.Single(moved).Action, moved[0].Period));
    }

    // Domknięcie przeglądu 98c977d: import nie obniża podstawy poniżej ulgi, która zostaje w ewidencji (ADR-069 §7.11).
    private static VatImportReliefDocument Relief(IEnumerable<VatImportExistingEntry> period, params (int Id, decimal Net, int Period)[] reliefs) => new(10, false,
        [.. period.Select(x => new VatAdjustmentEntry(x.Id, x.Register, x.EventKind, 1, x.Period, null, x.Amounts, false)),
         .. reliefs.Select(x => new VatAdjustmentEntry(x.Id, "Sale", "BadDebt", 1, x.Period, null, [new("K_19", x.Net), new("K_20", x.Net * 0.23m)], false))]);

    [Theory]
    [InlineData(false, 100, "Replace")]   // plik nie zmienia kwot
    [InlineData(false, 80, "Replace")]    // podstawa równa uldze
    [InlineData(false, 50, "KeepRelief")] // automatyczne zastąpienie wiersza z poprzedniego importu
    [InlineData(false, null, "KeepRelief")] // plik już nie ma tej faktury
    [InlineData(true, 80, "Conflict")]
    [InlineData(true, 50, "KeepRelief")]
    public void ReliefFromOtherMonth_KeepsBasisThatCoversIt(bool manual, int? net, string expected)
    {
        var rows = new[] { Row(1, 10, manual, 100), Row(2, 20, false, 100) };
        var file = new List<VatImportFileEntry> { File(20, 10) };
        if (net is { } value) file.Add(File(10, value));
        var reliefs = new[] { Relief(rows[..1], (7, -80, 210001)) };
        var groups = VatImportReliefs.Protect(VatImportConflicts.Plan(rows, file), file, reliefs);
        var group = groups.Single(x => x.DocumentId == 10);
        Assert.Equal((expected, expected == "KeepRelief" ? 7 : null), (group.Action, group.LinkedEntryId));
        Assert.Equal(VatImportConflicts.Replace, groups.Single(x => x.DocumentId == 20).Action); // faktura bez ulgi — bez zmian
        var replace = new Dictionary<string, bool> { [group.Key] = true };
        Assert.Equal(expected == "KeepRelief", VatImportConflicts.Skipped(groups, replace).Contains(group.Key));
        Assert.Equal(expected != "KeepRelief", VatImportConflicts.Removed(groups, replace).Contains(1));
        Assert.Empty(VatImportReliefs.Problems(groups, file, reliefs, replace));
    }

    [Fact]
    public void ReliefInTheSameFile_DecidesTogetherWithBasis()
    {
        // Podstawa 100 i ulga 80, obie wpisane ręcznie; plik ma podstawę 50 i ulgę 40 — razem są zgodne, sama podstawa nie.
        var rows = new[] { Row(1, 10, true, 100), Row(2, 10, true, -80, "BadDebt") };
        var file = new[] { File(10, 50), File(10, -40, "BadDebt") };
        var reliefs = new[] { Relief(rows) };
        var groups = VatImportReliefs.Protect(VatImportConflicts.Plan(rows, file), file, reliefs);
        Assert.All(groups, x => Assert.Equal(VatImportConflicts.Conflict, x.Action));
        IReadOnlyList<int> Problems(bool basis, bool relief) =>
            VatImportReliefs.Problems(groups, file, reliefs, groups.ToDictionary(x => x.Key, x => x.Kind == "BadDebt" ? relief : basis));
        Assert.Equal([10], Problems(true, false));
        Assert.Empty(Problems(true, true));
        Assert.Empty(Problems(false, true));
        Assert.Empty(Problems(false, false));

        // Wiersze poprzedniego importu zastępuje się razem, więc ulga z pliku nie wstrzymuje podstawy z pliku.
        rows = [Row(1, 10, false, 100), Row(2, 10, false, -80, "BadDebt")];
        Assert.All(VatImportReliefs.Protect(VatImportConflicts.Plan(rows, file), file, [Relief(rows)]), x => Assert.Equal(VatImportConflicts.Replace, x.Action));
    }

    [Fact]
    public void FileRowWithoutStoredCounterpart_CannotLowerBasis_AndReclassifiedRowIsNotDoubled()
    {
        // Faktura i ulga są w innych miesiącach, a plik dokłada do niej wiersz na minus.
        var other = new[] { Row(1, 10, true, 100, period: 209909) };
        var file = new[] { File(10, -50) };
        var reliefs = new[] { Relief(other, (7, -80, 210001)) };
        var group = Assert.Single(VatImportReliefs.Protect(VatImportConflicts.Plan([], file), file, reliefs));
        Assert.Equal((VatImportConflicts.KeepRelief, 0, 1), (group.Action, group.EntryIds.Length, group.FileRows));
        Assert.Equal([new("K_19", -50m), new("K_20", -11.5m)], group.FileAmounts);
        Assert.Empty(VatImportReliefs.Protect(VatImportConflicts.Plan([], [File(10, 50)]), [File(10, 50)], reliefs));

        // Wiersz „Imported” z poprzedniego pliku przychodzi teraz jako zwykły: oba działania razem nie zmieniają podstawy.
        var imported = new[] { Row(1, 10, false, 100, "Imported") };
        file = [File(10, 100)];
        reliefs = [Relief(imported, (7, -80, 210001))];
        Assert.Equal(VatImportConflicts.Replace, Assert.Single(VatImportReliefs.Protect(VatImportConflicts.Plan(imported, file), file, reliefs)).Action);
        // Gdy razem ją obniżają, zostają oba wiersze z Vatowca, a nie połowa każdej wersji.
        file = [File(10, 50)];
        Assert.All(VatImportReliefs.Protect(VatImportConflicts.Plan(imported, file), file, reliefs), x => Assert.Equal(VatImportConflicts.KeepRelief, x.Action));
    }

    [Fact]
    public void Token_ChangesWithRowVersionOrNewManualRow()
    {
        var rows = new[] { Row(1, 10, true, 100) };
        var file = new[] { File(10, 100) };
        var token = VatImportConflicts.Token("hash", VatImportConflicts.Plan(rows, file), rows);
        Assert.Equal(token, VatImportConflicts.Token("hash", VatImportConflicts.Plan(rows, file), rows));
        var newer = new[] { rows[0] with { RowVersion = "v1b" } };
        Assert.NotEqual(token, VatImportConflicts.Token("hash", VatImportConflicts.Plan(newer, file), newer));
        var more = rows.Append(Row(2, 10, true, 1)).ToArray();
        Assert.NotEqual(token, VatImportConflicts.Token("hash", VatImportConflicts.Plan(more, file), more));
        Assert.NotEqual(token, VatImportConflicts.Token("other", VatImportConflicts.Plan(rows, file), rows));
    }
}
