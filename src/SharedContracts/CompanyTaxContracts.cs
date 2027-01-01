namespace Vatowiec.SharedContracts;

// ADR-084 §11.9 i ADR-085 §5.2: widok „Cała firma” na ekranach zaliczek i ryczałtu — tylko do odczytu. Przychody i koszty pochodzą wprost z księgi albo
// ewidencji przychodów całej firmy, a zaliczki i wpłaty są sumą indywidualnych rozliczeń wspólników. Spółka sama podatku nie płaci.
public static class CompanyTaxRowKinds
{
    public const string Month = "Month";
    public const string Quarter = "Quarter";
    public const string Year = "Year";
}

// Jedna osoba w okresie wiersza. Remaining — stan na koniec okresu, razem z zaległymi; puste kwoty mają przyczynę w Problem.
public sealed record CompanyTaxPersonAmounts(string Name, string? Mode, decimal? Due, decimal Paid, decimal? Remaining, string? Problem = null);

// Miesiąc, kwartał (oznaczony ostatnim miesiącem) albo rok (oznaczony grudniem). Revenue i Costs są za okres, …ToDate — od początku roku; przy ryczałcie kosztów nie ma.
public sealed record CompanyTaxRow(int Period, string Kind, decimal? Revenue, decimal? Costs, decimal? RevenueToDate, decimal? CostsToDate, decimal? Due, decimal? Paid,
    decimal? Remaining, string State, CompanyTaxPersonAmounts[] People, string[] Blocking, string[] Info)
{
    public LumpSumAmount[] Rates { get; init; } = []; // przychody okresu według stawek ryczałtu
    public decimal? Income => Revenue - Costs;
    public decimal? IncomeToDate => RevenueToDate - CostsToDate;
}

public static class TurnoverLimitKinds
{
    public const string Books = "Books"; // księgi rachunkowe
    public const string LumpSum = "LumpSum"; // ryczałt
}

// Przychody firmy w roku wobec limitu na rok następny. Estimated — kurs z poprzedniego października, bo właściwego jeszcze nie ogłoszono.
public sealed record TurnoverLimit(string Kind, int ForYear, decimal Revenue, decimal? Euro, decimal? Rate, DateOnly? RateDate, bool Estimated, decimal? Amount,
    decimal? Percent, bool IsWarning, string Text, string Hint);

public sealed record CompanyTaxYearResponse(int Year, IncomeTaxOwner[] Owners, CompanyTaxRow[] Rows, string? Problem, string[] Info, TurnoverLimit[] Limits)
{
    public int[] Years { get; init; } = [];
}
