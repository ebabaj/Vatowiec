using System.Text.Json.Serialization;

namespace Vatowiec.SharedContracts;

public sealed record CompanyResponse(Guid CompanyId, string Name, string[] Permissions)
{
    [JsonIgnore]
    public bool CanViewContractors => Permissions.Contains("ViewContractors", StringComparer.Ordinal);
    [JsonIgnore]
    public bool CanEditContractors => CanViewContractors && Permissions.Contains("EditContractors", StringComparer.Ordinal);
    public override string ToString() => Name;
}

public sealed record CompanyProfileResponse(Guid CompanyId, string Name, string? Nip, string? Regon);
public sealed record ContractorResponse(int Id, Guid CompanyId, string? Code, string Name, string CountryCode,
    string? TaxId = null, bool IsActive = true, string RowVersion = "", int? ParentId = null,
    string? VatEuId = null, string? KsefIdWew = null, string? Regon = null, string? Krs = null,
    string? Bdo = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pesel = null)
{
    public override string ToString() => Code is null ? $"{Name} ({CountryCode})" : $"{Code} — {Name} ({CountryCode})";
    public RegisteredAddressResponse? RegisteredAddress { get; init; }
    public string? ParentName { get; init; }
    public DateTimeOffset? CreatedAtUtc { get; init; }
    public DateTimeOffset? UpdatedAtUtc { get; init; }
    // ADR-062: kontrahent występuje na dokumentach (numery tożsamości zablokowane) i stałe ostrzeżenia numerów
    // (pole → komunikat, np. błędna suma kontrolna NIP) — znak ⚠ w tabeli także po ponownym wczytaniu.
    public bool HasDocuments { get; init; }
    public Dictionary<string, string>? IdentifierWarnings { get; init; }
    // ADR-067: podmiot powiązany (TP) i forma działalności (nazwa ze słownika firmy do tabeli i podglądu).
    public bool IsRelatedParty { get; init; }
    public bool VatByReceipt { get; init; }
    public int? LegalFormId { get; init; }
    public string? LegalFormName { get; init; }
    // ADR-089: wartości pól własnych — na liście, gdy ich kolumny są widoczne; null — odpowiedź ich nie zawiera.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OwnValue[]? OwnValues { get; init; }
    [JsonIgnore]
    public string RelatedPartyLabel => IsRelatedParty ? "TP" : "";
    [JsonIgnore]
    public string ActivityLabel => IsActive ? "Aktywny" : "Nieaktywny";
}
public sealed record RegisteredAddressResponse(string? Name, string? Street, string? BuildingNo, string? ApartmentNo,
    string? PostalCode, string? City, string? Region, string? CountryCode, bool IsActive, bool IsDefault);
public sealed record SessionResponse(string UserName, DateTimeOffset ExpiresAtUtc, bool IsInstallationAdministrator = false, bool MustChangePassword = false, Guid UserId = default);
public sealed record CsrfResponse(string Token, string HeaderName);
