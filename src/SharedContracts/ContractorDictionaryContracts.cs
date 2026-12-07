namespace Vatowiec.SharedContracts;

// ADR-067: otwarte słowniki kartoteki kontrahentów — stanowiska kontaktu i formy działalności.
public static class ContractorDictionaries
{
    public const string ContactPositions = "contact-positions";
    public const string LegalForms = "legal-forms";
    public static readonly string[] All = [ContactPositions, LegalForms];

    public static string Label(string name) => name switch
    {
        ContactPositions => "Stanowiska / funkcje kontaktów",
        LegalForms => "Formy działalności",
        _ => name
    };

    public static string? ValidateName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 ? "Nazwa jest wymagana, najwyżej 100 znaków." : null;
}

// Code — stała pozycja programu (nieusuwalna, zawsze aktywna); InUse — używana (nie można jej usunąć).
public sealed record ContractorDictionaryItemResponse(int Id, string? Code, string Name, bool IsActive, string RowVersion, bool InUse = false)
{
    public static readonly ContractorDictionaryItemResponse None = new(0, null, "(brak)", true, "");
    public bool IsSystem => Code is not null;
    public override string ToString() => IsActive ? Name : $"{Name} (wyłączone)";
}

public sealed record ContractorDictionaryCreateRequest(Guid OperationId, string Name);
public sealed record ContractorDictionaryUpdateRequest(string Name, bool IsActive, string RowVersion);
public sealed record ContractorDictionaryDeleteRequest(string RowVersion);
