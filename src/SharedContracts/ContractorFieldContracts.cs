namespace Vatowiec.SharedContracts;

// ADR-057 krok 4: zapis jednej komórki kartoteki kontrahentów. Seen — wartość, którą użytkownik
// widział przed zmianą (postać kanoniczna, jak w autofiltrze); RowVersion — wersja wiersza z listy.
public sealed record ContractorFieldWriteRequest(string Field, string? Value, string? Seen, string RowVersion)
{
    public override string ToString() => $"ContractorFieldWriteRequest {Field} (wartości chronione)";
}

// Warning — treść ostrzeżenia zapisanego świadomie (prawo AcceptWarnings); komórka dostaje znacznik.
public sealed record ContractorFieldWriteResponse(ContractorResponse Contractor, string? Warning = null);

// 409 przy konflikcie pola: wartość na serwerze, kto i kiedy ostatnio zmienił to pole (z audytu).
public sealed record ContractorFieldConflictResponse(string Field, string? Server, string? ChangedBy,
    DateTimeOffset? ChangedAtUtc, ContractorResponse Current)
{
    public override string ToString() => $"ContractorFieldConflictResponse {Field} (wartości chronione)";
}

public static class ContractorFields
{
    // Pola samego kontrahenta i (ADR-062) pola adresu rejestrowego pokazywanego w tabeli. Rodzaj adresu, data
    // „obowiązuje od”, preferencja, powiązanie nadrzędne i daty — w karcie kontrahenta.
    public static readonly string[] AddressFields =
        ["AddressName", "AddressStreet", "AddressBuildingNo", "AddressApartmentNo", "AddressPostalCode", "AddressCity", "AddressRegion", "AddressCountryCode"];

    public static readonly string[] Editable =
        ["Code", "Name", "TaxId", "CountryCode", "IsActive", "VatEuId", "Regon", "Krs", "Bdo", "Pesel", "KsefIdWew", "IsRelatedParty", "LegalForm", "VatByReceipt", .. AddressFields];

    public static bool IsAddressField(string column) => AddressFields.Contains(column, StringComparer.Ordinal);

    // Wartość pola adresu rejestrowego (kolumna tabeli → pole adresu).
    public static string? AddressValue(RegisteredAddressResponse? address, string column) => address == null ? null : column switch
    {
        "AddressName" => address.Name,
        "AddressStreet" => address.Street,
        "AddressBuildingNo" => address.BuildingNo,
        "AddressApartmentNo" => address.ApartmentNo,
        "AddressPostalCode" => address.PostalCode,
        "AddressCity" => address.City,
        "AddressRegion" => address.Region,
        "AddressCountryCode" => address.CountryCode,
        _ => throw new ArgumentException("To nie jest pole adresu.", nameof(column))
    };

    // Pozycja adresu z jedną wartością — do wspólnej walidacji długości i kraju (DetailValidation).
    public static DetailValues WithAddress(DetailValues value, string column, string? text) => column switch
    {
        "AddressName" => value with { Name = text },
        "AddressStreet" => value with { Street = text },
        "AddressBuildingNo" => value with { BuildingNo = text },
        "AddressApartmentNo" => value with { ApartmentNo = text },
        "AddressPostalCode" => value with { PostalCode = text },
        "AddressCity" => value with { City = text },
        "AddressRegion" => value with { Region = text },
        "AddressCountryCode" => value with { CountryCode = text },
        _ => throw new ArgumentException("To nie jest pole adresu.", nameof(column))
    };

    public static bool IsEditable(string column) => Editable.Contains(column, StringComparer.Ordinal);

    // Bieżąca wartość pola w postaci kanonicznej (pusty tekst = null, znacznik „true”/„false”).
    public static string? Value(ContractorResponse row, string field) => TableFilters.Canonical(IsAddressField(field)
        ? AddressValue(row.RegisteredAddress, field) : field switch
        {
            "Code" => row.Code,
            "Name" => row.Name,
            "TaxId" => row.TaxId,
            "CountryCode" => row.CountryCode,
            "IsActive" => row.IsActive,
            "VatEuId" => row.VatEuId,
            "Regon" => row.Regon,
            "Krs" => row.Krs,
            "Bdo" => row.Bdo,
            "Pesel" => row.Pesel,
            "KsefIdWew" => row.KsefIdWew,
            "IsRelatedParty" => row.IsRelatedParty,
            "VatByReceipt" => row.VatByReceipt,
            "LegalForm" => row.LegalFormName,
            _ => throw new ArgumentException("Tej kolumny nie można edytować w tabeli.", nameof(field))
        });

    // Pełne żądanie zapisu z jedną zmienioną wartością — wspólne reguły walidacji i ostrzeżeń formularza.
    public static ContractorWriteRequest With(ContractorResponse row, string field, string? value)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var request = new ContractorWriteRequest(row.Id, row.Code, row.Name, row.CountryCode, row.IsActive, row.RowVersion,
            ParentId: row.ParentId, TaxId: row.TaxId, VatEuId: row.VatEuId, KsefIdWew: row.KsefIdWew,
            Regon: row.Regon, Krs: row.Krs, Bdo: row.Bdo, Pesel: row.Pesel, IsRelatedParty: row.IsRelatedParty, LegalFormId: row.LegalFormId, VatByReceipt: row.VatByReceipt);
        return field switch
        {
            "Code" => request with { Code = text ?? "" },
            "Name" => request with { Name = text ?? "" },
            "CountryCode" => request with { CountryCode = text ?? "" },
            "IsActive" => request with { IsActive = text == "true" },
            "TaxId" => request with { TaxId = text },
            "VatEuId" => request with { VatEuId = text },
            "KsefIdWew" => request with { KsefIdWew = text },
            "Regon" => request with { Regon = text },
            "Krs" => request with { Krs = text },
            "Bdo" => request with { Bdo = text },
            "Pesel" => request with { Pesel = text },
            "IsRelatedParty" => request with { IsRelatedParty = text == "true" },
            "VatByReceipt" => request with { VatByReceipt = text == "true" },
            // ADR-067: nazwę formy działalności zamienia na Id serwer (słownik firmy).
            "LegalForm" => request,
            _ => throw new ArgumentException("Tej kolumny nie można edytować w tabeli.", nameof(field))
        };
    }
}

// ADR-062: numery tożsamości kontrahenta — NIP / nr podatkowy, IDWew, a u kontrahenta spoza Polski numer
// VAT UE (u polskiego numer VAT UE oznacza rejestrację do VAT UE, nie tożsamość). Dopóki kontrahent nie ma
// dokumentów, można je poprawić; gdy występuje na dokumencie, zmiana numeru oznacza nowy podmiot.
public static class ContractorIdentity
{
    public const string LockedCode = "contractor_identity_locked";

    public static bool IsIdentityField(string field, string? countryCode) =>
        field is "TaxId" or "KsefIdWew" || field == "VatEuId" && !string.Equals(countryCode, "PL", StringComparison.OrdinalIgnoreCase);

    public static string Label(string field) => field switch
    {
        "TaxId" => "NIP",
        "VatEuId" => "numer VAT UE",
        "KsefIdWew" => "IDWew",
        _ => field
    };

    // ADR-112: błędny zapis numeru tego samego podmiotu poprawia osobna operacja na karcie; inny podmiot to zawsze nowy kontrahent. IDWew ta operacja nie zmienia.
    public static string LockedMessage(IEnumerable<string> fields)
    {
        var all = fields.ToArray();
        return $"Kontrahent występuje na dokumentach — {string.Join(", ", all.Select(Label))} to jego tożsamość i tutaj się nie zmienia. " +
            (all.Any(x => x != "KsefIdWew") ? "Błędnie zapisany numer tego samego podmiotu poprawia „Napraw numer…” na karcie kontrahenta. " : "") +
            "Jeżeli to inny podmiot, załóż nowego kontrahenta (dokumenty zostają przy dotychczasowym).";
    }
}
