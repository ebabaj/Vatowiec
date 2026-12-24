namespace Vatowiec.SharedContracts;

// ADR-092 §11.12: „Kopiuj dokument” — nowy dokument z treścią istniejącego, jak w starym VATowcu („kopiuję stary wpis, zmieniam ceny i daty”).
// Kopia nie bierze tego, co należy tylko do dokumentu źródłowego: numeru dokumentu i numeru ewidencyjnego, numeru i daty KSeF, oznaczenia uwagi,
// identyfikatorów pozycji (UU_ID), powiązań z innymi dokumentami (korekty), zapłat i zaliczek oraz kursów walut (zależą od daty). Ewidencja VAT i księga
// nie są częścią dokumentu — kopia trafia do nich dopiero po zapisie, jak każdy nowy dokument. Daty zostają do zmiany przez użytkownika.
public static class DocumentCopy
{
    public static readonly string[] Payments = ["DUE", "METHOD"];

    public static DocumentData Of(DocumentData source) => source with
    {
        Header = source.Header with { KsefNumber = null, KsefAssignedAt = null, Number = null, InternalNumber = null, Attention = null },
        Lines = source.Lines?.Select(x => x with { LineUid = null }).ToArray(),
        Relations = [],
        Payments = source.Payments?.Where(x => Payments.Contains(x.PaymentKind)).ToArray(),
        ExchangeRates = []
    };
}
