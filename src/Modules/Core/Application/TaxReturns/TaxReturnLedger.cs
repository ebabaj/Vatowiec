using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record TaxReturnAddress(string? Street, string? BuildingNo, string? ApartmentNo, string? PostalCode, string? City, string? CountryCode);

public sealed record TaxReturnPerson(string? TaxId, string? FirstName, string? LastName, DateOnly? BirthDate, TaxReturnAddress Address, string? Email, string? Phone, string? TaxOfficeCode);

// Firma: IsSole — działalność jednej osoby (PIT/B część B); inaczej spółka z udziałem. SharePercent puste — udział zmienił się w roku.
public sealed record TaxReturnFirm(string? Name, string? TaxId, bool IsSole, decimal? SharePercent);

// Przychód według stawki ryczałtu: całej firmy i część podatnika.
public sealed record TaxReturnRate(decimal Rate, decimal Firm, decimal Own);

// ADR-103 §4: dane zeznania z ksiąg i z zaliczek roku. Kwoty Firm… są całej firmy, Own… — podatnika, Opening… — sprzed rozpoczęcia pracy w programie,
// Other… — z działalności poza tą firmą. Social i Health — składki do odliczenia przed ograniczeniem do dochodu. Due i Paid — 12 miesięcy; Due puste — okres wstrzymany.
public sealed record TaxReturnLedger(int Year, TaxReturnPerson Person, TaxReturnFirm Firm, bool IsQuarterly = false, bool IsSimplified = false, bool HasLedger = true,
    decimal FirmRevenue = 0, decimal FirmCosts = 0, decimal OwnRevenue = 0, decimal OwnCosts = 0, decimal OpeningRevenue = 0, decimal OpeningCosts = 0, decimal OtherRevenue = 0, decimal OtherCosts = 0,
    decimal Loss = 0, decimal Social = 0, decimal Health = 0, decimal OtherDeduction = 0, decimal UnpaidIncrease = 0, decimal UnpaidDecrease = 0,
    decimal?[]? Due = null, decimal[]? Paid = null, decimal OpeningAdvance = 0, decimal? AdvanceTax = null, TaxRuleSet? Rules = null)
{
    public TaxReturnRate[] Rates { get; init; } = [];
    // Najem prywatny według stawek po podziale progiem.
    public LumpSumAmount[] Rents { get; init; } = [];
    public string[] Problems { get; init; } = [];
    public string[] Notes { get; init; } = [];
}
