namespace Vatowiec.SharedContracts;

// ADR-080 §4.5: dokumenty starego programu i ich ewidencja VAT. Program planuje, do decyzji trafia tylko to, czego nie rozstrzygają dane.
public static class LegacyDocumentStates
{
    public const string Moved = "Moved";
    public const string Changed = "Changed";    // zmieniony w starym programie i w Vatowcu — wybiera użytkownik
    public const string Ready = "Ready";
    public const string Decision = "Decision";
    public const string Waiting = "Waiting";
    public const string Outside = "Outside";    // sprzed roku, od którego przenosimy
    public const string Missing = "Missing";    // przeniesiony, a w starym programie już go nie ma
    public const string Skipped = "Skipped";    // decyzja użytkownika „nie przenoś”
    public static readonly string[] All = [Moved, Ready, Decision, Waiting, Changed, Skipped, Outside, Missing];
    public static string Label(string? x) => x switch
    {
        Moved => "przeniesiony",
        Changed => "zmieniony w obu programach",
        Ready => "gotowy",
        Decision => "do decyzji",
        Waiting => "czeka",
        Skipped => "pominięty",
        Outside => "poza zakresem lat",
        Missing => "usunięty w starym programie",
        _ => x ?? ""
    };
}

public static class LegacyDocumentActions
{
    public const string Create = "Create";
    public const string Link = "Link";       // to ten sam dokument — w Vatowcu bez zmian, najwyżej brakująca ewidencja VAT
    public const string Replace = "Replace"; // treść ze starego programu zastępuje przeniesioną wcześniej
    public const string Keep = "Keep";       // zostaje treść z Vatowca
    public const string Skip = "Skip";       // dokument zostaje tylko w starym programie
}

public sealed record LegacyDocumentChoice(string Action, int? DocumentId = null);

public sealed record LegacyDocumentOption(LegacyDocumentChoice Choice, string Text);

// VatPeriod — miesiąc ewidencji VAT, Net i Vat — sumy z rejestru starego programu (w złotych). DocumentId — dokument w Vatowcu po przeniesieniu.
public sealed record LegacyDocumentRow(string Key, DateOnly? Date, string Kind, string Number, string Contractor, decimal? Amount, int? VatPeriod, decimal? Net, decimal? Vat,
    string State, LegacyDocumentChoice? Choice, LegacyDocumentChoice? Proposal, LegacyDocumentOption[] Options, string TargetText, string? Remark, bool IsDecided, int? DocumentId);

// StartYear — od którego roku przenosimy dokumenty (null — cała historia); Years — lata w danych.
public sealed record LegacyDocumentView(LegacyDocumentRow[] Rows, string PlanToken, int? StartYear, int[] Years);

// Choice = null cofa decyzję.
public sealed record LegacyDocumentDecisionWrite(string Key, LegacyDocumentChoice? Choice);

public sealed record LegacyDocumentDecisions(string? PlanToken, LegacyDocumentDecisionWrite[] Items);

public sealed record LegacyDocumentMove(string? PlanToken);

// Jedno żądanie przenosi porcję najstarszych dokumentów; Left — ile gotowych jeszcze zostało.
public sealed record LegacyDocumentMoved(int Created, int Linked, int Replaced, int Left, LegacyDocumentView View);

public sealed record LegacyStartYear(int? Year);

// Zapis jednego dokumentu w starym programie, do wglądu. Sekcja bez wierszy — stary program nie ma tam nic o tym dokumencie.
public sealed record LegacySourceField(string Label, string Value);
public sealed record LegacySourceSection(string Title, LegacySourceField[][] Rows);
public sealed record LegacySourceRecord(string Key, LegacySourceSection[] Sections);

// ADR-080 §4.8: miesiąc ewidencji VAT — stary program i Vatowiec. Old* — sumy rejestru starego programu (RVV), OldTax — podatek z jego rozliczenia miesiąca
// (PVAT; null — brak rozliczenia). New* — wiersze ewidencji Vatowca w tym miesiącu, także wpisane poza importem.
public sealed record LegacyVatCheckRow(int Period, string Register, int OldDocuments, decimal OldNet, decimal OldVat, decimal? OldTax, int NewDocuments, decimal NewNet, decimal NewVat, string? Remark)
{
    public decimal NetDifference => NewNet - OldNet;
    public decimal VatDifference => NewVat - OldVat;
    public bool IsEqual => NetDifference == 0 && VatDifference == 0;
}

// CarryPeriod, CarryForward — nadwyżka VAT do przeniesienia z ostatniego rozliczonego okresu starego programu (null — nie było).
public sealed record LegacyVatCheck(LegacyVatCheckRow[] Rows, int? CarryPeriod, decimal? CarryForward);
