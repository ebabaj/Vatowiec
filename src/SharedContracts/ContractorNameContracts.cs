namespace Vatowiec.SharedContracts;

// ADR-050: historia nazwy kontrahenta. Wpis ma datę „obowiązuje od”; nazwa na dzień to wpis
// z największą datą nie późniejszą od tego dnia. Pierwszy wpis ma datę 1900-01-01 („od zawsze”).
// Documents — na ilu zapisanych dokumentach obowiązuje ta nazwa (tylko w odczycie listy; po zapisie wpisu puste).
public sealed record ContractorNameItem(int Id, int ContractorId, DateOnly ValidFrom, string Name, bool IsCurrent, string RowVersion, int? Documents = null)
{
    public static readonly DateOnly Always = new(1900, 1, 1);
    public string ValidFromText => ValidFrom == Always ? "od zawsze" : ValidFrom.ToString("yyyy-MM-dd");
    public override string ToString() => $"{ValidFromText} · {Name}{(IsCurrent ? " · obowiązuje dziś" : "")}";
}

// Nowy wpis: OperationId, bez RowVersion. Poprawka wpisu: RowVersion, bez OperationId.
// ConfirmDocuments — użytkownik widział listę dokumentów, których dane strony się zmienią.
public sealed record ContractorNameWriteRequest(DateOnly ValidFrom, string Name, string? RowVersion = null,
    Guid? OperationId = null, bool ConfirmDocuments = false);

// Podgląd skutków zmiany: NameId pusty — nowy wpis, inaczej poprawka tego wpisu.
public sealed record ContractorNameImpactRequest(int? NameId, DateOnly ValidFrom, string Name);
public sealed record ContractorNameImpactDocument(int DocumentId, string KindSymbol, string? Number, DateOnly? IssueDate,
    string? NameBefore, string NameAfter)
{
    public override string ToString() =>
        $"{KindSymbol} {Number ?? "(bez numeru)"} · {(IssueDate is { } d ? d.ToString("yyyy-MM-dd") : "bez daty")} · {NameBefore ?? "(brak)"} → {NameAfter}";
}
public sealed record ContractorNameImpactResponse(int Count, ContractorNameImpactDocument[] Documents);

public static class ContractorNameValidation
{
    public const int MaxLength = 512;

    public static Dictionary<string, string[]> Validate(DateOnly validFrom, string? name)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxLength)
            errors["Name"] = [$"Nazwa jest wymagana i może mieć najwyżej {MaxLength} znaków."];
        if (validFrom < ContractorNameItem.Always)
            errors["ValidFrom"] = ["Data „obowiązuje od” nie może być wcześniejsza niż 1900-01-01."];
        return errors;
    }
}
