namespace Vatowiec.SharedContracts;

// ADR-075 §6, §8: pola deklaracji wpisywane przez użytkownika w oknie RAPORTY → „Plik JPK_VAT” (kwoty w pełnych złotych).
// RefundTerm: P_540, P_55, P_56, P_560, P_57 (do stycznia 2026) albo P_58; Flags: P_63, P_64, P_65, P_66, P_660, P_67.
public sealed record JpkVatDeclarationInput(long? PreviousSurplus = null, long? CashRegisterRelief = null, long? Abandoned = null,
    long? Refund = null, string? RefundTerm = null, long? RefundOffset = null, string? RefundOffsetTaxKind = null,
    string[]? Flags = null, string? Justification = null);

// Okres pliku (RRRRMM), części pliku i dane deklaracji. ReplaceUnsent — usuń niewysłane pliki tej formy za ten okres
// (status „Wytworzony”) i zapisz nowy (ADR-075 §7).
public sealed record JpkVatFileRequest(int Period, bool IncludeRecords, bool IncludeDeclaration, JpkVatDeclarationInput? Input,
    bool InstructionsAccepted, Guid? OperationId = null, string? ComputerName = null, bool ReplaceUnsent = false, OwnValue[]? Own = null,
    string? Fingerprint = null);

public sealed record JpkVatAmount(string Field, long Amount);

// Podgląd: cel (1 — złożenie, 2 — korekta), podpowiedzi zakresu korekty i pól deklaracji, wyliczona deklaracja,
// liczby wierszy, sumy kontrolne, blokady (Errors) i uwagi (Warnings). Fingerprint — odcisk treści pliku; wytworzenie z tym
// odciskiem nie zapisze pliku o innej treści niż pokazana.
public sealed record JpkVatPreviewResponse(
    string? Form,
    int Period,
    byte Purpose,
    bool DeclarationAllowed,
    bool SuggestRecords,
    bool SuggestDeclaration,
    int? CorrectsDeclarationId,
    string? CorrectsDocumentNumber,
    JpkVatDeclarationInput SuggestedInput,
    string? SuggestedInputSource,
    JpkVatAmount[] Declaration,
    string[] Flags,
    int SaleRows,
    int PurchaseRows,
    decimal OutputTax,
    decimal InputTax,
    int UnsentDeclarations,
    string[] Errors,
    string[] Warnings,
    string? Origin = null,
    OwnField[]? OwnFields = null,
    string? Fingerprint = null);

public sealed record JpkVatGenerateResponse(DeclarationResponse Declaration, string FileName, string ContentBase64, string[] Warnings);

public static class JpkVatDeclarationFields
{
    // Terminy zwrotu (P_54) w kolejności XSD i te z nich, które ma wzór obowiązujący w danym miesiącu.
    public static readonly string[] RefundTerms = ["P_540", "P_55", "P_56", "P_560", JpkV7Fields.RefundIn60Days, "P_58"];
    public static string[] RefundTermsFor(int period) => [.. RefundTerms.Where(x => JpkV7Fields.MissingField(x, period) is null)];

    // Etykiety pól deklaracji w oknie generatora (opisy elementów XSD JPK_V7M(3), skrócone).
    public static string Label(string field) => field switch
    {
        "P_10" => "Dostawa i usługi zwolnione (kraj)",
        "P_11" => "Dostawa i usługi poza krajem",
        "P_12" => "  w tym usługi z art. 100 ust. 1 pkt 4",
        "P_13" => "Stawka 0% (kraj)",
        "P_14" => "  w tym dostawa z art. 129",
        "P_15" => "Stawka 5% — podstawa",
        "P_16" => "Stawka 5% — podatek",
        "P_17" => "Stawka 7%/8% — podstawa",
        "P_18" => "Stawka 7%/8% — podatek",
        "P_19" => "Stawka 22%/23% — podstawa",
        "P_20" => "Stawka 22%/23% — podatek",
        "P_21" => "Wewnątrzwspólnotowa dostawa towarów",
        "P_22" => "Eksport towarów",
        "P_23" => "WNT — podstawa",
        "P_24" => "WNT — podatek",
        "P_25" => "Import towarów (art. 33a) — podstawa",
        "P_26" => "Import towarów (art. 33a) — podatek",
        "P_27" => "Import usług (bez art. 28b z UE) — podstawa",
        "P_28" => "Import usług (bez art. 28b z UE) — podatek",
        "P_29" => "Import usług art. 28b z UE — podstawa",
        "P_30" => "Import usług art. 28b z UE — podatek",
        "P_31" => "Dostawa, dla której podatnikiem jest nabywca — podstawa",
        "P_32" => "Dostawa, dla której podatnikiem jest nabywca — podatek",
        "P_33" => "Spis z natury (art. 14 ust. 5)",
        "P_34" => "Zwrot ulgi na kasy (art. 111 ust. 6)",
        "P_35" => "WNT środków transportu (art. 103 ust. 3)",
        "P_36" => "WNT paliw (art. 103 ust. 5aa)",
        "P_360" => "Niezwrócona kaucja (art. 17b)",
        "P_37" => "Łączna podstawa opodatkowania",
        "P_38" => "Łączny podatek należny",
        "P_39" => "Nadwyżka z poprzedniej deklaracji",
        "P_40" => "Środki trwałe — netto",
        "P_41" => "Środki trwałe — podatek naliczony",
        "P_42" => "Pozostałe nabycia — netto",
        "P_43" => "Pozostałe nabycia — podatek naliczony",
        "P_44" => "Korekta naliczonego — środki trwałe",
        "P_45" => "Korekta naliczonego — pozostałe",
        "P_46" => "Korekta art. 89b ust. 1",
        "P_47" => "Korekta art. 89b ust. 4",
        "P_48" => "Łączny podatek naliczony do odliczenia",
        "P_49" => "Ulga na kasy odliczona od należnego",
        "P_50" => "Podatek objęty zaniechaniem poboru",
        "P_51" => "Podatek do wpłaty",
        "P_52" => "Ulga na kasy do zwrotu / przeniesienia",
        "P_53" => "Nadwyżka naliczonego nad należnym",
        "P_54" => "Nadwyżka do zwrotu",
        "P_60" => "Zwrot zaliczony na poczet zobowiązań",
        "P_62" => "Nadwyżka do przeniesienia",
        "P_68" => "Korekta art. 89a ust. 1 — podstawa",
        "P_69" => "Korekta art. 89a ust. 1 — podatek",
        _ => field
    };

    public static string FlagLabel(string field) => field switch
    {
        "P_540" => "Zwrot w terminie 15 dni (art. 87 ust. 6d)",
        "P_55" => "Zwrot na rachunek VAT w terminie 25 dni",
        "P_56" => "Zwrot w terminie 25 dni (art. 87 ust. 6)",
        "P_560" => "Zwrot w terminie 40 dni",
        "P_57" => "Zwrot w terminie 60 dni",
        "P_58" => "Zwrot w terminie 180 dni",
        "P_59" => "Zaliczenie zwrotu na poczet zobowiązań",
        "P_63" => "Usługi turystyki — marża (art. 119)",
        "P_64" => "Towary używane, dzieła sztuki — marża (art. 120 ust. 4 lub 5)",
        "P_65" => "Złoto inwestycyjne (art. 122)",
        "P_66" => "Transakcja trójstronna — drugi w kolejności (art. 136)",
        "P_660" => "Ułatwianie dostaw (art. 109b ust. 4)",
        "P_67" => "Obniżenie zobowiązania (art. 108d)",
        _ => field
    };
}
