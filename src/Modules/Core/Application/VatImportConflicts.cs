using System.Security.Cryptography;
using System.Text;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Wiersz ewidencji zastany przy ponownym imporcie okresu. Manual — wpisany w Vatowcu, poprawiony ręcznie po imporcie
// albo przeniesiony do innego miesiąca; ReferencedBy — wiersze spoza grupy, które go wskazują (RelatedEntryId).
public sealed record VatImportExistingEntry(int Id, int DocumentId, int Period, string Register, string EventKind, bool Manual, string RowVersion,
    IReadOnlyList<VatRegisterAmountItem> Amounts, IReadOnlyList<int> ReferencedBy);

// Wiersz pliku przypisany do dokumentu już istniejącego w bazie (nowe dokumenty nie mają z czym kolidować).
public sealed record VatImportFileEntry(int DocumentId, int Period, string Register, string EventKind, IReadOnlyDictionary<string, decimal> Amounts);

public sealed record VatImportGroup(string Key, int DocumentId, int Period, string Register, string Kind, string Action, int[] EntryIds,
    int FileRows, int? LinkedEntryId, VatRegisterAmountItem[] ExistingAmounts, VatRegisterAmountItem[] FileAmounts);

// ADR-069 §9 „konflikt” — plan ponownego importu okresu dla grup: dokument + okres + strona + rodzaj zdarzenia (zwykłe
// wiersze i korekty to jedna grupa — plik ich nie rozróżnia). Działania grupy:
// Replace — tylko wiersze poprzedniego importu: usunięte, w ich miejsce wiersze pliku;
// Conflict — wiersze ręczne i wiersze pliku: decyduje użytkownik (zostaw wiersze Vatowca / zastąp wierszami pliku);
// KeepManual — wiersze ręczne, plik ich nie ma: zostają, odłączone od importu;
// KeepLinked — wiersz grupy jest wskazywany przez wiersz spoza niej (np. zapłata po uldze): zostaje, wiersze pliku pominięte;
// KeepRelief — kwoty z pliku byłyby mniejsze od ulgi na złe długi policzonej od tej faktury: jak KeepLinked (VatImportReliefs).
public static class VatImportConflicts
{
    public const string Replace = "Replace", Conflict = "Conflict", KeepManual = "KeepManual", KeepLinked = "KeepLinked", KeepRelief = "KeepRelief";

    public static string Kind(string eventKind) => eventKind == VatEntryEventKind.Correction ? VatEntryEventKind.Regular : eventKind;

    public static string Key(int documentId, int period, string register, string eventKind) => $"{period}:{documentId}:{register}:{Kind(eventKind)}";

    public static IReadOnlyList<VatImportGroup> Plan(IReadOnlyList<VatImportExistingEntry> existing, IReadOnlyList<VatImportFileEntry> file)
    {
        var rows = existing.GroupBy(x => Key(x.DocumentId, x.Period, x.Register, x.EventKind)).ToDictionary(x => x.Key, x => x.ToList());
        var incoming = file.GroupBy(x => Key(x.DocumentId, x.Period, x.Register, x.EventKind)).ToDictionary(x => x.Key, x => x.ToList());
        var groups = new List<VatImportGroup>();
        foreach (var (key, own) in rows.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var fromFile = incoming.GetValueOrDefault(key) ?? [];
            var ids = own.Select(x => x.Id).ToHashSet();
            var linked = own.FirstOrDefault(x => x.ReferencedBy.Any(r => !ids.Contains(r)));
            var action = linked is not null ? KeepLinked
                : own.Any(x => x.Manual) ? fromFile.Count > 0 ? Conflict : KeepManual
                : Replace;
            var first = own[0];
            groups.Add(new(key, first.DocumentId, first.Period, first.Register, Kind(first.EventKind), action, [.. own.Select(x => x.Id).Order()],
                fromFile.Count, linked?.Id, Sum(own.SelectMany(x => x.Amounts)),
                Sum(fromFile.SelectMany(x => x.Amounts).Select(x => new VatRegisterAmountItem(x.Key, x.Value)))));
        }
        return groups;
    }

    // Klucze grup, których wiersze pliku nie trafiają do ewidencji (zostaje wersja z Vatowca).
    public static IReadOnlySet<string> Skipped(IReadOnlyList<VatImportGroup> groups, IReadOnlyDictionary<string, bool> replace) =>
        groups.Where(x => x.Action is KeepLinked or KeepRelief || x.Action == Conflict && !replace.GetValueOrDefault(x.Key)).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

    // Wiersze do usunięcia: grupy Replace i konflikty rozstrzygnięte „zastąp”. Pozostałe zastane wiersze zostają (odłączone).
    public static IReadOnlySet<int> Removed(IReadOnlyList<VatImportGroup> groups, IReadOnlyDictionary<string, bool> replace) =>
        groups.Where(x => x.Action == Replace || x.Action == Conflict && replace.GetValueOrDefault(x.Key)).SelectMany(x => x.EntryIds).ToHashSet();

    // Odcisk planu: plik, grupy, ich działania i wersje wierszy. Import porównuje go z podglądem pod blokadą ewidencji —
    // inna wartość znaczy, że od podglądu coś się zmieniło (wersja wiersza, nowy wiersz ręczny, nowe powiązanie).
    public static string Token(string fileHash, IReadOnlyList<VatImportGroup> groups, IReadOnlyList<VatImportExistingEntry> existing)
    {
        var versions = existing.ToDictionary(x => x.Id, x => x.RowVersion);
        var text = new StringBuilder(fileHash);
        foreach (var group in groups.OrderBy(x => x.Key, StringComparer.Ordinal))
            text.Append('|').Append(group.Key).Append(':').Append(group.Action).Append(':').Append(group.FileRows).Append(':')
                .AppendJoin(',', group.EntryIds.Select(id => $"{id}/{versions[id]}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    internal static VatRegisterAmountItem[] Sum(IEnumerable<VatRegisterAmountItem> amounts) =>
        [.. amounts.GroupBy(x => x.Field).Select(x => new VatRegisterAmountItem(x.Key, x.Sum(y => y.Amount)))
            .Where(x => x.Amount != 0).OrderBy(x => JpkV7Fields.Order(x.Field))];
}
