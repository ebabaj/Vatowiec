namespace Vatowiec.SharedContracts;

public sealed record DetailValues
{
    public int AddressTypeId { get; init; } = 1;
    public string? Name { get; init; }
    public string? Street { get; init; }
    public string? BuildingNo { get; init; }
    public string? ApartmentNo { get; init; }
    public string? PostalCode { get; init; }
    public string? City { get; init; }
    public string? Region { get; init; }
    public string? CountryCode { get; init; }
    // ADR-050/052: adres obowiązuje od tej daty (tylko adresy).
    public DateOnly? ValidFrom { get; init; }
    public bool IsDefault { get; init; }
    public bool IsActive { get; init; } = true;
    // ADR-067: kontakt — stanowisko ze słownika (ContactPositions), imię osobno (Name = „Nazwisko / nazwa kontaktu”),
    // data urodzenia (osoba fizyczna do JPK; dane osobowe — nie logujemy).
    public int? PositionId { get; init; }
    public string? FirstName { get; init; }
    public DateOnly? BirthDate { get; init; }
    // ADR-084 §5.1: kontakt „Właściciel” — urząd skarbowy (PIT) i udział z opodatkowaniem od miesiąca.
    public string? TaxOfficeCode { get; init; }
    public OwnerTaxTerms[]? OwnerTerms { get; init; }
    // ADR-101: NIP właściciela — do numeru jego mikrorachunku podatkowego.
    public string? TaxId { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Notes { get; init; }
    public string? AccountNumber { get; init; }
    public string? BankName { get; init; }
    public string? Bic { get; init; }
    public string? CurrencyCode { get; init; }
    public string? AccountHolderName { get; init; }
}

public sealed record DetailWriteRequest(int Id, DetailValues Data, string? RowVersion = null,
    Guid? OperationId = null, bool AcceptWarning = false, string? WarningHash = null);
public sealed record DetailResponse(int Id, Guid CompanyId, int ContractorId, string Kind, DetailValues Data, string RowVersion)
{
    public BankAccountValidationResponse? BankValidation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? AddressTypeName { get; init; }
    public override string ToString() => Kind switch
    {
        "addresses" => $"{AddressTypeName ?? "Adres"} · {Data.Name ?? Data.Street} · {Data.City} · {(Data.IsDefault ? "preferowany" : "")} · {(Data.IsActive ? "aktywny" : "nieaktywny")}"
            + (Data.ValidFrom is { } from ? $" · obowiązuje od {from:yyyy-MM-dd}" : ""),
        "contacts" => $"{(Data.FirstName is null ? "" : Data.FirstName + " ")}{Data.Name} · {Data.Email} · {PhoneNumberService.FormatForDisplay(Data.Phone)} · {Data.City}",
        _ => $"{Data.Name ?? Data.BankName ?? "Rachunek"} · {Data.AccountNumber} · {Data.CurrencyCode ?? "bez waluty"} · {(Data.IsDefault ? "domyślny" : "")} · {(Data.IsActive ? "aktywny" : "nieaktywny")} · {BankValidation?.Message}",
    };
}
public sealed record AddressTypeResponse(int Id, string Name)
{
    public override string ToString() => Name;
}
public sealed record AddressTypeWriteRequest(Guid OperationId, string Name);

public sealed record BankAccountValidationRequest(string AccountNumber);
public sealed record BankAccountValidationResponse(string Status, string Code, string Message,
    string NormalizedNumber, bool IsPolishNrb, string RuleVersion)
{
    public BankLookupResponse? BankLookup { get; init; }
}
public sealed record BankLookupResponse(string Status, string Message, string ClearingNumber,
    string? BankName, string[] Bics);

public static class DetailValidation
{
    public static Dictionary<string, string[]> Validate(string kind, DetailValues value, DetailValues? original = null)
    {
        var errors = new Dictionary<string, string[]>();
        void Length(string key, string? text, int max, string label, bool required = false)
        {
            if ((required && string.IsNullOrWhiteSpace(text)) || text?.Trim().Length > max)
                errors[key] = [$"{label}: {(required ? "pole wymagane; " : "")}najwyżej {max} znaków."];
        }
        Length("Name", value.Name, kind == "contacts" ? 256 : 100, kind == "contacts" ? "Nazwisko / nazwa kontaktu" : "Nazwa", kind == "contacts");
        Length("Street", value.Street, 200, "Ulica");
        Length("BuildingNo", value.BuildingNo, 20, "Numer budynku");
        Length("ApartmentNo", value.ApartmentNo, 20, "Numer lokalu");
        Length("PostalCode", value.PostalCode, 20, "Kod pocztowy");
        Length("City", value.City, 150, "Miejscowość");
        Length("Region", value.Region, 100, "Region");
        var country = value.CountryCode?.Trim();
        if (!string.IsNullOrEmpty(country) && (country.Length != 2 || country.Any(c => !char.IsAsciiLetter(c))))
            errors["CountryCode"] = ["Kraj: dwie litery albo puste pole."];
        if (kind == "addresses" && value.AddressTypeId <= 0) errors["AddressTypeId"] = ["Wybierz rodzaj adresu."];
        if (kind == "contacts")
        {
            Length("FirstName", value.FirstName, 100, "Imię");
            if (value.PositionId is <= 0) errors["PositionId"] = ["Wybierz stanowisko ze słownika albo zostaw puste."];
            if (value.BirthDate is { } born && (born.Year < 1900 || born > PolishTime.Today(TimeProvider.System)))
                errors["BirthDate"] = ["Data urodzenia: od 1900 roku do dziś."];
            if (value.TaxOfficeCode?.Trim() is { Length: > 0 } office && (office.Length != 4 || !office.All(char.IsAsciiDigit)))
                errors["TaxOfficeCode"] = ["Urząd skarbowy: wybierz z listy."];
            if (PolishNip.Digits(value.TaxId) is { } nip && !PolishNip.IsValid(nip)) errors["TaxId"] = ["NIP właściciela: 10 cyfr z poprawną cyfrą kontrolną."];
            if (OwnerTaxRules.Validate(value.OwnerTerms) is { } terms) errors["OwnerTerms"] = [terms];
            Length("Email", value.Email, 256, "E-mail");
            Length("Phone", value.Phone, 100, "Telefon");
            if (original is null || !PhoneNumberService.IsUnchanged(value.Phone, original.Phone))
            {
                var phone = PhoneNumberService.Validate(value.Phone);
                if (!phone.CanSave) errors["Phone"] = [phone.Message!];
            }
        }
        if (kind == "bank-accounts")
        {
            Length("AccountNumber", value.AccountNumber, 100, "Numer rachunku", true);
            Length("BankName", value.BankName, 200, "Nazwa banku");
            Length("Bic", value.Bic, 11, "BIC/SWIFT");
            if (value.Bic?.Any(c => c > 127) == true) errors["Bic"] = ["BIC/SWIFT: użyj znaków ASCII."];
            Length("AccountHolderName", value.AccountHolderName, 256, "Właściciel rachunku");
            var currency = value.CurrencyCode?.Trim();
            if (!string.IsNullOrEmpty(currency) && (currency.Length != 3 || currency.Any(c => !char.IsAsciiLetter(c))))
                errors["CurrencyCode"] = ["Waluta: trzy litery albo puste pole (osobna grupa bez waluty)."];
        }
        return errors;
    }
}
