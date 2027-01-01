namespace Vatowiec.SharedContracts;

// ADR-112: naprawa numeru zapisanego na karcie kontrahenta, który występuje już na dokumentach.
public static class NumberRepairScopes
{
    public const string Card = "Card";         // tylko kartoteka — dokumenty zostają przy dotychczasowym numerze
    public const string All = "All";           // wszystkie dokumenty, które można poprawić
    public const string FromDate = "FromDate"; // dokumenty wystawione od wskazanego dnia
    public static readonly string[] Values = [Card, All, FromDate];

    public static string Label(string? scope) => scope switch { Card => "tylko kartoteka", All => "wszystkie dokumenty, które można poprawić", FromDate => "dokumenty od wskazanej daty", _ => "" };
}

// Classification — ten sam numer w innym polu albo z prefiksem kraju. Identifier — inny numer, czyli poprawka błędu w numerze tego samego podmiotu.
public static class NumberRepairKinds
{
    public const string Classification = "Classification";
    public const string Identifier = "Identifier";
}

// Otwarcie naprawy. Suggested — propozycja programu (numer z pola NIP z prefiksem kraju UE jako numer VAT UE); zatwierdza ją użytkownik. Kept — dokumenty, które
// po wcześniejszej naprawie zostały przy dawnym numerze.
public sealed record ContractorNumberRepairStart(string? TaxId, string? VatEuId, string? SuggestedTaxId, string? SuggestedVatEuId, int Documents, int Kept)
{
    public override string ToString() => $"ContractorNumberRepairStart {Documents} (numery chronione)";
}

// Podgląd nie wymaga PlanToken ani OperationId. SameEntity — użytkownik potwierdza, że to ten sam podmiot; Reason — ustalenie (oba przy innym numerze).
public sealed record ContractorNumberRepairRequest(string? TaxId, string? VatEuId, string Scope, DateOnly? From = null,
    string? PlanToken = null, Guid? OperationId = null, bool SameEntity = false, string? Reason = null, bool AcceptWarnings = false)
{
    public override string ToString() => $"ContractorNumberRepairRequest {Scope} (numery chronione)";
}

// Now — numer na dokumencie przed naprawą. Changes — dokument dostanie nowy numer; Why — dlaczego zostaje przy dotychczasowym.
public sealed record ContractorNumberRepairDocument(int Id, string? Symbol, string? Number, DateOnly? IssueDate, string? KsefNumber, string? Now, bool Changes, string? Why);

public sealed record ContractorNumberRepairPreview(string Kind, string? OldTaxId, string? OldVatEuId, string? NewTaxId, string? NewVatEuId,
    int Changed, int Kept, ContractorNumberRepairDocument[] Documents, string[] Consequences, string[] Warnings, string PlanToken)
{
    public override string ToString() => $"ContractorNumberRepairPreview {Kind}, {Changed}/{Changed + Kept} (numery chronione)";
}

public sealed record ContractorNumberRepairResult(int Changed, int Kept, int LedgerEntries);
