using System.Text.Json.Serialization;

namespace Vatowiec.SharedContracts;

// ADR-049: kontrakty API dokumentów. Dokument zapisujemy w całości (nagłówek i tabele
// zależne) z wersją nagłówka. Opis i kurs wskazują pozycję lub wiersz płatności przez
// indeks w tablicy tego samego żądania (LineIndex, PaymentIndex), bo nowe wiersze nie mają
// jeszcze Id. Wymagane są tylko: rodzaj dokumentu oraz pole mówiące, czym jest wiersz.

public sealed record DocumentHeaderData(
    int DocumentKindId,
    string? KsefNumber = null,
    string? CurrencyCode = null,
    int? AuthorContractorId = null,
    DateOnly? IssueDate = null,
    string? IssuePlace = null,
    string? Number = null,
    DateOnly? SaleDate = null,
    DateOnly? PeriodFrom = null,
    DateOnly? PeriodTo = null,
    decimal? TotalAmount = null,
    DateTimeOffset? KsefAssignedAt = null,
    DateOnly? ReceivedDate = null,
    string? Notes = null,
    string? Description = null,
    string? InternalNumber = null,
    // ADR-055 §10: opis tego, co w dokumencie wymaga uwagi; użytkownik usuwa go po poprawieniu dokumentu.
    string? Attention = null);

public sealed record DocumentLineData(
    int? LineNumber = null, int? ProductId = null, string? Name = null, string? Unit = null, decimal? Quantity = null,
    decimal? UnitPriceNet = null, decimal? UnitPriceGross = null, int? VatCategoryId = null, int? VatRateId = null,
    int? AccountingCategoryId = null, decimal? NetAmount = null, decimal? VatAmount = null, decimal? GrossAmount = null,
    string? LineUid = null, DateOnly? LineSaleDate = null, string? ProductIndex = null, string? Gtin = null, string? Pkwiu = null,
    string? Cn = null, string? Pkob = null, decimal? Discount = null, decimal? OssVatRate = null, bool Annex15 = false,
    decimal? ExciseAmount = null, int? GtuCodeId = null, int? ProcedureCodeId = null, bool IsBeforeCorrection = false)
{
    // ADR-089 §12: pozycja zapisana w bazie, z której powstał ten wiersz (0 — nowa pozycja, null — nie wiadomo). Tylko na serwerze: przy zapisie, który
    // zakłada pozycje od nowa, wskazuje, dokąd przenieść pola własne. Nie jest treścią dokumentu, więc nie ma jej w JSON-ie ani w historii.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? SourceId { get; init; }
}

public sealed record DocumentVatSummaryData(int VatCategoryId, int? VatRateId = null, decimal? NetAmount = null,
    decimal? VatAmount = null, decimal? VatAmountPLN = null);

public sealed record DocumentPartyData(int PartyRoleId, int ContractorId, decimal? Share = null);

public sealed record DocumentRelationData(int RelationKindId, int? RelatedDocumentId = null, string? RelatedNumber = null,
    DateOnly? RelatedIssueDate = null, string? RelatedKsefNumber = null, string? CorrectionReason = null, byte? CorrectionEffect = null,
    string? CorrectedPeriod = null, string? CorrectedNumberFixed = null, decimal? TotalAmountBeforeCorrection = null);

public sealed record DocumentDescriptionData(int DescriptionKindId, int? LineIndex = null, string? Key = null, string? Value = null,
    DateOnly? ReferenceDate = null);

public sealed record DocumentBankAccountData(int ContractorBankAccountId, bool IsFactorAccount = false);

// Aktualne dane rachunku z kartoteki kontrahenta (tylko do odczytu) — do pokazania numeru w formularzu dokumentu.
public sealed record DocumentBankAccountView(int ContractorBankAccountId, int ContractorId, string? ContractorName, string AccountNumber,
    string? BankName, string? Name, string? CurrencyCode);

public sealed record DocumentPaymentData(string PaymentKind, DateOnly? Date = null, decimal? Amount = null, string? PaymentMethodCode = null,
    int? TermCount = null, string? TermUnit = null, string? TermEvent = null);

public sealed record DocumentSettlementData(string SettlementKind, decimal? Amount = null, string? Reason = null);

public sealed record DocumentExchangeRateData(int ExchangeRateKindId, decimal? Rate = null, int? LineIndex = null, int? PaymentIndex = null,
    DateOnly? RateDate = null, string? RateTable = null)
{
    // ADR-095: kurs wpisany przez program; bez pola w starszych zapisach historii, żeby „Cofnij” nadal je rozpoznawało.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAutomatic { get; init; }
}

public sealed record DocumentData(
    DocumentHeaderData Header,
    DocumentLineData[]? Lines = null,
    DocumentVatSummaryData[]? VatSummaries = null,
    DocumentPartyData[]? Parties = null,
    DocumentRelationData[]? Relations = null,
    DocumentDescriptionData[]? Descriptions = null,
    DocumentBankAccountData[]? BankAccounts = null,
    DocumentPaymentData[]? Payments = null,
    DocumentSettlementData[]? Settlements = null,
    DocumentExchangeRateData[]? ExchangeRates = null);

// Agreement — ADR-092 §4.3–4.4: zgoda na pytania z odpowiedzi 409 confirmation_required (DocumentConfirmation.Token).
// Entry — ADR-092 §11.18, tylko nowy dokument: od razu ujmij w ewidencji VAT i w księdze (razem z zapisem, w jednej transakcji).
public sealed record DocumentWriteRequest(DocumentData Data, string? RowVersion = null, Guid? OperationId = null, string? Agreement = null, DocumentEntryChoice? Entry = null)
{
    // ADR-092 §11.22: nowy dokument sprzedaży dostaje numer, daty i miejsce z reguł DocumentDefaults (tylko puste pola), a niedokończona sprzedaż
    // uzupełniona w formularzu — zwykły rejestr VAT i wpis do księgi.
    public bool Defaults { get; init; }
    public string[]? Renumber { get; init; }
    // ADR-089 §12: dla każdej pozycji z Data.Lines — Id pozycji, z której powstała (LineIds z odczytu), null — nowa pozycja.
    public int?[]? LineSources { get; init; }
}

// VatRegisterId — rejestr VAT wybrany przez użytkownika; null — poza ewidencją VAT. Do księgi dokument trafia, gdy pozycje mają kategorię księgową.
public sealed record DocumentEntryChoice(int? VatRegisterId = null);

// ADR-050: dane strony (i autora) na dzień wystawienia dokumentu, z historii kartoteki — tylko do odczytu.
public sealed record DocumentPartyView(int ContractorId, string? Name, string? Address, string? CorrespondenceAddress)
{
    // ADR-061: okienka „Sprzedawca” / „Nabywca” na dokumencie — kod (pusty = poza kartoteką) i numery podmiotu.
    public string? Code { get; init; }
    public string? CountryCode { get; init; }
    public string? TaxId { get; init; }
    public string? VatEuId { get; init; }

    public override string ToString() => $"{Name ?? $"Kontrahent nr {ContractorId}"}" + (Address is { Length: > 0 } a ? $" · {a}" : "") +
        (CorrespondenceAddress is { Length: > 0 } k ? $" · do korespondencji: {k}" : "");
}

// ADR-061: dane stron dla niezapisanego jeszcze wyboru w formularzu dokumentu (te same reguły co PartyViews). DocumentId — dokument już zapisany (ADR-112).
public sealed record DocumentPartyViewsRequest(int[] ContractorIds, DateOnly? IssueDate = null, int? DocumentId = null);

// ADR-065: wizualizacja PDF dokumentu. Dokument pobrany z KSeF (powiązany ze skrzynką) — oryginał XML z KSeF;
// pozostałe — plik FA(3) zbudowany wyłącznie z tabel dokumentów, gdy ma dane wymagane przez wzór.
public static class DocumentPdfSources
{
    public const string Header = "X-Vatowiec-Pdf-Source";
    public const string Ksef = "ksef";
    public const string Document = "document";
}

// ADR-065: znak wodny PDF zbudowanego z tabel dokumentu, czyli bez oryginału z KSeF (decyzja właściciela 2026-12-07):
// dokument bez numeru KSeF — wersja robocza; z numerem KSeF (faktura już w KSeF, np. z FakturaXL) — kopia.
public static class DocumentPdfWatermarks
{
    public const string Draft = "WERSJA ROBOCZA";
    public const string NotOriginal = "KOPIA — NIE ORYGINAŁ Z KSeF";
    public static string For(string? ksefNumber) => string.IsNullOrWhiteSpace(ksefNumber) ? Draft : NotOriginal;
}

public sealed record DocumentPdfCheck(int DocumentId, bool Available, string? Source, string? KsefNumber, string[] Problems);

public sealed record DocumentPdfFile(byte[] Content, string Source);

public sealed record DocumentResponse(int Id, Guid CompanyId, DocumentData Data, string? NumberNormalized,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, string RowVersion)
{
    public DocumentPartyView[] PartyViews { get; init; } = [];
    // ADR-092 §11.24: wolne numery serii — tylko w odpowiedzi na dodanie dokumentu.
    public DocumentFreeNumber[]? FreeNumbers { get; init; }
    // Stabilizacja 2, A14 (decyzja właściciela 2026-12-12): rachunki dokumentu z aktualnymi danymi z kartoteki — dokument trzyma
    // tylko odnośnik, więc zmiana numeru rachunku w kartotece (np. pismo kontrahenta o nowym rachunku) widać też na starych dokumentach.
    public DocumentBankAccountView[] BankAccountViews { get; init; } = [];
    // ADR-079 §13: identyfikatory pozycji w bazie (w kolejności Data.Lines) — pasek stanu pokazuje Id zaznaczonej pozycji.
    public int[] LineIds { get; init; } = [];
    // ADR-089 §12: wartości pól własnych dokumentu i jego pozycji (RecordId — identyfikator z LineIds).
    public OwnValue[] OwnValues { get; init; } = [];
    public OwnRecordValue[] LineOwnValues { get; init; } = [];
    // ADR-049 §7.4: faktury zaliczkowe rozliczane tym dokumentem.
    public DocumentAdvanceView[] Advances { get; init; } = [];
    // ADR-092 §4.7 B: symbole i nazwy towarów z kartoteki, z którymi powiązane są pozycje.
    public DocumentProductView[] Products { get; init; } = [];
    // ADR-092: skutki zapisu w ewidencji VAT i w księdze („Przeliczono ewidencję VAT za 12.2026.”) — tylko w odpowiedzi na zapis.
    public string[]? Messages { get; init; }
}

// Źródło danych zaliczki: dokument w bazie firmy, faktura o tym numerze KSeF w skrzynce albo tylko identyfikator z faktury końcowej.
public static class DocumentAdvanceSources
{
    public const string Document = "Document", Ksef = "Ksef", Missing = "Missing";
}

public sealed record DocumentAdvanceView(string Source, string? Number, DateOnly? IssueDate, string? KsefNumber, decimal? GrossAmount, string? CurrencyCode, int? DocumentId);

public sealed record DocumentProductView(int Id, string? Code, string Name)
{
    public string Label => ProductDefaults.Text(Code, Name);
}

public sealed record DocumentSearchRequest(string? Text = null, int? DocumentKindId = null, string? Direction = null,
    DateOnly? IssueDateFrom = null, DateOnly? IssueDateTo = null, int Offset = 0, int Limit = 50,
    TablePeriod? Period = null, TableSort[]? Sort = null, TableFilter[]? Filters = null,
    // ADR-092 §4.5: tylko dokumenty „do uzupełnienia”.
    bool OnlyIncomplete = false,
    // ADR-092 §11.21: dokumenty, w których kontrahent jest stroną (dowolna rola) albo wystawcą.
    int? ContractorId = null,
    // ADR-092 §11.32: dokumenty, których co najmniej jedna pozycja jest powiązana z tym towarem z kartoteki.
    int? ProductId = null)
{
    public override string ToString() => "DocumentSearchRequest (filtry chronione)";
}

// ADR-057 krok 5: lista wartości kolumny dokumentów (autofiltr) przy pozostałych filtrach.
public sealed record DocumentColumnValuesRequest(DocumentSearchRequest Table, string Column, string? Search = null)
{
    public override string ToString() => $"DocumentColumnValuesRequest {Column} (filtry chronione)";
}

public sealed record DocumentListItem(int Id, int DocumentKindId, string KindSymbol, string Direction, string? Number,
    string? InternalNumber, DateOnly? IssueDate, DateOnly? ReceivedDate, string? CurrencyCode, decimal? TotalAmount,
    string? KsefNumber, string? Description, int? CounterpartyId, string? CounterpartyName, string RowVersion, DateOnly? SaleDate = null)
{
    // ADR-079 §9: dodatkowe kolumny tabeli dokumentów (TableCatalog.Documents) — tylko do odczytu na liście,
    // poza „Uwagami” i „Miejscem wystawienia” (DocumentCellWriter). Starsze API ich nie podaje (puste).
    public string? KindName { get; init; }
    public string? DirectionName { get; init; }
    public string? IssuePlace { get; init; }
    public DateOnly? PeriodFrom { get; init; }
    public DateOnly? PeriodTo { get; init; }
    public DateTimeOffset? KsefAssignedAt { get; init; }
    public string? Notes { get; init; }
    public decimal? NetTotal { get; init; }
    public decimal? VatTotal { get; init; }
    public decimal? VatTotalPln { get; init; }
    // ADR-095: kursy dokumentu w walucie i wartość brutto przeliczona na złote.
    public decimal? RateVat { get; init; }
    public decimal? RateIncome { get; init; }
    public decimal? GrossPln { get; init; }
    // ADR-099 §4: stan ostatniej wysyłki do KSeF (KsefText.Submission); puste — faktury nie wysyłano z VATowca.
    public string? KsefSubmission { get; init; }
    public bool? InVatRegister { get; init; }
    public bool? InLedger { get; init; }
    public string? CounterpartyCode { get; init; }
    public string? CounterpartyTaxId { get; init; }
    public string? CounterpartyCountry { get; init; }
    public string? CounterpartyStreet { get; init; }
    public string? CounterpartyBuildingNo { get; init; }
    public string? CounterpartyApartmentNo { get; init; }
    public string? CounterpartyPostalCode { get; init; }
    public string? CounterpartyCity { get; init; }
    public int? LineCount { get; init; }
    // ADR-092 §11.22: nazwa jedynej (albo pierwszej) pozycji — kolumna „Towar lub usługa”.
    [JsonIgnore] public string? ItemName => FirstLineName;
    public string? FirstLineName { get; init; }
    public decimal? FirstLineQuantity { get; init; }
    public string? FirstLineUnit { get; init; }
    public decimal? FirstLineUnitPriceNet { get; init; }
    public decimal? FirstLineUnitPriceGross { get; init; }
    public decimal? FirstLineNetAmount { get; init; }
    public string? FirstLineVatRate { get; init; }
    public DateTimeOffset? CreatedAtUtc { get; init; }
    public DateTimeOffset? UpdatedAtUtc { get; init; }
    public string? Attention { get; init; }
    // ADR-092 §4.1: pola edytowane na liście. …Ids i VatPeriods — postać kanoniczna (DocumentFields): wartość widziana przez użytkownika.
    public string? VatRate { get; init; }
    public string? VatRateIds { get; init; }
    public string? VatCategory { get; init; }
    public string? VatCategoryIds { get; init; }
    public string? VatRegister { get; init; }
    public string? VatRegisterIds { get; init; }
    public int? VatPeriod { get; init; }
    public string? VatPeriods { get; init; }

    // Data, według której dokument należy do miesiąca listy — ta sama reguła co DocumentTableQuery.PeriodDate (zmieniaj obie razem).
    public DateOnly? PeriodDate(string dateKind) => dateKind switch
    {
        TablePeriods.Operation => SaleDate ?? IssueDate,
        TablePeriods.Received when Direction == "Purchase" => KsefNumber is { Length: > 0 } && KsefAssignedAt is { } assigned ? PolishTime.Date(assigned) : ReceivedDate ?? IssueDate,
        _ => IssueDate
    };

    // ADR-092 §11.26: miesiące ewidencji VAT inne niż miesiąc dokumentu na liście. Puste — miesiąc ten sam albo nie ma czego porównać.
    public int[] OtherVatPeriods(string dateKind) => PeriodDate(dateKind) is not { } date ? [] :
        [.. (VatPeriods ?? "").Split(',').Select(x => int.TryParse(x, out var month) && TablePeriods.ValidMonth(month) ? month : 0).Where(x => x > 0 && x != TablePeriods.Of(date))];
    public string? AccountingCategory { get; init; }
    public string? AccountingCategoryIds { get; init; }
    public string? PaymentMethodName { get; init; }
    public string? PaymentMethodCode { get; init; }
    public DateOnly? PaymentDueDate { get; init; }
    // Ostatnia data zapłaty z płatności dokumentu (PAID).
    public DateOnly? PaidDate { get; init; }
    // ADR-089 §12: wartości pól własnych dokumentu.
    public OwnValue[]? OwnValues { get; init; }
    // Dlaczego rejestru i miesiąca VAT nie zmienia się w tabeli; null — można.
    public string? VatLock { get; init; }
    public string[] Gaps { get; init; } = [];
}

// ADR-092 §4.5: braki, przez które dokument jest „do uzupełnienia”.
public static class DocumentGaps
{
    public const string VatCategory = "VatCategory", VatRegister = "VatRegister", AccountingCategory = "AccountingCategory", Attention = "Attention",
        VatDiffers = "VatDiffers";
}

public sealed record DocumentKindItem(int Id, string Symbol, string? Name, string Direction, string? InvoiceKind,
    int? CorrectionKindId, int? NumberingSeriesId, bool IsActive);

public sealed record DocumentLookupItem(int Id, string Code, string? Name, bool IsActive);

public sealed record DocumentVatRateItem(int Id, string Code, decimal? Rate, string? Name, bool IsActive);

public sealed record DocumentPaymentMethodItem(string Code, string Name, byte? FaPaymentForm, bool IsActive);

public sealed record DocumentLookups(
    DocumentKindItem[] Kinds,
    DocumentLookupItem[] PartyRoles,
    DocumentLookupItem[] RelationKinds,
    DocumentLookupItem[] DescriptionKinds,
    DocumentLookupItem[] ExchangeRateKinds,
    DocumentVatRateItem[] VatRates,
    DocumentLookupItem[] VatCategories,
    DocumentLookupItem[] GtuCodes,
    DocumentLookupItem[] ProcedureCodes,
    DocumentLookupItem[] AccountingCategories,
    DocumentLookupItem[] NumberingSeries,
    DocumentPaymentMethodItem[] PaymentMethods,
    string[] Currencies)
{
    // ADR-099 §4: czy firma ma włączoną wysyłkę faktur do KSeF.
    public bool KsefSending { get; init; }
}

public static class DocumentValidation
{
    public static readonly string[] PaymentKinds = ["DUE", "METHOD", "PAID", "ADVANCE"];
    public static readonly string[] SettlementKinds = ["CHARGE", "DEDUCTION", "CHARGE_SUM", "DEDUCTION_SUM", "TO_PAY", "TO_SETTLE"];
    public static readonly string[] Directions = ["Sale", "Purchase", "Internal"];

    // Kontrola zgodna z typami kolumn SQL (ADR-049). Bez kontroli zgodności kwot ani
    // wykluczania się pól — dokument zapisujemy tak, jak go wystawiono.
    public const int AttentionLength = 2000;

    public static Dictionary<string, string[]> Validate(DocumentData? data)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string key, string message) => errors[key] = errors.TryGetValue(key, out var old) ? [.. old, message] : [message];
        void Text(string key, string? value, int max) { if (value is not null && value.Length > max) Add(key, $"Najwyżej {max} znaków."); }
        void Amount(string key, decimal? value, int precision, int scale)
        {
            if (value is not { } v) return;
            if (decimal.Round(v, scale) != v || Math.Abs(decimal.Truncate(v)) >= Pow10(precision - scale))
                Add(key, $"Liczba może mieć najwyżej {precision - scale} cyfr przed przecinkiem i {scale} po przecinku.");
        }
        if (data?.Header is not { } h) { Add("Header", "Brak nagłówka dokumentu."); return errors; }
        if (h.DocumentKindId <= 0) Add("Header.DocumentKindId", "Wybierz rodzaj dokumentu.");
        Text("Header.KsefNumber", h.KsefNumber, 36);
        if (h.CurrencyCode is not null && (h.CurrencyCode.Length != 3 || h.CurrencyCode.Any(c => c is < 'A' or > 'Z'))) Add("Header.CurrencyCode", "Kod waluty: trzy wielkie litery.");
        if (h.AuthorContractorId is < 0) Add("Header.AuthorContractorId", "Nieprawidłowy kontrahent.");
        Text("Header.IssuePlace", h.IssuePlace, 256); Text("Header.Number", h.Number, 256); Text("Header.Notes", h.Notes, 2000);
        Text("Header.Description", h.Description, 256); Text("Header.InternalNumber", h.InternalNumber, 100);
        Text("Header.Attention", h.Attention, AttentionLength);
        Amount("Header.TotalAmount", h.TotalAmount, 18, 2);
        Rows("Lines", data.Lines, 10000, (k, x) =>
        {
            Text(k + ".Name", x.Name, 512); Text(k + ".Unit", x.Unit, 256); Text(k + ".LineUid", x.LineUid, 50);
            Text(k + ".ProductIndex", x.ProductIndex, 50); Text(k + ".Gtin", x.Gtin, 20); Text(k + ".Pkwiu", x.Pkwiu, 50);
            Text(k + ".Cn", x.Cn, 50); Text(k + ".Pkob", x.Pkob, 50);
            Amount(k + ".Quantity", x.Quantity, 22, 6); Amount(k + ".UnitPriceNet", x.UnitPriceNet, 22, 8);
            Amount(k + ".UnitPriceGross", x.UnitPriceGross, 22, 8); Amount(k + ".NetAmount", x.NetAmount, 18, 2);
            Amount(k + ".VatAmount", x.VatAmount, 18, 2); Amount(k + ".GrossAmount", x.GrossAmount, 18, 2);
            Amount(k + ".Discount", x.Discount, 22, 8); Amount(k + ".OssVatRate", x.OssVatRate, 9, 6); Amount(k + ".ExciseAmount", x.ExciseAmount, 18, 2);
        });
        Rows("VatSummaries", data.VatSummaries, 1000, (k, x) =>
        {
            if (x.VatCategoryId <= 0) Add(k + ".VatCategoryId", "Wybierz kategorię VAT.");
            Amount(k + ".NetAmount", x.NetAmount, 18, 2); Amount(k + ".VatAmount", x.VatAmount, 18, 2); Amount(k + ".VatAmountPLN", x.VatAmountPLN, 18, 2);
        });
        Rows("Parties", data.Parties, 1000, (k, x) =>
        {
            if (x.PartyRoleId <= 0) Add(k + ".PartyRoleId", "Wybierz rolę.");
            if (x.ContractorId < 0) Add(k + ".ContractorId", "Wybierz kontrahenta.");
            Amount(k + ".Share", x.Share, 9, 6);
        });
        Rows("Relations", data.Relations, 50000, (k, x) =>
        {
            if (x.RelationKindId <= 0) Add(k + ".RelationKindId", "Wybierz rodzaj powiązania.");
            Text(k + ".RelatedNumber", x.RelatedNumber, 256); Text(k + ".RelatedKsefNumber", x.RelatedKsefNumber, 36);
            Text(k + ".CorrectionReason", x.CorrectionReason, 256); Text(k + ".CorrectedPeriod", x.CorrectedPeriod, 256);
            Text(k + ".CorrectedNumberFixed", x.CorrectedNumberFixed, 256); Amount(k + ".TotalAmountBeforeCorrection", x.TotalAmountBeforeCorrection, 18, 2);
        });
        var lines = data.Lines?.Length ?? 0; var payments = data.Payments?.Length ?? 0;
        Rows("Descriptions", data.Descriptions, 10000, (k, x) =>
        {
            if (x.DescriptionKindId <= 0) Add(k + ".DescriptionKindId", "Wybierz rodzaj opisu.");
            if (x.LineIndex is { } i && (i < 0 || i >= lines)) Add(k + ".LineIndex", "Wskazana pozycja nie istnieje w dokumencie.");
            Text(k + ".Key", x.Key, 256); Text(k + ".Value", x.Value, 3500);
        });
        Rows("BankAccounts", data.BankAccounts, 120, (k, x) => { if (x.ContractorBankAccountId <= 0) Add(k + ".ContractorBankAccountId", "Wybierz rachunek."); });
        Rows("Payments", data.Payments, 1000, (k, x) =>
        {
            if (!PaymentKinds.Contains(x.PaymentKind)) Add(k + ".PaymentKind", "Rodzaj: DUE, METHOD, PAID albo ADVANCE.");
            Amount(k + ".Amount", x.Amount, 18, 2); Text(k + ".PaymentMethodCode", x.PaymentMethodCode, 32);
            Text(k + ".TermUnit", x.TermUnit, 50); Text(k + ".TermEvent", x.TermEvent, 256);
        });
        Rows("Settlements", data.Settlements, 1000, (k, x) =>
        {
            if (!SettlementKinds.Contains(x.SettlementKind)) Add(k + ".SettlementKind", "Nieznany rodzaj rozliczenia.");
            Amount(k + ".Amount", x.Amount, 18, 2); Text(k + ".Reason", x.Reason, 256);
        });
        Rows("ExchangeRates", data.ExchangeRates, 20000, (k, x) =>
        {
            if (x.ExchangeRateKindId <= 0) Add(k + ".ExchangeRateKindId", "Wybierz rodzaj kursu.");
            if (x.LineIndex is { } i && (i < 0 || i >= lines)) Add(k + ".LineIndex", "Wskazana pozycja nie istnieje w dokumencie.");
            if (x.PaymentIndex is { } p && (p < 0 || p >= payments)) Add(k + ".PaymentIndex", "Wskazany wiersz płatności nie istnieje w dokumencie.");
            Amount(k + ".Rate", x.Rate, 24, 8); Text(k + ".RateTable", x.RateTable, 32);
        });
        return errors;

        void Rows<T>(string name, T[]? rows, int max, Action<string, T> check)
        {
            if (rows is null) return;
            if (rows.Length > max) { Add(name, $"Najwyżej {max} wierszy."); return; }
            for (var i = 0; i < rows.Length; i++)
                if (rows[i] is null) Add($"{name}[{i}]", "Pusty wiersz.");
                else check($"{name}[{i}]", rows[i]);
        }
    }

    private static decimal Pow10(int digits)
    {
        var value = 1m;
        for (var i = 0; i < digits; i++) value *= 10;
        return value;
    }
}

// Edycja słowników dokumentów i kartoteki towarów jednym ogólnym API (ADR-049 zasada 2:
// słowniki edytuje użytkownik). Definicje kolumn opisują typ i wymagalność; klient buduje
// z nich tabelę edycji. Typy: text, int, decimal, bool, choice (Choices), ref (Reference
// = nazwa słownika wskazywanego).
public sealed record DocumentDictionaryColumn(string Name, string Label, string Type, bool Required = false, int? MaxLength = null,
    int? Precision = null, int? Scale = null, string[]? Choices = null, string? Reference = null);

public sealed record DocumentDictionaryDefinition(string Name, string Label, DocumentDictionaryColumn[] Columns);

// OwnValues — pola własne towaru albo grupy (ADR-089 §12), osobno od wartości słownika, bo zapisują się osobno.
public sealed record DocumentDictionaryRow(int Id, Dictionary<string, string?> Values, string RowVersion)
{
    public OwnValue[]? OwnValues { get; init; }
}

public sealed record DocumentDictionaryWriteRequest(Dictionary<string, string?> Values, string? RowVersion = null, Guid? OperationId = null);

// ADR-057 krok 6: słownik na wspólnej tabeli — sortowanie, autofiltr i porcje po stronie serwera.
public sealed record DocumentDictionarySearchRequest(string? Text = null, int Offset = 0, int Limit = 101, TableSort[]? Sort = null, TableFilter[]? Filters = null,
    // ADR-092 §11.25: bez wpisów wyłączonych; słownik bez pola „Aktywny” pokazuje wszystkie.
    bool OnlyActive = false)
{
    public override string ToString() => "DocumentDictionarySearchRequest (filtry chronione)";
}
public sealed record DocumentDictionaryColumnValuesRequest(DocumentDictionarySearchRequest Table, string Column, string? Search = null)
{
    public override string ToString() => $"DocumentDictionaryColumnValuesRequest {Column} (filtry chronione)";
}

public static class DocumentDictionaries
{
    private static DocumentDictionaryColumn Text(string name, string label, int max, bool required = false) => new(name, label, "text", required, max);
    private static DocumentDictionaryColumn Ref(string name, string label, string reference, bool required = false) => new(name, label, "ref", required, Reference: reference);
    private static DocumentDictionaryColumn Choice(string name, string label, bool required, params string[] choices) => new(name, label, "choice", required, Choices: choices);
    private static DocumentDictionaryColumn Bool(string name, string label) => new(name, label, "bool");
    private static readonly DocumentDictionaryColumn Active = Bool("IsActive", "Aktywny");

    public static readonly DocumentDictionaryDefinition[] All =
    [
        new("DocumentKinds", "Rodzaje dokumentów",
        [
            Text("Symbol", "Symbol", 16, true), Text("Name", "Nazwa", 100), Choice("Direction", "Kierunek", true, "Sale", "Purchase", "Internal"),
            Text("InvoiceKind", "Rodzaj faktury FA(3)", 16), Ref("CorrectionKindId", "Rodzaj korekty", "DocumentKinds"),
            Ref("DocumentNumberSeriesId", "Seria numeru dokumentu", "NumberingSeries"), Ref("NumberingSeriesId", "Seria numeru ewidencyjnego", "NumberingSeries"),
            Ref("DefaultSaleVatRegisterId", "Rejestr VAT sprzedaży", "VatRegisters"), Ref("DefaultPurchaseVatRegisterId", "Rejestr VAT zakupu", "VatRegisters"),
            Choice("JpkProofCode", "Oznaczenie dowodu JPK", false, "RO", "WEW", "VAT_RR"),
            Choice("JpkNoKsefMarker", "Bez numeru KSeF", false, "BFK", "DI"), Active
        ]),
        new("NumberingSeries", "Serie numeracji",
        [
            Text("Code", "Symbol", 16, true), Text("Name", "Nazwa", 100), Text("Pattern", "Wzór numeru", 100),
            Choice("ResetPeriod", "Zerowanie", false, "None", "Year", "Month"),
            Choice("DateSource", "Data numeracji", false, "IssueDate", "ReceivedDate", "SaleDate"), Bool("CheckContinuity", "Kontroluj ciągłość numerów"), Active
        ]),
        new("DocumentPartyRoles", "Role stron dokumentu",
        [
            Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 100), Text("FaElement", "Część FA(3)", 32),
            new("FaRoleCode", "Numer roli FA(3)", "int", Precision: 3), Active
        ]),
        new("DocumentRelationKinds", "Rodzaje powiązań", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 100), Active]),
        new("DocumentDescriptionKinds", "Rodzaje opisów", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 100), Text("FaField", "Pole FA(3)", 64), Active]),
        new("ExchangeRateKinds", "Rodzaje kursów", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 100), Active]),
        new("VatRates", "Stawki VAT", [Text("Code", "Kod", 16, true), new("Rate", "Stawka %", "decimal", Precision: 5, Scale: 2), Text("Name", "Nazwa", 100), Active]),
        new("VatCategories", "Kategorie VAT", [Text("Code", "Kod", 16, true), Text("Name", "Nazwa", 100), Bool("RequiresVatEu", "Wymaga VAT UE"), Active]),
        // ADR-069 §7.5: ten sam słownik mapuje pola FA(3) i pola K JPK_V7(3) (wersja wzoru „JPK_V7(3)”).
        new("VatFaMappings", "Mapa pól FA i JPK",
        [
            Ref("VatCategoryId", "Kategoria VAT", "VatCategories", true), Ref("VatRateId", "Stawka", "VatRates"),
            Text("SchemaVersion", "Wersja wzoru", 16), Text("NetField", "Pole netto", 32), Text("VatField", "Pole VAT", 32),
            Text("VatPlnField", "Pole VAT w zł", 32), Text("LineRateCode", "Kod P_12", 16), Text("AnnotationField", "Pole adnotacji / oznaczenie JPK", 32),
            Text("NetSubsetField", "Pole „w tym”", 32), Text("BuyerNetField", "Pole netto nabywcy", 32), Text("BuyerVatField", "Pole VAT nabywcy", 32),
            Bool("OutsideJpk", "Sprzedaż poza JPK_V7")
        ]),
        // ADR-069 §4: rejestry VAT (rodzaju nie zmienia się, gdy rejestr ma wiersze ewidencji).
        new("VatRegisters", "Rejestry VAT",
        [
            Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 256), Choice("Kind", "Rodzaj", true, "Sale", "Purchase"),
            new("DeductionPercent", "Odliczenie %", "decimal", Precision: 5, Scale: 2), Bool("FixedAssets", "Środki trwałe"),
            Bool("ApplyProportion", "Proporcja z art. 90"), Bool("ReduceNetAmount", "Netto pomniejszone"),
            Bool("MarginPurchases", "Zakupy do marży"), Active
        ]),
        new("GtuCodes", "Oznaczenia GTU", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 256), Active]),
        new("ProcedureCodes", "Oznaczenia procedur", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 256), Active]),
        // ADR-082 §2: pole księgi (KPiR), koszt B+R (także kolumna B+R) i stawka ryczałtu od przychodów ewidencjonowanych.
        new("AccountingCategories", "Kategorie księgowe",
        [
            Text("Code", "Kod", 16, true), Text("Name", "Opis", 100), Choice("KpirField", "Pole księgi (KPiR)", false, IncomeTaxRules.KpirFields),
            new("CostPercent", "Koszt podatkowy %", "decimal", Precision: 7, Scale: 4), Bool("ResearchCost", "Koszt B+R"), new("LumpSumRate", "Stawka ryczałtu %", "decimal", Precision: 5, Scale: 2),
            Text("Account", "Konto", 16), Active
        ]),
        new("ProductGroups", "Grupy towarów",
        [
            Text("Code", "Symbol", 16, true), Text("Name", "Nazwa", 100), Ref("ParentId", "Grupa nadrzędna", "ProductGroups"),
            Ref("VatRateId", "Stawka VAT", "VatRates"), Ref("VatCategoryId", "Kategoria VAT", "VatCategories"),
            Ref("SaleAccountingCategoryId", "Kategoria księgowa przy sprzedaży", "AccountingCategories"), Ref("PurchaseAccountingCategoryId", "Kategoria księgowa przy zakupie", "AccountingCategories"),
            Ref("GtuCodeId", "GTU", "GtuCodes"), Active
        ]),
        new("Products", "Towary i usługi",
        [
            Text("Code", "Symbol", 64), Text("Name", "Nazwa", 512, true), Ref("ProductGroupId", "Grupa", "ProductGroups"),
            Choice("ProductType", "Towar albo usługa", false, "Goods", "Service"), Text("Unit", "Jednostka", 256),
            Ref("VatRateId", "Stawka VAT", "VatRates"), Ref("VatCategoryId", "Kategoria VAT", "VatCategories"),
            Ref("SaleAccountingCategoryId", "Kategoria księgowa przy sprzedaży", "AccountingCategories"), Ref("PurchaseAccountingCategoryId", "Kategoria księgowa przy zakupie", "AccountingCategories"),
            Text("Gtin", "GTIN", 20),
            Text("Pkwiu", "PKWiU", 50), Text("Cn", "CN", 50), Text("Pkob", "PKOB", 50), Ref("GtuCodeId", "GTU", "GtuCodes"), Active
        ]),
    ];

    public static DocumentDictionaryDefinition? Find(string name) => All.FirstOrDefault(x => x.Name == name);

    // Kody wewnętrzne Vatowca (CHECK w bazie) z polską etykietą; tabela pokazuje, sortuje i filtruje etykiety.
    public static readonly IReadOnlyDictionary<string, string> ChoiceLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Sale"] = "Sprzedaż",
        ["Purchase"] = "Zakup",
        ["Internal"] = "Wewnętrzny",
        ["Goods"] = "Towar",
        ["Service"] = "Usługa",
        ["None"] = "Bez zerowania",
        ["Year"] = "Co rok",
        ["Month"] = "Co miesiąc",
        ["IssueDate"] = "Data wystawienia",
        ["ReceivedDate"] = "Data otrzymania",
        ["SaleDate"] = "Data dostawy / usługi",
        ["RO"] = "RO — raport z kas",
        ["WEW"] = "WEW — dowód wewnętrzny",
        ["VAT_RR"] = "VAT_RR — faktura VAT RR",
        ["BFK"] = "BFK — faktura poza KSeF",
        ["DI"] = "DI — inny dowód",
        [IncomeTaxRules.SalesRevenue] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.SalesRevenue),
        [IncomeTaxRules.OtherRevenue] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.OtherRevenue),
        [IncomeTaxRules.PurchaseGoods] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.PurchaseGoods),
        [IncomeTaxRules.IncidentalCosts] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.IncidentalCosts),
        [IncomeTaxRules.Salaries] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.Salaries),
        [IncomeTaxRules.OtherExpenses] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.OtherExpenses),
        [IncomeTaxRules.FreeColumn] = IncomeTaxRules.KpirFieldLabel(IncomeTaxRules.FreeColumn)
    };
    public static string? ChoiceLabel(string? code) => code is null ? null : ChoiceLabels.GetValueOrDefault(code, code);

    // Wpis wskazywany kolumną „ref” w tabeli: symbol/kod i nazwa — ta sama postać liczona w SQL (sortowanie, autofiltr).
    public static string? CodeColumn(DocumentDictionaryDefinition definition) =>
        definition.Columns.FirstOrDefault(c => c.Name is "Symbol" or "Code")?.Name;
    public static string? ReferenceLabel(string? code, string? name) =>
        string.IsNullOrEmpty(name) ? code : string.IsNullOrEmpty(code) ? name : code + " · " + name;

    // Kontrola wartości według definicji kolumn; brakująca kolumna = pusta wartość.
    public static Dictionary<string, string[]> Validate(DocumentDictionaryDefinition definition, IReadOnlyDictionary<string, string?>? values)
    {
        var errors = new Dictionary<string, string[]>();
        values ??= new Dictionary<string, string?>();
        foreach (var unknown in values.Keys.Where(k => definition.Columns.All(c => c.Name != k))) errors[unknown] = ["Nieznana kolumna słownika."];
        foreach (var column in definition.Columns)
        {
            values.TryGetValue(column.Name, out var raw);
            var value = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
            if (value is null) { if (column.Required) errors[column.Name] = ["Pole wymagane."]; continue; }
            var ok = column.Type switch
            {
                "text" => value.Length <= (column.MaxLength ?? int.MaxValue),
                "int" or "ref" => int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i) &&
                    i >= 0 && (column.Precision is not { } p || i < Math.Pow(10, p)),
                "decimal" => decimal.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var d) &&
                    decimal.Round(d, column.Scale ?? 0) == d && Math.Abs(decimal.Truncate(d)) < (decimal)Math.Pow(10, (column.Precision ?? 18) - (column.Scale ?? 0)),
                "bool" => value is "true" or "false",
                "choice" => column.Choices!.Contains(value),
                _ => false
            };
            if (!ok) errors[column.Name] = [column.Type switch
            {
                "text" => $"Najwyżej {column.MaxLength} znaków.",
                "bool" => "Wartość true albo false.",
                "choice" => "Dozwolone: " + string.Join(", ", column.Choices!) + ".",
                _ => "Nieprawidłowa liczba (separator dziesiętny: kropka)."
            }];
        }
        CrossCheck(definition.Name, values, errors);
        return errors;
    }

    // ADR-069: zależności między kolumnami jednego wpisu (bez odczytu bazy — te sprawdza API).
    private static void CrossCheck(string name, IReadOnlyDictionary<string, string?> values, Dictionary<string, string[]> errors)
    {
        string? V(string column) => values.TryGetValue(column, out var raw) && !string.IsNullOrWhiteSpace(raw) ? raw.Trim() : null;
        void Field(string column, IReadOnlySet<string> allowed, string what)
        {
            if (errors.ContainsKey(column) || V(column) is not { } value || allowed.Contains(value)) return;
            errors[column] = [$"{what}: dozwolone {string.Join(", ", allowed)}."];
        }
        if (name == "VatFaMappings" && V("SchemaVersion") == JpkV7Fields.SchemaVersion)
        {
            // §7.5: słownik pilnuje poprawności mapy JPK — tylko kody pól kwotowych danej strony z XSD JPK_V7M(3).
            Field("NetField", JpkV7Fields.SellerNet, "Pole netto sprzedawcy");
            Field("VatField", JpkV7Fields.SellerVat, "Pole VAT sprzedawcy");
            Field("NetSubsetField", JpkV7Fields.NetSubset, "Pole „w tym”");
            Field("BuyerNetField", JpkV7Fields.BuyerNet, "Pole netto nabywcy");
            Field("BuyerVatField", JpkV7Fields.BuyerVat, "Pole VAT nabywcy");
            Field("AnnotationField", JpkV7Fields.MapAnnotations, "Oznaczenie JPK");
            foreach (var column in new[] { "VatPlnField", "LineRateCode" })
                if (V(column) is not null && !errors.ContainsKey(column)) errors[column] = ["Pole dotyczy tylko mapy FA(3)."];
            if (V("NetSubsetField") is not null && V("NetField") is null && !errors.ContainsKey("NetSubsetField"))
                errors["NetSubsetField"] = ["Pole „w tym” wymaga pola netto sprzedawcy."];
        }
        else if (name == "VatFaMappings")
            foreach (var column in new[] { "NetSubsetField", "BuyerNetField", "BuyerVatField" })
                if (V(column) is not null && !errors.ContainsKey(column)) errors[column] = [$"Pole dotyczy tylko mapy wzoru {JpkV7Fields.SchemaVersion}."];
        if (name == "VatRegisters" && V("Kind") == VatRegisterSides.Sale)
            // §4: procent, środki trwałe, proporcja i zakupy do marży dotyczą tylko rejestru zakupu.
            foreach (var column in new[] { "DeductionPercent", "FixedAssets", "ApplyProportion", "MarginPurchases" })
                if (V(column) is { } value && value != "false" && !errors.ContainsKey(column)) errors[column] = ["Dotyczy tylko rejestru zakupu."];
        if (name == "DocumentKinds" && V("JpkProofCode") is { } proof && !errors.ContainsKey("JpkProofCode"))
        {
            var direction = V("Direction");
            if ((proof == "RO" && direction == "Purchase") || (proof == "VAT_RR" && direction == "Sale"))
                errors["JpkProofCode"] = [proof == "RO" ? "RO dotyczy tylko sprzedaży." : "VAT_RR dotyczy tylko zakupu."];
        }
        if (name == "AccountingCategories")
        {
            // ADR-082 §2: kolumna B+R uzupełnia kolumnę kosztu; zgodność stawki ryczałtu z regułami okresu (ADR-086) sprawdza „Do ewidencji”.
            if (V("ResearchCost") == "true" && !IncomeTaxRules.IsCostField(V("KpirField")) && !errors.ContainsKey("ResearchCost"))
                errors["ResearchCost"] = ["Koszt B+R wymaga pola kosztu księgi (zakup towarów, koszty uboczne, wynagrodzenia albo pozostałe wydatki)."];
            // ADR-082 §9: część wydatku będąca kosztem; wydatek w całości poza kosztami to kategoria bez pola księgi.
            if (V("CostPercent") is { } percent && !errors.ContainsKey("CostPercent"))
            {
                if (!decimal.TryParse(percent, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var p) || p is <= 0 or > 100)
                    errors["CostPercent"] = ["Procent od 0,0001 do 100. Puste — cały wydatek jest kosztem. Wydatek w całości poza kosztami: kategoria bez pola księgi."];
                else if (!IncomeTaxRules.IsCostField(V("KpirField"))) errors["CostPercent"] = ["Procent kosztu wymaga pola kosztu księgi (zakup towarów, koszty uboczne, wynagrodzenia albo pozostałe wydatki)."];
            }
            if (V("LumpSumRate") is { } rate && !errors.ContainsKey("LumpSumRate") &&
                (!decimal.TryParse(rate, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var r) || !RevenueRecordRules.IsRate(r)))
                errors["LumpSumRate"] = ["Stawka ryczałtu w procentach, np. 8.5."];
        }
    }
}

// ADR-069 §7.5, §7.10: kody pól i oznaczeń JPK_V7M(3)/JPK_V7K(3) (XSD crd.gov.pl/wzor/2025/12/19/14090 i …/14089,
// broszura MF 01.2026). Pola zakupu K_40–K_47 wynikają z rejestru, nie z mapy kategorii.
public static class JpkV7Fields
{
    public const string SchemaVersion = "JPK_V7(3)";
    // Pierwszy okres wzoru (3). Plik JPK powstaje według wzoru obowiązującego w miesiącu pliku (ADR-075 §13): (3) od lutego 2026,
    // a (2) od stycznia 2022 do stycznia 2026 — także korekty składane później. Starszych miesięcy program nie wytwarza.
    public const int FirstPeriod = 202602;
    public const int FirstFilePeriod = SecondVersionPeriod, LastSecondVersionPeriod = 202601;
    // Ewidencja (decyzja właściciela 2026-12-13: „ewidencje VAT prowadzi się od lat, zmieniają się tylko numery pól”):
    // pola K_10–K_47 i kwoty marży mają to samo znaczenie we wzorach JPK_V7(1) (od 10.2020, crd.gov.pl/wzor/2020/05/08/9393),
    // (2) (od 01.2022, …/2021/12/27/11148) i (3) (od 02.2026) — porównanie opisów pól w XSD MF. Kalkulator ewidencji liczy
    // więc kwoty od pierwszego okresu JPK_V7(1); wcześniej (JPK_VAT z deklaracją VAT-7) numeracja pól była inna.
    // Różnice wzorów: K_360 i P_360 dopiero w (3); oznaczenia IED i WSTO_EE dopiero w (2), a NrKSeF/OFF/BFK/DI w (3); termin zwrotu
    // P_57 (60 dni) tylko do wzoru (2); nazwa kontrahenta w (3) do 512 znaków, wcześniej do 256.
    public const int FirstEntryPeriod = 202010, SecondVersionPeriod = 202201;
    public const string DepositTax = "K_360", DeclaredDepositTax = "P_360", RefundIn60Days = "P_57";
    public static readonly IReadOnlySet<string> SinceSecondVersion = new HashSet<string>(StringComparer.Ordinal) { "IED", "WSTO_EE" };

    public static string SchemaFor(int period) => period >= FirstPeriod ? "JPK_V7(3)" : period >= SecondVersionPeriod ? "JPK_V7(2)"
        : period >= FirstEntryPeriod ? "JPK_V7(1)" : "JPK_VAT";

    // Pole ewidencji (K_) albo deklaracji (P_), którego nie ma we wzorze obowiązującym w danym miesiącu (null — pole istnieje).
    public static string? MissingField(string field, int period) =>
        field is DepositTax or DeclaredDepositTax && period < FirstPeriod ? $"Pola {field} (VAT od niezwróconej kaucji) nie ma we wzorze {SchemaFor(period)} — jest od lutego 2026."
        : field == RefundIn60Days && period >= FirstPeriod ? $"Terminu zwrotu 60 dni ({RefundIn60Days}) nie ma we wzorze {SchemaFor(period)} — był do stycznia 2026. Wybierz inny termin." : null;

    // Oznaczenia KSeF (numer, OFF, BFK, DI) wiersza są w pliku dopiero od wzoru (3).
    public static bool HasKsefMarkers(int period) => period >= FirstPeriod;
    public static int MaxNameLength(int period) => period >= FirstPeriod ? 512 : 256;

    // Oznaczenie wiersza, którego nie ma we wzorze obowiązującym w danym miesiącu (null — oznaczenie istnieje).
    public static string? MissingMarker(string marker, int period) =>
        SinceSecondVersion.Contains(marker) && period < SecondVersionPeriod ? $"Oznaczenia {marker} nie ma we wzorze {SchemaFor(period)} — jest od stycznia 2022."
        : KsefMarkers.Contains(marker) && period < FirstPeriod ? $"Oznaczenia {marker} nie ma we wzorze {SchemaFor(period)} — jest od lutego 2026." : null;

    public const string SaleMargin = "SprzedazVAT_Marza", PurchaseMargin = "ZakupVAT_Marza";

    public static readonly IReadOnlySet<string> SellerNet = new HashSet<string>(StringComparer.Ordinal)
        { "K_10", "K_11", "K_13", "K_14", "K_15", "K_17", "K_19", "K_21", "K_22", SaleMargin };
    public static readonly IReadOnlySet<string> SellerVat = new HashSet<string>(StringComparer.Ordinal) { "K_16", "K_18", "K_20" };
    public static readonly IReadOnlySet<string> NetSubset = new HashSet<string>(StringComparer.Ordinal) { "K_12" };
    public static readonly IReadOnlySet<string> BuyerNet = new HashSet<string>(StringComparer.Ordinal) { "K_23", "K_25", "K_27", "K_29", "K_31" };
    public static readonly IReadOnlySet<string> BuyerVat = new HashSet<string>(StringComparer.Ordinal) { "K_24", "K_26", "K_28", "K_30", "K_32" };
    public static readonly IReadOnlySet<string> MapAnnotations = new HashSet<string>(StringComparer.Ordinal)
        { "MR_T", "MR_UZ", "IMP", "WSTO_EE", "IED", "TT_D", "TT_WNT", "I_42", "I_63", "B_SPV", "B_SPV_DOSTAWA", "B_MPV_PROWIZJA" };

    // Wszystkie pola kwotowe wiersza ewidencji (do ręcznej poprawki kwot).
    public static readonly IReadOnlyList<string> SaleAmounts =
        ["K_10", "K_11", "K_12", "K_13", "K_14", "K_15", "K_16", "K_17", "K_18", "K_19", "K_20", "K_21", "K_22", "K_23", "K_24",
         "K_25", "K_26", "K_27", "K_28", "K_29", "K_30", "K_31", "K_32", "K_33", "K_34", "K_35", "K_36", "K_360", SaleMargin];
    public static readonly IReadOnlyList<string> PurchaseAmounts = ["K_40", "K_41", "K_42", "K_43", "K_44", "K_45", "K_46", "K_47", PurchaseMargin];

    // Podatek z wiersza do sum kontrolnych (opisy PodatekNalezny / PodatekNaliczony w XSD).
    public static readonly IReadOnlyList<string> SaleTaxPlus = ["K_16", "K_18", "K_20", "K_24", "K_26", "K_28", "K_30", "K_32", "K_33", "K_34"];
    public static readonly IReadOnlyList<string> SaleTaxMinus = ["K_35", "K_36", "K_360"];
    public static readonly IReadOnlyList<string> PurchaseTax = ["K_41", "K_43", "K_44", "K_45", "K_46", "K_47"];

    // Pola wiersza, które w XSD występują wyłącznie parami (sekwencja netto i VAT): obie albo żadna.
    public static readonly IReadOnlyList<(string Net, string Vat)> RowPairs =
        [("K_15", "K_16"), ("K_17", "K_18"), ("K_19", "K_20"), ("K_23", "K_24"), ("K_25", "K_26"), ("K_27", "K_28"), ("K_29", "K_30"),
         ("K_31", "K_32"), ("K_40", "K_41"), ("K_42", "K_43")];
    // Sprzedaż krajowa według stawek 5%, 8% i 23% (K_15–K_20): podstawa ulgi wierzyciela (art. 89a) oraz P_68/P_69.
    public static readonly IReadOnlyList<(string Net, string Vat)> DomesticRatePairs = [("K_15", "K_16"), ("K_17", "K_18"), ("K_19", "K_20")];
    // Nabycia z prawem do odliczenia: środki trwałe (K_40/K_41) i pozostałe (K_42/K_43); odliczony VAT — podstawa korekty dłużnika.
    public static readonly (string Net, string Vat) FixedAssetsPurchase = ("K_40", "K_41"), OtherPurchase = ("K_42", "K_43");
    public static readonly IReadOnlyList<string> DeductedTax = ["K_41", "K_43"];
    // Korekty odliczenia: K_44/K_45 (art. 90a, 91), K_46 — dłużnik po 90 dniach (art. 89b ust. 1), K_47 — po zapłacie (ust. 4).
    public const string DebtorReduction = "K_46", DebtorPaidIncrease = "K_47";
    public static readonly IReadOnlyList<string> DeductionCorrections = ["K_44", "K_45", DebtorReduction, DebtorPaidIncrease];

    // Oznaczenia wiersza w kolejności XSD. GTU i procedury to elementy SprzedazWiersz o wartości 1 (TWybor1);
    // TypDokumentu (sprzedaż) i DokumentZakupu (zakup) to jeden element z kodem; KorektaPodstawyOpodt ma własną datę.
    public static readonly IReadOnlyList<string> Gtu =
        ["GTU_01", "GTU_02", "GTU_03", "GTU_04", "GTU_05", "GTU_06", "GTU_07", "GTU_08", "GTU_09", "GTU_10", "GTU_11", "GTU_12", "GTU_13"];
    public const string RelatedParty = "TP", TriangularSecond = "TT_D", MarginTourism = "MR_T", MarginUsedGoods = "MR_UZ";
    public static readonly IReadOnlyList<string> SaleProcedures =
        ["WSTO_EE", "IED", RelatedParty, "TT_WNT", TriangularSecond, MarginTourism, MarginUsedGoods, "I_42", "I_63", "B_SPV", "B_SPV_DOSTAWA",
         "B_MPV_PROWIZJA"];
    public const string Receipts = "RO", Internal = "WEW", InvoiceToReceipt = "FP", CashMethod = "MK", FarmerInvoice = "VAT_RR";
    public static readonly IReadOnlyList<string> SaleDocumentTypes = [Receipts, Internal, InvoiceToReceipt];
    public static readonly IReadOnlyList<string> PurchaseDocumentTypes = [CashMethod, FarmerInvoice, Internal];
    // Wszystkie kody dowodu obu stron (najwyżej jeden w wierszu) — kolejność sprawdzania: najpierw sprzedaż.
    public static readonly IReadOnlyList<string> DocumentTypes = [.. SaleDocumentTypes, .. PurchaseDocumentTypes.Except(SaleDocumentTypes)];
    public const string BasisCorrection = "KorektaPodstawyOpodt";
    public const string Import = "IMP";

    // Oznaczenia wiersza sprzedaży i zakupu (§7.10) — dozwolone przy ręcznym dodawaniu i kontroli (zbiory, bez kolejności XSD).
    public static readonly IReadOnlyList<string> SaleMarkers = [.. Gtu, .. SaleProcedures, BasisCorrection, .. SaleDocumentTypes];
    public static readonly IReadOnlyList<string> PurchaseMarkers = [Import, .. PurchaseDocumentTypes];
    public static readonly IReadOnlySet<string> KsefMarkers = new HashSet<string>(StringComparer.Ordinal) { KsefOffline, KsefIssuedOutside, KsefPending };
    public const string KsefOffline = "OFF", KsefIssuedOutside = "BFK", KsefPending = "DI";

    // Pola K przenoszone do części deklaracyjnej (P_nn = suma K_nn; bez marży, która nie ma pola P).
    public static readonly IReadOnlyList<string> DeclarationSources =
        [.. SaleAmounts.Where(x => x != SaleMargin), .. PurchaseAmounts.Where(x => x != PurchaseMargin)];

    public static int Order(string field) =>
        field.StartsWith("K_", StringComparison.Ordinal) && int.TryParse(field[2..], out var n) ? n == 360 ? 365 : n * 10
            : field == SaleMargin ? 395 : field == PurchaseMargin ? 480 : int.MaxValue;
}
