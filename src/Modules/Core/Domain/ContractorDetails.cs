namespace Vatowiec.Core.Domain;

public sealed class AddressType
{
    private AddressType() { }
    public AddressType(string name) => Name = EntityText.Required(name, 100, nameof(name));
    public int Id { get; private set; }
    public string Name { get; private set; } = null!;
}

public sealed class ContractorAddress
{
    private ContractorAddress() { }
    public ContractorAddress(int contractorId, int addressTypeId)
    {
        if (contractorId < 0 || addressTypeId <= 0) throw new ArgumentException("Brak kontrahenta lub rodzaju adresu.");
        ContractorId = contractorId;
        AddressTypeId = addressTypeId;
    }
    public int Id { get; private set; }
    public int ContractorId { get; private set; }
    public int AddressTypeId { get; private set; }
    public string? Name { get; set; }
    public string? Street { get; set; }
    public string? BuildingNo { get; set; }
    public string? ApartmentNo { get; set; }
    public string? PostalCode { get; set; }
    public string? City { get; set; }
    public string? Region { get; set; }
    public string? CountryCode { get; set; }
    // ADR-050/052: data, od której adres obowiązuje (np. z daty historycznej faktury). Pusta — nie wiadomo.
    public DateOnly? ValidFrom { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; private set; } = [];

}

public sealed class ContractorBankAccount
{
    private ContractorBankAccount() { }
    public ContractorBankAccount(int contractorId, string accountNumber, string? currencyCode = null)
    {
        if (contractorId < 0) throw new ArgumentException("Brak kontrahenta.", nameof(contractorId));
        ContractorId = contractorId;
        AccountNumber = EntityText.Required(accountNumber, 100, nameof(accountNumber));
        CurrencyCode = EntityText.Optional(currencyCode, 3, nameof(currencyCode))?.ToUpperInvariant();
    }
    public int Id { get; private set; }
    public int ContractorId { get; private set; }
    public string AccountNumber { get; private set; } = null!;
    public string? BankName { get; set; }
    public string? Bic { get; set; }
    public string? CurrencyCode { get; private set; }
    public string? AccountHolderName { get; set; }
    public string? Name { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public void SetNumberAndCurrency(string accountNumber, string? currencyCode)
    {
        AccountNumber = EntityText.Required(accountNumber, 100, nameof(accountNumber));
        CurrencyCode = EntityText.Optional(currencyCode, 3, nameof(currencyCode))?.ToUpperInvariant();
    }
}

// ADR-084 §5.1: udział właściciela w zysku (ułamek) oraz jego forma opodatkowania i zaliczki od miesiąca RRRRMM
// (puste — jak firma). Zapisywane razem z kontaktem: ta sama wersja i ten sam audyt.
public sealed class ContactOwnerTerm
{
    public int FromPeriod { get; set; }
    public int ShareNumerator { get; set; }
    public int ShareDenominator { get; set; }
    public string? IncomeTaxForm { get; set; }
    public string? AdvancePayments { get; set; }
}

public sealed class ContractorContact
{
    private ContractorContact() { }
    public ContractorContact(int contractorId, string name)
    {
        if (contractorId < 0) throw new ArgumentException("Brak kontrahenta.", nameof(contractorId));
        ContractorId = contractorId;
        Name = EntityText.Required(name, 256, nameof(name));
    }
    public void Rename(string name) => Name = EntityText.Required(name, 256, nameof(name));
    public int Id { get; private set; }
    public int ContractorId { get; private set; }
    public string Name { get; private set; } = null!;
    // ADR-067: stanowisko/funkcja ze słownika ref.ContactPositions; imię osobno (Name = „Nazwisko / nazwa kontaktu”).
    public int? PositionId { get; set; }
    public string? FirstName { get; set; }
    public DateOnly? BirthDate { get; set; }
    // ADR-084 §5.1: właściciel jako podatnik PIT — urząd skarbowy i udział z opodatkowaniem od miesiąca.
    public string? TaxOfficeCode { get; set; }
    // ADR-101: NIP właściciela (10 cyfr) — jego mikrorachunek podatkowy.
    public string? TaxId { get; set; }
    public List<ContactOwnerTerm> OwnerTerms { get; private set; } = [];
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Street { get; set; }
    public string? BuildingNo { get; set; }
    public string? ApartmentNo { get; set; }
    public string? PostalCode { get; set; }
    public string? City { get; set; }
    public string? CountryCode { get; set; }
    public string? Notes { get; set; }
    public byte[] RowVersion { get; private set; } = [];
}
