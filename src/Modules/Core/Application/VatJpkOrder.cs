using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-069 §8: kolejność i Lp. JPK robocza. Wiersz do kolejności: dane zapisane w wierszu ewidencji (data klucza —
// sprzedaż: data sprzedaży, bez niej wystawienia; zakup: data wpływu, bez niej wystawienia), oznaczenie dowodu
// (TypDokumentu / DokumentZakupu) i oznaczenie KSeF — od nich zależy łączenie części (§7.6).
public sealed record VatJpkOrderRow(int Id, int DocumentId, int Period, DateOnly? Date, string EventKind, bool ExportToJpk, string? ProofMarker,
    string? KsefMarker);

public sealed record VatJpkPosition(int Lp, int Period, DateOnly? GroupDate, int GroupId);

public static class VatJpkOrder
{
    // Oznaczenia dowodu w pliku: SprzedazWiersz/TypDokumentu i ZakupWiersz/DokumentZakupu (XSD JPK_V7(3)).
    public static readonly IReadOnlyList<string> SaleProofMarkers = JpkV7Fields.SaleDocumentTypes;
    public static readonly IReadOnlyList<string> PurchaseProofMarkers = JpkV7Fields.PurchaseDocumentTypes;

    public static IReadOnlyList<string> ProofMarkers(string register) => register == VatRegisterKind.Purchase ? PurchaseProofMarkers : SaleProofMarkers;

    // Lp. liczona od 1 w każdym miesiącu (§8, §11 pkt 8) dla wierszy, które trafią do pliku. Przy łączeniu części (§7.6)
    // zwykłe wiersze jednego dokumentu w miesiącu o zgodnych oznaczeniach dowodu i KSeF mają wspólną Lp.; taki wiersz
    // pliku zajmuje miejsce według najpóźniejszej daty części. Klucz zawsze kończy się Id — kolejność jednoznaczna.
    public static Dictionary<int, VatJpkPosition> Positions(IEnumerable<VatJpkOrderRow> rows, bool mergeParts)
    {
        var inFile = rows.Where(x => x.ExportToJpk).ToList();
        var groups = inFile.GroupBy(x => mergeParts && x.EventKind == VatEntryEventKind.Regular
                ? (x.Period, x.DocumentId, x.ProofMarker, x.KsefMarker, Single: 0)
                : (x.Period, DocumentId: 0, ProofMarker: (string?)null, KsefMarker: (string?)null, Single: x.Id))
            .Select(g => (Rows: g.ToList(), Period: g.Key.Period, Date: g.Max(x => x.Date), Id: g.Min(x => x.Id)))
            .OrderBy(g => g.Period).ThenBy(g => g.Date ?? DateOnly.MinValue).ThenBy(g => g.Id);
        var result = new Dictionary<int, VatJpkPosition>();
        var period = 0; var lp = 0;
        foreach (var group in groups)
        {
            if (group.Period != period) { period = group.Period; lp = 0; }
            lp++;
            foreach (var row in group.Rows) result[row.Id] = new(lp, group.Period, group.Date, group.Id);
        }
        return result;
    }

    // Kolejność wierszy w widoku według Lp. JPK; wiersze spoza pliku — według własnej daty, między wierszami pliku.
    public static List<int> Ordered(IEnumerable<VatJpkOrderRow> rows, IReadOnlyDictionary<int, VatJpkPosition> positions, bool descending = false)
    {
        var keyed = rows.Select(x => positions.TryGetValue(x.Id, out var p)
            ? (x.Id, x.Period, Date: p.GroupDate ?? DateOnly.MinValue, Group: p.GroupId, Own: x.Date ?? DateOnly.MinValue)
            : (x.Id, x.Period, Date: x.Date ?? DateOnly.MinValue, Group: x.Id, Own: x.Date ?? DateOnly.MinValue));
        var ordered = keyed.OrderBy(x => x.Period).ThenBy(x => x.Date).ThenBy(x => x.Group).ThenBy(x => x.Own).ThenBy(x => x.Id).Select(x => x.Id).ToList();
        if (descending) ordered.Reverse();
        return ordered;
    }
}
