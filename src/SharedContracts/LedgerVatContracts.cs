namespace Vatowiec.SharedContracts;

// ADR-102: kontrola zgodności przychodu w księdze (albo ewidencji przychodów) ze sprzedażą w ewidencji VAT.
public static class LedgerVatStates
{
    public const string Check = "Check", Explained = "Explained", Consistent = "Consistent";
    public static string Label(string state) => state switch { Check => "do sprawdzenia", Explained => "wyjaśnione", _ => "zgodne" };
}

// Dokument miesiąca (albo wpis bez dokumentu — DocumentId puste). Ledger — przychód wpisany w miesiącu, Vat — podstawa sprzedaży w ewidencji VAT tego miesiąca.
public sealed record LedgerVatRow(string Key, int? DocumentId, string? Number, DateOnly? IssueDate, string? Counterparty, decimal Ledger, decimal Vat, string State, string Reason)
{
    public decimal Difference => Ledger - Vat;
}

// Purchases — podstawa nabyć, od których VAT nalicza firma (WNT, import usług): jest w deklaracji po stronie sprzedaży, ale nie jest przychodem.
public sealed record LedgerVatResponse(int Period, LedgerVatRow[] Rows, decimal Purchases, string[] Remarks)
{
    public decimal Ledger => Rows.Sum(x => x.Ledger);
    public decimal Vat => Rows.Sum(x => x.Vat);
}
