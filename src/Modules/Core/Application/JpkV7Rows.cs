using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-075 §5: wiersz ewidencji (doc.VatRegisterEntries) z danymi dokumentu i kontrahenta na dzień wystawienia — wejście
// do budowy wierszy pliku. PersistedKsefMarker — oznaczenie utrwalone przy złożeniu (ADR-069 §7.10 pkt 2);
// DocumentKsefNumber — numer KSeF z nagłówka dokumentu; KindKsefMarker — JpkNoKsefMarker rodzaju dokumentu.
public sealed record JpkV7Entry(int Id, int DocumentId, string Register, int Period, string EventKind, DateOnly? IssueDate, DateOnly? SaleDate,
    DateOnly? ReceivedDate, string? CountryCode, string? TaxId, string? VatEuId, string? Name, string? DocumentNumber,
    string? PersistedKsefMarker, string? DocumentKsefNumber, string? KindKsefMarker, IReadOnlyCollection<string> Markers,
    IReadOnlyDictionary<string, decimal> Amounts, DateOnly? PaymentDueDate, DateOnly? PaidDate, int? ContractorId = null);

public sealed record JpkV7RowsResult(IReadOnlyList<JpkV7Row> Rows, IReadOnlyList<string> Errors);

public static class JpkV7Rows
{
    // Oznaczenie KSeF wiersza (ADR-069 §7.10 pkt 1–2): utrwalone (DI zmienia się na numer KSeF, gdy dokument go dostał);
    // inaczej ręczne BFK (faktura wystawiona poza KSeF i później przesłana); numer KSeF dokumentu; ręczne OFF / DI;
    // domyślne oznaczenie rodzaju dokumentu. Null — brak oznaczenia (plik według wzoru (3) nie powstaje).
    public static string? KsefMarker(string? persisted, string? documentKsefNumber, IEnumerable<string> markers, string? kindDefault)
    {
        var number = string.IsNullOrWhiteSpace(documentKsefNumber) ? null : documentKsefNumber.Trim();
        if (!string.IsNullOrWhiteSpace(persisted)) return persisted == JpkV7Fields.KsefPending && number is not null ? number : persisted;
        var manual = markers.FirstOrDefault(JpkV7Fields.KsefMarkers.Contains);
        if (manual == JpkV7Fields.KsefIssuedOutside) return manual;
        return number ?? manual ?? (string.IsNullOrWhiteSpace(kindDefault) ? null : kindDefault);
    }

    // Kod kraju i numer kontrahenta (broszura s. 14–15): numer bez kodu kraju, tylko litery i cyfry, brak — BRAK;
    // numer VAT UE — kraj z prefiksu (Grecja: EL); pozostałe — kraj kontrahenta; polski numer bez kodu kraju.
    public static (string? Country, string Number) Counterparty(string? countryCode, string? taxId, string? vatEuId)
    {
        var country = (countryCode ?? "PL").Trim().ToUpperInvariant();
        var vat = Clean(vatEuId);
        if (vat.Length > 2 && char.IsAsciiLetter(vat[0]) && char.IsAsciiLetter(vat[1]) && TaxSchemeSeed.VatEuPrefixes.Contains(vat[..2]) && vat[..2] != "PL")
            return (vat[..2], vat[2..]);
        var tax = Clean(taxId);
        if (country == "PL" && tax.StartsWith("PL", StringComparison.Ordinal)) tax = tax[2..];
        if (tax.Length == 0) return (null, "BRAK");
        return (country is "PL" or "" ? null : country == "GR" ? "EL" : country, tax);
    }

    private static string Clean(string? value) => new((value ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    // Wiersze do części deklaracyjnej (ADR-075 §6): kwoty i oznaczenia każdego wiersza ewidencji okresu — bez łączenia
    // i bez kontroli danych wiersza pliku (V7K: także miesiące kwartału, których ewidencja jest w innych plikach).
    public static IReadOnlyList<JpkV7Row> ForDeclaration(IEnumerable<JpkV7Entry> entries) => [.. entries.Select(x =>
        new JpkV7Row(x.Register, 1, null, "", "", "", x.IssueDate ?? DateOnly.MinValue, null, "", x.Markers.ToHashSet(StringComparer.Ordinal),
            x.Amounts, x.PaymentDueDate, x.PaidDate, [x.Id]))];

    // Wiersze pliku jednej strony (sprzedaż albo zakup) jednego miesiąca: Lp. i łączenie części wyłącznie przez VatJpkOrder.
    // Także przy samej deklaracji i przed sumowaniem części. Błędne znaki nie mogą się wzajemnie znieść.
    public static IEnumerable<string> ReliefErrors(IEnumerable<JpkV7Entry> entries)
    {
        foreach (var part in entries.Where(x => x.Register == VatRegisterKind.Sale))
        {
            var marked = part.Markers.Contains(JpkV7Fields.BasisCorrection);
            var error = JpkV7Writer.ReliefError(marked, part.PaymentDueDate, part.PaidDate, part.Amounts.Values);
            if (error is null && (part.EventKind == VatEntryEventKind.BadDebt && part.PaymentDueDate is null ||
                part.EventKind == VatEntryEventKind.BadDebtPaid && part.PaidDate is null))
                error = "Brak oznaczenia lub właściwej daty ulgi na złe długi.";
            if (error is not null) yield return $"Wpis {part.Id} ({part.Period}) — {error}";
        }
    }

    public static JpkV7RowsResult Build(IEnumerable<JpkV7Entry> entries, bool mergeParts)
    {
        var errors = new List<string>();
        var list = entries.ToList();
        var markers = list.ToDictionary(x => x.Id, x => KsefMarker(x.PersistedKsefMarker, x.DocumentKsefNumber, x.Markers, x.KindKsefMarker));
        var order = list.Select(x => new VatJpkOrderRow(x.Id, x.DocumentId, x.Period,
            x.Register == VatRegisterKind.Purchase ? x.ReceivedDate ?? x.IssueDate : x.SaleDate ?? x.IssueDate,
            x.EventKind, true, JpkV7Fields.DocumentTypes.FirstOrDefault(x.Markers.Contains), markers[x.Id])).ToList();
        var positions = VatJpkOrder.Positions(order, mergeParts);
        var rows = new List<JpkV7Row>();
        // Lp. zaczyna się od 1 w każdym miesiącu, więc wiersz wskazuje miesiąc razem z Lp.; plik z kilku miesięcy numeruje je po kolei.
        var lp = 0;
        foreach (var group in list.GroupBy(x => (positions[x.Id].Period, positions[x.Id].Lp)).OrderBy(x => x.Key))
        {
            var parts = group.OrderBy(x => x.Id).ToList();
            var first = parts[0];
            lp++;
            var side = first.Register == VatRegisterKind.Purchase ? "zakup" : "sprzedaż";
            if (first.IssueDate is not { } issued)
            {
                errors.Add($"Wiersz {lp} ({side}, {first.DocumentNumber ?? "bez numeru"}): brak daty wystawienia.");
                continue;
            }
            errors.AddRange(ReliefErrors(parts));
            var marker = markers[first.Id];
            // Wzór (2) nie ma oznaczeń KSeF, więc ich brak nie wstrzymuje pliku.
            if (marker is null && JpkV7Fields.HasKsefMarkers(first.Period)) errors.Add($"Wiersz {lp} ({side}, {first.DocumentNumber ?? "bez numeru"}): brak numeru KSeF albo oznaczenia OFF / BFK / DI.");
            var (country, number) = Counterparty(first.CountryCode, first.TaxId, first.VatEuId);
            var amounts = parts.SelectMany(x => x.Amounts).GroupBy(x => x.Key, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.Sum(y => y.Value), StringComparer.Ordinal);
            var rowMarkers = parts.SelectMany(x => x.Markers).Where(x => !JpkV7Fields.KsefMarkers.Contains(x)).ToHashSet(StringComparer.Ordinal);
            var second = first.Register == VatRegisterKind.Purchase ? parts.Max(x => x.ReceivedDate) : parts.Max(x => x.SaleDate);
            rows.Add(new JpkV7Row(first.Register, lp, country, number, first.Name ?? "", first.DocumentNumber ?? "", issued, second, marker ?? "",
                rowMarkers, amounts, first.PaymentDueDate, first.PaidDate, [.. parts.Select(x => x.Id)], first.ContractorId));
        }
        return new(rows, errors);
    }
}
