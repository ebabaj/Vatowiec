namespace Vatowiec.SharedContracts;

// ADR-053: integracja z FakturaXL — token API firmy, pobieranie miesiąca i faktury z KSeF.
public sealed record FakturaXlConfigurationResponse(Guid CompanyId, bool IsConfigured, string? RowVersion);

public sealed class SaveFakturaXlTokenRequest
{
    public string Token { get; set; } = "";
    public string? RowVersion { get; set; }
    public override string ToString() => "SaveFakturaXlTokenRequest [REDACTED]";
}

public sealed record DeleteFakturaXlTokenRequest(string? RowVersion, bool Confirm);

public sealed record FakturaXlFetchRequest(int Period, bool IncludeReceipts);

public sealed record FakturaXlFetchItem(Guid Id, int Period, bool IncludeReceipts, string Status, int Total, int Done, string? Error,
    DateTimeOffset CreatedAtUtc, string ActorName, int? ImportId);

// Action: New — nowy; Fill — jest w kartotece bez pozycji (np. z JPK_V7), zostanie uzupełniony;
// Update — zmieniony w FakturaXL, zostanie nadpisany; Same — bez zmian; Edited — poprawiony ręcznie w VATowcu;
// Present — jest w dokumentach z własną treścią albo ujęty w ewidencji; Skip — odrzucony (przyczyna w Problem).
// Question (ADR-092 §11.30) — treść dokumentu zastąpi się tylko po zgodzie, a bez niej dokument zostaje bez zmian.
public sealed record FakturaXlPreviewRow(long ExternalId, string? Number, bool IsCost, string Counterparty, DateOnly? Date, decimal? Gross,
    string? Currency, string Action, int? DocumentId, string? Problem)
{
    public ImportQuestion? Question { get; init; }
}

public sealed record FakturaXlPreview(Guid FetchId, int Period, int Sales, int Costs, FakturaXlPreviewRow[] Rows, int NewContractors,
    int Addresses, string[] Warnings)
{
    public int Count(string action) => Rows.Count(x => x.Action == action);
}

public sealed record FakturaXlKsefInvoice(long Id, string? KsefNumber, string? Number, string? Kind, string? SellerName, string? SellerTaxId,
    DateOnly? IssueDate, decimal? Net, decimal? Vat, decimal? Gross, string? Currency);

// Rodzaj kosztu w KPiR (decyzja 7): 0 — towary handlowe, 1 — pozostałe wydatki.
public sealed record FakturaXlAddToCostsRequest(int KpirKind);

public sealed record FakturaXlAddToCostsResponse(long ExternalId, int DocumentId, string? Number);

public static class FakturaXlText
{
    public static string Action(string action) => action switch
    {
        "New" => "nowy",
        "Fill" => "uzupełnienie (jest bez pozycji)",
        "Update" => "aktualizacja (zmieniony w FakturaXL)",
        "Account" => "dopisanie rachunku bankowego (treść bez zmian)",
        "Same" => "bez zmian",
        "Edited" => "poprawiony w VATowcu — program zapyta, czy zastąpić",
        "Present" => "jest już w dokumentach — program zapyta, czy zastąpić",
        "Skip" => "pominięty",
        _ => action
    };

    public static string Status(string status) => status switch
    {
        "Running" => "pobieranie trwa",
        "Ready" => "pobrane — gotowe do podglądu",
        "Failed" => "błąd",
        "Saved" => "zapisane",
        _ => status
    };
}
