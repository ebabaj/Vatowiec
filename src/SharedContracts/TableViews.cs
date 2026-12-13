namespace Vatowiec.SharedContracts;

public sealed record TableColumn(string Id, string Label, string DataType, int Order,
    bool DefaultVisible = false, string? RequiredPermission = null, bool Searchable = true,
    string? Format = null, bool CanHide = true, double? Width = null, string? Hint = null);
public sealed record TableDefinition(string Id, string ReadPermission, TableColumn[] Columns)
{
    public TableColumn[] Available(IEnumerable<string> permissions) => Columns.Where(c =>
        c.RequiredPermission == null || permissions.Contains(c.RequiredPermission, StringComparer.Ordinal)).OrderBy(c => c.Order).ToArray();
}
public sealed record TableViewResponse(string TableId, TableColumn[] Columns, string[] VisibleColumns,
    int PageSize, string Source, string? UserVersion, string? InstallationVersion,
    string[]? ColumnOrder = null, Dictionary<string, double>? ColumnWidths = null);
public sealed record TableViewRequest(string[]? Columns = null, int? PageSize = null, string? RowVersion = null, bool Reset = false,
    string[]? ColumnOrder = null, Dictionary<string, double>? ColumnWidths = null);

// Stable identifiers are the API/storage contract. Labels and presentation can evolve independently.
public static class TableCatalog
{
    public static readonly int[] PageSizes = [25, 50, 100, 200];
    public static readonly TableDefinition Contractors = new("Contractors", "ViewContractors", [
        new("Code", "Kod", "Text", 0, true), new("Name", "Nazwa kontrahenta", "Text", 1, true),
        new("TaxId", "NIP", "Text", 2, true), new("CountryCode", "Kraj", "Text", 3, true),
        new("IsActive", "Status", "Boolean", 4, true, Format: "Activity"),
        new("AddressCity", "Miasto", "Text", 5, true),
        new("VatEuId", "VAT UE", "Text", 6), new("Regon", "REGON", "Text", 7),
        new("Krs", "KRS", "Text", 8), new("Bdo", "BDO", "Text", 9),
        new("Pesel", "PESEL", "Text", 10, RequiredPermission: "ManageContractorPesel"),
        new("KsefIdWew", "Identyfikator wewnętrzny KSeF", "Text", 11),
        new("ParentName", "Kontrahent nadrzędny", "Text", 12),
        new("AddressName", "Adres rejestrowy — nazwa", "Text", 13),
        new("AddressStreet", "Ulica", "Text", 14), new("AddressBuildingNo", "Numer budynku", "Text", 15),
        new("AddressApartmentNo", "Numer lokalu", "Text", 16), new("AddressPostalCode", "Kod pocztowy", "Text", 17),
        new("AddressRegion", "Region", "Text", 18), new("AddressCountryCode", "Kraj adresu", "Text", 19),
        new("AddressIsActive", "Adres aktywny", "Boolean", 20, Format: "Activity"),
        new("AddressIsDefault", "Adres preferowany", "Boolean", 21, Format: "YesNo"),
        new("CreatedAtUtc", "Utworzono (UTC)", "DateTime", 22, Format: "yyyy-MM-dd HH:mm 'UTC'"),
        new("UpdatedAtUtc", "Zaktualizowano (UTC)", "DateTime", 23, Format: "yyyy-MM-dd HH:mm 'UTC'"),
        // ADR-067: podmiot powiązany (TP) i forma działalności ze słownika firmy.
        new("IsRelatedParty", "Podmiot powiązany (TP)", "Boolean", 24, Format: "YesNo"),
        new("LegalForm", "Forma działalności", "Text", 25)]);
    public static readonly TableDefinition Currencies = new("Currencies", "ViewExchangeRates", [
        new("Code", "Kod", "Text", 0, true), new("Name", "Nazwa", "Text", 1, true),
        new("IsActive", "Status", "Boolean", 2, true, Format: "Activity")]);
    public static readonly TableDefinition CurrencyRates = new("CurrencyRates", "ViewExchangeRates", [
        new("CurrencyCode", "Waluta", "Text", 0, true), new("Table", "Tabela", "Text", 1, true),
        new("TableNumber", "Numer tabeli", "Text", 2, true),
        new("EffectiveDate", "Data publikacji", "Date", 3, true, Format: "dd.MM.yyyy"),
        new("TradingDate", "Data notowania", "Date", 4, true, Format: "dd.MM.yyyy"),
        new("Mid", "Średni", "Decimal", 5, true, Format: "0.0000########"),
        new("Bid", "Kupna", "Decimal", 6, true, Format: "0.0000########"),
        new("Ask", "Sprzedaży", "Decimal", 7, true, Format: "0.0000########")]);
    // ADR-057 krok 5: dokumenty i skrzynka KSeF — wspólna tabela z podziałem na miesiące.
    public static readonly TableDefinition Documents = new("Documents", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 90), new("Number", "Numer", "Text", 1, true),
        new("InternalNumber", "Nr ewidencyjny", "Text", 2, true),
        new("IssueDate", "Data wystawienia", "Date", 3, true, Format: "dd.MM.yyyy", Width: 120),
        new("SaleDate", "Data operacji", "Date", 4, Format: "dd.MM.yyyy", Width: 120),
        new("ReceivedDate", "Data otrzymania", "Date", 5, true, Format: "dd.MM.yyyy", Width: 120),
        new("CounterpartyName", "Kontrahent", "Text", 6, true, Width: 260),
        new("TotalAmount", "Kwota ogółem", "Decimal", 7, true, Format: "N2", Width: 130),
        new("CurrencyCode", "Waluta", "Text", 8, true, Width: 80),
        new("KsefNumber", "Numer KSeF", "Text", 9),
        new("Description", "Opis", "Text", 10, true, Width: 260),
        // ADR-079 §9 (uwaga właściciela 2026-12-12: „wszystkie pola dokumentu”): kolumny do wyboru, domyślnie ukryte.
        // Kontrahent jak w kolumnie „Kontrahent” (nabywca sprzedaży, sprzedawca zakupu), adres rejestrowy na dzień wystawienia;
        // „Pozycja 1” — pierwsza pozycja dokumentu (bez pozycji „stan przed” korekty).
        new("KindName", "Rodzaj — nazwa", "Text", 11, Width: 180),
        new("DirectionName", "Kierunek", "Text", 12, Width: 100),
        new("IssuePlace", "Miejsce wystawienia", "Text", 13),
        new("PeriodFrom", "Okres od", "Date", 14, Format: "dd.MM.yyyy", Width: 110),
        new("PeriodTo", "Okres do", "Date", 15, Format: "dd.MM.yyyy", Width: 110),
        new("KsefAssignedAt", "Nadanie numeru KSeF", "DateTime", 16, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("Notes", "Uwagi", "Text", 17, Width: 260),
        new("NetTotal", "Netto (stopka VAT)", "Decimal", 18, Format: "N2", Width: 130),
        new("VatTotal", "VAT (stopka VAT)", "Decimal", 19, Format: "N2", Width: 130),
        new("VatTotalPln", "VAT w PLN", "Decimal", 20, Format: "N2", Width: 120),
        new("InVatRegister", "W ewidencji VAT", "Boolean", 21, Format: "YesNo", Width: 110),
        new("CounterpartyCode", "Kontrahent — kod", "Text", 22, Width: 130),
        new("CounterpartyTaxId", "Kontrahent — NIP", "Text", 23, Width: 130),
        new("CounterpartyCountry", "Kontrahent — kraj", "Text", 24, Width: 90),
        new("CounterpartyStreet", "Kontrahent — ulica", "Text", 25),
        new("CounterpartyBuildingNo", "Kontrahent — nr domu", "Text", 26, Width: 110),
        new("CounterpartyApartmentNo", "Kontrahent — nr lokalu", "Text", 27, Width: 110),
        new("CounterpartyPostalCode", "Kontrahent — kod pocztowy", "Text", 28, Width: 110),
        new("CounterpartyCity", "Kontrahent — miejscowość", "Text", 29),
        new("LineCount", "Liczba pozycji", "Integer", 30, Width: 100),
        new("FirstLineName", "Pozycja 1 — nazwa", "Text", 31, Width: 260),
        new("FirstLineQuantity", "Pozycja 1 — ilość", "Decimal", 32, Format: "#,##0.######", Width: 110),
        new("FirstLineUnit", "Pozycja 1 — jednostka", "Text", 33, Width: 100),
        new("FirstLineUnitPriceNet", "Pozycja 1 — cena netto", "Decimal", 34, Format: "#,##0.00######", Width: 130),
        new("FirstLineUnitPriceGross", "Pozycja 1 — cena brutto", "Decimal", 35, Format: "#,##0.00######", Width: 130),
        new("FirstLineNetAmount", "Pozycja 1 — wartość netto", "Decimal", 36, Format: "N2", Width: 130),
        new("FirstLineVatRate", "Pozycja 1 — stawka VAT", "Text", 37, Width: 110),
        new("CreatedAtUtc", "Utworzono (UTC)", "DateTime", 38, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("UpdatedAtUtc", "Zmieniono (UTC)", "DateTime", 39, Format: "dd.MM.yyyy HH:mm", Width: 140)]);
    public static readonly TableDefinition KsefInvoices = new("KsefInvoices", "ViewDocuments", [
        new("InvoiceNumber", "Numer faktury", "Text", 0, true), new("InvoiceType", "Rodzaj", "Text", 1, Width: 90),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("AcquisitionAtUtc", "Wpływ do KSeF", "DateTime", 3, true, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("SellerNip", "NIP sprzedawcy", "Text", 4), new("SellerName", "Sprzedawca", "Text", 5, true, Width: 240),
        new("BuyerId", "Identyfikator nabywcy", "Text", 6), new("BuyerName", "Nabywca", "Text", 7, true, Width: 240),
        new("NetAmount", "Netto", "Decimal", 8, Format: "N2", Width: 120), new("VatAmount", "VAT", "Decimal", 9, Format: "N2", Width: 120),
        new("GrossAmount", "Brutto", "Decimal", 10, true, Format: "N2", Width: 130), new("Currency", "Waluta", "Text", 11, true, Width: 80),
        new("InDocuments", "W dokumentach", "Boolean", 12, true, Format: "YesNo", Width: 120),
        new("KsefNumber", "Numer KSeF", "Text", 13, true, Width: 280)]);
    // ADR-057 krok 6b: listy wczytywane w całości — użytkownicy instalacji (prawo: rola administratora instalacji)
    // i importy rejestru VAT / JPK_FA (ostatnie 100). Sortuje i filtruje klient na pełnym zbiorze wierszy.
    public const string InstallationAdministrator = "InstallationAdministrator";
    public static readonly TableDefinition Users = new("Users", InstallationAdministrator, [
        new("DisplayName", "Login", "Text", 0, true, CanHide: false, Width: 220),
        new("IsInstallationAdministrator", "Administrator instalacji", "Boolean", 1, true, Format: "YesNo", Width: 130),
        new("IsBlocked", "Zablokowane", "Boolean", 2, true, Format: "YesNo", Width: 110),
        new("MustChangePassword", "Musi zmienić hasło", "Boolean", 3, true, Format: "YesNo", Width: 130),
        new("IsArchived", "Usunięte (archiwum)", "Boolean", 4, true, Format: "YesNo", Width: 130),
        new("ArchivedAtUtc", "Usunięto", "DateTime", 5, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("ArchivedByName", "Usunął", "Text", 6)]);
    public static readonly TableDefinition VatImports = new("VatImports", "ViewDocuments", [
        new("Id", "Nr", "Integer", 0, true, Width: 70), new("Period", "Okres", "Text", 1, true, Width: 200),
        new("FormCode", "Formularz", "Text", 2, true, Width: 120), new("FileName", "Plik", "Text", 3, true, Width: 220),
        new("ImportedAtUtc", "Zaimportowano", "DateTime", 4, true, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("ActorName", "Użytkownik", "Text", 5, true), new("SaleRows", "Sprzedaż / faktury", "Integer", 6, true, Width: 110),
        new("PurchaseRows", "Zakup", "Integer", 7, true, Width: 90), new("DocumentsCreated", "Nowe dokumenty", "Integer", 8, true, Width: 110),
        new("DocumentsCompleted", "Uzupełnione dokumenty", "Integer", 9, Width: 130),
        new("ContractorsCreated", "Nowi kontrahenci", "Integer", 10, true, Width: 120), new("Gus", "GUS", "Text", 11, true, Width: 130),
        new("ReplacedByImportId", "Zastąpiony importem", "Integer", 12, Width: 130)]);

    // ADR-072: RAPORTY → Deklaracje — tabela wytworzonych deklaracji (cała w pamięci, sortowanie i autofiltr lokalnie).
    public static readonly TableDefinition Declarations = new("Declarations", "ViewDocuments", [
        new("DocumentNumber", "Numer", "Text", 0, true, Width: 170), new("FormCode", "Formularz", "Text", 1, true, Width: 100),
        new("Period", "Okres", "Text", 2, true, Width: 90), new("Purpose", "Cel", "Text", 3, true, Width: 90),
        new("Status", "Status", "Text", 4, true, Width: 150), new("ReferenceNumber", "Nr referencyjny", "Text", 5, true, Width: 200),
        new("SentAtUtc", "Wysłano", "DateTime", 6, true, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("UpoReceiptDate", "Data wpływu (UPO)", "DateTime", 7, true, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("Upo", "UPO", "Text", 8, true, Width: 90),
        new("TaxDue", "Do wpłaty", "Decimal", 9, true, Format: "#,##0.00", Width: 110),
        new("CarryForward", "Do przeniesienia", "Decimal", 10, true, Format: "#,##0.00", Width: 120),
        new("Surplus", "Nadwyżka", "Decimal", 11, Format: "#,##0.00", Width: 110),
        new("PreviousSurplus", "Nadwyżka z poprzedniej", "Decimal", 12, Format: "#,##0.00", Width: 130),
        new("FileName", "Plik", "Text", 13, true, Width: 220), new("FilePath", "Ścieżka pliku", "Text", 14, Width: 300),
        new("ComputerName", "Komputer", "Text", 15, Width: 120), new("FileSha256", "Skrót pliku (SHA-256)", "Text", 16, Width: 200),
        new("FileCreatedAt", "Wytworzono", "DateTime", 17, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("IsExternal", "Spoza Vatowca", "Boolean", 18, true, Format: "YesNo", Width: 100),
        new("UpoReferenceNumber", "Nr ref. z UPO", "Text", 19, Width: 200), new("UpoDocumentHash", "Skrót z UPO", "Text", 20, Width: 200),
        new("UpoTaxOfficeCode", "Urząd z UPO", "Text", 21, Width: 90), new("TaxOfficeCode", "Urząd", "Text", 22, Width: 80),
        new("TaxId", "NIP", "Text", 23, Width: 110), new("SystemName", "Program", "Text", 24, Width: 160),
        new("CreatedByName", "Dodał", "Text", 25, Width: 120), new("Notes", "Uwagi", "Text", 26, true, Width: 220),
        // ADR-074: odpowiedź bramki JPK (kod i opis metody Status), sprawdzana przez usługę Operations.
        new("Gateway", "Bramka MF", "Text", 27, true, Width: 280),
        new("GatewayCheckedAtUtc", "Sprawdzono w bramce", "DateTime", 28, Format: "dd.MM.yyyy HH:mm", Width: 140)]);

    // ADR-069 §8: DOKUMENTY → Rejestry VAT — osobna tabela sprzedaży i zakupu (różne pola K), miesiąc ewidencji,
    // sortowanie i autofiltr na serwerze. Lp. JPK liczy serwer poza SQL — bez autofiltru (Searchable = false).
    public static readonly TableDefinition VatSaleEntries = VatEntryTable.Definition(VatEntryTable.SaleTableId, true);
    public static readonly TableDefinition VatPurchaseEntries = VatEntryTable.Definition(VatEntryTable.PurchaseTableId, false);
    // Lista pomocnicza: dokumenty poza ewidencją i ujęte częściowo (wczytywana w całości, sortowanie i filtr w pamięci).
    public static readonly TableDefinition VatPendingDocuments = new("VatPendingDocuments", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 80), new("Number", "Numer dokumentu", "Text", 1, true, Width: 180),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("PeriodDate", "Data sprzedaży / wpływu", "Date", 3, true, Format: "dd.MM.yyyy", Width: 140),
        new("CounterpartyName", "Kontrahent", "Text", 4, true, Width: 240),
        new("TotalAmount", "Kwota ogółem", "Decimal", 5, true, Format: "N2", Width: 120),
        new("CurrencyCode", "Waluta", "Text", 6, true, Width: 70),
        new("State", "Stan", "Text", 7, true, Width: 170),
        new("MissingNet", "Nieujęte netto", "Decimal", 8, true, Format: "N2", Width: 120),
        new("MissingVat", "Nieujęty VAT", "Decimal", 9, true, Format: "N2", Width: 120)]);

    // ADR-069 §7.11: podpowiedzi ulgi na złe długi i korekty niezapłaconego zakupu (lista w pamięci, jak dokumenty do ujęcia).
    public static readonly TableDefinition VatBadDebtCandidates = new("VatBadDebtCandidates", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 80), new("Number", "Numer dokumentu", "Text", 1, true, Width: 180),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("CounterpartyName", "Kontrahent", "Text", 3, true, Width: 240),
        new("TotalAmount", "Kwota ogółem", "Decimal", 4, true, Format: "N2", Width: 120),
        new("CurrencyCode", "Waluta", "Text", 5, true, Width: 70),
        new("DueDate", "Termin płatności", "Date", 6, true, Format: "dd.MM.yyyy", Width: 120),
        new("Day90", "90. dzień", "Date", 7, true, Format: "dd.MM.yyyy", Width: 110),
        new("Vat", "VAT w ewidencji", "Decimal", 8, true, Format: "N2", Width: 120),
        new("State", "Stan", "Text", 9, true, Width: 260)]);

    // ADR-060: pozycje karty kontrahenta (adresy, kontakty, rachunki) — lista wczytywana w całości,
    // sortowanie i autofiltr w pamięci, edycja w komórce. Identyfikatory kolumn = pola DetailValues.
    public static readonly TableDefinition ContractorAddresses = new("ContractorAddresses", "ViewContractors", [
        new("AddressType", "Rodzaj", "Text", 0, true, Width: 180), new("Name", "Nazwa", "Text", 1, true, Width: 120),
        new("Street", "Ulica", "Text", 2, true, Width: 180), new("BuildingNo", "Nr domu", "Text", 3, true, Width: 75),
        new("ApartmentNo", "Nr lokalu", "Text", 4, true, Width: 75), new("PostalCode", "Kod", "Text", 5, true, Width: 80),
        new("City", "Miejscowość", "Text", 6, true, Width: 140), new("Region", "Województwo/region", "Text", 7, Width: 150),
        new("CountryCode", "Kraj", "Text", 8, true, Width: 64),
        new("ValidFrom", "Obowiązuje od", "Date", 9, true, Format: "dd.MM.yyyy", Width: 115),
        new("IsDefault", "Preferowany", "Boolean", 10, true, Format: "YesNo", Width: 100),
        new("IsActive", "Status", "Boolean", 11, true, Format: "Activity", Width: 100)]);
    public static readonly TableDefinition ContractorContacts = new("ContractorContacts", "ViewContractors", [
        new("Name", "Nazwisko / nazwa kontaktu", "Text", 0, true, Width: 200), new("FirstName", "Imię", "Text", 1, true, Width: 120),
        new("Position", "Stanowisko", "Text", 2, true, Width: 150),
        new("Email", "E-mail", "Text", 3, true, Width: 220), new("Phone", "Telefon", "Text", 4, true, Width: 150),
        new("Street", "Ulica", "Text", 5, Width: 180), new("BuildingNo", "Nr domu", "Text", 6, Width: 75),
        new("ApartmentNo", "Nr lokalu", "Text", 7, Width: 75), new("PostalCode", "Kod", "Text", 8, Width: 80),
        new("City", "Miejscowość", "Text", 9, true, Width: 150), new("CountryCode", "Kraj", "Text", 10, Width: 64),
        new("BirthDate", "Data urodzenia", "Date", 11, Format: "dd.MM.yyyy", Width: 115),
        new("Notes", "Uwagi", "Text", 12, true, Width: 220)]);
    public static readonly TableDefinition ContractorBankAccounts = new("ContractorBankAccounts", "ViewContractors", [
        new("AccountNumber", "Numer rachunku", "Text", 0, true, CanHide: false, Width: 280),
        new("CurrencyCode", "Waluta", "Text", 1, true, Width: 70), new("BankName", "Bank", "Text", 2, true, Width: 200),
        new("Bic", "BIC/SWIFT", "Text", 3, true, Width: 110), new("AccountHolderName", "Właściciel", "Text", 4, Width: 200),
        new("Name", "Nazwa", "Text", 5, Width: 150), new("Validation", "Kontrola numeru", "Text", 6, true, Width: 240),
        new("IsDefault", "Domyślny", "Boolean", 7, true, Format: "YesNo", Width: 90),
        new("IsActive", "Status", "Boolean", 8, true, Format: "Activity", Width: 100), new("Notes", "Uwagi", "Text", 9, Width: 200)]);
    public static TableDefinition ContractorDetails(string kind) => kind switch
    {
        "addresses" => ContractorAddresses,
        "contacts" => ContractorContacts,
        _ => ContractorBankAccounts
    };

    // ADR-057 krok 6: słowniki dokumentów i towary — tabela z definicji kolumn słownika („Dictionary.<nazwa>”).
    public const string DictionaryPrefix = "Dictionary.";
    public static string DictionaryId(string name) => DictionaryPrefix + name;
    private static readonly Dictionary<string, TableDefinition> DictionaryTables = DocumentDictionaries.All.ToDictionary(d => DictionaryId(d.Name), d =>
        new TableDefinition(DictionaryId(d.Name), "ViewDocuments", [.. d.Columns.Select((c, i) => new TableColumn(c.Name, c.Label, c.Type switch
        {
            "int" => "Integer",
            "decimal" => "Decimal",
            "bool" => "Boolean",
            _ => "Text"
        }, i, true, Format: c.Type switch
        {
            "decimal" => "0.##",
            "bool" => c.Name == "IsActive" ? "Activity" : "YesNo",
            _ => null
        }, Width: c.Name == "Name" ? 260 : c.Type is "ref" ? 200 : c.Type is "bool" or "int" or "decimal" ? 110 : null))]), StringComparer.Ordinal);

    public static TableDefinition? Find(string id) => id switch
    {
        _ when id.StartsWith(DictionaryPrefix, StringComparison.Ordinal) => DictionaryTables.GetValueOrDefault(id),
        "Contractors" => Contractors,
        "Currencies" => Currencies,
        "CurrencyRates" => CurrencyRates,
        "Documents" => Documents,
        "KsefInvoices" => KsefInvoices,
        "Users" => Users,
        "VatImports" => VatImports,
        "Declarations" => Declarations,
        VatEntryTable.SaleTableId => VatSaleEntries,
        VatEntryTable.PurchaseTableId => VatPurchaseEntries,
        "VatPendingDocuments" => VatPendingDocuments,
        "VatBadDebtCandidates" => VatBadDebtCandidates,
        "ContractorAddresses" => ContractorAddresses,
        "ContractorContacts" => ContractorContacts,
        "ContractorBankAccounts" => ContractorBankAccounts,
        _ => null
    };

    public static string[] EffectiveColumns(TableDefinition definition, IEnumerable<string> permissions, string[]? own, string[]? installation)
    {
        var available = definition.Available(permissions);
        var selected = own ?? installation;
        var columns = available.Where(c => selected == null ? c.DefaultVisible : selected.Contains(c.Id, StringComparer.Ordinal)).Select(c => c.Id).ToArray();
        // Removed/unauthorized IDs never leak through saved views. A wholly unavailable view falls back safely.
        return columns.Length > 0 ? columns : available.Where(c => c.DefaultVisible).Select(c => c.Id).DefaultIfEmpty(available[0].Id).ToArray();
    }
    public static TableViewResponse Factory(string id, string[] permissions)
    {
        var table = Find(id) ?? throw new ArgumentException("Nieznana tabela.");
        return new(id, table.Available(permissions), EffectiveColumns(table, permissions, null, null), 50, "Factory", null, null);
    }
}
