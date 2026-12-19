namespace Vatowiec.SharedContracts;

// ADR-087 §3: środki trwałe, wartości niematerialne i wyposażenie — jedna kartoteka, różni je status.

public static class AssetStatuses
{
    public const string FixedAsset = "FixedAsset";
    public const string Intangible = "Intangible";
    public const string Equipment = "Equipment";
    public static readonly string[] All = [FixedAsset, Intangible, Equipment];
    public static string Label(string? x) => x switch { FixedAsset => "Środek trwały", Intangible => "Wartość niematerialna i prawna", Equipment => "Wyposażenie", _ => x ?? "" };
}

// Rodzaj dokumentu nabycia — oznaczenia JPK_ST.
public static class AssetAcquisitions
{
    public const string Invoice = "F";
    public static readonly string[] All = [Invoice, "S", "D", "N", "W", "I"];
    public static string Label(string? x) => x switch
    {
        Invoice => "Faktura",
        "S" => "Umowa sprzedaży",
        "D" => "Darowizna",
        "N" => "Wkład niepieniężny",
        "W" => "Wytworzenie",
        "I" => "Inne",
        _ => x ?? ""
    };
}

// Wartości niematerialne: najkrótszy okres amortyzacji zależy od rodzaju (art. 22m).
public static class IntangibleKinds
{
    public const string Licence = "Licence";
    public const string Development = "Development";
    public const string Other = "Other";
    public static readonly string[] All = [Licence, Development, Other];
    public static string Label(string? x) => x switch { Licence => "Licencja albo prawo autorskie", Development => "Prace rozwojowe", Other => "Pozostałe prawa", _ => x ?? "" };
}

// Samochód osobowy: limit kosztu według napędu (art. 23 ust. 1 pkt 4). Rented — stale wynajmowany albo w leasingu u klientów (art. 23 ust. 5b): bez limitu.
public static class AssetCarKinds
{
    public const string Electric = "Electric";
    public const string LowEmission = "LowEmission";
    public const string Other = "Other";
    public const string Rented = "Rented";
    public static readonly string[] All = [Electric, LowEmission, Other, Rented];
    public static string Label(string? x) => x switch
    {
        Electric => "Osobowy elektryczny albo na wodór",
        LowEmission => "Osobowy, emisja CO₂ poniżej 50 g/km",
        Other => "Osobowy, emisja od 50 g/km",
        Rented => "Osobowy oddawany w najem (bez limitu)",
        _ => x ?? ""
    };
    public static string? Parameter(string? x) => x switch { Electric => AssetRules.ElectricCar, LowEmission => AssetRules.LowEmissionCar, Other => AssetRules.OtherCar, _ => null };
}

public static class DepreciationMethods
{
    public const string Linear = "Linear";
    public const string Individual = "Individual";
    public const string Declining = "Declining";
    public const string OneOff = "OneOff";
    public const string None = "None";
    public static readonly string[] All = [Linear, Individual, Declining, OneOff, None];
    public static string Label(string? x) => x switch
    {
        Linear => "Liniowa",
        Individual => "Liczba miesięcy (stawka indywidualna)",
        Declining => "Degresywna",
        OneOff => "Jednorazowa",
        None => "Bez amortyzacji",
        _ => x ?? ""
    };
}

public static class DepreciationFrequencies
{
    public const string Monthly = "Monthly";
    public const string Quarterly = "Quarterly";
    public const string Yearly = "Yearly";
    public static readonly string[] All = [Monthly, Quarterly, Yearly];
    public static string Label(string? x) => x switch { Monthly => "co miesiąc", Quarterly => "co kwartał", Yearly => "raz na koniec roku", _ => x ?? "" };
    // Miesiąc, w którym zapisuje się odpis za dotychczasowe miesiące.
    public static bool Posts(string? x, int month) => x switch { Quarterly => month % 3 == 0, Yearly => month == 12, _ => true };
}

// Podstawa odpisu jednorazowego — każda ma własny limit.
public static class OneOffLimits
{
    public const string LowValue = "LowValue";
    public const string DeMinimis = "DeMinimis";
    public const string New = "New";
    public static readonly string[] All = [LowValue, DeMinimis, New];
    public static string Label(string? x) => x switch
    {
        LowValue => "środek do 10 000 zł (art. 22f ust. 3)",
        DeMinimis => "mały podatnik albo rozpoczynający, pomoc de minimis (art. 22k ust. 7)",
        New => "środek fabrycznie nowy (art. 22k ust. 14)",
        _ => x ?? ""
    };
    public static string? Parameter(string? x) => x switch { LowValue => AssetRules.LowValue, DeMinimis => AssetRules.DeMinimis, New => AssetRules.NewAssets, _ => null };
}

// Zasady odpisów od miesiąca FromPeriod. Rate — stawka podstawowa z Wykazu, Factor — współczynnik; Individual używa Months. Jednorazowa:
// OneOffAmount w miesiącu OneOffPeriod, reszta od następnego roku metodą RestMethod. Sezon: odpisy tylko w miesiącach SeasonFrom–SeasonTo.
public sealed record AssetTerms(int FromPeriod, string Method, decimal? Rate = null, decimal Factor = 1, int? Months = null,
    string Frequency = DepreciationFrequencies.Monthly, string? OneOffLimit = null, decimal? OneOffAmount = null, int? OneOffPeriod = null, string? RestMethod = null,
    decimal BusinessShare = 100, int? SeasonFrom = null, int? SeasonTo = null, bool SeasonFullRate = false, string? Notes = null)
{
    // Stawka roczna po korekcie, w procentach.
    public decimal? YearlyRate => Method switch
    {
        DepreciationMethods.Individual => Months is > 0 ? 1200m / Months.Value : null,
        DepreciationMethods.None => null,
        _ => Rate * Factor
    };

    public bool InSeason(int month) => SeasonFrom is not { } from || SeasonTo is not { } to || (from <= to ? month >= from && month <= to : month >= from || month <= to);
    public int SeasonMonths => SeasonFrom is null || SeasonTo is null ? 12 : Enumerable.Range(1, 12).Count(InSeason);
}

public static class AssetEventKinds
{
    public const string Improvement = "Improvement";
    public const string Detachment = "Detachment";
    public const string Attachment = "Attachment";
    public const string ValueCorrection = "ValueCorrection";
    public const string Suspension = "Suspension";
    public const string Sale = "Sale";
    public const string Liquidation = "Liquidation";
    public const string Theft = "Theft";
    public const string Shortage = "Shortage";
    public const string PrivateUse = "PrivateUse";
    public const string Donation = "Donation";
    public const string Contribution = "Contribution";
    public const string Reversal = "Reversal";
    public static readonly string[] All =
        [Improvement, Detachment, Attachment, ValueCorrection, Suspension, Sale, Liquidation, Theft, Shortage, PrivateUse, Donation, Contribution, Reversal];
    // Zmieniają wartość początkową.
    public static readonly string[] Values = [Improvement, Detachment, Attachment, ValueCorrection];
    // Kończą odpisy.
    public static readonly string[] Ends = [Sale, Liquidation, Theft, Shortage, PrivateUse, Donation, Contribution];
    public static bool IsEnd(string? x) => Ends.Contains(x);
    // Niezamortyzowana część nie jest kosztem: nie ma przychodu firmy ani straty w działalności.
    public static bool ResidualIsCost(string? x) => x is Sale or Liquidation or Theft or Shortage;
    public static string Label(string? x) => x switch
    {
        Improvement => "Ulepszenie",
        Detachment => "Odłączenie części",
        Attachment => "Przyłączenie części",
        ValueCorrection => "Korekta wartości początkowej",
        Suspension => "Wstrzymanie odpisów",
        Sale => "Sprzedaż",
        Liquidation => "Likwidacja",
        Theft => "Kradzież",
        Shortage => "Niedobór",
        PrivateUse => "Przekazanie na cele prywatne",
        Donation => "Darowizna",
        Contribution => "Wkład niepieniężny (aport)",
        Reversal => "Cofnięcie zdarzenia",
        _ => x ?? ""
    };
    // Przyczyna wykreślenia w JPK_ST.
    public static string? JpkReason(string? x) => x switch
    {
        Sale => "S",
        Shortage => "X",
        Theft => "K",
        Donation => "D",
        Contribution => "N",
        Liquidation or PrivateUse => "I",
        _ => null
    };
}

// Rodzaj zapisanego odpisu. Opening — odpisy sprzed prowadzenia kartoteki w programie, suma za okres; Residual — część niezamortyzowana przy wykreśleniu.
public static class AssetWriteOffKinds
{
    public const string Regular = "Regular";
    public const string Opening = "Opening";
    public const string Correction = "Correction";
    public const string Residual = "Residual";
    public static readonly string[] All = [Regular, Opening, Correction, Residual];
    public static string Label(string? x) => x switch { Regular => "odpis", Opening => "stan początkowy", Correction => "korekta", Residual => "część niezamortyzowana", _ => x ?? "" };
}

// Wiersz planu: Amount — odpis, Cost — z tego koszt. Booked — zatwierdzony. Total — umorzenie po miesiącu, Value — wartość początkowa w miesiącu.
public sealed record AssetPlanRow(int Period, string Kind, decimal Amount, decimal Cost, bool Booked, decimal Value, decimal Total, string? Notes = null)
{
    public decimal Net => Value - Total;
    public decimal NotCost => Amount - Cost;
}

// Difference — ile należało odpisać do ostatniego zatwierdzonego miesiąca ponad zatwierdzone kwoty (do korekty); CostDifference — z tego koszt.
public sealed record AssetPlan(AssetPlanRow[] Rows, string[] Blocking, string[] Info, decimal Difference = 0, decimal CostDifference = 0)
{
    public decimal? Monthly => Rows.FirstOrDefault(x => !x.Booked && x.Kind == AssetWriteOffKinds.Regular)?.Amount;
    public int? LastPeriod => Rows.LastOrDefault()?.Period;
}
