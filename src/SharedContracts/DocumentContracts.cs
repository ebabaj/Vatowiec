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
    string? InternalNumber = null);

public sealed record DocumentLineData(
    int? LineNumber = null, int? ProductId = null, string? Name = null, string? Unit = null, decimal? Quantity = null,
    decimal? UnitPriceNet = null, decimal? UnitPriceGross = null, int? VatCategoryId = null, int? VatRateId = null,
    int? AccountingCategoryId = null, decimal? NetAmount = null, decimal? VatAmount = null, decimal? GrossAmount = null,
    string? LineUid = null, DateOnly? LineSaleDate = null, string? ProductIndex = null, string? Gtin = null, string? Pkwiu = null,
    string? Cn = null, string? Pkob = null, decimal? Discount = null, decimal? OssVatRate = null, bool Annex15 = false,
    decimal? ExciseAmount = null, int? GtuCodeId = null, int? ProcedureCodeId = null, bool IsBeforeCorrection = false);

public sealed record DocumentVatSummaryData(int VatCategoryId, int? VatRateId = null, decimal? NetAmount = null,
    decimal? VatAmount = null, decimal? VatAmountPLN = null);

public sealed record DocumentPartyData(int PartyRoleId, int ContractorId, decimal? Share = null);

public sealed record DocumentRelationData(int RelationKindId, int? RelatedDocumentId = null, string? RelatedNumber = null,
    DateOnly? RelatedIssueDate = null, string? RelatedKsefNumber = null, string? CorrectionReason = null, byte? CorrectionEffect = null,
    string? CorrectedPeriod = null, string? CorrectedNumberFixed = null, decimal? TotalAmountBeforeCorrection = null);

public sealed record DocumentDescriptionData(int DescriptionKindId, int? LineIndex = null, string? Key = null, string? Value = null,
    DateOnly? ReferenceDate = null);

public sealed record DocumentBankAccountData(int ContractorBankAccountId, bool IsFactorAccount = false);

public sealed record DocumentPaymentData(string PaymentKind, DateOnly? Date = null, decimal? Amount = null, string? PaymentMethodCode = null,
    int? TermCount = null, string? TermUnit = null, string? TermEvent = null);

public sealed record DocumentSettlementData(string SettlementKind, decimal? Amount = null, string? Reason = null);

public sealed record DocumentExchangeRateData(int ExchangeRateKindId, decimal? Rate = null, int? LineIndex = null, int? PaymentIndex = null,
    DateOnly? RateDate = null, string? RateTable = null);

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

public sealed record DocumentWriteRequest(DocumentData Data, string? RowVersion = null, Guid? OperationId = null);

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

// ADR-061: dane stron dla niezapisanego jeszcze wyboru w formularzu dokumentu (te same reguły co PartyViews).
public sealed record DocumentPartyViewsRequest(int[] ContractorIds, DateOnly? IssueDate = null);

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
}

public sealed record DocumentSearchRequest(string? Text = null, int? DocumentKindId = null, string? Direction = null,
    DateOnly? IssueDateFrom = null, DateOnly? IssueDateTo = null, int Offset = 0, int Limit = 50,
    TablePeriod? Period = null, TableSort[]? Sort = null, TableFilter[]? Filters = null)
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
    string? KsefNumber, string? Description, int? CounterpartyId, string? CounterpartyName, string RowVersion, DateOnly? SaleDate = null);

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
    string[] Currencies);

public static class DocumentValidation
{
    public static readonly string[] PaymentKinds = ["DUE", "METHOD", "PAID", "ADVANCE"];
    public static readonly string[] SettlementKinds = ["CHARGE", "DEDUCTION", "CHARGE_SUM", "DEDUCTION_SUM", "TO_PAY", "TO_SETTLE"];
    public static readonly string[] Directions = ["Sale", "Purchase", "Internal"];

    // Kontrola zgodna z typami kolumn SQL (ADR-049). Bez kontroli zgodności kwot ani
    // wykluczania się pól — dokument zapisujemy tak, jak go wystawiono.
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
            Amount(k + ".Rate", x.Rate, 22, 6); Text(k + ".RateTable", x.RateTable, 32);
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

public sealed record DocumentDictionaryRow(int Id, Dictionary<string, string?> Values, string RowVersion);

public sealed record DocumentDictionaryWriteRequest(Dictionary<string, string?> Values, string? RowVersion = null, Guid? OperationId = null);

// ADR-057 krok 6: słownik na wspólnej tabeli — sortowanie, autofiltr i porcje po stronie serwera.
public sealed record DocumentDictionarySearchRequest(string? Text = null, int Offset = 0, int Limit = 101, TableSort[]? Sort = null, TableFilter[]? Filters = null)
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
            Ref("NumberingSeriesId", "Seria numeracji", "NumberingSeries"), Active
        ]),
        new("NumberingSeries", "Serie numeracji",
        [
            Text("Code", "Symbol", 16, true), Text("Name", "Nazwa", 100), Text("Pattern", "Wzór numeru", 100),
            Choice("ResetPeriod", "Zerowanie", false, "None", "Year", "Month"),
            Choice("DateSource", "Data numeracji", false, "IssueDate", "ReceivedDate", "SaleDate"), Active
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
        new("VatFaMappings", "Przypisanie VAT do pól FA(3)",
        [
            Ref("VatCategoryId", "Kategoria VAT", "VatCategories", true), Ref("VatRateId", "Stawka", "VatRates"),
            Text("SchemaVersion", "Wersja wzoru", 16), Text("NetField", "Pole netto", 32), Text("VatField", "Pole VAT", 32),
            Text("VatPlnField", "Pole VAT w zł", 32), Text("LineRateCode", "Kod P_12", 16), Text("AnnotationField", "Pole adnotacji", 32)
        ]),
        new("GtuCodes", "Oznaczenia GTU", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 256), Active]),
        new("ProcedureCodes", "Oznaczenia procedur", [Text("Code", "Kod", 32, true), Text("Name", "Nazwa", 256), Active]),
        new("AccountingCategories", "Kategorie księgowe", [Text("Code", "Kod", 16, true), Text("Name", "Opis", 100), Text("Account", "Konto", 16), Active]),
        new("ProductGroups", "Grupy towarów",
        [
            Text("Code", "Symbol", 16, true), Text("Name", "Nazwa", 100), Ref("ParentId", "Grupa nadrzędna", "ProductGroups"),
            Ref("VatRateId", "Stawka VAT", "VatRates"), Ref("VatCategoryId", "Kategoria VAT", "VatCategories"),
            Ref("AccountingCategoryId", "Kategoria księgowa", "AccountingCategories"), Ref("GtuCodeId", "GTU", "GtuCodes"), Active
        ]),
        new("Products", "Towary i usługi",
        [
            Text("Code", "Symbol", 64), Text("Name", "Nazwa", 512, true), Ref("ProductGroupId", "Grupa", "ProductGroups"),
            Choice("ProductType", "Towar albo usługa", false, "Goods", "Service"), Text("Unit", "Jednostka", 256),
            Ref("VatRateId", "Stawka VAT", "VatRates"), Ref("VatCategoryId", "Kategoria VAT", "VatCategories"),
            Ref("AccountingCategoryId", "Kategoria księgowa", "AccountingCategories"), Text("Gtin", "GTIN", 20),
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
        ["SaleDate"] = "Data dostawy / usługi"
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
        return errors;
    }
}
