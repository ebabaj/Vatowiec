namespace Vatowiec.SharedContracts;

public sealed record TableColumn(string Id, string Label, string DataType, int Order,
    bool DefaultVisible = false, string? RequiredPermission = null, bool Searchable = true,
    string? Format = null, bool CanHide = true, double? Width = null, string? Hint = null,
    // ADR-089: pozycje pola własnego „wybór z listy” — edytor komórki pokazuje listę zamiast pola tekstowego.
    string[]? Choices = null);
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
        new("LegalForm", "Forma działalności", "Text", 25),
        new("VatByReceipt", "VAT według daty otrzymania", "Boolean", 26, Format: "YesNo", Hint: "Miesiąc VAT zakupów od tego kontrahenta program podpowiada z daty otrzymania faktury (telefon, internet, prąd, najem, leasing).")]);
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
    private const string TotalHint = "Kwota należności ogółem z dokumentu, razem z VAT (pole P_15 wzoru FA(3)), w walucie dokumentu.";
    public static readonly TableDefinition Documents = new("Documents", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 70), new("Number", "Numer", "Text", 1, true, Width: 140),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 100),
        new("CounterpartyName", "Kontrahent", "Text", 3, true, Width: 180),
        // ADR-092 §11.22: jedyna (albo pierwsza) pozycja — wpisywana w wierszu, gdy dokument nie ma ich więcej.
        new(DocumentFields.ItemName, "Towar lub usługa", "Text", 4, true, Width: 180, Hint: "Nazwa pozycji dokumentu. Gdy pozycji jest kilka — nazwa pierwszej; zmienia się ją wtedy w pozycjach pod listą."),
        // ADR-092 §11.19: kwoty dokumentu z jedną pozycją wpisuje się w wierszu listy.
        new("NetTotal", "Wartość netto", "Decimal", 5, true, Format: "N2", Width: 110, Hint: "Suma z podsumowania VAT dokumentu, w walucie dokumentu. Można wpisać w wierszu, gdy dokument ma jedną pozycję — resztę kwot program policzy ze stawki."),
        new(DocumentFields.VatRate, "Stawka VAT", "Text", 6, true, Width: 90, Hint: "Stawka pozycji dokumentu. Kilka różnych stawek zmienia się w pozycjach pod listą."),
        new("VatTotal", "Kwota VAT", "Decimal", 7, true, Format: "N2", Width: 100, Hint: "Suma z podsumowania VAT dokumentu, w walucie dokumentu. Można wpisać w wierszu, gdy dokument ma jedną pozycję — resztę kwot program policzy ze stawki."),
        new("TotalAmount", "Wartość brutto", "Decimal", 8, true, Format: "N2", Width: 115, Hint: TotalHint),
        // ADR-092 §4.1: klasyfikacja dokumentu, wybierana bezpośrednio na liście; brak ma żółte tło. Kolejność kolumn
        // to kolejność wpisywania: Tab prowadzi od rodzaju i numeru przez kwoty do ewidencji i księgi.
        new(DocumentFields.VatCategory, "Kategoria VAT", "Text", 9, true, Width: 130),
        new(DocumentFields.VatRegister, "Rejestr VAT", "Text", 10, true, Width: 110, Hint: "Rejestr, w którym dokument jest ujęty w ewidencji VAT; wybór od razu wpisuje dokument do ewidencji. Puste — poza ewidencją."),
        new(DocumentFields.VatPeriod, "Miesiąc VAT", "Integer", 11, true, Format: "0000-00", Width: 90, Hint: "Miesiąc, w którym dokument jest w ewidencji VAT."),
        new(DocumentFields.AccountingCategory, "Kategoria księgowa", "Text", 12, true, Width: 135),
        new("CurrencyCode", "Waluta", "Text", 13, true, Width: 70),
        new("ReceivedDate", "Data otrzymania", "Date", 14, true, Format: "dd.MM.yyyy", Width: 110),
        new("InternalNumber", "Nr ewidencyjny", "Text", 15, true, Width: 130),
        new("SaleDate", "Data operacji", "Date", 16, Format: "dd.MM.yyyy", Width: 120),
        new("KsefNumber", "Numer KSeF", "Text", 17),
        new("Description", "Opis", "Text", 18, true, Width: 260),
        // ADR-079 §9 (uwaga właściciela 2026-12-12: „wszystkie pola dokumentu”): kolumny do wyboru, domyślnie ukryte.
        // Kontrahent jak w kolumnie „Kontrahent” (nabywca sprzedaży, sprzedawca zakupu), adres rejestrowy na dzień wystawienia;
        // „Pozycja 1” — pierwsza pozycja dokumentu (bez pozycji „stan przed” korekty).
        new("KindName", "Rodzaj — nazwa", "Text", 19, Width: 180),
        new("DirectionName", "Kierunek", "Text", 20, Width: 100),
        new("IssuePlace", "Miejsce wystawienia", "Text", 21),
        new("PeriodFrom", "Okres od", "Date", 22, Format: "dd.MM.yyyy", Width: 110),
        new("PeriodTo", "Okres do", "Date", 23, Format: "dd.MM.yyyy", Width: 110),
        new("KsefAssignedAt", "Nadanie numeru KSeF", "DateTime", 24, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("Notes", "Uwagi", "Text", 25, Width: 260),
        new("VatTotalPln", "Kwota VAT w zł", "Decimal", 26, Format: "N2", Width: 120),
        new("InVatRegister", "W ewidencji VAT", "Boolean", 27, Format: "YesNo", Width: 110),
        new("CounterpartyCode", "Kontrahent — kod", "Text", 28, Width: 130),
        new("CounterpartyTaxId", "Kontrahent — NIP", "Text", 29, Width: 130),
        new("CounterpartyCountry", "Kontrahent — kraj", "Text", 30, Width: 90),
        new("CounterpartyStreet", "Kontrahent — ulica", "Text", 31),
        new("CounterpartyBuildingNo", "Kontrahent — nr domu", "Text", 32, Width: 110),
        new("CounterpartyApartmentNo", "Kontrahent — nr lokalu", "Text", 33, Width: 110),
        new("CounterpartyPostalCode", "Kontrahent — kod pocztowy", "Text", 34, Width: 110),
        new("CounterpartyCity", "Kontrahent — miejscowość", "Text", 35),
        new("LineCount", "Liczba pozycji", "Integer", 36, Width: 100),
        new("FirstLineQuantity", "Pozycja 1 — ilość", "Decimal", 37, Format: "#,##0.######", Width: 110),
        new("FirstLineUnit", "Pozycja 1 — jednostka", "Text", 38, Width: 100),
        new("FirstLineUnitPriceNet", "Pozycja 1 — cena netto", "Decimal", 39, Format: "#,##0.00######", Width: 130),
        new("FirstLineUnitPriceGross", "Pozycja 1 — cena brutto", "Decimal", 40, Format: "#,##0.00######", Width: 130),
        new("FirstLineNetAmount", "Pozycja 1 — wartość netto", "Decimal", 41, Format: "N2", Width: 130),
        new("FirstLineVatRate", "Pozycja 1 — stawka VAT", "Text", 42, Width: 110),
        new("CreatedAtUtc", "Utworzono (UTC)", "DateTime", 43, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("UpdatedAtUtc", "Zmieniono (UTC)", "DateTime", 44, Format: "dd.MM.yyyy HH:mm", Width: 140),
        // ADR-055 §10: widoczna od razu — dokumenty z błędem wystawcy albo niepełnym importem (znak ⚠ jest też przy numerze).
        new("Attention", "Wymaga uwagi", "Text", 45, true, Width: 260),
        new(DocumentFields.PaymentMethod, "Forma płatności", "Text", 46, Width: 120),
        new(DocumentFields.PaymentDue, "Termin płatności", "Date", 47, Format: "dd.MM.yyyy", Width: 120),
        // ADR-092 §11.14 (uwaga użytkownika: „co jest w księdze, co nie, tego już nie wiadomo”): widoczna od razu, także w zapisanych układach.
        new("InLedger", "W księdze", "Boolean", 48, true, Format: "YesNo", Width: 90,
            Hint: "Czy dokument jest wpisany do księgi przychodów i rozchodów albo do ewidencji przychodów (ryczałt). Wpisuje go wybór kategorii księgowej."),
        // ADR-095: kursy dokumentu w walucie obcej.
        new("RateVat", "Kurs VAT", "Decimal", 49, Format: "0.0000####", Width: 90,
            Hint: "Kurs, po którym VATowiec liczy VAT dokumentu w walucie obcej. Dobiera go z tabel NBP; można wpisać własny."),
        new("RateIncome", "Kurs PIT", "Decimal", 50, Format: "0.0000####", Width: 90,
            Hint: "Kurs do podatku dochodowego (księga albo ewidencja przychodów). Bywa inny niż kurs VAT. Dobiera go VATowiec z tabel NBP; można wpisać własny."),
        new("GrossPln", "Wartość brutto w zł", "Decimal", 51, Format: "N2", Width: 130,
            Hint: "Wartość brutto przeliczona po kursie VAT, a gdy go nie ma — po kursie PIT."),
        // ADR-099 §4.
        new("KsefSubmission", "Wysyłka do KSeF", "Text", 52, Width: 200, Hint: "Stan ostatniej wysyłki faktury z VATowca do KSeF."),
        // ADR-069 §7.3: potrzebna przy zakupie z metodą kasową sprzedawcy.
        new(DocumentFields.PaidDate, "Data zapłaty", "Date", 53, Format: "dd.MM.yyyy", Width: 110,
            Hint: "Dzień zapłaty faktury. Przy zakupie z adnotacją „metoda kasowa” VAT odlicza się dopiero w miesiącu zapłaty.")]);
    public static readonly TableDefinition KsefInvoices = new("KsefInvoices", "ViewDocuments", [
        new("InvoiceNumber", "Numer faktury", "Text", 0, true), new("InvoiceType", "Rodzaj", "Text", 1, Width: 90),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("AcquisitionAtUtc", "Wpływ do KSeF", "DateTime", 3, true, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("SellerNip", "NIP sprzedawcy", "Text", 4), new("SellerName", "Sprzedawca", "Text", 5, true, Width: 240),
        new("BuyerId", "Identyfikator nabywcy", "Text", 6), new("BuyerName", "Nabywca", "Text", 7, true, Width: 240),
        new("NetAmount", "Wartość netto", "Decimal", 8, Format: "N2", Width: 130), new("VatAmount", "Kwota VAT", "Decimal", 9, Format: "N2", Width: 120),
        new("GrossAmount", "Wartość brutto", "Decimal", 10, true, Format: "N2", Width: 135), new("Currency", "Waluta", "Text", 11, true, Width: 80),
        new("InDocuments", "W dokumentach", "Boolean", 12, true, Format: "YesNo", Width: 120),
        new("KsefNumber", "Numer KSeF", "Text", 13, true, Width: 280),
        new("HashMatches", "Plik zgodny z KSeF", "Boolean", 14, Format: "YesNo", Width: 130, Hint: "Skrót pobranego pliku jest taki sam jak podany przez KSeF")]);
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
        new("GatewayCheckedAtUtc", "Sprawdzono w bramce", "DateTime", 28, Format: "dd.MM.yyyy HH:mm", Width: 140),
        new("PeriodFrom", "Okres od", "Date", 29, Format: "dd.MM.yyyy", Width: 100, Hint: "Początek okresu pliku księgi, ewidencji przychodów albo środków trwałych."),
        new("PeriodTo", "Okres do", "Date", 30, Format: "dd.MM.yyyy", Width: 100, Hint: "Koniec okresu pliku księgi, ewidencji przychodów albo środków trwałych."),
        new("IsOnDemand", "Na żądanie", "Boolean", 31, Format: "YesNo", Width: 90, Hint: "Plik wytworzony na żądanie urzędu skarbowego."),
        new("CaseNumber", "Znak sprawy", "Text", 32, Width: 160, Hint: "Znak z wezwania urzędu — tylko przy pliku na żądanie.")]);

    // ADR-088 §8: RAPORTY → Pliki JPK: uwagi do pliku i różnice korekty (listy w pamięci).
    public static readonly TableDefinition JpkLedgerRemarks = new("JpkLedgerRemarks", "ViewDocuments", [
        new("Kind", "Rodzaj", "Text", 0, true, Width: 120, Hint: "Uwaga „do poprawy” wstrzymuje wytworzenie pliku, „do sprawdzenia” — nie."),
        new("Subject", "Pozycja", "Text", 1, true, Width: 220, Hint: "Liczba porządkowa i numer dowodu albo numer inwentarzowy środka."),
        new("Text", "Uwaga", "Text", 2, true, CanHide: false, Width: 760)]);

    public static readonly TableDefinition JpkLedgerChanges = new("JpkLedgerChanges", "ViewDocuments", [
        new("Change", "Zmiana", "Text", 0, true, Width: 110, Hint: "Wiersz dodany, usunięty albo zmieniony w stosunku do złożonego pliku."),
        new("Text", "Wiersz", "Text", 1, true, CanHide: false, Width: 900)]);

    // ADR-103: RAPORTY → Zeznania roczne: pozycje zeznania (lista w pamięci).
    public static readonly TableDefinition TaxReturn = new("TaxReturn", "ViewDocuments", [
        new("Position", "Poz.", "Text", 0, true, Width: 75, Hint: "Numer pozycji na urzędowym formularzu."),
        new("Part", "Część", "Text", 1, true, Width: 210),
        new("Name", "Nazwa pozycji", "Text", 2, true, CanHide: false, Width: 360),
        new("Value", "Wartość", "Text", 3, true, CanHide: false, Width: 170, Hint: "Kwotę z programu możesz zastąpić własną. Pozycje wyliczone zmieniają się same."),
        new("Source", "Skąd", "Text", 4, true, Width: 110, Hint: "Z programu — z księgi, zaliczek i kartoteki; propozycja — do sprawdzenia; wyliczone — wynika z innych pozycji; wpisane — podane przez użytkownika."),
        new("ProgramValue", "Według programu", "Text", 5, true, Width: 150, Hint: "Wartość z programu, gdy wpisano inną."),
        new("Note", "Uwaga", "Text", 6, true, Width: 420),
        new("Key", "Oznaczenie w pliku", "Text", 7, false, Width: 200)]);

    // ADR-096: RAPORTY → VAT-UE: pozycje kontrahentów i dokumenty zaznaczonej pozycji (listy w pamięci).
    public static readonly TableDefinition EuSummary = new("EuSummary", "ViewDocuments", [
        new("Part", "Część", "Text", 0, true, CanHide: false, Width: 170, Hint: "Część formularza VAT-UE: dostawy, nabycia albo usługi."),
        new("CountryCode", "Kraj", "Text", 1, true, Width: 80),
        new("Number", "Numer VAT UE", "Text", 2, true, Width: 135),
        new("Name", "Kontrahent", "Text", 3, true, Width: 210),
        new("IsTriangular", "Trójstronna", "Boolean", 4, true, Format: "YesNo", Width: 130, Hint: "Transakcja trójstronna, w której firma jest drugim podatnikiem w kolejności."),
        new("Filed", "Było (zł)", "Integer", 5, true, Format: "N0", Width: 100, Hint: "Kwota ze złożonej informacji i jej korekt."),
        new("Amount", "Jest (zł)", "Integer", 6, true, Format: "N0", Width: 100, Hint: "Kwota do informacji w pełnych złotych, z ewidencji VAT."),
        new("Exact", "Kwota dokładna", "Decimal", 9, true, Format: "N2", Width: 150, Hint: "Suma dokumentów co do grosza, przed zaokrągleniem."),
        new("Documents", "Dokumenty", "Integer", 10, true, Width: 120),
        new("State", "Stan", "Text", 7, true, Width: 130),
        new("Problem", "Uwaga", "Text", 8, true, Width: 420)]);

    public static readonly TableDefinition EuSummaryDocuments = new("EuSummaryDocuments", "ViewDocuments", [
        new("Number", "Numer", "Text", 0, true, CanHide: false, Width: 170),
        new("IssueDate", "Data wystawienia", "Date", 1, true, Format: "dd.MM.yyyy", Width: 150),
        new("Amount", "Kwota w złotych", "Decimal", 2, true, Format: "N2", Width: 150, Hint: "Kwota dokumentu w ewidencji VAT tego miesiąca."),
        new("State", "Stan", "Text", 3, true, Width: 110),
        new("Reason", "Powód niewykazania", "Text", 4, true, Width: 300, Hint: "Wpisany powód wyłącza dokument z informacji, wyczyszczony — przywraca go."),
        new("Problem", "Uwaga", "Text", 5, true, Width: 420)]);

    // ADR-102: RAPORTY → Księga a VAT (lista w pamięci).
    public static readonly TableDefinition LedgerVat = new("LedgerVat", "ViewDocuments", [
        new("Number", "Numer", "Text", 0, true, CanHide: false, Width: 160),
        new("IssueDate", "Data wystawienia", "Date", 1, true, Format: "dd.MM.yyyy", Width: 130),
        new("Counterparty", "Kontrahent", "Text", 2, true, Width: 200),
        new("Ledger", "Przychód", "Decimal", 3, true, Format: "N2", Width: 120, Hint: "Kwota wpisana w tym miesiącu w księdze przychodów i rozchodów albo w ewidencji przychodów."),
        new("Vat", "Sprzedaż w VAT", "Decimal", 4, true, Format: "N2", Width: 130, Hint: "Kwota netto dokumentu w ewidencji VAT sprzedaży tego miesiąca, w wierszach do JPK_V7."),
        new("Difference", "Różnica", "Decimal", 5, true, Format: "N2", Width: 110, Hint: "Przychód bez sprzedaży w VAT."),
        new("State", "Stan", "Text", 6, true, Width: 130, Hint: "„Wyjaśnione” — program zna przyczynę i zgadza się ona co do kwoty. „Do sprawdzenia” — trzeba zajrzeć do dokumentu."),
        new("Reason", "Przyczyna", "Text", 7, true, Width: 560)]);

    // ADR-108: RAPORTY → Zestawienie roczne VAT (lista w pamięci).
    public static readonly TableDefinition VatYear = new("VatYear", "ViewDocuments", [
        new("Period", "Okres", "Text", 0, true, CanHide: false, Width: 125, Hint: "Wszystkie miesiące roku. Przy rozliczeniu kwartalnym po każdym kwartale jest jego podsumowanie."),
        TaxAmount("SalesNet", "Sprzedaż netto", 1, true, "Ewidencja VAT teraz: podstawa opodatkowania własnej sprzedaży z korektami i ulgą na złe długi. Bez faktur do paragonów (FP) i wierszy, które nie trafiają do JPK.") with { Width = 145 },
        TaxAmount("AcquisitionsNet", "Nabycia z VAT należnym", 2, true, "Ewidencja VAT teraz: zakupy, od których VAT należny nalicza nabywca — z UE, import usług i towarów, odwrotne obciążenie. To nie jest sprzedaż, ale jej podatek jest w VAT należnym.") with { Width = 210 },
        TaxAmount("OutputTax", "VAT należny", 3, true, "Ewidencja VAT teraz: podatek od sprzedaży i od nabyć z VAT należnym.") with { Width = 125 },
        TaxAmount("PurchasesNet", "Zakupy netto", 4, true, "Ewidencja VAT teraz: zakupy z prawem do odliczenia. Przy odliczeniu częściowym netto jest całe albo pomniejszone — tak, jak ustawiono w rejestrze VAT. Bez zakupów w procedurze marży.") with { Width = 135 },
        TaxAmount("InputTax", "VAT naliczony do odliczenia", 5, true, "Ewidencja VAT teraz: tylko część podatku, którą odlicza firma, razem z korektami odliczenia. Bez nadwyżki z poprzedniego okresu.") with { Width = 230 },
        TaxAmount("Difference", "Różnica VAT", 6, true, "VAT należny minus naliczony z ewidencji, co do grosza. To nie jest kwota do zapłaty — tę podaje deklaracja.") with { Width = 130 },
        new("State", "Stan deklaracji", "Text", 7, true, Width: 230, Hint: "Stan pliku JPK_VAT z ekranu Deklaracje. „Sprawdź korektę” — ewidencja różni się od wysłanego pliku."),
        TaxAmount("DeclaredOutputTax", "VAT należny (deklaracja)", 8, false, "Z zapisanego albo wysłanego pliku (P_38), w pełnych złotych.") with { Width = 210 },
        TaxAmount("DeclaredInputTax", "VAT naliczony (deklaracja)", 9, false, "Z zapisanego albo wysłanego pliku, bez nadwyżki z poprzedniej deklaracji (P_48 bez P_39).") with { Width = 220 },
        TaxAmount("PreviousSurplus", "Nadwyżka z poprzedniej deklaracji", 10, false, "Z pliku (P_39). Nie sumuje się w roku — ta sama nadwyżka przechodzi z okresu na okres.") with { Width = 270 },
        TaxAmount("TaxDue", "Do zapłaty (deklaracja)", 11, true, "Podatek do wpłaty z pliku deklaracji (P_51). Puste — nie ma jeszcze deklaracji.") with { Width = 200 },
        TaxAmount("Refund", "Do zwrotu (deklaracja)", 12, false, "Kwota zwrotu z pliku deklaracji (P_54).") with { Width = 190 },
        TaxAmount("CarryForward", "Do przeniesienia (deklaracja)", 13, true, "Nadwyżka na następny okres z pliku deklaracji (P_62). Nie sumuje się w roku — ta sama nadwyżka przechodzi z okresu na okres.") with { Width = 235 },
        new("Number", "Numer deklaracji", "Text", 14, false, Width: 170),
        new("Note", "Uwaga", "Text", 15, false, Width: 420)]);

    // ADR-100: RAPORTY → Terminy podatkowe (lista w pamięci).
    public static readonly TableDefinition TaxCalendar = new("TaxCalendar", "ViewDocuments", [
        new("Date", "Termin", "Date", 0, true, CanHide: false, Format: "dd.MM.yyyy", Width: 110, Hint: "Ostatni dzień terminu. Sobota, niedziela i święto przesuwają termin na najbliższy dzień roboczy."),
        new("Title", "Obowiązek", "Text", 1, true, CanHide: false, Width: 290),
        new("PeriodName", "Za okres", "Text", 2, true, Width: 140),
        new("Person", "Podatnik", "Text", 3, true, Width: 140),
        new("Amount", "Kwota", "Decimal", 4, true, Format: "N2", Width: 110, Hint: "Kwota do zapłaty z obliczenia zaliczki, ryczałtu albo deklaracji VAT, a przy ZUS — suma wpisanych składek. Pusta — kwoty jeszcze nie wiadomo."),
        new("State", "Stan", "Text", 5, true, Width: 180),
        new("Note", "Uwaga", "Text", 6, true, Width: 420),
        new("Source", "Podstawa prawna", "Text", 7, false, Width: 420),
        new("Sms", "SMS", "Text", 8, false, Width: 200, Hint: "Stan i dzień ostatniego SMS-a do właściciela o tym terminie.")]);

    // ADR-080: IMPORTY → Import ze starego VATowca: uwagi, lata i pliki rozpoznanej paczki (listy w pamięci).
    public static readonly TableDefinition LegacyFindings = new("LegacyFindings", "ViewDocuments", [
        new("Kind", "Rodzaj", "Text", 0, true, Width: 120, Hint: "Uwaga „wstrzymuje” nie pozwala przyjąć danych, „do sprawdzenia” — nie wstrzymuje."),
        new("Subject", "Czego dotyczy", "Text", 1, true, Width: 180),
        new("Text", "Uwaga", "Text", 2, true, CanHide: false, Width: 780)]);

    public static readonly TableDefinition LegacyYears = new("LegacyYears", "ViewDocuments", [
        new("Year", "Rok", "Integer", 0, true, CanHide: false, Width: 70),
        new("Form", "Forma opodatkowania", "Text", 1, true, Width: 340, Hint: "Według zaliczek zapisanych w starym programie."),
        new("Ledger", "Dokumenty w księdze", "Integer", 2, true, Width: 150),
        new("Vat", "Dokumenty w rejestrze VAT", "Integer", 3, true, Width: 180)]);

    public static readonly TableDefinition LegacyFiles = new("LegacyFiles", "ViewDocuments", [
        new("Label", "Zawartość", "Text", 0, true, CanHide: false, Width: 280),
        new("Name", "Plik", "Text", 1, true, Width: 120),
        new("Records", "Rekordy", "Integer", 2, true, Width: 90),
        new("Skipped", "Pominięte", "Integer", 3, true, Width: 90, Hint: "Rekordy usunięte w starym programie i wiersze sum."),
        new("Years", "Lata", "Text", 4, true, Width: 110),
        new("Purpose", "Przeznaczenie", "Text", 5, true, Width: 150, Hint: "„Tylko archiwum” — plik zostaje w paczce, ale import z niego nie korzysta.")]);

    public static readonly TableDefinition LegacyMappings = new("LegacyMappings", "ViewDocuments", [
        new("State", "Stan", "Text", 0, true, Width: 110, Hint: "Propozycja działa dopiero po zatwierdzeniu."),
        new("Kind", "Słownik", "Text", 1, true, Width: 140),
        new("Source", "W starym programie", "Text", 2, true, CanHide: false, Width: 190),
        new("Description", "Opis", "Text", 3, true, Width: 290),
        new("Target", "W Vatowcu", "Text", 4, true, Width: 330),
        new("Uses", "Użycia", "Integer", 5, true, Width: 80, Hint: "Ile razy dane starego programu używają tej pozycji."),
        new("Years", "Lata", "Text", 6, true, Width: 100),
        new("Remark", "Uwaga", "Text", 7, true, Width: 360)]);

    public static readonly TableDefinition LegacyContractors = new("LegacyContractors", "ViewDocuments", [
        new("State", "Stan", "Text", 0, true, Width: 110, Hint: "„Gotowy” zostanie przeniesiony, „do decyzji” i „czeka” — jeszcze nie."),
        new("Key", "Nr", "Text", 1, true, Width: 60, Hint: "Numer kontrahenta w starym programie."),
        new("Name", "Nazwa", "Text", 2, true, CanHide: false, Width: 280),
        new("ShortName", "Nazwa skrócona", "Text", 3, false, Width: 140),
        new("Number", "Numer podatkowy", "Text", 4, true, Width: 130),
        new("Country", "Kraj", "Text", 5, true, Width: 55),
        new("Target", "W Vatowcu", "Text", 6, true, Width: 280),
        new("Code", "Kod", "Text", 7, true, Width: 130, Hint: "Kod, który kontrahent dostanie w kartotece — nazwa skrócona ze starego programu."),
        new("Documents", "Dokumenty", "Integer", 8, true, Width: 90, Hint: "Liczba dokumentów kontrahenta w starym programie. Zero — kontrahent jest tylko w kartotece."),
        new("Remark", "Uwaga", "Text", 9, true, Width: 460)]);

    public static readonly TableDefinition LegacyProducts = new("LegacyProducts", "ViewDocuments", [
        new("State", "Stan", "Text", 0, true, Width: 110, Hint: "„Gotowy” i „zatwierdzony” przeniesie „Przenieś zaznaczone”; „do decyzji” trzeba najpierw zatwierdzić pod tabelą."),
        new("Key", "Nr", "Text", 1, true, Width: 60, Hint: "Numer pozycji w starym programie."),
        new("Name", "Nazwa", "Text", 2, true, CanHide: false, Width: 300),
        new("Code", "Kod", "Text", 3, true, Width: 120),
        new("Type", "Rodzaj", "Text", 4, true, Width: 80),
        new("Unit", "Jedn.", "Text", 5, true, Width: 60),
        new("Rate", "Stawka VAT", "Text", 6, true, Width: 110),
        new("Gtu", "GTU", "Text", 7, true, Width: 80),
        new("Active", "W użyciu", "Text", 8, true, Width: 70),
        new("Remark", "Uwaga", "Text", 9, true, Width: 460)]);

    public static readonly TableDefinition LegacyDocuments = new("LegacyDocuments", "ViewDocuments", [
        new("State", "Stan", "Text", 0, true, Width: 110, Hint: "„Gotowy” zostanie przeniesiony, „do decyzji” i „czeka” — jeszcze nie."),
        new("Key", "Nr wewnętrzny", "Text", 1, true, Width: 115, Hint: "Numer wewnętrzny dokumentu w starym programie — po nim i po dacie znajdziesz tam dokument."),
        new("Date", "Data", "Date", 2, true, Format: "dd.MM.yyyy", Width: 100, Hint: "Data dokumentu w księdze starego programu, a bez niej — w jego rejestrze VAT."),
        new("Kind", "Rodzaj", "Text", 3, true, Width: 75),
        new("Number", "Numer dokumentu", "Text", 4, true, CanHide: false, Width: 170),
        new("Contractor", "Kontrahent", "Text", 5, true, Width: 230),
        new("Amount", "Kwota w księdze", "Decimal", 6, true, Format: "N2", Width: 145, Hint: "Suma kwot dokumentu w księdze starego programu."),
        new("VatPeriod", "Miesiąc VAT", "Integer", 7, true, Format: "0000-00", Width: 105),
        new("Net", "Wartość netto", "Decimal", 8, true, Format: "N2", Width: 130, Hint: "Suma netto z rejestru VAT starego programu, w złotych."),
        new("Vat", "Kwota VAT", "Decimal", 9, true, Format: "N2", Width: 115, Hint: "Suma VAT z rejestru VAT starego programu, w złotych."),
        new("Target", "W Vatowcu", "Text", 10, true, Width: 260),
        new("Remark", "Uwaga", "Text", 11, true, Width: 460)]);

    public static readonly TableDefinition LegacyLedger = new("LegacyLedger", "ViewDocuments", [
        new("State", "Stan", "Text", 0, true, Width: 120, Hint: "„Gotowy” zostanie przeniesiony, „czeka” — jeszcze nie. „Poza księgą” to np. koszt na ryczałcie."),
        new("Period", "Miesiąc", "Integer", 1, true, Format: "0000-00", Width: 85, Hint: "Miesiąc podatku dochodowego w starym programie."),
        new("Number", "Lp.", "Integer", 2, true, Width: 60, Hint: "Lp. ze starego programu, liczona od nowa w każdym miesiącu. Zostaje w Vatowcu."),
        new("Date", "Data", "Date", 3, true, Format: "dd.MM.yyyy", Width: 100),
        new("Kind", "Rodzaj", "Text", 4, true, Width: 75),
        new("ProofNumber", "Numer dowodu", "Text", 5, true, CanHide: false, Width: 170),
        new("Contractor", "Kontrahent", "Text", 6, true, Width: 230),
        new("Target", "Dokąd", "Text", 7, true, Width: 160, Hint: "Księga albo ewidencja przychodów — decyduje forma opodatkowania w danym miesiącu."),
        new("Revenue", "Przychód", "Decimal", 8, true, Format: "N2", Width: 110),
        new("Cost", "Koszt", "Decimal", 9, true, Format: "N2", Width: 110),
        new("Key", "Nr wewnętrzny", "Text", 10, false, Width: 120, Hint: "Numer wewnętrzny dokumentu w starym programie."),
        new("Remark", "Uwaga", "Text", 11, true, Width: 460)]);

    public static readonly TableDefinition LegacyTaxCheck = new("LegacyTaxCheck", "ViewDocuments", [
        new("Period", "Miesiąc", "Integer", 0, true, CanHide: false, Format: "0000-00", Width: 85),
        new("Form", "Forma opodatkowania", "Text", 1, true, Width: 160),
        new("State", "Wynik", "Text", 2, true, Width: 90),
        new("OldRevenue", "Przychód — stary program", "Decimal", 3, true, Format: "N2", Width: 180),
        new("NewRevenue", "Przychód — Vatowiec", "Decimal", 4, true, Format: "N2", Width: 160),
        new("RevenueDifference", "Różnica przychodu", "Decimal", 5, true, Format: "N2", Width: 140),
        new("OldCost", "Koszt — stary program", "Decimal", 6, true, Format: "N2", Width: 160),
        new("NewCost", "Koszt — Vatowiec", "Decimal", 7, true, Format: "N2", Width: 140),
        new("CostDifference", "Różnica kosztu", "Decimal", 8, true, Format: "N2", Width: 120),
        new("RevenueYear", "Przychód od początku roku", "Decimal", 9, true, Format: "N2", Width: 185, Hint: "Suma wpisów w Vatowcu od stycznia do tego miesiąca."),
        new("CostYear", "Koszt od początku roku", "Decimal", 10, true, Format: "N2", Width: 165, Hint: "Suma wpisów w Vatowcu od stycznia do tego miesiąca."),
        new("OldRevenueYear", "Przychód w dawnym rozliczeniu", "Decimal", 11, true, Format: "N2", Width: 205, Hint: "Z rozliczenia podatku w starym programie, od początku roku."),
        new("OldCostYear", "Koszt w dawnym rozliczeniu", "Decimal", 12, true, Format: "N2", Width: 190, Hint: "Z rozliczenia podatku w starym programie, od początku roku."),
        new("Income", "Dochód", "Decimal", 13, false, Format: "N2", Width: 110, Hint: "Dochód albo strata (minus) z rozliczenia w starym programie."),
        new("EarlierLoss", "Straty z lat ubiegłych", "Decimal", 14, false, Format: "N2", Width: 150, Hint: "Z rozliczenia w starym programie."),
        new("Contributions", "Składki ZUS", "Decimal", 15, false, Format: "N2", Width: 110, Hint: "Z rozliczenia w starym programie."),
        new("TaxBase", "Podstawa podatku", "Decimal", 16, false, Format: "N2", Width: 130, Hint: "Z rozliczenia w starym programie."),
        new("Tax", "Podatek", "Decimal", 17, true, Format: "N2", Width: 100, Hint: "Podatek z rozliczenia w starym programie."),
        new("Advance", "Zaliczka", "Decimal", 18, true, Format: "N2", Width: 100, Hint: "Zaliczka z rozliczenia w starym programie."),
        new("Paid", "Zapłacono", "Decimal", 19, true, Format: "N2", Width: 100, Hint: "Wpłata zapisana w starym programie."),
        new("PaidOn", "Data wpłaty", "Date", 20, false, Format: "dd.MM.yyyy", Width: 100),
        new("Remark", "Uwaga", "Text", 21, true, Width: 460)]);

    public static readonly TableDefinition LegacyAssets = new("LegacyAssets", "ViewDocuments", [
        new("State", "Stan", "Text", 0, true, Width: 120, Hint: "„Gotowy” zostanie przeniesiony, „czeka” — jeszcze nie; powód jest w uwadze."),
        new("InventoryNumber", "Nr inwentarzowy", "Text", 1, true, CanHide: false, Width: 130),
        new("Name", "Nazwa", "Text", 2, true, Width: 240),
        new("Status", "Rodzaj", "Text", 3, true, Width: 120),
        new("Symbol", "KŚT", "Text", 4, true, Width: 60, Hint: "Symbol Klasyfikacji Środków Trwałych."),
        new("EnteredOn", "Wprowadzony", "Date", 5, true, Format: "dd.MM.yyyy", Width: 110),
        new("Value", "Wartość początkowa", "Decimal", 6, true, Format: "N2", Width: 140),
        new("Rate", "Stawka %", "Decimal", 7, true, Format: "0.##", Width: 80),
        new("WriteOffs", "Wykonane odpisy", "Integer", 8, true, Width: 125, Hint: "Liczba odpisów z dokumentem kosztu. Odpisy tylko zaplanowane w starym programie nie są przenoszone."),
        new("LastPeriod", "Ostatni odpis", "Integer", 9, true, Format: "0000-00", Width: 105),
        new("Written", "Suma odpisów", "Decimal", 10, true, Format: "N2", Width: 115),
        new("WrittenCost", "W tym koszt", "Decimal", 11, true, Format: "N2", Width: 110, Hint: "Część odpisów, która była kosztem podatkowym. Na ryczałcie odpis nie jest kosztem."),
        new("Net", "Wartość netto", "Decimal", 12, true, Format: "N2", Width: 115),
        new("EndedOn", "Wykreślony", "Date", 13, true, Format: "dd.MM.yyyy", Width: 100),
        new("EndReason", "Przyczyna wykreślenia", "Text", 14, false, Width: 160, Hint: "Tekst ze starego programu."),
        new("Remark", "Uwaga", "Text", 15, true, Width: 460)]);

    public static readonly TableDefinition LegacyClosing = new("LegacyClosing", "ViewDocuments", [
        new("Period", "Miesiąc", "Integer", 0, true, CanHide: false, Format: "0000-00", Width: 85),
        new("Area", "Obszar", "Text", 1, true, Width: 290),
        new("State", "Stan", "Text", 2, true, Width: 150, Hint: "„Do zamknięcia” — kwoty są zgodne i nie ma uwag. Program sam niczego nie zamyka."),
        new("Difference", "Różnica", "Text", 3, true, Width: 320, Hint: "Kwoty w Vatowcu minus kwoty w starym programie."),
        new("Remark", "Uwaga", "Text", 4, true, Width: 460),
        new("Notes", "Wyjaśnienie", "Text", 5, true, Width: 320),
        new("ClosedBy", "Kto zamknął", "Text", 6, true, Width: 150)]);

    public static readonly TableDefinition LegacyVatCheck = new("LegacyVatCheck", "ViewDocuments", [
        new("Period", "Miesiąc", "Integer", 0, true, CanHide: false, Format: "0000-00", Width: 85),
        new("Register", "Strona", "Text", 1, true, Width: 90),
        new("State", "Wynik", "Text", 2, true, Width: 90),
        new("OldNet", "Netto — stary program", "Decimal", 3, true, Format: "N2", Width: 165),
        new("NewNet", "Netto — Vatowiec", "Decimal", 4, true, Format: "N2", Width: 145),
        new("NetDifference", "Różnica netto", "Decimal", 5, true, Format: "N2", Width: 120),
        new("OldVat", "VAT — stary program", "Decimal", 6, true, Format: "N2", Width: 155),
        new("NewVat", "VAT — Vatowiec", "Decimal", 7, true, Format: "N2", Width: 135),
        new("VatDifference", "Różnica VAT", "Decimal", 8, true, Format: "N2", Width: 110),
        new("OldTax", "VAT z rozliczenia", "Decimal", 9, true, Format: "N2", Width: 135, Hint: "Podatek z rozliczenia tego miesiąca w starym programie. Może różnić się od sumy rejestru o zaokrąglenia."),
        new("OldDocuments", "Dokumenty — stary program", "Integer", 10, false, Width: 170),
        new("NewDocuments", "Dokumenty — Vatowiec", "Integer", 11, false, Width: 150),
        new("Remark", "Wyjaśnienie", "Text", 12, true, Width: 460)]);

    // ADR-081 §2.3: DOKUMENTY → Składki ZUS — zapłacone składki właściciela (cała lista w pamięci, sortowanie i autofiltr lokalnie).
    public static readonly TableDefinition SocialContributions = new("SocialContributions", "ViewDocuments", [
        new("Period", "Za miesiąc", "Text", 0, true, Width: 100, Hint: "Miesiąc, za który zapłacono składkę."),
        new("PaidOn", "Data zapłaty", "Date", 1, true, Format: "dd.MM.yyyy", Width: 110,
            Hint: "Składkę odlicza się według daty zapłaty; zamknięty okres podatku dochodowego liczy się od tej daty."),
        new("Kind", "Rodzaj", "Text", 2, true, Width: 110, Hint: "Społeczne albo zdrowotna."),
        new("Amount", "Kwota", "Decimal", 3, true, Format: "#,##0.00", Width: 120),
        new("PersonName", "Osoba", "Text", 4, true, Width: 200, Hint: "Opcjonalnie — np. osoba współpracująca."),
        new("Notes", "Uwagi", "Text", 5, true, Width: 260),
        new("Owner", "Właściciel", "Text", 6, true, Width: 180, Hint: "Czyją zaliczkę na podatek pomniejsza składka. Przy jednym właścicielu można nie wskazywać."),
        new("Treatment", "Ujęcie", "Text", 7, true, Width: 170, Hint: "Do odliczenia od dochodu, ujęta w kosztach księgi albo odliczona gdzie indziej (np. od ryczałtu).")]);
    // ADR-084 §7: DOKUMENTY → Zaliczki na podatek dochodowy (listy w pamięci, sortowanie i autofiltr lokalnie).
    private static TableColumn TaxAmount(string id, string label, int order, bool visible, string? hint = null) =>
        new(id, label, "Decimal", order, visible, Format: "#,##0.00", Width: 115, Hint: hint);

    private static TableColumn[] IncomeTaxAmounts(int from, bool history) => [
        TaxAmount("Revenue", "Przychody narastająco", from, true, "Udział podatnika w przychodach z księgi od początku roku.") with { Width = 195 },
        TaxAmount("Costs", "Koszty narastająco", from + 1, true, "Udział podatnika w kosztach z księgi od początku roku.") with { Width = 170 },
        TaxAmount("OtherRevenue", "Inne przychody narastająco", from + 2, false, "Przychody spoza tej firmy i dane otwarcia (Korekty i odliczenia) od początku roku.") with { Width = 225 },
        TaxAmount("OtherCosts", "Inne koszty narastająco", from + 3, false, "Koszty spoza tej firmy i dane otwarcia (Korekty i odliczenia) od początku roku.") with { Width = 205 },
        TaxAmount("InventoryDifference", "Różnica spisów", from + 4, false, "Różnica spisu z natury na koniec okresu i na początek roku (art. 24 ust. 2 ustawy o PIT)."),
        TaxAmount("Income", "Dochód narastająco", from + 5, true, "Dochód od początku roku, razem z różnicą spisów z natury; strata ze znakiem minus.") with { Width = 180 },
        TaxAmount("LossDeduction", "Strata z lat ubiegłych", from + 6, true, "Odliczona w tym roku (art. 9 ust. 3 ustawy o PIT)."),
        TaxAmount("SocialDeduction", "Składki społeczne", from + 7, true, "Zapłacone od początku roku i odliczone od dochodu."),
        TaxAmount("HealthDeduction", "Składka zdrowotna", from + 8, true, "Odliczona od dochodu — od 2022 r. tylko przy podatku liniowym, do rocznego limitu."),
        TaxAmount("OtherDeduction", "Inne odliczenia", from + 9, false),
        TaxAmount("UnpaidIncrease", "Niezapłacone zobowiązania", from + 10, false, "Zwiększenie dochodu po 90 dniach od terminu płatności (art. 44 ust. 17 i nast. ustawy o PIT)."),
        TaxAmount("UnpaidDecrease", "Nieotrzymane należności", from + 11, false, "Zmniejszenie dochodu po 90 dniach od terminu płatności (art. 44 ust. 17 i nast. ustawy o PIT)."),
        TaxAmount("TaxBase", "Podstawa", from + 12, true, "Podstawa opodatkowania w pełnych złotych."),
        TaxAmount("TaxDeduction", "Odliczono od podatku", from + 13, false, "Odliczenia od podatku według reguł roku, np. składka zdrowotna do 2021 r."),
        TaxAmount("Tax", "Podatek", from + 14, true, "Podatek od początku roku po odliczeniach, w pełnych złotych."),
        TaxAmount("DueEarlier", "Zaliczki wcześniejsze", from + 15, history, "Należne za wcześniejsze okresy roku."),
        TaxAmount("Due", "Zaliczka należna", from + 16, true, "Za ten okres."),
        TaxAmount("PaidEarlier", "Wpłacono wcześniej", from + 17, false, "Wpłaty za wcześniejsze okresy roku."),
        TaxAmount("ToPay", "Do wpłaty", from + 18, true, "Podatek od początku roku pomniejszony o wpłaty za wcześniejsze okresy.")];

    public static readonly TableDefinition IncomeTaxPeriods = new("IncomeTaxPeriods", "ViewDocuments", [
        new("Period", "Okres", "Text", 0, true, Width: 125, Hint: "Wszystkie miesiące roku. Przy zaliczkach kwartalnych po każdym kwartale jest jego podsumowanie z zaliczką."),
        TaxAmount("PeriodRevenue", "Przychody za okres", 1, true, "Udział podatnika w przychodach z księgi za ten miesiąc; w podsumowaniu — za kwartał.") with { Width = 175 },
        TaxAmount("PeriodCosts", "Koszty za okres", 2, true, "Udział podatnika w kosztach z księgi za ten miesiąc; w podsumowaniu — za kwartał.") with { Width = 150 },
        TaxAmount("PeriodOtherRevenue", "Inne przychody za okres", 3, false, "Przychody spoza tej firmy i dane otwarcia wpisane w tym miesiącu (Korekty i odliczenia).") with { Width = 205 },
        TaxAmount("PeriodOtherCosts", "Inne koszty za okres", 4, false, "Koszty spoza tej firmy i dane otwarcia wpisane w tym miesiącu (Korekty i odliczenia).") with { Width = 180 },
        TaxAmount("PeriodIncome", "Dochód za okres", 5, true, "Przychody minus koszty tego miesiąca albo kwartału; strata ze znakiem minus. Różnica spisów z natury jest tylko w kwotach narastająco.") with { Width = 155 },
        new("Share", "Udział podatnika", "Text", 6, false, Width: 155, Hint: "Udział w przychodach i kosztach firmy w tym miesiącu (karta własnej firmy → Kontakty → Właściciel)."),
        .. IncomeTaxAmounts(7, false),
        new("DueDate", "Termin", "Date", 26, true, Format: "dd.MM.yyyy", Width: 100, Hint: "20. dzień następnego miesiąca; sobota i niedziela przesuwa się na poniedziałek. Świąt program nie uwzględnia."),
        TaxAmount("Paid", "Wpłacono", 27, true, "Wpłaty za ten okres. Wpisz kwotę i datę wpłaty; kilka wpłat za jeden okres poprawisz w widoku „Wpłaty”."),
        new("PaidOn", "Data wpłaty", "Date", 28, true, Format: "dd.MM.yyyy", Width: 105),
        TaxAmount("Remaining", "Pozostaje", 29, false, "Do wpłaty po odjęciu wpłat za ten okres."),
        new("State", "Stan", "Text", 30, true, Width: 170, Hint: "Rozliczenie: nie zapisano, zapisano, zmieniło się po zapisie albo wstrzymane. Miesiąc bez własnej zaliczki: dlaczego jej nie ma."),
        new("Version", "Wersja", "Integer", 31, false, Width: 75, Hint: "Numer obowiązującej zapisanej wersji."),
        new("SavedAt", "Zapisano", "DateTime", 32, false, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("IsClosed", "Okres zamknięty", "Boolean", 33, false, Width: 110),
        new("PaymentNotes", "Uwagi do wpłaty", "Text", 34, false, Width: 200)]);

    // ADR-084 §11.8: okresy wszystkich podatników w jednej tabeli — ma własny układ użytkownika. Składki i odliczenia są od początku roku, więc mówi to ich nazwa;
    // przychody, koszty i dochód pokazuje się tu domyślnie za okres, a narastająco — po włączeniu kolumn.
    private static readonly Dictionary<string, (bool Visible, string? Label, double? Width)> EveryoneColumns = new()
    {
        ["Share"] = (true, "Udział", 95),
        ["Revenue"] = (false, null, null),
        ["Costs"] = (false, null, null),
        ["Income"] = (false, null, null),
        ["LossDeduction"] = (true, "Strata z lat ubiegłych narastająco", 235),
        ["SocialDeduction"] = (true, "Składki społeczne narastająco", 210),
        ["HealthDeduction"] = (true, "Składka zdrowotna narastająco", 215),
        ["OtherDeduction"] = (true, "Inne odliczenia narastająco", 190),
        ["TaxBase"] = (false, "Podstawa narastająco", 150),
        ["Tax"] = (false, "Podatek narastająco", 145),
        ["Remaining"] = (true, null, null)
    };

    private static readonly string[] EveryoneFirst = ["Taxpayer", "Period", "Share", "Form", "Mode"];

    public static readonly TableDefinition IncomeTaxEveryone = new("IncomeTaxEveryone", "ViewDocuments", [.. new TableColumn[] {
            new("Taxpayer", "Podatnik", "Text", 0, true, Width: 170, Hint: "Właściciel z karty własnej firmy (Kontakty → Właściciel). Operacje po prawej dotyczą podatnika i okresu z zaznaczonego wiersza."),
            new("Form", "Forma opodatkowania", "Text", 0, true, Width: 160),
            new("Mode", "Zaliczki", "Text", 0, true, Width: 110, Hint: "Jak podatnik wpłaca zaliczki: miesięcznie, kwartalnie albo w formie uproszczonej.") }
        .Concat(IncomeTaxPeriods.Columns)
        .Select(x => EveryoneColumns.TryGetValue(x.Id, out var own) ? x with { DefaultVisible = own.Visible, Label = own.Label ?? x.Label, Width = own.Width ?? x.Width } : x)
        .OrderBy(x => Array.IndexOf(EveryoneFirst, x.Id) is >= 0 and var first ? first : EveryoneFirst.Length)
        .Select((x, order) => x with { Order = order })]);

    // ADR-084 §11.9, ADR-085 §5.2: cała firma — miesiące, kwartały i rok; osobny układ użytkownika, tylko do odczytu.
    private static TableColumn[] CompanyTaxColumns(string source, string due, bool costs) =>
    [
        new("Period", "Okres", "Text", 0, true, Width: 125, Hint: "Miesiące roku, po każdym kwartale jego podsumowanie, a na końcu cały rok."),
        TaxAmount("Revenue", "Przychody za okres", 1, true, $"Wprost z {source} całej firmy, tylko za ten okres.") with { Width = 155 },
        .. costs ? new[]
        {
            TaxAmount("Costs", "Koszty za okres", 2, true, $"Wprost z {source} całej firmy, tylko za ten okres.") with { Width = 140 },
            TaxAmount("Income", "Dochód za okres", 3, true, "Przychody minus koszty okresu; strata ze znakiem minus. Bez różnicy spisów z natury.") with { Width = 145 }
        } : [],
        TaxAmount("RevenueToDate", "Przychody narastająco", 4, true, "Od początku roku do końca okresu.") with { Width = 170 },
        .. costs ? new[]
        {
            TaxAmount("CostsToDate", "Koszty narastająco", 5, true, "Od początku roku do końca okresu.") with { Width = 150 },
            TaxAmount("IncomeToDate", "Dochód narastająco", 6, true, "Od początku roku do końca okresu; strata ze znakiem minus.") with { Width = 155 }
        } : [],
        TaxAmount("Due", due, 7, true, "Suma z rozliczeń wspólników. Kwota wspólnika, który wpłaca co kwartał, jest dopiero w wierszu kwartału i roku. Puste — u kogoś kwota nie jest jeszcze znana (kolumna „Stan”).") with { Width = 190 },
        TaxAmount("Paid", "Wpłacono razem", 8, true, "Suma wpłat wspólników za ten okres. Wpisuje się je w widoku podatnika albo wszystkich podatników.") with { Width = 130 },
        TaxAmount("Remaining", "Pozostaje do zapłaty", 9, true, "Stan na koniec okresu, razem z zaległymi za wcześniejsze okresy — dlatego tych kwot się nie dodaje.") with { Width = 155 },
        new("State", "Stan", "Text", 10, true, Width: 210),
        new("Notes", "Uwagi", "Text", 11, false, Width: 300)
    ];

    public static readonly TableDefinition IncomeTaxCompany = new("IncomeTaxCompany", "ViewDocuments", CompanyTaxColumns("księgi", "Zaliczki należne razem", true));
    public static readonly TableDefinition LumpSumCompany = new("LumpSumCompany", "ViewDocuments", CompanyTaxColumns("ewidencji przychodów", "Ryczałt należny razem", false));

    public static readonly TableDefinition IncomeTaxAdjustments = new("IncomeTaxAdjustments", "ViewDocuments", [
        new("Period", "Okres", "Text", 0, true, Width: 90, Hint: "Miesiąc, od którego kwota wchodzi do sumy od początku roku."),
        new("Kind", "Rodzaj", "Text", 1, true, Width: 310),
        TaxAmount("Amount", "Kwota", 2, true, "Zawsze dodatnia — znak wynika z rodzaju."),
        new("Description", "Opis", "Text", 3, true, Width: 260),
        new("DocumentNumber", "Dokument", "Text", 4, true, Width: 160, Hint: "Faktura, której dotyczy kwota (gdy ją wskazano)."),
        new("Notes", "Uwagi", "Text", 5, true, Width: 240)]);

    // Podpowiedzi korekt za niezapłacone faktury — 90. dzień od terminu płatności w wybranym roku.
    public static readonly TableDefinition IncomeTaxUnpaid = new("IncomeTaxUnpaid", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 80), new("Number", "Numer dokumentu", "Text", 1, true, Width: 150),
        new("IssueDate", "Data wystawienia", "Date", 2, false, Format: "dd.MM.yyyy", Width: 120),
        new("CounterpartyName", "Kontrahent", "Text", 3, true, Width: 180),
        new("Effect", "Korekta dochodu", "Text", 4, true, Width: 125, Hint: "Niezapłacony zakup zwiększa dochód (obowiązek), nieotrzymana należność może go zmniejszyć (prawo) — art. 44 ust. 17 ustawy o PIT."),
        new("TotalAmount", "Kwota dokumentu", "Decimal", 5, false, Format: "N2", Width: 120),
        new("CurrencyCode", "Waluta", "Text", 6, false, Width: 70),
        new("DueDate", "Termin płatności", "Date", 7, true, Format: "dd.MM.yyyy", Width: 115),
        new("Day90", "90. dzień", "Date", 8, false, Format: "dd.MM.yyyy", Width: 100),
        new("Period", "Okres korekty", "Text", 9, true, Width: 105, Hint: "Miesiąc 90. dnia po terminie, ale nie wcześniejszy niż wpis w księdze."),
        TaxAmount("LedgerAmount", "Kwota w księdze", 10, false, "Przychód albo koszt z wpisów księgi dla tego dokumentu."),
        TaxAmount("Amount", "Kwota korekty", 11, true, "Udział podatnika. Przy zapłacie części albo kilku terminach wpisz niezapłaconą kwotę (w udziale podatnika)."),
        new("State", "Stan", "Text", 12, true, Width: 300)]);

    public static readonly TableDefinition IncomeTaxPayments = new("IncomeTaxPayments", "ViewDocuments", [
        new("Period", "Za okres", "Text", 0, true, Width: 90),
        new("PaidOn", "Data wpłaty", "Date", 1, true, Format: "dd.MM.yyyy", Width: 110),
        TaxAmount("Amount", "Kwota", 2, true),
        new("Notes", "Uwagi", "Text", 3, true, Width: 300)]);

    public static readonly TableDefinition IncomeTaxBases = new("IncomeTaxBases", "ViewDocuments", [
        new("FromPeriod", "Od miesiąca", "Text", 0, true, Width: 100, Hint: "Styczeń albo miesiąc po złożeniu korekty zeznania."),
        new("ReturnYear", "Zeznanie za rok", "Text", 1, true, Width: 120),
        TaxAmount("Income", "Dochód z zeznania", 2, true, "Dochód z działalności gospodarczej wykazany w zeznaniu (art. 44 ust. 6b ustawy o PIT)."),
        new("Notes", "Uwagi", "Text", 3, true, Width: 300)]);

    public static readonly TableDefinition IncomeTaxLosses = new("IncomeTaxLosses", "ViewDocuments", [
        new("Year", "Rok straty", "Text", 0, true, Width: 90),
        TaxAmount("Amount", "Strata", 1, true),
        TaxAmount("DeductedBefore", "Odliczono wcześniej", 2, true, "Odliczenia sprzed przejścia do VATowca."),
        TaxAmount("OtherYears", "Odliczono w innych latach", 3, true, "Odliczenia zapisane w VATowcu w pozostałych latach."),
        TaxAmount("Deduction", "Odliczenie w tym roku", 4, true, "Kwota odliczana w roku wybranym nad tabelą. Puste pole usuwa odliczenie."),
        new("DeductionKind", "Sposób", "Text", 5, true, Width: 130, Hint: "Do 50% kwoty straty w jednym roku albo — raz — jednorazowo do 5 000 000 zł."),
        TaxAmount("Limit", "Najwyżej w tym roku", 6, true, "Najwyższe odliczenie w wybranym roku przy wybranym sposobie (art. 9 ust. 3 ustawy o PIT)."),
        TaxAmount("Left", "Pozostaje", 7, true, "Strata po wszystkich odliczeniach."),
        new("OneTimeUsed", "Jednorazowe już wykorzystano", "Boolean", 8, false, Width: 130, Hint: "Jednorazowe odliczenie wykorzystane przed przejściem do VATowca."),
        new("LastYear", "Ostatni rok odliczenia", "Text", 9, true, Width: 130),
        new("Notes", "Uwagi", "Text", 10, true, Width: 220)]);

    public static readonly TableDefinition IncomeTaxHistory = new("IncomeTaxHistory", "ViewDocuments", [
        new("Version", "Wersja", "Integer", 0, true, Width: 75, Hint: "Obowiązuje najwyższa wersja. Zapisanych wersji nie da się zmienić."),
        new("SavedAt", "Zapisano", "DateTime", 1, true, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("ActorName", "Kto", "Text", 2, true, Width: 160),
        .. IncomeTaxAmounts(3, true),
        new("Form", "Forma", "Text", 22, false, Width: 130),
        new("Mode", "Zaliczki", "Text", 23, false, Width: 150),
        new("RulesVersion", "Reguły", "Text", 24, false, Width: 110, Hint: "Oznaczenie reguł podatkowych użytych do obliczenia.")]);

    // ADR-082 §5: DOKUMENTY → Księga przychodów i rozchodów — wpisy zakresu miesięcy (lista w pamięci, sortowanie i autofiltr
    // lokalnie). Nagłówki po polsku, numer kolumny wzoru w dymku (wzór od 2026 — Dz.U. 2025 poz. 1299; 2020–2025 — Dz.U. 2019 poz. 2544).
    private static string Kpir(int? column2026, int? column2020, string? text = null) =>
        (text is null ? "" : text + " ") + (column2026 is { } a ? $"Kolumna {a} księgi (wzór od 2026)" : "Kolumna nie występuje we wzorze od 2026")
        + (column2020 is { } b ? $", kolumna {b} (wzór 2020–2025)." : ", nie występuje we wzorze 2020–2025.");

    public static readonly TableDefinition KpirEntries = new("KpirEntries", "ViewDocuments", [
        new("Lp", "Lp.", "Integer", 0, true, Width: 60, Hint: Kpir(1, 1, "Numeracja od 1 w każdym roku: miesiąc księgi, data zdarzenia, kolejność wpisu.")),
        new("Period", "Miesiąc księgi", "Text", 1, true, Width: 90, Hint: "Miesiąc, w którym wpis jest w księdze (MM.RRRR). Program go podpowiada, decyduje użytkownik."),
        new("EventDate", "Data zdarzenia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 110, Hint: Kpir(2, 2, "Data zdarzenia gospodarczego.")),
        new("KsefNumber", "Numer KSeF", "Text", 3, true, Width: 200, Hint: Kpir(3, null)),
        new("ProofNumber", "Numer dowodu", "Text", 4, true, Width: 150, Hint: Kpir(4, 3, "Numer dowodu księgowego.")),
        new("CounterpartyCountryCode", "Kraj kontrahenta", "Text", 5, true, Width: 70, Hint: "Kod kraju numeru podatkowego: PL, DE, GR (Grecja)… Wymagany w pliku JPK razem z numerem."),
        new("CounterpartyTaxId", "NIP kontrahenta", "Text", 6, true, Width: 120, Hint: Kpir(5, null, "Identyfikator podatkowy kontrahenta.")),
        new("CounterpartyName", "Kontrahent", "Text", 7, true, Width: 220, Hint: Kpir(6, 4, "Imię i nazwisko (firma) — dane z chwili wpisu.")),
        new("CounterpartyAddress", "Adres kontrahenta", "Text", 8, false, Width: 220, Hint: Kpir(7, 5)),
        new("Description", "Opis zdarzenia", "Text", 9, true, Width: 220, Hint: Kpir(8, 6, "Opis zdarzenia gospodarczego.")),
        new("SalesRevenue", "Sprzedaż", "Decimal", 10, true, Format: "#,##0.00", Width: 110, Hint: Kpir(9, 7, "Przychód — wartość sprzedanych towarów i usług.")),
        new("OtherRevenue", "Pozostałe przychody", "Decimal", 11, true, Format: "#,##0.00", Width: 110, Hint: Kpir(10, 8)),
        new("TotalRevenue", "Razem przychód", "Decimal", 12, true, Format: "#,##0.00", Width: 110, Hint: Kpir(11, 9, "Liczy program.")),
        new("PurchaseGoods", "Zakup towarów i materiałów", "Decimal", 13, true, Format: "#,##0.00", Width: 120, Hint: Kpir(12, 10, "Zakup towarów handlowych i materiałów według cen zakupu.")),
        new("IncidentalCosts", "Koszty uboczne zakupu", "Decimal", 14, true, Format: "#,##0.00", Width: 110, Hint: Kpir(13, 11)),
        new("Salaries", "Wynagrodzenia", "Decimal", 15, true, Format: "#,##0.00", Width: 110, Hint: Kpir(14, 12, "Wynagrodzenia w gotówce i w naturze.")),
        new("OtherExpenses", "Pozostałe wydatki", "Decimal", 16, true, Format: "#,##0.00", Width: 110, Hint: Kpir(15, 13)),
        new("TotalExpenses", "Razem wydatki", "Decimal", 17, true, Format: "#,##0.00", Width: 110, Hint: Kpir(16, 14, "Wynagrodzenia i pozostałe wydatki — liczy program.")),
        new("FreeAmount", "Kolumna wolna", "Decimal", 18, false, Format: "#,##0.00", Width: 110, Hint: Kpir(17, 15)),
        new("FreeText", "Kolumna wolna — opis", "Text", 19, false, Width: 160),
        new("ResearchAmount", "Koszty B+R", "Decimal", 20, false, Format: "#,##0.00", Width: 110, Hint: Kpir(18, 16, "Koszty działalności badawczo-rozwojowej (art. 26e ustawy o PIT) — wartość.")),
        new("ResearchDescription", "Koszty B+R — opis", "Text", 21, false, Width: 160, Hint: Kpir(18, 16, "Koszty działalności badawczo-rozwojowej — opis.")),
        new("Notes", "Uwagi", "Text", 22, true, Width: 200, Hint: Kpir(19, 17)),
        new("EntryKind", "Rodzaj wpisu", "Text", 23, false, Width: 90, Hint: "Zwykły, korekta albo ręczny."),
        new("DocumentKind", "Rodzaj dokumentu", "Text", 24, false, Width: 80)]);

    // ADR-082 §5: dokumenty zakresu miesięcy bez wpisu w księdze (przychód — data sprzedaży albo wystawienia, koszt — data wpływu
    // albo wystawienia).
    public static readonly TableDefinition KpirPendingDocuments = new("KpirPendingDocuments", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 80), new("Number", "Numer dokumentu", "Text", 1, true, Width: 180),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("Date", "Data do księgi", "Date", 3, true, Format: "dd.MM.yyyy", Width: 120,
            Hint: "Sprzedaż — wcześniejsza z dat sprzedaży i wystawienia; zakup — data wpływu, bez niej data wystawienia."),
        new("Direction", "Strona", "Text", 4, true, Width: 90),
        new("CounterpartyName", "Kontrahent", "Text", 5, true, Width: 240),
        new("NetAmount", "Wartość netto", "Decimal", 6, true, Format: "N2", Width: 130),
        new("GrossAmount", "Wartość brutto", "Decimal", 7, true, Format: "N2", Width: 135),
        new("State", "Stan", "Text", 8, true, Width: 320, Hint: "Wynik „Do księgi”: zapisano albo powód pominięcia.")]);

    // ADR-082 §8: spisy z natury lat okresu (i spis na 31 grudnia roku poprzedniego — spis na początek roku).
    public static readonly TableDefinition KpirInventories = new("KpirInventories", "ViewDocuments", [
        new("Date", "Data spisu", "Date", 0, true, Format: "dd.MM.yyyy", Width: 110),
        new("Reason", "Okazja", "Text", 1, true, Width: 240, Hint: "Kiedy sporządzono spis (§20 rozporządzenia w sprawie KPiR z 2025 r., §24 z 2019 r.)."),
        new("OwnerName", "Właściciel (firma)", "Text", 2, true, Width: 240),
        new("ItemCount", "Pozycje", "Integer", 3, true, Width: 80),
        new("ItemsValue", "Wartość pozycji", "Decimal", 4, true, Format: "#,##0.00", Width: 130),
        new("Reductions", "Pomniejszenia", "Decimal", 5, true, Format: "#,##0.00", Width: 120,
            Hint: "Pomniejszenie wartości spisu (§22 ust. 5 rozporządzenia z 2025 r.; §26 ust. 5 z 2019 r.)."),
        new("Total", "Wartość spisu", "Decimal", 6, true, Format: "#,##0.00", Width: 130, Hint: "Łączna wartość spisu z natury — wpisywana do księgi."),
        new("Notes", "Uwagi", "Text", 7, true, Width: 260)]);

    // ADR-082 §8: pozycje arkusza spisu z natury (§21 ust. 2 rozporządzenia z 2025 r.; §25 ust. 2 z 2019 r.).
    public static readonly TableDefinition KpirInventoryItems = new("KpirInventoryItems", "ViewDocuments", [
        new("Ordinal", "Lp.", "Integer", 0, true, Width: 60, Hint: "Numer kolejny pozycji arkusza spisu z natury."),
        new("Kind", "Rodzaj składnika", "Text", 1, true, Width: 160),
        new("Name", "Określenie składnika", "Text", 2, true, Width: 300, Hint: "Szczegółowe określenie towaru albo innego składnika."),
        new("Unit", "J.m.", "Text", 3, true, Width: 70, Hint: "Jednostka miary."),
        new("Quantity", "Ilość", "Decimal", 4, true, Format: "#,##0.####", Width: 100, Hint: "Ilość stwierdzona w czasie spisu."),
        new("UnitPrice", "Cena", "Decimal", 5, true, Format: "#,##0.00", Width: 110, Hint: "Cena w złotych i groszach za jednostkę miary (wycena — §22 rozporządzenia z 2025 r.)."),
        new("Value", "Wartość", "Decimal", 6, true, Format: "#,##0.00", Width: 120, Hint: "Ilość × cena — liczy program."),
        new("OriginalUnitPrice", "Cena zakupu przy wycenie niższej", "Decimal", 7, false, Format: "#,##0.00", Width: 140,
            Hint: "Przy wycenie niższej od ceny zakupu (nabycia) albo kosztu wytworzenia — np. uszkodzenie, wyjście z mody — podaj tę cenę (§22 ust. 8)."),
        new("IsForeign", "Towar obcy", "Boolean", 8, false, Width: 90, Hint: "Towary obce nie podlegają wycenie — tylko ilość i właściciel (§21 ust. 3)."),
        new("ForeignOwner", "Właściciel towaru obcego", "Text", 9, false, Width: 200),
        new("Notes", "Uwagi", "Text", 10, false, Width: 200)]);

    // ADR-085 §5: DOKUMENTY → Ewidencja przychodów (firma na ryczałcie). Numer kolumny wzoru w dymku; kolumny stawek z RevenueRecordRules.
    private static string Revenue(int column, string text) => $"{text} Kolumna {column} ewidencji (wzór od 2026 — {RevenueRecordRules.Layouts[^1].Source}).";

    public static readonly TableDefinition RevenueEntries = new("RevenueEntries", "ViewDocuments", [
        new("Lp", "Lp.", "Integer", 0, true, Width: 60, Hint: Revenue(1, "Numeracja od 1 w każdym roku: miesiąc ewidencji, data uzyskania przychodu, kolejność wpisu.")),
        new("Period", "Miesiąc ewidencji", "Text", 1, true, Width: 90, Hint: "Miesiąc, w którym przychód jest w ewidencji (MM.RRRR)."),
        new("EntryDate", "Data wpisu", "Date", 2, true, Format: "dd.MM.yyyy", Width: 100, Hint: Revenue(2, "Data dokonania wpisu.")),
        new("RevenueDate", "Data uzyskania przychodu", "Date", 3, true, Format: "dd.MM.yyyy", Width: 120, Hint: Revenue(3, "Data uzyskania przychodu.")),
        new("KsefNumber", "Numer KSeF", "Text", 4, true, Width: 200, Hint: Revenue(4, "Numer faktury w KSeF.")),
        new("ProofNumber", "Numer dowodu", "Text", 5, true, Width: 150, Hint: Revenue(5, "Numer dowodu, na podstawie którego dokonano wpisu.")),
        new("CounterpartyCountryCode", "Kraj kontrahenta", "Text", 6, true, Width: 70, Hint: "Kod kraju numeru podatkowego: PL, DE, GR (Grecja)… Wymagany w pliku JPK razem z numerem."),
        new("CounterpartyTaxId", "NIP kontrahenta", "Text", 7, true, Width: 120, Hint: Revenue(6, "Identyfikator podatkowy kontrahenta.")),
        .. RevenueRecordRules.RateColumns.Select((x, i) => new TableColumn(x.Key, $"Przychód {RevenueRecordRules.RateText(x.Value)}", "Decimal", 8 + i, x.Value != 20, Format: "#,##0.00", Width: 105,
            Hint: RevenueRecordRules.Layouts[^1].Rates.TryGetValue(x.Value, out var number) ? Revenue(number, $"Przychód opodatkowany stawką {RevenueRecordRules.RateText(x.Value)}.")
                : $"Przychód opodatkowany stawką {RevenueRecordRules.RateText(x.Value)} — we wzorze ewidencji do 2020 r.")),
        new(RevenueRecordRules.OtherRates, "Inne stawki", "Text", 18, false, Width: 160, Hint: "Przychody ze stawką, która nie ma własnej kolumny (np. wprowadzoną później w regułach podatkowych). Wpisz: 4%: 1 200,00; kolejne rozdziel średnikiem."),
        new("Total", "Ogółem", "Decimal", 19, true, Format: "#,##0.00", Width: 110, Hint: Revenue(RevenueRecordRules.Layouts[^1].TotalColumn, "Ogółem przychód — liczy program.")),
        new("Notes", "Uwagi", "Text", 20, true, Width: 200, Hint: Revenue(17, "Uwagi.")),
        new("EntryKind", "Rodzaj wpisu", "Text", 21, false, Width: 110),
        new("DocumentKind", "Rodzaj dokumentu", "Text", 22, false, Width: 110)]);

    public static readonly TableDefinition RevenuePendingDocuments = new("RevenuePendingDocuments", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 80), new("Number", "Numer dokumentu", "Text", 1, true, Width: 180),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("Date", "Data przychodu", "Date", 3, true, Format: "dd.MM.yyyy", Width: 120, Hint: "Wcześniejsza z dat sprzedaży i wystawienia; korekta — data wystawienia korekty."),
        new("CounterpartyName", "Kontrahent", "Text", 4, true, Width: 240),
        new("NetAmount", "Wartość netto", "Decimal", 5, true, Format: "N2", Width: 130),
        new("GrossAmount", "Wartość brutto", "Decimal", 6, true, Format: "N2", Width: 135),
        new("Rates", "Stawki", "Text", 7, true, Width: 190, Hint: "Stawki, które program zaproponuje. „Stawka podstawowa” — pozycja nie ma stawki w kategorii księgowej i dostanie stawkę z ustawień firmy."),
        new("State", "Stan", "Text", 8, true, Width: 320, Hint: "Co wstrzyma wpis zbiorczy, a po „Do ewidencji” — powód pominięcia.")]);

    // ADR-085 §5: DOKUMENTY → Ryczałt (listy w pamięci, sortowanie i autofiltr lokalnie). Kwoty od początku roku.
    private static TableColumn[] LumpSumAmounts(int from, bool history) => [
        TaxAmount("BusinessRevenue", "Przychody z działalności", from, true, "Udział właściciela w ewidencji przychodów, przychody spoza firmy i dane otwarcia — od początku roku."),
        TaxAmount("RentRevenue", "Najem prywatny", from + 1, true, "Otrzymany od początku roku."),
        TaxAmount("LossDeduction", "Strata z lat ubiegłych", from + 2, false, "Odliczona w tym roku (art. 11 ust. 1 ustawy o ryczałcie)."),
        TaxAmount("SocialDeduction", "Składki społeczne", from + 3, true, "Zapłacone od początku roku i odliczone od przychodów."),
        TaxAmount("HealthDeduction", "Składka zdrowotna", from + 4, true, "Odliczona od przychodów według reguł roku — od czerwca 2022 r. połowa zapłaconej, tylko od przychodów z działalności (art. 11 ust. 1a)."),
        TaxAmount("OtherDeduction", "Inne odliczenia", from + 5, false),
        TaxAmount("UnpaidIncrease", "Niezapłacone zobowiązania", from + 6, false, "Zwiększenie przychodu po 90 dniach od terminu płatności (art. 11 ust. 4 i nast.)."),
        TaxAmount("UnpaidDecrease", "Nieotrzymane należności", from + 7, false, "Zmniejszenie przychodu po 90 dniach od terminu płatności (art. 11 ust. 4 i nast.)."),
        TaxAmount("TaxBase", "Podstawa", from + 8, true, "Suma podstaw według stawek, każda w pełnych złotych."),
        TaxAmount("TaxDeduction", "Odliczono od ryczałtu", from + 9, false, "Odliczenia od podatku według reguł roku, np. składka zdrowotna do 2021 r."),
        TaxAmount("Tax", "Ryczałt", from + 10, true, "Suma ryczałtu według stawek po odliczeniach, w pełnych złotych — od początku roku, a przy liczeniu osobno za sam okres."),
        TaxAmount("DueEarlier", "Należny wcześniej", from + 11, history, "Ryczałt należny za wcześniejsze okresy roku."),
        TaxAmount("Due", "Ryczałt należny", from + 12, true, "Za ten okres."),
        TaxAmount("PaidEarlier", "Wpłacono wcześniej", from + 13, false, "Wpłaty za wcześniejsze okresy roku."),
        TaxAmount("ToPay", "Do wpłaty", from + 14, true, "Ryczałt od początku roku pomniejszony o wpłaty za wcześniejsze okresy.")];

    public static readonly TableDefinition LumpSumPeriods = new("LumpSumPeriods", "ViewDocuments", [
        new("Period", "Okres", "Text", 0, true, Width: 90, Hint: "Miesiąc, a przy wpłatach kwartalnych — ostatni miesiąc kwartału. Kwoty są liczone od początku roku."),
        .. LumpSumAmounts(1, false),
        new("DueDate", "Termin", "Date", 16, true, Format: "dd.MM.yyyy", Width: 100, Hint: "20. dzień następnego miesiąca; sobota i niedziela przesuwa się na poniedziałek. Świąt program nie uwzględnia."),
        TaxAmount("Paid", "Wpłacono", 17, true, "Wpłaty za ten okres. Wpisz kwotę i datę wpłaty; kilka wpłat za jeden okres poprawisz w widoku „Wpłaty”."),
        new("PaidOn", "Data wpłaty", "Date", 18, true, Format: "dd.MM.yyyy", Width: 105),
        TaxAmount("Remaining", "Pozostaje", 19, false, "Do wpłaty po odjęciu wpłat za ten okres."),
        new("State", "Stan", "Text", 20, true, Width: 170, Hint: "Nie zapisano, zapisano, zmieniło się po zapisie albo wstrzymane."),
        new("Version", "Wersja", "Integer", 21, false, Width: 75, Hint: "Numer obowiązującej zapisanej wersji."),
        new("SavedAt", "Zapisano", "DateTime", 22, false, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("IsClosed", "Okres zamknięty", "Boolean", 23, false, Width: 110),
        new("PaymentNotes", "Uwagi do wpłaty", "Text", 24, false, Width: 200)]);

    // ADR-085 §5.1: okresy wszystkich właścicieli w jednej tabeli — ma własny układ użytkownika. Jedni mogą liczyć od początku roku, a inni każdy okres osobno,
    // dlatego obok kwot z obliczenia stoi „Sposób liczenia”, a przychody samego okresu, znaczące u wszystkich to samo, mają własne kolumny.
    private const string CalculatedHint = "Kwota z obliczenia okresu: od początku roku, a przy liczeniu każdego okresu osobno — tylko za ten okres (kolumna „Sposób liczenia”).";

    private static readonly Dictionary<string, (bool Visible, string? Label, double? Width)> LumpSumEveryoneColumns = new()
    {
        ["BusinessRevenue"] = (false, "Przychody z działalności w obliczeniu", 250),
        ["RentRevenue"] = (false, "Najem prywatny w obliczeniu", 200),
        ["LossDeduction"] = (true, null, null),
        ["SocialDeduction"] = (true, null, null),
        ["HealthDeduction"] = (true, null, null),
        ["OtherDeduction"] = (true, null, null),
        ["TaxBase"] = (false, null, null),
        ["Tax"] = (false, "Ryczałt w obliczeniu", 150)
    };

    public static readonly TableDefinition LumpSumEveryone = new("LumpSumEveryone", "ViewDocuments", [.. new TableColumn[] {
            new("Taxpayer", "Podatnik", "Text", 0, true, Width: 170, Hint: "Właściciel z karty własnej firmy (Kontakty → Właściciel). Operacje po prawej dotyczą osoby i okresu z zaznaczonego wiersza."),
            LumpSumPeriods.Columns[0] with { Width = 120, Hint = "Miesiąc, a przy wpłatach kwartalnych — kwartał." },
            new("Share", "Udział", "Text", 0, true, Width: 95, Hint: "Udział w firmie w tym okresie; gdy zmienił się w trakcie kwartału — oba. Najem prywatny nie zależy od udziału."),
            new("Mode", "Wpłaty", "Text", 0, true, Width: 110, Hint: "Jak właściciel wpłaca ryczałt: miesięcznie albo kwartalnie."),
            new("Method", "Sposób liczenia", "Text", 0, true, Width: 150, Hint: "Ustawienia roku tej osoby: od początku roku albo każdy okres osobno."),
            TaxAmount("PeriodRevenue", "Przychody za okres", 0, true, "Z działalności, tylko za ten okres: udział w ewidencji przychodów, przychody spoza firmy i dane otwarcia.") with { Width = 165 },
            TaxAmount("PeriodRent", "Najem prywatny za okres", 0, true, "Otrzymany w tym okresie. Najem całego małżeństwa jest w całości u osoby, która go rozlicza.") with { Width = 190 } }
        .Concat(LumpSumPeriods.Columns.Skip(1).Select(x => LumpSumEveryoneColumns.TryGetValue(x.Id, out var own)
            ? x with { DefaultVisible = own.Visible, Label = own.Label ?? x.Label, Width = own.Width ?? x.Width, Hint = CalculatedHint } : x.Id == "Remaining" ? x with { DefaultVisible = true } : x))
        .Select((x, order) => x with { Order = order })]);

    // Obliczenie okresu według stawek; ostatni okres roku jest zestawieniem rocznym do PIT-28.
    public static readonly TableDefinition LumpSumRates = new("LumpSumRates", "ViewDocuments", [
        new("Source", "Źródło", "Text", 0, true, Width: 130),
        new("Rate", "Stawka", "Text", 1, true, Width: 80),
        TaxAmount("Revenue", "Przychód", 2, true, "Od początku roku."),
        new("Percent", "Udział w przychodach (%)", "Decimal", 3, true, Format: "0.00", Width: 130, Hint: "Do pokazania w zeznaniu; program dzieli odliczenia według dokładnej proporcji."),
        TaxAmount("Loss", "Strata z lat ubiegłych", 4, true),
        TaxAmount("Social", "Składki społeczne", 5, true),
        TaxAmount("Other", "Inne odliczenia", 6, true),
        TaxAmount("Health", "Składka zdrowotna", 7, true, "Odliczona od przychodów, od których pozwalają reguły roku."),
        TaxAmount("Unpaid", "Niezapłacone faktury", 8, true, "Zwiększenie ze znakiem plus, zmniejszenie ze znakiem minus."),
        TaxAmount("TaxBase", "Podstawa", 9, true, "W pełnych złotych."),
        TaxAmount("Tax", "Ryczałt", 10, true, "Z groszami; w pełnych złotych jest dopiero suma.")]);

    public static readonly TableDefinition LumpSumRents = new("LumpSumRents", "ViewDocuments", [
        new("ReceivedOn", "Data otrzymania", "Date", 0, true, Format: "dd.MM.yyyy", Width: 120, Hint: "Przychód z najmu prywatnego powstaje w dniu otrzymania pieniędzy."),
        TaxAmount("Amount", "Kwota", 1, true),
        new("Description", "Opis", "Text", 2, true, Width: 300, Hint: "Np. czego dotyczy najem i za jaki miesiąc."),
        new("RelatedParty", "Najemca powiązany", "Boolean", 3, true, Width: 130, Hint: "Najem podmiotowi powiązanemu może mieć ponad próg wyższą stawkę — od 2027 r. 15% (art. 12 ust. 1 ustawy o ryczałcie)."),
        new("Notes", "Uwagi", "Text", 4, true, Width: 260)]);

    public static readonly TableDefinition LumpSumAdjustments = new("LumpSumAdjustments", "ViewDocuments", [
        new("Period", "Okres", "Text", 0, true, Width: 90, Hint: "Miesiąc, od którego kwota wchodzi do sumy od początku roku."),
        new("Kind", "Rodzaj", "Text", 1, true, Width: 330),
        new("Rate", "Stawka", "Text", 2, true, Width: 80, Hint: "Tylko przy przychodach."),
        TaxAmount("Amount", "Kwota", 3, true, "Zawsze dodatnia — znak wynika z rodzaju."),
        new("Description", "Opis", "Text", 4, true, Width: 260),
        new("DocumentNumber", "Dokument", "Text", 5, true, Width: 160, Hint: "Faktura, której dotyczy kwota (gdy ją wskazano)."),
        new("Notes", "Uwagi", "Text", 6, true, Width: 240)]);

    public static readonly TableDefinition LumpSumPayments = new("LumpSumPayments", "ViewDocuments", [
        new("Period", "Za okres", "Text", 0, true, Width: 90),
        new("PaidOn", "Data wpłaty", "Date", 1, true, Format: "dd.MM.yyyy", Width: 110),
        TaxAmount("Amount", "Kwota", 2, true),
        new("Notes", "Uwagi", "Text", 3, true, Width: 300)]);

    public static readonly TableDefinition LumpSumHistory = new("LumpSumHistory", "ViewDocuments", [
        new("Version", "Wersja", "Integer", 0, true, Width: 75, Hint: "Obowiązuje najwyższa wersja. Zapisanych wersji nie da się zmienić."),
        new("SavedAt", "Zapisano", "DateTime", 1, true, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("ActorName", "Kto", "Text", 2, true, Width: 160),
        .. LumpSumAmounts(3, true),
        new("Mode", "Wpłaty", "Text", 18, false, Width: 110),
        new("RulesVersion", "Reguły", "Text", 19, false, Width: 110, Hint: "Oznaczenie reguł podatkowych użytych do obliczenia."),
        new("Method", "Sposób liczenia", "Text", 20, false, Width: 200)]);

    // ADR-086 §6: wielkości, których program nie zna, a używają ich reguły podatkowe — jedna lista dla ryczałtu i zaliczek.
    private static TableDefinition OwnValues(string id) => new(id, "ViewDocuments", [
        new("Description", "Co wpisać", "Text", 0, true, Width: 340, Hint: "Opis z reguł podatkowych (Ustawienia instalacji → Reguły podatkowe)."),
        new("Month", "Za miesiąc", "Text", 1, true, Width: 110, Hint: "„cały rok” — jedna wartość na rok."),
        new("Amount", "Wartość", "Decimal", 2, true, Format: "#,##0.00##", Width: 130, Hint: "Puste — brak danych, który wstrzymuje obliczenie. Gdy nic nie przysługuje, wpisz 0."),
        new("Notes", "Uwagi", "Text", 3, true, Width: 300),
        new("Name", "Nazwa w regułach", "Text", 4, false, Width: 180)]);

    public static readonly TableDefinition LumpSumOwn = OwnValues("LumpSumOwn");
    public static readonly TableDefinition IncomeTaxOwn = OwnValues("IncomeTaxOwn");

    // ADR-086 §5: Ustawienia instalacji → Reguły podatkowe (listy w pamięci, tylko administrator instalacji).
    private static TableDefinition Rules(string id, params TableColumn[] columns) => new(id, InstallationAdministrator, columns);
    private static TableColumn RuleNumber() => new("No", "Lp.", "Integer", 0, true, Width: 70);
    private static TableColumn RuleProblem(int order) => new("Problem", "Uwaga", "Text", order, true, Width: 300, Hint: "Co poprawić przed zatwierdzeniem.");
    public static readonly TableDefinition TaxRuleSets = Rules("TaxRuleSets",
        new("Form", "Rodzaj", "Text", 0, true, Width: 170, Hint: "Forma opodatkowania albo środki trwałe."), new("Year", "Rok", "Integer", 1, true, Format: "0", Width: 70),
        new("Periods", "Okresy", "Text", 2, true, Width: 150), new("Name", "Nazwa", "Text", 3, true, Width: 260),
        new("State", "Stan", "Text", 4, true, Width: 210, Hint: "Własny zatwierdzony zestaw ma pierwszeństwo przed regułami programu dla swoich okresów."),
        new("Source", "Źródło prawne", "Text", 5, true, Width: 380),
        new("Version", "Oznaczenie", "Text", 6, false, Width: 130, Hint: "Zapisuje się w rozliczeniu policzonym tym zestawem."),
        new("UpdatedAt", "Zmieniono", "DateTime", 7, false, Format: "dd.MM.yyyy HH:mm", Width: 130), new("UpdatedBy", "Kto", "Text", 8, false, Width: 140));
    public static readonly TableDefinition TaxRuleSet = Rules("TaxRuleSet",
        new("Field", "Pole", "Text", 0, true, Width: 210), new("Value", "Wartość", "Text", 1, true, Width: 420), RuleProblem(2),
        new("Description", "Opis", "Text", 3, true, Width: 520));
    public static readonly TableDefinition TaxRuleParameters = Rules("TaxRuleParameters", RuleNumber(),
        new("Name", "Nazwa", "Text", 1, true, Width: 230, Hint: "Tej nazwy używa się w formułach: małe litery, cyfry i podkreślenia."),
        new("Formula", "Kwota albo formuła", "Text", 2, true, Width: 320, Hint: "Np. 100 000 albo JEŻELI(miesiac < 7; 60 000; 30 000). Stawkę można zapisać jako 8,5% albo 0,085."),
        new("Value", "Wynik", "Decimal", 3, true, Format: "#,##0.00##", Width: 110, Hint: "Wartość parametru, który nie zależy od danych podatnika — liczy program."),
        RuleProblem(4), new("Description", "Opis", "Text", 5, true, Width: 320), new("Source", "Źródło", "Text", 6, true, Width: 260));
    public static readonly TableDefinition TaxRuleRates = Rules("TaxRuleRates", RuleNumber(),
        new("Rate", "Stawka (%)", "Decimal", 1, true, Format: "0.##", Width: 95),
        new("From", "Od kwoty", "Decimal", 2, true, Format: "#,##0.00", Width: 120, Hint: "Skala i podatek liniowy: próg podstawy, od którego działa stawka."),
        new("Reduction", "Kwota zmniejszająca", "Text", 3, true, Width: 260, Hint: "Skala: kwota albo formuła zmniejszająca podatek, gdy podstawa kończy się w tym progu."),
        new("Evidence", "W ewidencji", "Boolean", 4, true, Format: "YesNo", Width: 105, Hint: "Ryczałt: czy stawki używa się w ewidencji przychodów (nie tylko w najmie prywatnym)."),
        RuleProblem(5), new("Description", "Opis", "Text", 6, true, Width: 420),
        new("Symbol", "Symbol KŚT", "Text", 7, true, Width: 100, Hint: "Środki trwałe: grupa, podgrupa albo rodzaj z Klasyfikacji Środków Trwałych."));
    public static readonly TableDefinition TaxRuleSteps = Rules("TaxRuleSteps", RuleNumber(),
        new("Name", "Krok", "Text", 1, true, Width: 200), new("Action", "Co zrobić", "Text", 2, true, Width: 150),
        new("Formula", "Kwota albo formuła", "Text", 3, true, Width: 260, Hint: "Np. zdrowotna / 2. Kwoty są od początku roku."),
        new("Place", "Skąd", "Text", 4, true, Width: 110, Hint: "Od przychodu albo dochodu, czy od podatku."),
        new("Scope", "Z których przychodów", "Text", 5, true, Width: 150, Hint: "Ryczałt: ze wszystkich, tylko z działalności albo tylko z najmu prywatnego."),
        new("Limit", "Najwyżej", "Text", 6, true, Width: 200, Hint: "Kwota albo formuła, której odliczenie nie może przekroczyć. Puste — bez limitu."),
        new("Condition", "Pod warunkiem", "Text", 7, true, Width: 200, Hint: "Np. przychod < 1 000 000. Puste — zawsze."),
        new("CarryOver", "Reszta na później", "Boolean", 8, true, Format: "YesNo", Width: 130, Hint: "Czy kwota, która się nie zmieściła, przechodzi na kolejne okresy roku."),
        new("Column", "Rubryka rozliczenia", "Text", 9, true, Width: 170), RuleProblem(10), new("Notes", "Uwagi", "Text", 11, true, Width: 300));
    public static readonly TableDefinition TaxRuleOwnData = Rules("TaxRuleOwnData", RuleNumber(),
        new("Name", "Nazwa", "Text", 1, true, Width: 230, Hint: "Tej nazwy używa się w formułach."),
        new("Description", "Co wpisać", "Text", 2, true, Width: 460, Hint: "Opis, który zobaczy osoba rozliczająca firmę."),
        new("Monthly", "Co miesiąc", "Boolean", 3, true, Format: "YesNo", Width: 110, Hint: "Tak — osobna kwota na każdy miesiąc, Nie — jedna kwota na rok."), RuleProblem(4));
    public static readonly TableDefinition TaxRuleExamples = Rules("TaxRuleExamples", RuleNumber(),
        new("Name", "Przykład", "Text", 1, true, Width: 220), new("Month", "Miesiąc", "Integer", 2, true, Width: 85, Hint: "Miesiąc kończący okres, 1–12."),
        new("Data", "Dane", "Text", 3, true, Width: 400, Hint: "Kwoty od początku roku, np. przychod_8_5 = 120 000; zdrowotna = 3 000."),
        new("Tax", "Ma wyjść", "Decimal", 4, true, Format: "#,##0.00", Width: 110),
        new("Result", "Wychodzi", "Decimal", 5, true, Format: "#,##0.00", Width: 110, Hint: "Liczy ten sam kalkulator co rozliczenie."),
        RuleProblem(6), new("Source", "Źródło", "Text", 7, true, Width: 260));
    public static readonly TableDefinition TaxRuleTrial = Rules("TaxRuleTrial", RuleNumber(),
        new("Owner", "Właściciel", "Text", 1, true, Width: 200), new("Period", "Okres", "Text", 2, true, Width: 90),
        TaxAmount("TaxNow", "Podatek teraz", 3, true, "Od początku roku, według reguł, które dziś obowiązują."),
        TaxAmount("TaxNew", "Podatek z zestawem", 4, true, "Od początku roku, według tego zestawu."),
        TaxAmount("Difference", "Różnica", 5, true), TaxAmount("DueNow", "Za okres teraz", 6, true), TaxAmount("DueNew", "Za okres z zestawem", 7, true),
        new("Problem", "Uwaga", "Text", 8, true, Width: 360));

    // ADR-089 §4: Ustawienia instalacji → Pliki JPK (listy w pamięci, tylko administrator instalacji). Nazwa pola ze wzoru jest tu daną, nie nagłówkiem.
    private static TableColumn JpkText(string id, string label, int order, double width, string? hint = null, bool visible = true) => new(id, label, "Text", order, visible, Width: width, Hint: hint);
    private static TableColumn JpkSource(int order) => JpkText("Source", "Źródło wierszy", order, 230, "Skąd brać powtarzane wiersze, np. wpisy księgi. W wierszach działają nazwy danych tego źródła.");
    public static readonly TableDefinition JpkDefinitions = Rules("JpkDefinitions",
        JpkText("SystemCode", "Plik", 0, 130), JpkText("Name", "Nazwa", 1, 280), JpkText("Periods", "Obowiązuje", 2, 190),
        JpkText("State", "Stan", 3, 230, "Własna definicja ma pierwszeństwo przed wzorem programu w swoich miesiącach."), JpkText("Modes", "Kiedy się składa", 4, 260),
        JpkText("SchemaVersion", "Wersja schematu", 5, 120), new("UpdatedAt", "Zmieniono", "DateTime", 6, true, Format: "dd.MM.yyyy HH:mm", Width: 130), JpkText("UpdatedBy", "Kto", 7, 140));
    public static readonly TableDefinition JpkOwnFields = Rules("JpkOwnFields",
        JpkText("Label", "Nazwa na ekranach", 0, 240), JpkText("Place", "Miejsce", 1, 200, "Gdzie użytkownik wpisuje wartość."), JpkText("Kind", "Rodzaj", 2, 130),
        JpkText("Options", "Wartości listy", 3, 260, "Pozycje listy wyboru, rozdzielone średnikiem."), JpkText("Formula", "Nazwa w formułach", 4, 260),
        new("IsActive", "Widoczne", "Boolean", 5, true, Format: "YesNo", Width: 95, Hint: "Ukryte pole znika z formularzy i tabel, a wpisane wartości zostają."));
    public static readonly TableDefinition JpkDefinitionGeneral = Rules("JpkDefinitionGeneral",
        JpkText("Field", "Dana", 0, 260), JpkText("Value", "Wartość", 1, 300), JpkText("Description", "Opis", 2, 560));
    public static readonly TableDefinition JpkDefinitionFields = Rules("JpkDefinitionFields",
        JpkText("Path", "Pole", 0, 240, "Nazwa pola we wzorze, razem z elementami, w których leży."), JpkText("Description", "Opis z MF", 1, 300),
        new("Required", "Wymagane", "Boolean", 2, true, Format: "YesNo", Width: 95), JpkText("State", "Stan", 3, 120), JpkSource(4),
        JpkText("Value", "Wartość", 5, 320, "Nazwa danej albo formuła, np. wpis.wolna_kwota. Nazwy pokazuje „Nazwy i funkcje”."),
        JpkText("Condition", "Pod warunkiem", 6, 230, "Pole albo wiersz trafia do pliku tylko wtedy, gdy warunek jest spełniony. Puste — zawsze."),
        JpkText("Missing", "Gdy pusto", 7, 130, "Co zrobić, gdy wartości nie ma."), JpkText("Text", "Stała albo treść uwagi", 8, 220),
        JpkText("Problem", "Uwaga", 9, 320, "Co poprawić przed zatwierdzeniem."), JpkText("Type", "Rodzaj pola", 10, 180),
        new("Cut", "Skróć za długi tekst", "Boolean", 11, false, Format: "YesNo", Width: 140, Hint: "Tak — program skróci tekst do długości pola i przypomni o tym. Nie — za długi tekst wstrzymuje plik."));
    public static readonly TableDefinition JpkDefinitionChecks = Rules("JpkDefinitionChecks", RuleNumber(),
        JpkText("Condition", "Gdy", 1, 380, "Warunek, przy którym program pokaże uwagę."), JpkText("Text", "Treść uwagi", 2, 420, "Wynik formuły można wstawić w klamrach, np. {wpis.lp}."),
        new("Blocks", "Wstrzymuje plik", "Boolean", 3, true, Format: "YesNo", Width: 120), JpkSource(4));
    public static readonly TableDefinition JpkDefinitionDictionaries = Rules("JpkDefinitionDictionaries", RuleNumber(),
        JpkText("Name", "Słowniczek", 1, 200, "Nazwa używana w funkcji SŁOWNIK."), JpkText("From", "Wartość w programie", 2, 260), JpkText("To", "Wartość w pliku", 3, 260));
    public static readonly TableDefinition JpkDefinitionChanges = Rules("JpkDefinitionChanges", RuleNumber(),
        JpkText("Path", "Pole", 1, 260), JpkText("Change", "Zmiana", 2, 110), JpkText("Text", "Na czym polega", 3, 640));
    public static readonly TableDefinition JpkDefinitionTrial = Rules("JpkDefinitionTrial", RuleNumber(),
        JpkText("Kind", "Rodzaj", 1, 150), JpkText("Subject", "Pozycja", 2, 200), JpkText("Text", "Treść", 3, 700));
    public static readonly TableDefinition JpkDefinitionSchema = Rules("JpkDefinitionSchema",
        JpkText("Field", "Dana", 0, 180), JpkText("Value", "Wartość", 1, 380), JpkText("Description", "Opis", 2, 620));

    // ADR-087 §3: DOKUMENTY → Środki trwałe — środki trwałe, wartości niematerialne i wyposażenie na jednej liście (różni je status),
    // karta z częściami i odpisy miesiąca. Wszystkie listy w pamięci, sortowanie i autofiltr lokalnie.
    private static TableDefinition Assets(string id, params TableColumn[] columns) => new(id, "ViewDocuments", columns);
    private static TableColumn AssetDate(string id, string label, int order, bool visible, string? hint = null) =>
        new(id, label, "Date", order, visible, Format: "dd.MM.yyyy", Width: 105, Hint: hint);
    private static TableColumn AssetMonth(string id, string label, int order, bool visible, string? hint = null) =>
        new(id, label, "Date", order, visible, Format: "MM.yyyy", Width: 90, Hint: hint);
    private static TableColumn AssetText(string id, string label, int order, bool visible, double width, string? hint = null) =>
        new(id, label, "Text", order, visible, Width: width, Hint: hint);

    public static readonly TableDefinition AssetList = Assets("Assets",
        AssetText("InventoryNumber", "Nr inwentarzowy", 0, true, 100), AssetText("Name", "Nazwa", 1, true, 260),
        AssetText("Status", "Status", 2, true, 130, "Środek trwały, wartość niematerialna albo wyposażenie. Wyposażenie nie ma odpisów."),
        AssetText("Symbol", "KŚT", 3, true, 60, "Symbol Klasyfikacji Środków Trwałych (3 cyfry)."),
        AssetDate("AcquiredOn", "Data nabycia", 4, false), AssetDate("AcceptedOn", "Przyjęcie do używania", 5, true),
        AssetDate("EnteredOn", "Wpis do ewidencji", 6, false, "Odpisy liczą się od następnego miesiąca."),
        AssetText("Method", "Metoda", 7, true, 120), new("Rate", "Stawka %", "Decimal", 8, true, Format: "0.####", Width: 80, Hint: "Stawka roczna po uwzględnieniu współczynnika."),
        TaxAmount("InitialValue", "Wartość przy wpisie", 9, false), TaxAmount("Value", "Wartość początkowa", 10, true, "Razem z ulepszeniami i innymi zmianami wartości."),
        TaxAmount("Written", "Umorzenie", 11, true, "Suma zatwierdzonych odpisów."), TaxAmount("WrittenCost", "W tym koszt", 12, false, "Część odpisów zaliczona do kosztów podatkowych."),
        TaxAmount("Net", "Wartość netto", 13, true, "Wartość początkowa bez umorzenia."), TaxAmount("Monthly", "Najbliższy odpis", 14, true),
        AssetMonth("NextPeriod", "Odpis za", 15, true, "Najbliższy miesiąc bez zatwierdzonego odpisu."), AssetMonth("LastPeriod", "Ostatni odpis", 16, false, "Koniec amortyzacji według planu."),
        AssetText("State", "Stan", 17, true, 110), AssetText("Place", "Miejsce używania", 18, false, 160), AssetText("Person", "Osoba odpowiedzialna", 19, false, 160),
        AssetText("DocumentNumber", "Dokument nabycia", 20, false, 160), AssetText("EndKind", "Przyczyna wykreślenia", 21, false, 150), AssetDate("EndedOn", "Data wykreślenia", 22, false),
        AssetText("Problem", "Do zrobienia", 23, true, 320), AssetText("Notes", "Uwagi", 24, false, 200));

    public static readonly TableDefinition AssetItems = Assets("AssetItems",
        AssetText("Name", "Składnik wartości", 0, true, 320, "Cena, VAT nieodliczony, transport, montaż i inne wydatki do dnia przyjęcia do używania."),
        TaxAmount("Amount", "Kwota", 1, true), AssetText("DocumentNumber", "Dokument", 2, true, 200));

    public static readonly TableDefinition AssetTerms = Assets("AssetTerms",
        AssetText("FromPeriod", "Od miesiąca", 0, true, 95), AssetText("Method", "Metoda", 1, true, 190),
        new("Rate", "Stawka %", "Decimal", 2, true, Format: "0.####", Width: 80, Hint: "Stawka roczna z Wykazu, bez współczynnika."),
        new("Factor", "Współczynnik", "Decimal", 3, true, Format: "0.####", Width: 100, Hint: "Podwyższa albo obniża stawkę; 1 — bez zmiany."),
        new("Months", "Liczba miesięcy", "Integer", 4, true, Width: 100, Hint: "Okres amortyzacji przy stawce indywidualnej."),
        AssetText("Frequency", "Odpisy", 5, true, 150), AssetText("OneOffLimit", "Podstawa odpisu jednorazowego", 6, false, 300),
        TaxAmount("OneOffAmount", "Odpis jednorazowy", 7, false), AssetText("OneOffPeriod", "Miesiąc odpisu jednorazowego", 8, false, 110),
        AssetText("RestMethod", "Reszta wartości", 9, false, 150, "Metoda od następnego roku, gdy odpis jednorazowy nie objął całej wartości."),
        new("BusinessShare", "Używany w działalności %", "Decimal", 10, true, Format: "0.####", Width: 110, Hint: "Kosztem jest tylko ta część odpisu."),
        new("SeasonFrom", "Sezon od miesiąca", "Integer", 11, false, Width: 100), new("SeasonTo", "Sezon do miesiąca", "Integer", 12, false, Width: 100),
        new("SeasonFullRate", "Roczny odpis w sezonie", "Boolean", 13, false, Width: 120, Hint: "Zaznaczone: cały odpis roczny dzieli się na miesiące sezonu. Niezaznaczone: 1/12 za każdy miesiąc sezonu."),
        AssetText("Notes", "Uwagi", 14, true, 220));

    public static readonly TableDefinition AssetOpenings = Assets("AssetOpenings",
        AssetText("Period", "Do miesiąca", 0, true, 100, "Ostatni miesiąc, który obejmuje kwota — np. 12.2025 dla całego roku."),
        TaxAmount("Amount", "Suma odpisów", 1, true), TaxAmount("Cost", "W tym koszt", 2, true, "Bez części ponad limit samochodu, pokrytej dotacją albo prywatnej."));

    public static readonly TableDefinition AssetPlanRows = Assets("AssetPlan",
        AssetMonth("Period", "Miesiąc", 0, true), AssetText("Kind", "Rodzaj", 1, true, 160), TaxAmount("Amount", "Odpis", 2, true), TaxAmount("Cost", "W tym koszt", 3, true),
        TaxAmount("NotCost", "Nie koszt", 4, false), TaxAmount("Total", "Umorzenie", 5, true, "Suma odpisów po tym miesiącu."), TaxAmount("Value", "Wartość początkowa", 6, false),
        TaxAmount("Net", "Wartość netto", 7, true), new("Booked", "Zatwierdzony", "Boolean", 8, true, Width: 110), AssetText("Notes", "Uwagi", 9, true, 260));

    public static readonly TableDefinition AssetEvents = Assets("AssetEvents",
        AssetDate("Date", "Data", 0, true), AssetText("Kind", "Zdarzenie", 1, true, 220), AssetMonth("FromPeriod", "Działa od", 2, true, "Miesiąc, od którego zdarzenie zmienia odpisy."),
        AssetMonth("ToPeriod", "Do miesiąca", 3, false, "Ostatni miesiąc wstrzymania odpisów."), TaxAmount("Amount", "Kwota", 4, true),
        new("ResidualExcluded", "Reszta nie jest kosztem", "Boolean", 5, false, Width: 130), AssetText("DocumentNumber", "Dokument", 6, true, 160), AssetText("Notes", "Uwagi", 7, true, 240),
        AssetText("State", "Stan", 8, true, 110), AssetText("ActorName", "Kto zapisał", 9, false, 140), new("CreatedAt", "Kiedy zapisano", "DateTime", 10, false, Format: "dd.MM.yyyy HH:mm", Width: 130));

    public static readonly TableDefinition AssetWriteOffs = Assets("AssetWriteOffs",
        AssetMonth("Period", "Miesiąc", 0, true), AssetText("Kind", "Rodzaj", 1, true, 170), TaxAmount("Amount", "Odpis", 2, true), TaxAmount("Cost", "W tym koszt", 3, true),
        AssetText("StatementNumber", "Zestawienie", 4, true, 150));

    public static readonly TableDefinition AssetProposal = Assets("AssetProposal",
        AssetText("InventoryNumber", "Nr inwentarzowy", 0, true, 100), AssetText("Name", "Nazwa", 1, true, 280), AssetText("Kind", "Rodzaj", 2, true, 160),
        TaxAmount("Amount", "Odpis", 3, true), TaxAmount("Cost", "W tym koszt", 4, true), AssetText("Notes", "Uwagi", 5, true, 240),
        AssetText("Problem", "Dlaczego pominięty", 6, true, 380, "Środek, którego odpisu nie będzie w zestawieniu, dopóki go nie uzupełnisz."));

    public static readonly TableDefinition AssetStatements = Assets("AssetStatements",
        AssetMonth("Period", "Miesiąc", 0, true), AssetText("Kind", "Rodzaj", 1, true, 130), AssetText("Number", "Numer", 2, true, 140), TaxAmount("Amount", "Odpisy", 3, true),
        TaxAmount("Cost", "W tym koszt", 4, true), new("Count", "Liczba środków", "Integer", 5, true, Width: 100),
        new("InLedger", "Wpis w księdze", "Boolean", 6, true, Width: 110, Hint: "Zestawienie jest dokumentem i kosztem w księdze. Na ryczałcie odpisy tylko się zapisuje."),
        AssetText("Notes", "Uwagi", 7, true, 260), AssetText("ActorName", "Kto zatwierdził", 8, false, 140), new("CreatedAt", "Kiedy zatwierdzono", "DateTime", 9, false, Format: "dd.MM.yyyy HH:mm", Width: 130));

    public static readonly TableDefinition AssetStatementRows = Assets("AssetStatementRows",
        AssetText("InventoryNumber", "Nr inwentarzowy", 0, true, 100), AssetText("Name", "Nazwa", 1, true, 280), AssetMonth("Period", "Miesiąc", 2, true), AssetText("Kind", "Rodzaj", 3, true, 170),
        TaxAmount("Amount", "Odpis", 4, true), TaxAmount("Cost", "W tym koszt", 5, true));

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
        new("TotalAmount", "Wartość brutto", "Decimal", 5, true, Format: "N2", Width: 135, Hint: TotalHint),
        new("CurrencyCode", "Waluta", "Text", 6, true, Width: 70),
        new("State", "Stan", "Text", 7, true, Width: 170),
        new("MissingNet", "Nieujęta wartość netto", "Decimal", 8, true, Format: "N2", Width: 120),
        new("MissingVat", "Nieujęta kwota VAT", "Decimal", 9, true, Format: "N2", Width: 120)]);

    // ADR-069 §7.11: podpowiedzi ulgi na złe długi i korekty niezapłaconego zakupu (lista w pamięci, jak dokumenty do ujęcia).
    public static readonly TableDefinition VatBadDebtCandidates = new("VatBadDebtCandidates", "ViewDocuments", [
        new("KindSymbol", "Rodzaj", "Text", 0, true, Width: 80), new("Number", "Numer dokumentu", "Text", 1, true, Width: 180),
        new("IssueDate", "Data wystawienia", "Date", 2, true, Format: "dd.MM.yyyy", Width: 120),
        new("CounterpartyName", "Kontrahent", "Text", 3, true, Width: 240),
        new("TotalAmount", "Wartość brutto", "Decimal", 4, true, Format: "N2", Width: 135, Hint: TotalHint),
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
        new("Notes", "Uwagi", "Text", 12, true, Width: 220),
        new("OwnerShare", "Udział właściciela", "Text", 13, Width: 120), new("TaxOfficeCode", "Urząd skarbowy (PIT)", "Text", 14, Width: 220),
        new("TaxId", "NIP właściciela", "Text", 15, Width: 120)]);
    public static readonly TableDefinition ContractorBankAccounts = new("ContractorBankAccounts", "ViewContractors", [
        new("AccountNumber", "Numer rachunku", "Text", 0, true, CanHide: false, Width: 280),
        new("CurrencyCode", "Waluta", "Text", 1, true, Width: 70), new("BankName", "Bank", "Text", 2, true, Width: 200),
        new("Bic", "BIC/SWIFT", "Text", 3, true, Width: 110), new("AccountHolderName", "Właściciel", "Text", 4, Width: 200),
        new("Name", "Nazwa", "Text", 5, Width: 150), new("Validation", "Kontrola numeru", "Text", 6, true, Width: 240),
        new("IsDefault", "Domyślny", "Boolean", 7, true, Format: "YesNo", Width: 90),
        new("IsActive", "Status", "Boolean", 8, true, Format: "Activity", Width: 100), new("Notes", "Uwagi", "Text", 9, Width: 200)]);

    // ADR-092 §11.9: historia nazwy i historia zmian na karcie kontrahenta — tylko do odczytu, sortowanie i autofiltr w pamięci.
    public static readonly TableDefinition ContractorNames = new("ContractorNames", "ViewContractors", [
        new("ValidFrom", "Obowiązuje od", "Date", 0, true, Format: "dd.MM.yyyy", Width: 130),
        new("Name", "Nazwa", "Text", 1, true, CanHide: false, Width: 460),
        new("Documents", "Na dokumentach", "Integer", 2, true, Width: 150, Hint: "Liczba zapisanych dokumentów wystawionych, gdy obowiązywała ta nazwa."),
        new("IsCurrent", "Obowiązuje dziś", "Boolean", 3, true, Format: "YesNo", Width: 165)]);
    public static readonly TableDefinition ContractorChanges = new("ContractorChanges", "ViewContractors", [
        new("At", "Kiedy", "DateTime", 0, true, Format: "dd.MM.yyyy HH:mm", Width: 145),
        new("Actor", "Kto", "Text", 1, true, Width: 110),
        new("Subject", "Czego dotyczy", "Text", 2, true, Width: 210),
        new("Field", "Pole", "Text", 3, true, CanHide: false, Width: 150),
        new("Before", "Było", "Text", 4, true, Width: 175),
        new("After", "Jest", "Text", 5, true, Width: 175)]);

    // ADR-079 §13 (uwaga właściciela 2026-12-13: „tabela ma trzymać styl pozostałych”): pozycje formularza dokumentu na
    // wspólnej tabeli — kolumny do wyboru (wszystkie pola pozycji FA(3)), suwak powiększenia, autofiltr i sortowanie
    // w pamięci (pozycje jednego dokumentu), edycja w komórce szkicu dokumentu (zapis — „Zapisz” dokumentu). Kod pola FA(3)
    // tylko w dymku nagłówka (ADR-079 §11). Format ilości i ceny wynika z ustawień dokumentów firmy (§13).
    public static readonly TableDefinition DocumentLines = new("DocumentLines", "ViewDocuments", [
        new("LineNumber", "Lp.", "Integer", 0, true, Width: 50, Hint: "Numer pozycji (pole NrWierszaFa wzoru FA(3))"),
        new("LineSaleDate", "Data operacji", "Date", 1, true, Format: "dd.MM.yyyy", Width: 110,
            Hint: "Data dostawy lub wykonania usługi dla pozycji (pole P_6A wzoru FA(3)). Wpisuje się ją tylko, gdy jest inna niż w nagłówku — bez niej tabela pokazuje datę sprzedaży z nagłówka (a bez tej daty — datę wystawienia)."),
        new("Name", "Nazwa towaru lub usługi", "Text", 2, true, CanHide: false, Width: 260, Hint: "Pole P_7 wzoru FA(3)"),
        // ADR-092 §4.1: kategorie wybiera się wprost w tabeli.
        new("VatCategory", "Kategoria VAT", "Text", 3, true, Width: 160),
        new("AccountingCategory", "Kategoria księgowa", "Text", 4, true, Width: 160),
        new("Quantity", "Ilość", "Decimal", 5, true, Width: 90, Hint: "Pole P_8B wzoru FA(3)"),
        new("Unit", "J.m.", "Text", 6, true, Width: 60, Hint: "Miara (pole P_8A wzoru FA(3))"),
        new("UnitPriceNet", "Cena jedn. netto", "Decimal", 7, true, Width: 145, Hint: "Cena jednostkowa netto (pole P_9A wzoru FA(3))"),
        new("UnitPriceGross", "Cena jedn. brutto", "Decimal", 8, Width: 150, Hint: "Cena jednostkowa brutto (pole P_9B wzoru FA(3))"),
        new("VatRate", "Stawka VAT", "Text", 9, true, Width: 90, Hint: "Pole P_12 wzoru FA(3)"),
        new("NetAmount", "Wartość netto", "Decimal", 10, true, Format: "#,##0.00######", Width: 130, Hint: "Wartość całej pozycji bez VAT (pole P_11 wzoru FA(3))"),
        new("VatAmount", "Kwota VAT", "Decimal", 11, true, Format: "#,##0.00######", Width: 115, Hint: "VAT od całej pozycji (pole P_11Vat wzoru FA(3))"),
        new("GrossAmount", "Wartość brutto", "Decimal", 12, true, Format: "#,##0.00######", Width: 135, Hint: "Wartość całej pozycji z VAT (pole P_11A wzoru FA(3))"),
        new("GtuCode", "GTU", "Text", 13, Width: 80, Hint: "Oznaczenie grupy towarów i usług (pole GTU wzoru FA(3))"),
        new("ProcedureCode", "Procedura", "Text", 14, Width: 100, Hint: "Oznaczenie procedury (pole Procedura wzoru FA(3))"),
        new("Discount", "Rabat", "Decimal", 15, Format: "#,##0.00######", Width: 90, Hint: "Pole P_10 wzoru FA(3)"),
        new("ProductIndex", "Indeks", "Text", 16, Width: 100, Hint: "Pole Indeks wzoru FA(3)"),
        new("Gtin", "GTIN", "Text", 17, Width: 120, Hint: "Pole GTIN wzoru FA(3)"),
        new("Pkwiu", "PKWiU", "Text", 18, Width: 100, Hint: "Pole PKWiU wzoru FA(3)"),
        new("Cn", "CN", "Text", 19, Width: 100, Hint: "Pole CN wzoru FA(3)"),
        new("Pkob", "PKOB", "Text", 20, Width: 100, Hint: "Pole PKOB wzoru FA(3)"),
        new("OssVatRate", "Stawka OSS %", "Decimal", 21, Format: "0.######", Width: 100, Hint: "Pole P_12_XII wzoru FA(3)"),
        new("ExciseAmount", "Akcyza", "Decimal", 22, Format: "#,##0.00######", Width: 100, Hint: "Pole KwotaAkcyzy wzoru FA(3)"),
        new("Annex15", "Załącznik nr 15", "Boolean", 23, Format: "YesNo", Width: 110, Hint: "Towar lub usługa z załącznika nr 15 do ustawy (pole P_12_Zal_15 wzoru FA(3))"),
        new("IsBeforeCorrection", "Stan przed korektą", "Boolean", 24, Format: "YesNo", Width: 120, Hint: "Pole StanPrzed wzoru FA(3)"),
        new("LineUid", "Identyfikator pozycji", "Text", 25, Width: 150, Hint: "Unikalny identyfikator pozycji (pole UU_ID wzoru FA(3))"),
        new("ProductId", "Towar z kartoteki", "Text", 26, Width: 180, Hint: "Towar albo usługa z kartoteki — wybór uzupełnia puste pola pozycji")]);

    // ADR-092 §3.2: podsumowanie VAT zaznaczonego dokumentu pod listą (w pamięci).
    public static readonly TableDefinition DocumentVatSummaries = new("DocumentVatSummaries", "ViewDocuments", [
        new("VatCategory", "Kategoria VAT", "Text", 0, true, CanHide: false, Width: 300),
        new("VatRate", "Stawka VAT", "Text", 1, true, Width: 110),
        new("NetAmount", "Wartość netto", "Decimal", 2, true, Format: "#,##0.00######", Width: 130, Hint: "Przy marży — wartość sprzedaży"),
        new("VatAmount", "Kwota VAT", "Decimal", 3, true, Format: "#,##0.00######", Width: 130),
        new("VatAmountPLN", "Kwota VAT w zł", "Decimal", 4, true, Format: "#,##0.00######", Width: 130, Hint: "Dla dokumentu w walucie obcej")]);
    // ADR-049 §7.4: faktury zaliczkowe rozliczane dokumentem (szczegóły pod listą).
    public static readonly TableDefinition DocumentAdvances = new("DocumentAdvances", "ViewDocuments", [
        new("Number", "Numer faktury zaliczkowej", "Text", 0, true, CanHide: false, Width: 220),
        new("IssueDate", "Data wystawienia", "Date", 1, true, Width: 130, Hint: "Faktura końcowa jej nie podaje — data pochodzi z faktury zaliczkowej"),
        new("KsefNumber", "Numer KSeF", "Text", 2, true, Width: 290),
        new("GrossAmount", "Wartość brutto", "Decimal", 3, true, Format: "#,##0.00", Width: 130, Hint: "Z faktury zaliczkowej, bez jej późniejszych korekt"),
        new("Currency", "Waluta", "Text", 4, true, Width: 80),
        new("Source", "Faktura zaliczkowa", "Text", 5, true, Width: 330)]);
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

    // Uwaga właściciela 2026-12-13: status VAT dostawców okresu JPK (RAPORTY → Plik JPK_VAT). Lista w pamięci klienta.
    public static readonly TableDefinition VatSuppliers = new("VatSuppliers", "ViewDocuments", [
        new("Name", "Dostawca", "Text", 0, true, CanHide: false, Width: 260),
        new("Code", "Kod", "Text", 1, true, Width: 110),
        new("CountryCode", "Kraj", "Text", 2, true, Width: 60),
        new("Number", "NIP / VAT UE", "Text", 3, true, Width: 140),
        new("Entries", "Wiersze zakupu", "Integer", 4, true, Width: 90, Hint: "Liczba wierszy rejestru zakupu w miesiącach pliku, w których kontrahent jest sprzedawcą."),
        new("Registry", "Rejestr", "Text", 5, true, Width: 110, Hint: "Wykaz podatników VAT MF (polski NIP) albo VIES (numer VAT UE spoza Polski)."),
        new("Status", "Status VAT", "Text", 6, true, Width: 170),
        new("Warning", "Uwaga", "Text", 7, true, Width: 200, Hint: "Status inny niż czynny podatnik VAT, numer VAT UE nieważny albo brak odpowiedzi rejestru."),
        new("StateDate", "Stan na dzień", "Date", 8, true, Format: "dd.MM.yyyy", Width: 100),
        new("CheckedAt", "Sprawdzono", "DateTime", 9, true, Format: "dd.MM.yyyy HH:mm", Width: 130),
        new("Environment", "Środowisko", "Text", 10, true, Width: 100, Hint: "TEST i MOCK nie są urzędowym potwierdzeniem produkcyjnym."),
        new("Message", "Komunikat", "Text", 11, Width: 320),
        new("Reference", "Referencja urzędu", "Text", 12, Width: 160),
        new("Id", "ID kontrahenta", "Integer", 13, Width: 90)
    ]);

    public static TableDefinition? Find(string id) => id switch
    {
        _ when id.StartsWith(DictionaryPrefix, StringComparison.Ordinal) => DictionaryTables.GetValueOrDefault(id),
        "Contractors" => Contractors,
        "Currencies" => Currencies,
        "CurrencyRates" => CurrencyRates,
        "Documents" => Documents,
        "VatSuppliers" => VatSuppliers,
        "KsefInvoices" => KsefInvoices,
        "Users" => Users,
        "VatImports" => VatImports,
        "Declarations" => Declarations,
        "JpkLedgerRemarks" => JpkLedgerRemarks,
        "JpkLedgerChanges" => JpkLedgerChanges,
        "EuSummary" => EuSummary,
        "TaxReturn" => TaxReturn,
        "TaxCalendar" => TaxCalendar,
        "LedgerVat" => LedgerVat,
        "VatYear" => VatYear,
        "EuSummaryDocuments" => EuSummaryDocuments,
        "LegacyFindings" => LegacyFindings,
        "LegacyYears" => LegacyYears,
        "LegacyFiles" => LegacyFiles,
        "LegacyMappings" => LegacyMappings,
        "LegacyContractors" => LegacyContractors,
        "LegacyProducts" => LegacyProducts,
        "LegacyDocuments" => LegacyDocuments,
        "LegacyVatCheck" => LegacyVatCheck,
        "LegacyLedger" => LegacyLedger,
        "LegacyTaxCheck" => LegacyTaxCheck,
        "LegacyAssets" => LegacyAssets,
        "LegacyClosing" => LegacyClosing,
        "SocialContributions" => SocialContributions,
        "IncomeTaxPeriods" => IncomeTaxPeriods,
        "IncomeTaxEveryone" => IncomeTaxEveryone,
        "IncomeTaxCompany" => IncomeTaxCompany,
        "IncomeTaxAdjustments" => IncomeTaxAdjustments,
        "IncomeTaxPayments" => IncomeTaxPayments,
        "IncomeTaxUnpaid" => IncomeTaxUnpaid,
        "IncomeTaxBases" => IncomeTaxBases,
        "IncomeTaxLosses" => IncomeTaxLosses,
        "IncomeTaxHistory" => IncomeTaxHistory,
        "IncomeTaxOwn" => IncomeTaxOwn,
        "KpirEntries" => KpirEntries,
        "KpirPendingDocuments" => KpirPendingDocuments,
        "KpirInventories" => KpirInventories,
        "KpirInventoryItems" => KpirInventoryItems,
        "RevenueEntries" => RevenueEntries,
        "RevenuePendingDocuments" => RevenuePendingDocuments,
        "LumpSumPeriods" => LumpSumPeriods,
        "LumpSumEveryone" => LumpSumEveryone,
        "LumpSumCompany" => LumpSumCompany,
        "LumpSumRates" => LumpSumRates,
        "LumpSumRents" => LumpSumRents,
        "LumpSumAdjustments" => LumpSumAdjustments,
        "LumpSumPayments" => LumpSumPayments,
        "LumpSumHistory" => LumpSumHistory,
        "LumpSumOwn" => LumpSumOwn,
        "JpkDefinitions" => JpkDefinitions,
        "JpkOwnFields" => JpkOwnFields,
        "JpkDefinitionGeneral" => JpkDefinitionGeneral,
        "JpkDefinitionFields" => JpkDefinitionFields,
        "JpkDefinitionChecks" => JpkDefinitionChecks,
        "JpkDefinitionDictionaries" => JpkDefinitionDictionaries,
        "JpkDefinitionChanges" => JpkDefinitionChanges,
        "JpkDefinitionTrial" => JpkDefinitionTrial,
        "JpkDefinitionSchema" => JpkDefinitionSchema,
        "TaxRuleSets" => TaxRuleSets,
        "TaxRuleSet" => TaxRuleSet,
        "TaxRuleParameters" => TaxRuleParameters,
        "TaxRuleRates" => TaxRuleRates,
        "TaxRuleSteps" => TaxRuleSteps,
        "TaxRuleOwnData" => TaxRuleOwnData,
        "TaxRuleExamples" => TaxRuleExamples,
        "TaxRuleTrial" => TaxRuleTrial,
        "Assets" => AssetList,
        "AssetItems" => AssetItems,
        "AssetTerms" => AssetTerms,
        "AssetOpenings" => AssetOpenings,
        "AssetPlan" => AssetPlanRows,
        "AssetEvents" => AssetEvents,
        "AssetWriteOffs" => AssetWriteOffs,
        "AssetProposal" => AssetProposal,
        "AssetStatements" => AssetStatements,
        "AssetStatementRows" => AssetStatementRows,
        VatEntryTable.SaleTableId => VatSaleEntries,
        VatEntryTable.PurchaseTableId => VatPurchaseEntries,
        "VatPendingDocuments" => VatPendingDocuments,
        "VatBadDebtCandidates" => VatBadDebtCandidates,
        "ContractorAddresses" => ContractorAddresses,
        "ContractorContacts" => ContractorContacts,
        "ContractorBankAccounts" => ContractorBankAccounts,
        "ContractorNames" => ContractorNames,
        "ContractorChanges" => ContractorChanges,
        "DocumentLines" => DocumentLines,
        "DocumentVatSummaries" => DocumentVatSummaries,
        "DocumentAdvances" => DocumentAdvances,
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
