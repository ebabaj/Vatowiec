namespace Vatowiec.SharedContracts;

// ADR-088: pliki JPK podatku dochodowego — księga, ewidencja przychodów, środki trwałe. Wartości to kody formularzy MF.
public static class JpkLedgerKinds
{
    public const string Kpir = "JPK_PKPIR";
    public const string Revenue = "JPK_EWP";
    public const string Assets = "JPK_ST";
    public static readonly string[] All = [Kpir, Revenue, Assets];
    public static string Label(string? x) => x switch
    {
        Kpir => "Księga przychodów i rozchodów",
        Revenue => "Ewidencja przychodów (ryczałt)",
        Assets => "Środki trwałe i wartości niematerialne",
        _ => x ?? ""
    };

    // Pierwszy rok, za który JPK_ST składa się co roku (zwolnienie za lata 2026–2028: Dz.U. 2026 poz. 1695 i 1697).
    public const int FirstAnnualAssetsYear = 2029;
    // Pierwszy rok plików składanych co roku (Dz.U. 2021 poz. 2105, art. 66).
    public const int FirstAnnualYear = 2026;
}

public static class JpkLedgerText
{
    // Cel złożenia: 0 — na żądanie (wzory od 2026 r.), 1 — pierwszy raz, 2 — korekta.
    public static string Purpose(byte? purpose) => purpose == 0 ? "na żądanie urzędu" : VatRegisterText.Purpose(purpose);
}

// Wzór sprzed 2026 r.: tylko na żądanie, cel złożenia zawsze 1, potrzebny adres firmy. Rates — JPK_EWP z osobną kolumną na każdą stawkę.
// AuthData — czy bramka przyjmuje dane autoryzujące zamiast podpisu. Nowsze wzory opisują definicje (ADR-089).
public sealed record JpkLedgerForm(string Kind, int Variant, string SchemaVersion, bool AuthData, decimal[] Rates)
{
    public string SystemCode => $"{Kind} ({Variant})";
    public bool HasAssetList => Kind == JpkLedgerKinds.Revenue && Variant == 3;
}

// Wybór wzoru za okresy do 2025 r. (ADR-088 §7). Źródła: broszury MF JPK_PKPIR(2), JPK_EWP(3).
public static class JpkLedgerForms
{
    public static readonly JpkLedgerForm[] All =
    [
        new(JpkLedgerKinds.Kpir, 2, "1-0", true, []),
        new(JpkLedgerKinds.Revenue, 3, "1-1", true, [17, 15, 14, 12.5m, 12, 10, 8.5m, 5.5m, 3]),
        new(JpkLedgerKinds.Revenue, 2, "1-1", false, [17, 15, 12.5m, 10, 8.5m, 5.5m, 3]),
        new(JpkLedgerKinds.Revenue, 1, "1-0", false, [20, 17, 8.5m, 5.5m, 3, 10])
    ];

    public static JpkLedgerForm? For(string? kind, int year)
    {
        int? variant = year >= JpkLedgerKinds.FirstAnnualYear ? null : kind switch
        {
            JpkLedgerKinds.Kpir => 2,
            JpkLedgerKinds.Revenue => year >= 2022 ? 3 : year == 2021 ? 2 : 1,
            _ => null
        };
        return variant is { } v ? All.Single(x => x.Kind == kind && x.Variant == v) : null;
    }

    public static JpkLedgerForm? BySystemCode(string? code) => All.FirstOrDefault(x => x.SystemCode == code?.Trim());
}

// Dane, których program nie zna i nie zgaduje. Opening/Closing — wartość spisu z natury wpisana albo potwierdzona (0,00), gdy spisu nie ma
// w programie. AcceptPlaceholders — zgoda na słowo „brak” we wpisach bez kontrahenta. Region–PostOffice — adres firmy we wzorach sprzed 2026 r.
public sealed record JpkLedgerInput(bool CashMethod = false, decimal? InKindWages = null, decimal? Opening = null, decimal? Closing = null, bool AcceptPlaceholders = false,
    string? Region = null, string? District = null, string? Commune = null, string? PostOffice = null, OwnValue[]? Own = null);

// Plik do wyboru na ekranie: rodzaj, nazwa, kiedy się go składa (JpkModes) i pierwszy rok pliku rocznego.
public sealed record JpkLedgerChoice(string Kind, string Label, string[] Modes, int YearlyFrom);

// Okres: rok (tryb roczny; From tylko przy rozpoczęciu działalności w ciągu roku), miesiąc (Monthly, w To) albo dowolne „od–do” w jednym roku (na żądanie).
public sealed record JpkLedgerRequest(string? Kind, bool OnDemand, DateOnly? From, DateOnly? To, JpkLedgerInput? Input = null, string? CaseNumber = null,
    string? Fingerprint = null, Guid? OperationId = null, string? ComputerName = null, bool ReplaceUnsent = false, bool Monthly = false);

public static class JpkLedgerRemarkKinds
{
    public const string Blocking = "Blocking";
    public const string Reminder = "Reminder";
    public static string Label(string? x) => x switch { Blocking => "do poprawy", Reminder => "do sprawdzenia", _ => x ?? "" };
}

// Uwaga do pliku. EntryId — wpis księgi albo ewidencji przychodów, DocumentId — jego dokument, AssetId — karta środka; Subject — np. „Lp. 12, FV 5/2026”.
public sealed record JpkLedgerRemark(string Kind, string Text, string? Subject = null, int? EntryId = null, int? DocumentId = null, int? AssetId = null)
{
    public bool IsBlocking => Kind == JpkLedgerRemarkKinds.Blocking;
}

// Obliczenie dochodu roku (objaśnienia do wzoru księgi pkt 22). Advances — dochód z zapisanej zaliczki za ostatni miesiąc okresu, do porównania.
public sealed record JpkLedgerIncome(decimal Revenue, decimal Opening, decimal PurchaseGoods, decimal IncidentalCosts, decimal Closing, decimal Expenses, decimal InKindWages,
    decimal Costs, decimal Income, string? OpeningSource, string? ClosingSource, decimal? Advances = null, int? AdvancesPeriod = null);

// Różnica korekty od ostatniego złożonego pliku: „dodany”, „usunięty” albo „zmieniony” wiersz.
public sealed record JpkLedgerChange(string Change, string Text);

public sealed record JpkLedgerPreview(string Kind, string? FormLabel, bool OnDemand, DateOnly From, DateOnly To, byte Purpose, string? IncomeTaxForm, int Rows, decimal Total,
    decimal? YearWriteOffs, JpkLedgerIncome? Income, int Placeholders, bool NeedsAddress, JpkLedgerInput Input, int? CorrectsDeclarationId, string? CorrectsDocumentNumber,
    JpkLedgerChange[] Changes, int ChangeCount, int Unsent, JpkLedgerRemark[] Remarks, string? Fingerprint, string? Name = null, string? Origin = null, string[]? Areas = null,
    OwnField[]? OwnFields = null)
{
    // Część danych, z której korzysta plik (JpkDataAreas).
    public bool Uses(string area) => Areas?.Contains(area) == true;
    public bool CanGenerate => Fingerprint is not null;
}

public sealed record JpkLedgerGenerated(DeclarationResponse Declaration, string FileName, string ContentBase64, JpkLedgerRemark[] Remarks);

// Wspólne dla księgi i ewidencji przychodów: uzupełnienie kraju, nazwy i adresu kontrahenta we wpisach z kartoteki na dzień dokumentu.
public sealed record JpkCounterpartyFillRequest(string? Kind, DateOnly? From, DateOnly? To, Guid OperationId);
public sealed record JpkCounterpartyFillResult(int Filled, int Left, string[] ClosedMonths);
