namespace Vatowiec.Core.Application.Legacy;

// ADR-080 §10.11: co usuwa „Wycofaj import”. Bez EF — dane składa LegacyRollbackService. Usuwa się tylko to, co założył import i czego od tamtej pory nikt
// w Vatowcu nie zmienił ani nie wskazał. Dokument, który zostaje, zostaje w całości — z ewidencją VAT i księgą; kontrahenci zostają zawsze (§10.11).
// Towary i usługi (§10.12) nie zależą od dokumentów importu: zostaje tylko pozycja zmieniona albo użyta w Vatowcu.
public static class LegacyRollbackKinds
{
    public const string VatEntry = "VatRegisterEntry", Kpir = "KpirEntry", Revenue = "RevenueEntry", Inventory = "KpirInventory", Asset = "Asset";
    // §10.12: pozycja kartoteki towarów i usług (nie wskazuje dokumentów; Touched — zmieniona w Vatowcu albo użyta w pozycji dokumentu).
    public const string Product = "Products";
}

// Dokument założony przez import. Touched — zmieniony w Vatowcu po przeniesieniu; Used — wskazany w danych Vatowca spoza importu (np. środek trwały założony
// w Vatowcu, korekta podatku, wskazanie marży, powiązanie z FakturaXL).
public sealed record LegacyRollbackDocument(int Id, string Label, bool Touched, bool Used, bool HasOwnFields = false);

// Wpis ewidencji, księgi, remanent albo środek trwały. Imported — założony przez import (nieimportowany wpis zawsze zostaje); Documents — dokumenty, które wskazuje;
// Area i Periods — miesiące, których dotyczy usunięcie (ClosedPeriodAreas); RelatedId — wiersz ewidencji VAT, na który wskazuje (np. zapłata po uldze na złe długi).
public sealed record LegacyRollbackItem(string Kind, int Id, string Label, int[] Documents, string? Area, int[] Periods, bool Imported, bool Touched, int? RelatedId = null, bool HasOwnFields = false);

// Relation — dokument From wskazuje na To (np. korekta na fakturę).
public sealed record LegacyRollbackRelation(int From, int To);

public sealed record LegacyRollbackKeptItem(string Label, string Reason);

public sealed record LegacyRollbackPlan(int[] Documents, LegacyRollbackItem[] Items, LegacyRollbackKeptItem[] Kept, (string Area, int Period)[] Periods);

public static class LegacyRollback
{
    public const string Touched = "zmieniony w Vatowcu po przeniesieniu";
    public const string Used = "jest wskazany w danych Vatowca spoza importu (np. środek trwały, korekta podatku)";
    public const string HasOwn = "ma wpis dodany albo zmieniony w Vatowcu (ewidencja VAT, księga albo środek trwały)";
    public const string Referenced = "wskazuje na niego dokument, który zostaje (np. korekta)";
    public const string EntryUsed = "wskazuje na niego wiersz ewidencji, który zostaje";
    public const string OwnFields = "ma wartości pól własnych wpisane w Vatowcu";
    public const string AssetTouched = "zmieniony w Vatowcu albo ma odpisy zatwierdzone w Vatowcu";
    public const string ProductTouched = "zmieniony w Vatowcu albo użyty w pozycji dokumentu";

    public static LegacyRollbackPlan Plan(IReadOnlyList<LegacyRollbackDocument> documents, IReadOnlyList<LegacyRollbackItem> items, IReadOnlyList<LegacyRollbackRelation> relations)
    {
        var candidates = documents.ToDictionary(x => x.Id);
        var kept = new Dictionary<int, string>();
        foreach (var x in documents.Where(x => x.Touched || x.Used || x.HasOwnFields)) kept[x.Id] = x.Touched ? Touched : x.Used ? Used : OwnFields;
        var stays = new Dictionary<(string, int), string>();
        foreach (var x in items.Where(x => x.Imported && (x.Touched || x.HasOwnFields))) stays[(x.Kind, x.Id)] = x.Kind switch
        {
            _ when !x.Touched => OwnFields,
            LegacyRollbackKinds.Asset => AssetTouched,
            LegacyRollbackKinds.Product => ProductTouched,
            _ => Touched
        };
        bool Removed(LegacyRollbackItem x) => x.Imported && !stays.ContainsKey((x.Kind, x.Id));

        var byDocument = items.SelectMany(x => x.Documents.Select(d => (d, x))).ToLookup(x => x.d, x => x.x);
        var pointing = items.Where(x => x.Kind == LegacyRollbackKinds.VatEntry && x.RelatedId is not null).ToLookup(x => x.RelatedId!.Value);
        var referring = relations.ToLookup(x => x.To, x => x.From);
        // Zależności się przenoszą (wpis trzyma dokument, dokument trzyma swoje wpisy i dokument, na który wskazuje), więc liczymy do ustalenia się wyniku.
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var x in items.Where(Removed).ToArray())
            {
                if (x.Kind != LegacyRollbackKinds.Asset && x.Documents.Any(kept.ContainsKey)) (stays[(x.Kind, x.Id)], changed) = ("", true);
                else if (x.Kind == LegacyRollbackKinds.VatEntry && pointing[x.Id].Any(o => !Removed(o))) (stays[(x.Kind, x.Id)], changed) = (EntryUsed, true);
            }
            foreach (var id in candidates.Keys.Where(id => !kept.ContainsKey(id)).ToArray())
            {
                if (byDocument[id].Any(x => !Removed(x))) (kept[id], changed) = (HasOwn, true);
                else if (referring[id].Any(from => !candidates.ContainsKey(from) || kept.ContainsKey(from))) (kept[id], changed) = (Referenced, true);
            }
        }

        var removed = items.Where(Removed).ToArray();
        // Wpis, który zostaje razem ze swoim dokumentem, nie ma osobnej pozycji — wyjaśnia go dokument.
        var keptItems = items.Where(x => x.Imported && stays.TryGetValue((x.Kind, x.Id), out var why) && why.Length > 0).Select(x => new LegacyRollbackKeptItem(x.Label, stays[(x.Kind, x.Id)]));
        return new(
            [.. candidates.Keys.Where(id => !kept.ContainsKey(id)).Order()],
            removed,
            [.. documents.Where(x => kept.ContainsKey(x.Id)).OrderBy(x => x.Id).Select(x => new LegacyRollbackKeptItem(x.Label, kept[x.Id])).Concat(keptItems)],
            [.. removed.Where(x => x.Area is not null).SelectMany(x => x.Periods.Select(p => (Area: x.Area!, Period: p))).Distinct().OrderBy(x => x.Area, StringComparer.Ordinal).ThenBy(x => x.Period)]);
    }
}
