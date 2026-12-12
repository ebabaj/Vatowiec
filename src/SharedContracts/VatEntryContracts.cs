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
    string[]? Blocking = null, bool HasBuyerRate = false, bool HasMargin = false);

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

// Zapis wierszy dokumentu: klucz operacji (ponowienie nie tworzy drugiego wpisu) i wersja dokumentu z chwili propozycji.
public sealed record VatEntrySaveRequest(Guid OperationId, string DocumentRowVersion, VatEntryDraft[] Entries);

// Zmiana wiersza (miesiąc, rejestr, data, kwoty, oznaczenia). Bases null — objęta część bez zmian.
public sealed record VatEntryUpdateRequest(string RowVersion, int Period, int VatRegisterId, DateOnly? SaleDate, VatRegisterAmountItem[] Amounts,
    string[] Markers, bool ExportToJpk = true, string? ExclusionReason = null, string? Notes = null, VatEntryBaseItem[]? Bases = null);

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
    string? Notes, string RowVersion, VatRegisterAmountItem[] Amounts, string[] Markers, decimal TaxTotal);

// Sumy całego wyniku filtrowania (nie wczytanej porcji). Wiersze FP są liczone w Rows, ale nie w kwotach (§7.10).
public sealed record VatEntryTotals(int Rows, int JpkRows, VatRegisterAmountItem[] Amounts, decimal TaxTotal);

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
    public const string JpkLp = "JpkLp", TaxTotal = "TaxTotal", Markers = "Markers";

    public static string TableId(string register) => register == VatRegisterSides.Purchase ? PurchaseTableId : SaleTableId;
    public static IReadOnlyList<string> Fields(bool sale) => sale ? JpkV7Fields.SaleAmounts : JpkV7Fields.PurchaseAmounts;

    // Krótki opis pola przy kodzie; pozostałe pola — sam kod (pełne opisy w XSD JPK_V7(3)).
    public static string Label(string field) => field switch
    {
        "K_10" => "K_10 zwolnione",
        "K_11" => "K_11 poza krajem",
        "K_12" => "K_12 w tym art. 100",
        "K_13" => "K_13 netto 0%",
        "K_14" => "K_14 w tym art. 129",
        "K_15" => "K_15 netto 5%",
        "K_16" => "K_16 VAT 5%",
        "K_17" => "K_17 netto 8%",
        "K_18" => "K_18 VAT 8%",
        "K_19" => "K_19 netto 23%",
        "K_20" => "K_20 VAT 23%",
        "K_21" => "K_21 WDT",
        "K_22" => "K_22 eksport",
        "K_23" => "K_23 netto WNT",
        "K_24" => "K_24 VAT WNT",
        "K_25" => "K_25 netto import art. 33a",
        "K_26" => "K_26 VAT import art. 33a",
        "K_27" => "K_27 netto import usług",
        "K_28" => "K_28 VAT import usług",
        "K_29" => "K_29 netto import usług art. 28b",
        "K_30" => "K_30 VAT import usług art. 28b",
        "K_31" => "K_31 netto nabywca podatnikiem",
        "K_32" => "K_32 VAT nabywca podatnikiem",
        "K_40" => "K_40 netto środki trwałe",
        "K_41" => "K_41 VAT środki trwałe",
        "K_42" => "K_42 netto pozostałe",
        "K_43" => "K_43 VAT pozostałe",
        "K_44" => "K_44 korekta VAT środki trwałe",
        "K_45" => "K_45 korekta VAT pozostałe",
        "K_46" => "K_46 korekta art. 89b ust. 1",
        "K_47" => "K_47 korekta art. 89b ust. 4",
        JpkV7Fields.SaleMargin => "Marża — brutto",
        JpkV7Fields.PurchaseMargin => "Zakup do marży — brutto",
        _ => field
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
            new("KindSymbol", "Rodzaj", "Text", 3, true, Width: 75),
            new("DocumentNumber", "Numer dokumentu", "Text", 4, true, Width: 180),
            sale ? new("SaleDate", "Data sprzedaży", "Date", 5, true, Format: "dd.MM.yyyy", Width: 115)
                 : new("ReceivedDate", "Data wpływu", "Date", 5, true, Format: "dd.MM.yyyy", Width: 115),
            new("IssueDate", "Data wystawienia", "Date", 6, true, Format: "dd.MM.yyyy", Width: 115),
            new("CounterpartyName", "Kontrahent", "Text", 7, true, Width: 240),
            new("CounterpartyTaxId", "NIP kontrahenta", "Text", 8, true, Width: 120)
        };
        var order = 9;
        foreach (var field in Fields(sale))
            columns.Add(new(field, Label(field), "Decimal", order++, (sale ? SaleDefault : PurchaseDefault).Contains(field), Format: "N2", Width: 115));
        columns.Add(new(TaxTotal, sale ? "VAT należny" : "VAT naliczony", "Decimal", order++, true, Format: "N2", Width: 120));
        columns.Add(new(Markers, "Oznaczenia", "Text", order++, true, Searchable: false, Width: 160));
        columns.Add(new("EventKind", "Zdarzenie", "Text", order++, true, Width: 120));
        columns.Add(new("ExportToJpk", "W pliku JPK", "Boolean", order++, true, Format: "YesNo", Width: 90));
        columns.Add(new("ManualChanged", "Zmieniony ręcznie", "Boolean", order++, Format: "YesNo", Width: 110));
        columns.Add(new("ImportLineNumber", "Lp. z importu", "Integer", order++, Width: 90));
        columns.Add(new("Notes", "Uwagi", "Text", order, Width: 200));
        return new(id, "ViewDocuments", [.. columns]);
    }
}

// §7.11: ulga na złe długi — propozycja jednego wiersza. Kind: BadDebt (wierzyciel, zmniejszenie), BadDebtPaid (zapłata
// po uldze), DebtorCorr (dłużnik, korekta odliczenia), DebtorPaid (zapłata po korekcie). Amount — brutto niezapłacone albo
// zapłacone w walucie dokumentu (puste: całe brutto, a przy zapłacie — pozostała część). RelatedEntryId — wiersz
// zmniejszenia, którego dotyczy zapłata (puste: jedyny taki wiersz dokumentu).
public sealed record VatBadDebtRequest(string Kind, int? Period = null, DateOnly? PaymentDueDate = null, DateOnly? PaidDate = null,
    decimal? Amount = null, int? RelatedEntryId = null);
