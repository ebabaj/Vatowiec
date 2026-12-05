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
    // Pola samego kontrahenta. Adresy (historia od daty), powiązanie nadrzędne i daty — w formularzu.
    public static readonly string[] Editable =
        ["Code", "Name", "TaxId", "CountryCode", "IsActive", "VatEuId", "Regon", "Krs", "Bdo", "Pesel", "KsefIdWew"];

    public static bool IsEditable(string column) => Editable.Contains(column, StringComparer.Ordinal);

    // Bieżąca wartość pola w postaci kanonicznej (pusty tekst = null, znacznik „true”/„false”).
    public static string? Value(ContractorResponse row, string field) => TableFilters.Canonical(field switch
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
        _ => throw new ArgumentException("Tej kolumny nie można edytować w tabeli.", nameof(field))
    });

    // Pełne żądanie zapisu z jedną zmienioną wartością — wspólne reguły walidacji i ostrzeżeń formularza.
    public static ContractorWriteRequest With(ContractorResponse row, string field, string? value)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var request = new ContractorWriteRequest(row.Id, row.Code, row.Name, row.CountryCode, row.IsActive, row.RowVersion,
            ParentId: row.ParentId, TaxId: row.TaxId, VatEuId: row.VatEuId, KsefIdWew: row.KsefIdWew,
            Regon: row.Regon, Krs: row.Krs, Bdo: row.Bdo, Pesel: row.Pesel);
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
            _ => throw new ArgumentException("Tej kolumny nie można edytować w tabeli.", nameof(field))
        };
    }
}
