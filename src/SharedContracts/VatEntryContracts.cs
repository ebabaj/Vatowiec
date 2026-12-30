namespace Vatowiec.SharedContracts;

// ADR-069 §7: „Do ewidencji” — propozycja wierszy ewidencji z dokumentu, zapis, zmiana, wycofanie i kompletność.

// Wybory użytkownika w oknie „Do ewidencji”; puste — podpowiedź programu.
// Marża (§7.7): MarginPurchaseValue — wartość nabycia brutto (puste — suma marż za okres na dowodzie WEW), MarginRateId —
// stawka VAT od marży (wymaga wyboru przy podanej wartości nabycia), MarginNote — opis kalkulacji.
public sealed record VatEntryProposalRequest(int? SaleRegisterId = null, int? PurchaseRegisterId = null, VatEntryLineDate[]? LineDates = null,
    int? SalePeriod = null, int? PurchasePeriod = null, int? BuyerRateId = null, short? ProportionYear = null,
    decimal? MarginPurchaseValue = null, int? MarginRateId = null, string? MarginNote = null);

// Data do ewidencji pozycji (Ordinal — miejsce pozycji w dokumencie od 1); dokument się nie zmienia (§7.2).
public sealed record VatEntryLineDate(int Ordinal, DateOnly Date);

// Blocking — uwagi wymagające decyzji użytkownika (podzbiór Warnings); brak listy = każda uwaga wymaga decyzji.
public sealed record VatEntryProposal(int DocumentId, string DocumentRowVersion, VatEntryDraft[] Entries, VatEntryProposalLine[] Lines, string[] Warnings,
    string[]? Blocking = null, bool HasBuyerRate = false, bool HasMargin = false, string? RegisterState = null);

// Pozycja dokumentu w oknie „Do ewidencji”: data z dokumentu, data do ewidencji i strony, w których już jest ujęta.
public sealed record VatEntryProposalLine(int Ordinal, int? LineNumber, string? Name, decimal? NetAmount, decimal? VatAmount, int? VatCategoryId,
    int? VatRateId, DateOnly? LineSaleDate, DateOnly Date, bool IsBeforeCorrection, string[] RegisteredIn);

// Wiersz do zapisu: wyliczony przez program albo poprawiony przez użytkownika. EventKind (§9 pkt 13): null — zwykły wiersz,
// „Correction” — faktura korygująca (§7.12); BadDebt/BadDebtPaid/DebtorCorr/DebtorPaid — ulga na złe długi (§7.11, propozycja
// z …/vat-register/bad-debt/proposal; zwiększenie wskazuje zmniejszenie w RelatedEntryId). Marża (§7.7): wartość nabycia
// i opis kalkulacji zapisywane w wierszu (art. 119 ust. 3a, art. 120 ust. 15).
public sealed record VatEntryDraft(string Register, int VatRegisterId, int Period, DateOnly? SaleDate, DateOnly? IssueDate, DateOnly? ReceivedDate,
    bool BuyerSide, VatRegisterAmountItem[] Amounts, string[] Markers, VatEntryBaseItem[] Bases, VatEntryLineItem[] Lines,
    bool ExportToJpk = true, string? ExclusionReason = null, decimal? DeductionPercent = null, short? ProportionYear = null,
    decimal? ProportionPercent = null, bool? ReduceNetAmount = null, decimal? ExchangeRate = null, string? Notes = null,
    string? EventKind = null, decimal? MarginPurchaseValue = null, string? MarginNote = null,
    int? RelatedEntryId = null, DateOnly? PaymentDueDate = null, DateOnly? PaidDate = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? BuyerRateId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? MarginRateId = null);

// Objęta część stopki — grupa kategoria + stawka w walucie dokumentu, przed ograniczeniem odliczenia (§7.1).
public sealed record VatEntryBaseItem(int VatCategoryId, int? VatRateId, decimal NetAmount, decimal VatAmount);

// Kopia pozycji z chwili wpisu z użytym kursem (§9 pkt 8).
public sealed record VatEntryLineItem(int Ordinal, int? LineNumber, string? LineUid, string? Name, decimal? NetAmount, decimal? VatAmount,
    int? VatCategoryId, int? VatRateId, bool IsBeforeCorrection, decimal? ExchangeRate, string? ExchangeRateSource, decimal? NetAmountPln,
    decimal? VatAmountPln);

// Zapis wierszy dokumentu: klucz operacji (ponowienie nie tworzy drugiego wpisu), wersja dokumentu i stan jego ewidencji z chwili
// propozycji (RegisterState) — wpis zapisany w międzyczasie przez kogoś innego wymaga nowej propozycji.
public sealed record VatEntrySaveRequest(Guid OperationId, string DocumentRowVersion, VatEntryDraft[] Entries, string? RegisterState = null,
    string? Agreement = null);

// Zmiana wiersza (miesiąc, rejestr, data, kwoty, oznaczenia). Bases null — objęta część bez zmian. Agreement — zgoda na pytanie serwera
// (409 confirmation_required), gdy miesiąc ma wysłany JPK (ADR-092 §4.4).
public sealed record VatEntryUpdateRequest(string RowVersion, int Period, int VatRegisterId, DateOnly? SaleDate, VatRegisterAmountItem[] Amounts,
    string[] Markers, bool ExportToJpk = true, string? ExclusionReason = null, string? Notes = null, VatEntryBaseItem[]? Bases = null,
    string? Agreement = null);

// Kompletność dokumentu po jednej stronie (§7.1): None — poza ewidencją, Partial — ujęty częściowo, Full — w całości,
// Unknown — nie ustalono (wiersze z importu), Check — do sprawdzenia (ręczna zmiana kwot), Reviewed — „rozpatrzono w całości”,
// NotApplicable — dokument nie wymaga wiersza po tej stronie.
public sealed record VatDocumentCoverage(string Register, string State, VatCoverageGroup[] Groups, string? ReviewNote, string? ReviewRowVersion);

public sealed record VatCoverageGroup(int VatCategoryId, int? VatRateId, decimal NetAmount, decimal VatAmount, decimal CoveredNet, decimal CoveredVat);

public sealed record VatCoverageRequest(string? Note, string? RowVersion = null);

public sealed record VatDocumentRegister(VatRegisterEntryItem[] Entries, VatDocumentCoverage[] Coverage);

public static class VatCoverageStates
{
    public const string None = "None", Partial = "Partial", Full = "Full", Unknown = "Unknown", Check = "Check", Reviewed = "Reviewed",
        NotApplicable = "NotApplicable";

    public static string Label(string state) => state switch
    {
        None => "poza ewidencją",
        Partial => "ujęty częściowo",
        Full => "ujęty w całości",
        Unknown => "nie ustalono (import)",
        Check => "do sprawdzenia",
        Reviewed => "rozpatrzono w całości",
        _ => "nie dotyczy"
    };
}

// ---- ADR-069 §8: ekran DOKUMENTY → Rejestry VAT ----

// Register — strona (Sale/Purchase); VatRegisterId null — wszystkie rejestry strony („Cała sprzedaż” / „Cały zakup”).
// OnlyJpk — tylko wiersze, które trafią do pliku JPK. Period — miesiące ewidencji (TablePeriods.VatPeriod).
public sealed record VatEntrySearchRequest(string Register, int? VatRegisterId, TablePeriod Period, bool OnlyJpk = false,
    TableSort[]? Sort = null, TableFilter[]? Filters = null, int Offset = 0, int Limit = 101)
{
    public override string ToString() => $"VatEntrySearchRequest {Register} {Period.From}-{Period.To} (filtry chronione)";
}

public sealed record VatEntryColumnValuesRequest(VatEntrySearchRequest Table, string Column, string? Search = null)
{
    public override string ToString() => $"VatEntryColumnValuesRequest {Column} (filtry chronione)";
}

// Wiersz tabeli ewidencji: dane dokumentu (bieżące, kontrahent na dzień wystawienia), Lp. JPK robocza (§8; null —
// wiersz nie trafi do pliku), kwoty pól K i oznaczenia. TaxTotal — podatek wiersza (należny albo naliczony).
public sealed record VatEntryTableItem(int Id, int DocumentId, string Register, int VatRegisterId, string? VatRegisterName, int Period,
    int? JpkLp, int? ImportLineNumber, string? KindSymbol, string? DocumentNumber, DateOnly? IssueDate, DateOnly? SaleDate, DateOnly? ReceivedDate,
    string? CounterpartyName, string? CounterpartyTaxId, string EventKind, bool ExportToJpk, string? ExclusionReason, bool ManualChanged,
    string? Notes, string RowVersion, VatRegisterAmountItem[] Amounts, string[] Markers, decimal TaxTotal)
{
    // Uwaga właściciela 2026-12-13 („daj możliwość wszystko, co się da”): pozostałe pola wiersza i dokumentu — kolumny
    // ukryte domyślnie, do włączenia w menu „Kolumny”.
    public OwnValue[]? OwnValues { get; init; }
    public string? KsefNumber { get; init; }
    public DateTimeOffset? KsefAssignedAt { get; init; }
    public string? KsefMarker { get; init; }
    public string? InternalNumber { get; init; }
    public string? InvoiceNumber { get; init; }
    public string? DocumentDescription { get; init; }
    public string? CurrencyCode { get; init; }
    public decimal? DocumentTotal { get; init; }
    public string? CounterpartyCode { get; init; }
    public string? CounterpartyCountry { get; init; }
    public DateOnly? PaymentDueDate { get; init; }
    public DateOnly? PaidDate { get; init; }
    public int? RelatedEntryId { get; init; }
    public decimal? DeductionPercent { get; init; }
    public short? ProportionYear { get; init; }
    public decimal? ProportionPercent { get; init; }
    public bool? ReduceNetAmount { get; init; }
    public decimal? ExchangeRate { get; init; }
    public decimal? MarginPurchaseValue { get; init; }
    public string? MarginNote { get; init; }
    public DateTimeOffset? ManualChangedAt { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    // Kwoty wiersza według stawek VAT, w złotych i przed odliczeniem (null — wiersz ich nie ma, np. z pliku JPK). Dla miesięcy sprzed JPK_V7 — jedyne kwoty.
    public decimal? RateNet { get; init; }
    public decimal? RateVat { get; init; }
}

// Sumy całego wyniku filtrowania (nie wczytanej porcji). Wiersze FP są liczone w Rows, ale nie w kwotach (§7.10).
public sealed record VatEntryTotals(int Rows, int JpkRows, VatRegisterAmountItem[] Amounts, decimal TaxTotal)
{
    // Sumy kwot według stawek (RateNet, RateVat wierszy).
    public decimal RateNet { get; init; }
    public decimal RateVat { get; init; }
}

// Lista pomocnicza (§7.1): dokumenty poza ewidencją i ujęte częściowo po jednej stronie. Dokument należy do miesiąca
// według daty sprzedaży (bez niej — wystawienia) dla sprzedaży i daty wpływu (bez niej — wystawienia) dla zakupu;
// dokumenty bez dat są w każdym miesiącu.
public sealed record VatPendingRequest(string Register, int From, int To);

public sealed record VatPendingDocument(int DocumentId, string? KindSymbol, string? Number, DateOnly? IssueDate, DateOnly? PeriodDate,
    string? CounterpartyName, decimal? TotalAmount, string? CurrencyCode, string State, decimal MissingNet, decimal MissingVat);

// §7.11: podpowiedź ulgi na złe długi (sprzedaż) albo korekty niezapłaconego zakupu — dokument ujęty w ewidencji, którego
// termin płatności (rata) ma 90. dzień w wybranych miesiącach, bez wcześniejszej korekty dla tego terminu. Program nie wie
// o zapłacie — niezapłacone zaznacza użytkownik. Vat — VAT z ewidencji (sprzedaż: pola stawek, zakup: odliczony).
public sealed record VatBadDebtCandidate(int DocumentId, string? KindSymbol, string? Number, DateOnly? IssueDate, string? CounterpartyName,
    decimal? TotalAmount, string? CurrencyCode, DateOnly DueDate, DateOnly Day90, decimal Vat);

// Kolumny tabel ewidencji (ADR-069 §8). Identyfikatory kolumn kwot = kody pól JPK.
public static class VatEntryTable
{
    public const string SaleTableId = "VatSaleEntries", PurchaseTableId = "VatPurchaseEntries";
    public const string JpkLp = "JpkLp", TaxTotal = "TaxTotal", Markers = "Markers", RateNet = "RateNet", RateVat = "RateVat";

    public static string TableId(string register) => register == VatRegisterSides.Purchase ? PurchaseTableId : SaleTableId;
    public static IReadOnlyList<string> Fields(bool sale) => sale ? JpkV7Fields.SaleAmounts : JpkV7Fields.PurchaseAmounts;

    // Nagłówek kolumny kwoty: zwykły opis po polsku (uwaga właściciela 2026-12-13: „K_19 — co to znaczy?”); kod pola JPK
    // i urzędowy opis z XSD JPK_V7(3) są w dymku nagłówka (Hint), a pełna nazwa w menu „Kolumny”.
    public static string Label(string field) => field switch
    {
        "K_10" => "Netto zwolnione",
        "K_11" => "Netto poza krajem",
        "K_12" => "w tym usługi art. 100",
        "K_13" => "Netto 0%",
        "K_14" => "w tym art. 129 (podróżni)",
        "K_15" => "Netto 5%",
        "K_16" => "VAT 5%",
        "K_17" => "Netto 8%",
        "K_18" => "VAT 8%",
        "K_19" => "Netto 23%",
        "K_20" => "VAT 23%",
        "K_21" => "Netto WDT",
        "K_22" => "Netto eksport",
        "K_23" => "Netto WNT",
        "K_24" => "VAT WNT",
        "K_25" => "Netto import towarów (art. 33a)",
        "K_26" => "VAT import towarów (art. 33a)",
        "K_27" => "Netto import usług",
        "K_28" => "VAT import usług",
        "K_29" => "Netto import usług (art. 28b)",
        "K_30" => "VAT import usług (art. 28b)",
        "K_31" => "Netto — nabywca podatnikiem",
        "K_32" => "VAT — nabywca podatnikiem",
        "K_33" => "VAT od spisu z natury",
        "K_34" => "Zwrot ulgi na kasy",
        "K_35" => "VAT WNT środków transportu",
        "K_36" => "VAT WNT paliw",
        "K_360" => "VAT od niezwróconej kaucji",
        "K_40" => "Netto środki trwałe",
        "K_41" => "VAT środki trwałe",
        "K_42" => "Netto pozostałe zakupy",
        "K_43" => "VAT pozostałe zakupy",
        "K_44" => "Korekta VAT środki trwałe",
        "K_45" => "Korekta VAT pozostałe zakupy",
        "K_46" => "Korekta VAT — niezapłacone (złe długi)",
        "K_47" => "Korekta VAT — zapłata po złych długach",
        JpkV7Fields.SaleMargin => "Marża — brutto",
        JpkV7Fields.PurchaseMargin => "Zakup do marży — brutto",
        _ => field
    };

    // Dymek nagłówka: kod pola JPK_V7 i jego opis dosłownie z XSD JPK_V7M(3) (crd.gov.pl/wzor/2025/12/19/14090).
    public static string? Hint(string field) => field switch
    {
        "K_10" => "Pole K_10 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, zwolnionych od podatku.",
        "K_11" => "Pole K_11 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów oraz świadczenia usług poza terytorium kraju.",
        "K_12" => "Pole K_12 JPK_V7. Wysokość podstawy opodatkowania wynikająca ze świadczenia usług, o których mowa w art. 100 ust. 1 pkt 4 ustawy.",
        "K_13" => "Pole K_13 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 0%.",
        "K_14" => "Pole K_14 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów, o której mowa w art. 129 ustawy.",
        "K_15" => "Pole K_15 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 5%, z uwzględnieniem korekty dokonanej zgodnie z art. 89a ust. 1 i 4 ustawy.",
        "K_16" => "Pole K_16 JPK_V7. Wysokość podatku należnego wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 5%, z uwzględnieniem korekty dokonanej zgodnie z art. 89a ust. 1 i 4 ustawy.",
        "K_17" => "Pole K_17 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 7% albo 8%, z uwzględnieniem korekty dokonanej zgodnie z art. 89a ust. 1 i 4 ustawy.",
        "K_18" => "Pole K_18 JPK_V7. Wysokość podatku należnego wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 7% albo 8%, z uwzględnieniem korekty dokonanej zgodnie z art. 89a ust. 1 i 4 ustawy.",
        "K_19" => "Pole K_19 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 22% albo 23%, z uwzględnieniem korekty dokonanej zgodnie z art. 89a ust. 1 i 4 ustawy.",
        "K_20" => "Pole K_20 JPK_V7. Wysokość podatku należnego wynikająca z dostawy towarów oraz świadczenia usług na terytorium kraju, opodatkowanych stawką 22% albo 23%, z uwzględnieniem korekty dokonanej zgodnie z art. 89a ust. 1 i 4 ustawy.",
        "K_21" => "Pole K_21 JPK_V7. Wysokość podstawy opodatkowania wynikająca z wewnątrzwspólnotowej dostawy towarów, o której mowa w art. 13 ust. 1 i 3 ustawy.",
        "K_22" => "Pole K_22 JPK_V7. Wysokość podstawy opodatkowania wynikająca z eksportu towarów.",
        "K_23" => "Pole K_23 JPK_V7. Wysokość podstawy opodatkowania wynikająca z wewnątrzwspólnotowego nabycia towarów.",
        "K_24" => "Pole K_24 JPK_V7. Wysokość podatku należnego wynikająca z wewnątrzwspólnotowego nabycia towarów.",
        "K_25" => "Pole K_25 JPK_V7. Wysokość podstawy opodatkowania wynikająca z importu towarów rozliczanego zgodnie z art. 33a ustawy, potwierdzona zgłoszeniem celnym lub deklaracją importową, o której mowa w art. 33b ustawy.",
        "K_26" => "Pole K_26 JPK_V7. Wysokość podatku należnego wynikająca z importu towarów rozliczanego zgodnie z art. 33a ustawy, potwierdzona zgłoszeniem celnym lub deklaracją importową, o której mowa w art. 33b ustawy.",
        "K_27" => "Pole K_27 JPK_V7. Wysokość podstawy opodatkowania wynikająca z importu usług, z wyłączeniem usług nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b ustawy.",
        "K_28" => "Pole K_28 JPK_V7. Wysokość podatku należnego wynikająca z importu usług, z wyłączeniem usług nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b ustawy.",
        "K_29" => "Pole K_29 JPK_V7. Wysokość podstawy opodatkowania wynikająca z importu usług nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b ustawy.",
        "K_30" => "Pole K_30 JPK_V7. Wysokość podatku należnego wynikająca z importu usług nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b ustawy.",
        "K_31" => "Pole K_31 JPK_V7. Wysokość podstawy opodatkowania wynikająca z dostawy towarów, dla których podatnikiem jest nabywca zgodnie z art. 17 ust. 1 pkt 5 ustawy.",
        "K_32" => "Pole K_32 JPK_V7. Wysokość podatku należnego wynikająca z dostawy towarów, dla których podatnikiem jest nabywca zgodnie z art. 17 ust. 1 pkt 5 ustawy.",
        "K_33" => "Pole K_33 JPK_V7. Wysokość podatku należnego od towarów objętych spisem z natury, o którym mowa w art. 14 ust. 5 ustawy.",
        "K_34" => "Pole K_34 JPK_V7. Wysokość zwrotu odliczonej lub zwróconej kwoty wydanej na zakup kas rejestrujących, o którym mowa w art. 111 ust. 6 ustawy.",
        "K_35" => "Pole K_35 JPK_V7. Wysokość podatku należnego od wewnątrzwspólnotowego nabycia środków transportu, wykazana w wysokości podatku należnego z tytułu wewnątrzwspólnotowego nabycia towarów, podlegająca wpłacie w terminie, o którym mowa w art. 103 ust. 3, w związku z ust. 4 ustawy.",
        "K_36" => "Pole K_36 JPK_V7. Wysokość podatku należnego od wewnątrzwspólnotowego nabycia towarów, o których mowa w art. 103 ust. 5aa ustawy, podlegająca wpłacie w terminie, o którym mowa w art. 103 ust. 5a i 5ac ustawy.",
        "K_360" => "Pole K_360 JPK_V7. Wysokość podatku od niezwróconej kaucji pobranej za produkty w opakowaniach na napoje objęte systemem kaucyjnym, podlegająca wpłacie przez podmiot reprezentujący, o którym mowa w art. 17b ustawy.",
        "K_40" => "Pole K_40 JPK_V7. Wartość netto wynikająca z nabycia towarów i usług zaliczanych u podatnika do środków trwałych.",
        "K_41" => "Pole K_41 JPK_V7. Wysokość podatku naliczonego przysługująca do odliczenia z podstaw określonych w art. 86 ust. 2 ustawy, na warunkach określonych w ustawie wynikająca z nabycia towarów i usług zaliczanych u podatnika do środków trwałych.",
        "K_42" => "Pole K_42 JPK_V7. Wartość netto wynikająca z nabycia pozostałych towarów i usług.",
        "K_43" => "Pole K_43 JPK_V7. Wysokość podatku naliczonego przysługująca do odliczenia z podstaw określonych w art. 86 ust. 2 ustawy, na warunkach określonych w ustawie wynikająca z nabycia pozostałych towarów i usług.",
        "K_44" => "Pole K_44 JPK_V7. Wysokość podatku naliczonego wynikająca z korekt podatku naliczonego, o których mowa w art. 90a-90c oraz art. 91 ustawy, z tytułu nabycia towarów i usług zaliczanych u podatnika do środków trwałych.",
        "K_45" => "Pole K_45 JPK_V7. Wysokość podatku naliczonego wynikająca z korekt podatku naliczonego, o których mowa w art. 90a-90c oraz art. 91 ustawy, z tytułu nabycia pozostałych towarów i usług.",
        "K_46" => "Pole K_46 JPK_V7. Wysokość podatku naliczonego wynikająca z korekty podatku naliczonego, o której mowa w art. 89b ust. 1 ustawy.",
        "K_47" => "Pole K_47 JPK_V7. Wysokość podatku naliczonego wynikająca z korekty podatku naliczonego, o której mowa w art. 89b ust. 4 ustawy.",
        JpkV7Fields.SaleMargin => "Element SprzedazVAT_Marza JPK_V7. Wartość sprzedaży brutto dostawy towarów i świadczenia usług opodatkowanych na zasadach marży zgodnie z art. 119 i art. 120 ustawy.",
        JpkV7Fields.PurchaseMargin => "Element ZakupVAT_Marza JPK_V7. Wartość nabycia towarów i usług nabytych od innych podatników dla bezpośredniej korzyści turysty albo wartość nabycia towarów używanych, dzieł sztuki, przedmiotów kolekcjonerskich i antyków związanych ze sprzedażą opodatkowaną na zasadach marży zgodnie z art. 120 ustawy.",
        _ => null
    };

    private static readonly HashSet<string> SaleDefault = new(StringComparer.Ordinal) { "K_10", "K_13", "K_15", "K_16", "K_17", "K_18", "K_19", "K_20" };
    private static readonly HashSet<string> PurchaseDefault = new(StringComparer.Ordinal) { "K_40", "K_41", "K_42", "K_43" };

    public static TableDefinition Definition(string id, bool sale)
    {
        var columns = new List<TableColumn>
        {
            new(JpkLp, "Lp. JPK", "Integer", 0, true, Searchable: false, Width: 70),
            new("Period", "Miesiąc", "Integer", 1, true, Format: "0000-00", Width: 85),
            new("RegisterName", "Rejestr", "Text", 2, true, Width: 150),
            new("KindSymbol", "Rodzaj", "Text", 3, true, Width: 95),
            new("DocumentNumber", "Numer dokumentu", "Text", 4, true, Width: 180),
            sale ? new("SaleDate", "Data sprzedaży", "Date", 5, true, Format: "dd.MM.yyyy", Width: 140)
                 : new("ReceivedDate", "Data wpływu", "Date", 5, true, Format: "dd.MM.yyyy", Width: 140),
            new("IssueDate", "Data wystawienia", "Date", 6, true, Format: "dd.MM.yyyy", Width: 150),
            new("CounterpartyName", "Kontrahent", "Text", 7, true, Width: 240),
            new("CounterpartyTaxId", "NIP kontrahenta", "Text", 8, true, Width: 150)
        };
        var order = 9;
        foreach (var field in Fields(sale))
            columns.Add(new(field, Label(field), "Decimal", order++, (sale ? SaleDefault : PurchaseDefault).Contains(field), Format: "N2", Width: 130, Hint: Hint(field)));
        columns.Add(new(TaxTotal, sale ? "VAT należny" : "VAT naliczony", "Decimal", order++, true, Format: "N2", Width: 120));
        columns.Add(new(RateNet, "Wartość netto według stawek", "Decimal", order++, Format: "N2", Width: 150,
            Hint: "Suma kwot netto wiersza według stawek VAT, w złotych i przed odliczeniem. Dla miesięcy sprzed października 2020 r. to jedyne kwoty wiersza — nie ma dla nich pól JPK_V7."));
        columns.Add(new(RateVat, "Kwota VAT według stawek", "Decimal", order++, Format: "N2", Width: 140,
            Hint: "Suma kwot VAT wiersza według stawek, w złotych i przed odliczeniem. Dla miesięcy sprzed października 2020 r. to jedyne kwoty wiersza."));
        columns.Add(new(Markers, "Oznaczenia", "Text", order++, true, Searchable: false, Width: 160));
        columns.Add(new("EventKind", "Zdarzenie", "Text", order++, true, Width: 120));
        columns.Add(new("ExportToJpk", "Do pliku JPK", "Boolean", order++, true, Format: "YesNo", Width: 90,
            Hint: "Tak — wiersz wejdzie do pliku JPK_V7 tego miesiąca, gdy go wytworzysz. Czy plik już powstał, pokazują RAPORTY → Deklaracje."));
        columns.Add(new("ManualChanged", "Zmieniony ręcznie", "Boolean", order++, Format: "YesNo", Width: 110));
        columns.Add(new("ImportLineNumber", "Lp. z importu", "Integer", order++, Width: 90));
        columns.Add(new("Notes", "Uwagi", "Text", order++, Width: 200));
        // Pozostałe pola (ukryte domyślnie). Data „drugiej strony”: zakup ma też datę zakupu (DataZakupu w JPK).
        if (!sale) columns.Add(new("SaleDate", "Data zakupu", "Date", order++, Format: "dd.MM.yyyy", Width: 120, Hint: "Element DataZakupu JPK_V7 — data nabycia, gdy różni się od daty wystawienia."));
        columns.Add(new("KsefNumber", "Numer KSeF", "Text", order++, Width: 260, Hint: "Numer KSeF dokumentu (z nagłówka dokumentu)."));
        columns.Add(new("KsefAssignedAt", "Nadanie numeru KSeF", "DateTime", order++, Format: "dd.MM.yyyy HH:mm", Width: 140));
        columns.Add(new("KsefMarker", "Oznaczenie KSeF w JPK", "Text", order++, Width: 200,
            Hint: "Zapisane w wierszu ewidencji: numer KSeF albo OFF, BFK, DI (element NrKSeF / OFF / BFK / DI pliku JPK_V7)."));
        columns.Add(new("InternalNumber", "Nr ewidencyjny", "Text", order++, Width: 140));
        columns.Add(new("InvoiceNumber", "Numer faktury", "Text", order++, Width: 160));
        columns.Add(new("DocumentDescription", "Opis dokumentu", "Text", order++, Width: 200));
        columns.Add(new("CurrencyCode", "Waluta dokumentu", "Text", order++, Width: 80));
        columns.Add(new("DocumentTotal", "Wartość brutto dokumentu", "Decimal", order++, Format: "N2", Width: 120, Hint: "Kwota należności ogółem z dokumentu (P_15 FA(3)), w walucie dokumentu."));
        columns.Add(new("ExchangeRate", "Kurs", "Decimal", order++, Format: "0.0000######", Width: 100));
        columns.Add(new("CounterpartyCode", "Kod kontrahenta", "Text", order++, Width: 120));
        columns.Add(new("CounterpartyCountry", "Kraj kontrahenta", "Text", order++, Width: 80));
        columns.Add(new("ExclusionReason", "Powód pominięcia w JPK", "Text", order++, Width: 200));
        columns.Add(new("DeductionPercent", "Odliczenie %", "Decimal", order++, Format: "0.##", Width: 90));
        columns.Add(new("ProportionYear", "Rok proporcji", "Integer", order++, Width: 90));
        columns.Add(new("ProportionPercent", "Proporcja %", "Decimal", order++, Format: "0.##", Width: 90));
        columns.Add(new("ReduceNetAmount", "Netto pomniejszone", "Boolean", order++, Format: "YesNo", Width: 110));
        columns.Add(new("MarginPurchaseValue", "Wartość nabycia (marża)", "Decimal", order++, Format: "N2", Width: 130));
        columns.Add(new("MarginNote", "Kalkulacja marży", "Text", order++, Width: 200));
        columns.Add(new("PaymentDueDate", "Termin płatności (złe długi)", "Date", order++, Format: "dd.MM.yyyy", Width: 120));
        columns.Add(new("PaidDate", "Data zapłaty (złe długi)", "Date", order++, Format: "dd.MM.yyyy", Width: 120));
        columns.Add(new("RelatedEntryId", "ID wiersza powiązanego", "Integer", order++, Width: 100));
        columns.Add(new("Id", "ID wiersza", "Integer", order++, Width: 80));
        columns.Add(new("DocumentId", "ID dokumentu", "Integer", order++, Width: 90));
        columns.Add(new("ManualChangedAt", "Zmieniony ręcznie (data)", "DateTime", order++, Format: "dd.MM.yyyy HH:mm", Width: 140));
        columns.Add(new("CreatedAt", "Utworzono", "DateTime", order++, Format: "dd.MM.yyyy HH:mm", Width: 140));
        columns.Add(new("UpdatedAt", "Zmieniono", "DateTime", order, Format: "dd.MM.yyyy HH:mm", Width: 140));
        return new(id, "ViewDocuments", [.. columns]);
    }
}

// §7.11: ulga na złe długi — propozycja jednego wiersza. Kind: BadDebt (wierzyciel, zmniejszenie), BadDebtPaid (zapłata
// po uldze), DebtorCorr (dłużnik, korekta odliczenia), DebtorPaid (zapłata po korekcie). Amount — brutto niezapłacone albo
// zapłacone w walucie dokumentu (puste: całe brutto, a przy zapłacie — pozostała część). RelatedEntryId — wiersz
// zmniejszenia, którego dotyczy zapłata (puste: jedyny taki wiersz dokumentu).
public sealed record VatBadDebtRequest(string Kind, int? Period = null, DateOnly? PaymentDueDate = null, DateOnly? PaidDate = null,
    decimal? Amount = null, int? RelatedEntryId = null);
