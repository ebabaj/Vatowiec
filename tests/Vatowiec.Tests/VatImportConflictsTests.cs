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
