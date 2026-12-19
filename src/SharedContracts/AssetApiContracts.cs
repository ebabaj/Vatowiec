namespace Vatowiec.SharedContracts;

// ADR-087 §3, §5, §6: karta środka, zdarzenia i zestawienia odpisów w API firmy (/assets).

// Składnik wartości początkowej: cena, nieodliczony VAT, transport, montaż…
public sealed record AssetValueItem(string Name, decimal Amount, int? DocumentId = null, string? DocumentNumber = null);

// Odpisy sprzed prowadzenia kartoteki w programie: suma do miesiąca Period włącznie (np. za rok — grudzień).
public sealed record AssetOpening(int Period, decimal Amount, decimal Cost);

// Karta. Miesiąc wprowadzenia do ewidencji wynika z EnteredOn. CarLimit — limit wpisany ręcznie (np. samochody sprzed 2019 r.).
// CostInLedgerAccepted — użytkownik rozstrzygnął, że wpis faktury zakupu w księdze dotyczy innych pozycji.
public sealed record AssetData(string? InventoryNumber, string? Name, string Status = AssetStatuses.FixedAsset, string? Symbol = null, string? IntangibleKind = null,
    DateOnly? AcquiredOn = null, DateOnly? AcceptedOn = null, DateOnly? EnteredOn = null, string? AcquisitionKind = null, int? DocumentId = null, string? DocumentNumber = null,
    string? KsefNumber = null, string? AcceptanceNumber = null, string? Place = null, string? Person = null, decimal OwnershipShare = 100, string? CarKind = null,
    decimal? CarLimit = null, decimal Subsidy = 0, decimal? DeductedVat = null, bool IsNew = false, bool IsUsed = false, bool Reclassified = false,
    bool CostInLedgerAccepted = false, string? Notes = null, AssetValueItem[]? Items = null, AssetTerms[]? Terms = null, AssetOpening[]? Openings = null)
{
    public int? EntryPeriod => EnteredOn is { } x ? TablePeriods.Of(x) : null;

    // Wartość początkowa: suma składników w części odpowiadającej udziałowi we współwłasności (art. 22g ust. 11).
    public decimal InitialValue => decimal.Round((Items ?? []).Sum(x => x.Amount) * OwnershipShare / 100, 2, MidpointRounding.AwayFromZero);

    public bool IsDepreciated => Status != AssetStatuses.Equipment;

    // Błędy, których nie da się świadomie przyjąć: brak oznaczenia karty albo wartości spoza słowników i zakresów.
    public Dictionary<string, string[]> Validate(string prefix = "")
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string text) => errors[prefix + field] = [text];
        void Max(string field, string? text, int max)
        {
            if (text?.Trim().Length > max) Add(field, $"Najwyżej {max} znaków.");
        }
        if (string.IsNullOrWhiteSpace(InventoryNumber)) Add("InventoryNumber", "Podaj numer inwentarzowy.");
        if (string.IsNullOrWhiteSpace(Name)) Add("Name", "Podaj nazwę.");
        foreach (var (field, text, max) in new[]
        {
            ("InventoryNumber", InventoryNumber, 40), ("Name", Name, 256), ("DocumentNumber", DocumentNumber, 256), ("KsefNumber", KsefNumber, 64), ("AcceptanceNumber", AcceptanceNumber, 256),
            ("Place", Place, 200), ("Person", Person, 200), ("Notes", Notes, 2000)
        }) Max(field, text, max);
        if (!AssetStatuses.All.Contains(Status)) Add("Status", "Wybierz: środek trwały, wartość niematerialna albo wyposażenie.");
        if (!string.IsNullOrWhiteSpace(Symbol) && !FixedAssetClasses.IsKind(Symbol)) Add("Symbol", "Symbol KŚT ma trzy cyfry i musi być w klasyfikacji, np. 741.");
        if (IntangibleKind is not null && !IntangibleKinds.All.Contains(IntangibleKind)) Add("IntangibleKind", "Wybierz rodzaj wartości niematerialnej z listy.");
        if (AcquisitionKind is not null && !AssetAcquisitions.All.Contains(AcquisitionKind)) Add("AcquisitionKind", "Wybierz rodzaj dokumentu nabycia z listy.");
        if (CarKind is not null && !AssetCarKinds.All.Contains(CarKind)) Add("CarKind", "Wybierz rodzaj samochodu z listy.");
        if (OwnershipShare is <= 0 or > 100 || decimal.Round(OwnershipShare, 4) != OwnershipShare) Add("OwnershipShare", "Udział większy od 0 i najwyżej 100%.");
        if (CarLimit is <= 0 || !Money(CarLimit)) Add("CarLimit", "Limit większy od zera, co do grosza.");
        if (Subsidy < 0 || !Money(Subsidy)) Add("Subsidy", "Dotacja nie może być ujemna; kwota co do grosza.");
        if (DeductedVat < 0 || !Money(DeductedVat)) Add("DeductedVat", "VAT odliczony nie może być ujemny; kwota co do grosza.");
        foreach (var (field, date) in new[] { ("AcquiredOn", AcquiredOn), ("AcceptedOn", AcceptedOn), ("EnteredOn", EnteredOn) })
            if (date?.Year is < 1950 or > 9998) Add(field, "Sprawdź rok.");
        if (AcceptedOn < AcquiredOn) Add("AcceptedOn", "Przyjęcie do używania jest przed nabyciem.");
        if (EnteredOn < AcceptedOn) Add("EnteredOn", "Wprowadzenie do ewidencji jest przed przyjęciem do używania.");

        foreach (var (x, i) in (Items ?? []).Select((x, i) => (x, i)))
            if (x is null || string.IsNullOrWhiteSpace(x.Name) || x.Name.Trim().Length > 256 || x.DocumentNumber?.Length > 256 || !Money(x.Amount))
                Add($"Items[{i}]", "Składnik wartości: nazwa (do 256 znaków) i kwota co do grosza.");
        if (Items?.Length > 100) Add("Items", "Najwyżej 100 składników wartości.");

        if (!IsDepreciated)
        {
            if (Terms is { Length: > 0 }) Add("Terms", "Wyposażenie nie ma amortyzacji — zakup jest kosztem od razu.");
            if (Openings is { Length: > 0 }) Add("Openings", "Wyposażenie nie ma odpisów.");
            return errors;
        }
        var terms = Terms ?? [];
        if (terms.Length > 100) Add("Terms", "Najwyżej 100 zmian zasad.");
        for (var i = 0; i < terms.Length; i++)
        {
            var x = terms[i];
            string Field(string name) => $"Terms[{i}].{name}";
            if (x is null)
            {
                Add($"Terms[{i}]", "Brak zasad.");
                continue;
            }
            if (!ClosedPeriodAreas.IsPeriod(x.FromPeriod)) Add(Field("FromPeriod"), "Miesiąc, od którego obowiązują zasady.");
            else if (terms.Take(i).Any(t => t is not null && t.FromPeriod >= x.FromPeriod)) Add(Field("FromPeriod"), "Zmiany zasad wpisz od najwcześniejszego miesiąca, każdy miesiąc raz.");
            if (!DepreciationMethods.All.Contains(x.Method)) Add(Field("Method"), "Wybierz metodę.");
            else if (i > 0 && terms[0] is { } first && first.Method != x.Method) Add(Field("Method"), "Metodę wybiera się raz, przed pierwszym odpisem (art. 22h ust. 2).");
            if (!DepreciationFrequencies.All.Contains(x.Frequency)) Add(Field("Frequency"), "Wybierz, jak często robić odpisy.");
            if (x.Rate is <= 0 or > 100 || (x.Rate is { } rate && decimal.Round(rate, 4) != rate)) Add(Field("Rate"), "Stawka w procentach, większa od 0 i najwyżej 100.");
            if (x.Factor is <= 0 or > 10 || decimal.Round(x.Factor, 4) != x.Factor) Add(Field("Factor"), "Współczynnik większy od 0 i najwyżej 10.");
            if (x.Months is <= 0 or > 1200) Add(Field("Months"), "Liczba miesięcy od 1 do 1200.");
            if (x.OneOffLimit is not null && !OneOffLimits.All.Contains(x.OneOffLimit)) Add(Field("OneOffLimit"), "Wybierz podstawę odpisu jednorazowego.");
            if (x.OneOffAmount is <= 0 || !Money(x.OneOffAmount)) Add(Field("OneOffAmount"), "Kwota większa od zera, co do grosza.");
            if (x.OneOffPeriod is { } period && !ClosedPeriodAreas.IsPeriod(period)) Add(Field("OneOffPeriod"), "Miesiąc odpisu jednorazowego.");
            if (x.RestMethod is not (null or DepreciationMethods.Linear or DepreciationMethods.Declining)) Add(Field("RestMethod"), "Reszta wartości: liniowo albo degresywnie.");
            if (x.BusinessShare is <= 0 or > 100) Add(Field("BusinessShare"), "Część używana w działalności: większa od 0 i najwyżej 100%.");
            if ((x.SeasonFrom is null) != (x.SeasonTo is null) || x.SeasonFrom is < 1 or > 12 || x.SeasonTo is < 1 or > 12) Add(Field("SeasonFrom"), "Sezon: oba miesiące od 1 do 12 albo puste.");
            Max(Field("Notes"), x.Notes, 500);
        }
        foreach (var (x, i) in (Openings ?? []).Select((x, i) => (x, i)))
        {
            if (x is null || !ClosedPeriodAreas.IsPeriod(x.Period) || x.Amount <= 0 || x.Cost < 0 || x.Cost > x.Amount || !Money(x.Amount) || !Money(x.Cost))
                Add($"Openings[{i}]", "Dotychczasowe odpisy: miesiąc, suma większa od zera i część będąca kosztem (nie większa od sumy).");
            else if (Openings!.Take(i).Any(o => o?.Period == x.Period)) Add($"Openings[{i}]", "Ten okres jest wpisany drugi raz.");
            else if (x.Period < EntryPeriod) Add($"Openings[{i}]", "Odpisy są przed wprowadzeniem do ewidencji.");
        }
        if (errors.Count == 0 && (Openings ?? []).Sum(x => x.Amount) is > 0 and var sum && sum > InitialValue) Add("Openings", "Dotychczasowe odpisy są większe od wartości początkowej.");
        return errors;
    }

    internal static bool Money(decimal? x) => x is not { } v || (decimal.Round(v, 2) == v && Math.Abs(v) < 10_000_000_000_000m);
}

// Wiersz listy środków. Monthly — najbliższy odpis, Written — umorzenie, NextPeriod — najbliższy miesiąc bez zatwierdzonego odpisu.
public sealed record AssetListItem(int Id, string InventoryNumber, string Name, string Status, string? Symbol, DateOnly? AcquiredOn, DateOnly? AcceptedOn, DateOnly? EnteredOn,
    string? Method, decimal? Rate, decimal InitialValue, decimal Value, decimal Written, decimal WrittenCost, decimal? Monthly, int? NextPeriod, int? LastPeriod, string State,
    string? Place, string? Person, string? DocumentNumber, int? DocumentId, string? EndKind, DateOnly? EndedOn, string? Problem, string? Notes, string RowVersion)
{
    public decimal Net => Value - Written;
}

public static class AssetStates
{
    public const string Used = "Used";
    public const string Depreciated = "Depreciated";
    public const string Ended = "Ended";
    public static string Label(string? x) => x switch { Used => "w używaniu", Depreciated => "zamortyzowany", Ended => "wykreślony", _ => x ?? "" };
}

// Zdarzenie po przyjęciu środka. FromPeriod — miesiąc, od którego działa; ToPeriod — koniec wstrzymania; Amount — zmiana wartości (przy
// odłączeniu części: o ile wartość maleje).
public sealed record AssetEventDraft(string Kind, DateOnly? Date, int? FromPeriod = null, int? ToPeriod = null, decimal? Amount = null, bool ResidualExcluded = false,
    int? DocumentId = null, string? DocumentNumber = null, string? Notes = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (!AssetEventKinds.All.Contains(Kind) || Kind == AssetEventKinds.Reversal) errors["Kind"] = ["Wybierz rodzaj zdarzenia."];
        if (Date is null || Date.Value.Year is < 1950 or > 9998) errors["Date"] = ["Podaj datę zdarzenia."];
        if (AssetEventKinds.Values.Contains(Kind))
        {
            if (Amount is null or 0 || !AssetData.Money(Amount) || (Amount < 0 && Kind != AssetEventKinds.ValueCorrection)) errors["Amount"] = ["Podaj kwotę zmiany wartości, co do grosza."];
        }
        else if (Amount is not null) errors["Amount"] = ["To zdarzenie nie zmienia wartości początkowej."];
        if (FromPeriod is { } from && !ClosedPeriodAreas.IsPeriod(from)) errors["FromPeriod"] = ["Miesiąc, od którego działa zdarzenie."];
        if (ToPeriod is { } to && (Kind != AssetEventKinds.Suspension || !ClosedPeriodAreas.IsPeriod(to) || to < Effective)) errors["ToPeriod"] = ["Ostatni miesiąc wstrzymania — nie wcześniejszy niż pierwszy."];
        if (DocumentNumber?.Length > 256) errors["DocumentNumber"] = ["Najwyżej 256 znaków."];
        if (Notes?.Length > 2000) errors["Notes"] = ["Najwyżej 2000 znaków."];
        return errors;
    }

    // Domyślnie: zmiana wartości i wstrzymanie — od następnego miesiąca, wykreślenie — miesiąc zdarzenia.
    public int Effective => AssetEventKinds.IsEnd(Kind) ? Date is { } day ? TablePeriods.Of(day) : 0
        : FromPeriod ?? (Date is { } x ? TablePeriods.Shift(TablePeriods.Of(x), 1) : 0);
}

// ReversedBy — zdarzenie cofnięte innym zdarzeniem.
public sealed record AssetEventItem(int Id, AssetEventDraft Event, int? Reverses, int? ReversedBy, string ActorName, DateTimeOffset CreatedAtUtc);

// Zapisany odpis środka z zestawieniem, do którego należy (puste — stan początkowy).
public sealed record AssetWriteOffItem(int Id, int Period, string Kind, decimal Amount, decimal Cost, int? StatementId, string? StatementNumber, int? DocumentId);

// Locked — są odpisy zatwierdzone w zestawieniach: wartość, daty i dotychczasowe zasady zmienia już tylko zdarzenie.
public sealed record AssetDetails(int Id, AssetData Data, AssetPlan Plan, string[] Warnings, string[] Info, AssetEventItem[] Events, AssetWriteOffItem[] WriteOffs, bool Locked,
    string State, string RowVersion);

// Podgląd niezapisanej karty: plan, uwagi i stawki Wykazu dla symbolu.
public sealed record AssetPreviewRequest(int? Id, AssetData? Data);
public sealed record AssetPreview(AssetPlan Plan, string[] Warnings, string[] Info, TaxRuleRate[] Rates, decimal InitialValue, Dictionary<string, string[]> Errors);

public sealed record AssetWriteRequest(AssetData? Data, string? RowVersion = null, Guid? OperationId = null, bool AcceptWarnings = false);
// Previous — wartość widziana przez użytkownika: konflikt tylko wtedy, gdy ktoś zmienił to samo pole.
public sealed record AssetFieldRequest(string Field, string? Value, string? Previous);
public sealed record AssetEventRequest(AssetEventDraft? Event, string? RowVersion, Guid OperationId, bool AcceptWarnings = false);
public sealed record AssetReversalRequest(string? Notes, string? RowVersion, Guid OperationId);

// Nowa karta: kolejny numer inwentarzowy, a przy dokumencie zakupu także dane i wartość pozycji.
public sealed record AssetDraft(AssetData Data, string[] Info);

// Odpis do zatwierdzenia. Problem — środek pominięty, z wyjaśnieniem.
public sealed record AssetProposalRow(int AssetId, string InventoryNumber, string Name, string Kind, decimal Amount, decimal Cost, string? Notes = null, string? Problem = null);

// Propozycja „Odpisów miesiąca”. InLedger — miesiąc z księgą: powstanie dokument i wpis. Token — skrót propozycji, sprawdzany przy zatwierdzeniu.
public sealed record AssetProposal(int Period, AssetProposalRow[] Rows, bool InLedger, string[] Blocking, string[] Info, string Token, string? Number, int? DocumentKindId, int? CategoryId)
{
    public decimal Amount => Rows.Where(x => x.Problem is null).Sum(x => x.Amount);
    public decimal Cost => Rows.Where(x => x.Problem is null).Sum(x => x.Cost);
}

public static class AssetStatementKinds
{
    public const string Monthly = "Monthly";
    public const string Correction = "Correction";
    public static readonly string[] All = [Monthly, Correction];
    public static string Label(string? x) => x switch { Monthly => "odpisy miesiąca", Correction => "korekta", _ => x ?? "" };
}

public sealed record AssetStatementRequest(int Period, string? Token, Guid OperationId, int? DocumentKindId = null, int? CategoryId = null);

// Korekta różnicy środka (AssetPlan.Difference) zapisana w miesiącu Period; Reason — przyczyna, trafia do opisu w księdze.
public sealed record AssetCorrectionRequest(int AssetId, int Period, string? Reason, string? RowVersion, Guid OperationId, int? DocumentKindId = null, int? CategoryId = null);

public sealed record AssetStatementRow(int AssetId, string InventoryNumber, string Name, int Period, string Kind, decimal Amount, decimal Cost);

public sealed record AssetStatementItem(int Id, int Period, string Kind, string Number, bool InLedger, decimal Amount, decimal Cost, int? DocumentId, string? Notes, string ActorName,
    DateTimeOffset CreatedAtUtc, string RowVersion, AssetStatementRow[] Rows);

public sealed record AssetDeleted(int Id);

// Kategorie księgowe i rodzaj dokumentu podpowiadane przy zestawieniu odpisów (kody słowników startowych).
public static class AssetDictionaryCodes
{
    public const string Depreciation = "AMORTYZACJA";
    public const string Purchase = "ZAKUP-ST";
    public const string NotCost = "NKUP";
    public const string DocumentKind = "PK";
}
