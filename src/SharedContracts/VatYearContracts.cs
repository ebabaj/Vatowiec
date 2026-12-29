namespace Vatowiec.SharedContracts;

// ADR-108: zestawienie roczne VAT — ewidencja z tej chwili obok kwot zapisanej albo wysłanej deklaracji.
public static class VatYearStates
{
    public const string NoFile = "NoFile", Open = "Open", Later = "Later", Exempt = "Exempt", BeforeJpk = "BeforeJpk", Legacy = "Legacy";

    // Stan pliku (DeclarationStatuses) albo powód, dla którego pliku nie ma.
    public static string Label(string state) => state switch
    {
        NoFile => "brak pliku JPK_VAT",
        Open => "okres w toku",
        Later => "jeszcze nie rozliczany",
        Exempt => "zwolnienie z VAT",
        BeforeJpk => "przed JPK_V7",
        Legacy => "rozliczony w starym programie",
        DeclarationStatuses.Created => "wytworzony, niewysłany",
        DeclarationStatuses.Sent => "wysłany",
        DeclarationStatuses.Processing => "przetwarzany",
        DeclarationStatuses.Accepted => "przyjęty (jest UPO)",
        DeclarationStatuses.Rejected => "odrzucony",
        _ => state
    };
}

// Ewidencja VAT z tej chwili: wiersze do JPK_V7 bez faktur do paragonów, w groszach. AcquisitionsNet — nabycia, od których VAT nalicza nabywca
// (WNT, import usług i towarów, odwrotne obciążenie): ich podatek jest w OutputTax, ale to nie sprzedaż.
public sealed record VatYearAmounts(decimal SalesNet, decimal AcquisitionsNet, decimal OutputTax, decimal PurchasesNet, decimal InputTax)
{
    public decimal Difference => OutputTax - InputTax;
    public static VatYearAmounts operator +(VatYearAmounts a, VatYearAmounts b) => new(a.SalesNet + b.SalesNet, a.AcquisitionsNet + b.AcquisitionsNet,
        a.OutputTax + b.OutputTax, a.PurchasesNet + b.PurchasesNet, a.InputTax + b.InputTax);
}

// Kwoty z pliku deklaracji (pełne złote) albo z rozliczenia starego programu. InputTax — bez nadwyżki z poprzedniego okresu (PreviousSurplus).
// Puste — kwoty nie ma w źródle; program jej nie wylicza.
public sealed record VatYearDeclaration(string? Number, decimal? OutputTax, decimal? InputTax, decimal? PreviousSurplus, decimal? TaxDue, decimal? Refund, decimal? CarryForward);

// Miesiąc albo podsumowanie kwartału (Period — jego ostatni miesiąc). IsSettled — okres, za który składa się deklarację.
// NeedsReview — ewidencja różni się od pliku. Receipts i Outside — wiersze ewidencji poza sumami: faktury do paragonów i wiersze, które nie trafiają do JPK.
public sealed record VatYearRow(int Period, bool IsQuarter, bool IsSettled, VatYearAmounts? Current, string State, bool IsSubmitted, bool NeedsReview,
    VatYearDeclaration? Declaration, int Receipts, int Outside, string Note);

// Sumy roku: ewidencja — miesiące (kwartały nie liczą się drugi raz), deklaracje — okresy, które ją mają. Nadwyżek przechodzących między okresami się nie sumuje.
public sealed record VatYearTotal(VatYearAmounts? Current, decimal? OutputTax, decimal? InputTax, decimal? TaxDue, decimal? Refund, string Note);

public sealed record VatYearResponse(int Year, int[] Years, VatYearRow[] Rows, VatYearTotal Total, string[] Remarks);
