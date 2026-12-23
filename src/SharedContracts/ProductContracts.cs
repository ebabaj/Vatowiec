namespace Vatowiec.SharedContracts;

// ADR-092 §4.7 B: towar albo usługa z wartościami domyślnymi do pozycji dokumentu. Puste pole towaru uzupełnia jego grupa, a potem grupy
// nadrzędne; kategorii, stawki i GTU wyłączonych w słowniku nie podajemy.
public sealed record ProductDefaults(int Id, string? Code, string Name, string? Unit = null, string? Gtin = null, string? Pkwiu = null, string? Cn = null, string? Pkob = null,
    int? VatRateId = null, int? VatCategoryId = null, int? SaleAccountingCategoryId = null, int? PurchaseAccountingCategoryId = null, int? GtuCodeId = null)
{
    public string Label => Text(Code, Name);
    public static string Text(string? code, string name) => string.IsNullOrWhiteSpace(code) ? name : $"{code} · {name}";

    // Kategoria księgowa zależy od strony dokumentu; dokument wewnętrzny nie ma strony, więc tylko gdy obie są takie same.
    public int? AccountingCategory(string? direction) => direction switch
    {
        "Sale" => SaleAccountingCategoryId,
        "Purchase" => PurchaseAccountingCategoryId,
        _ => SaleAccountingCategoryId == PurchaseAccountingCategoryId ? SaleAccountingCategoryId : null
    };
}

// Uzupełnianie pozycji z kartoteki — wspólne dla serwera i formularza dokumentu. Wypełnionych pól nigdy nie zastępuje.
public static class ProductFill
{
    // Początek wyjaśnienia serwera, dlaczego czegoś z kartoteki nie wpisano („Pozycja 2: …”).
    public const string NotePrefix = "Pozycja ";

    // Kategorię VAT wpisuje wywołujący, bo zmienia ona też podsumowanie VAT. locked — faktura z KSeF (treść jest w KSeF): tylko kategoria księgowa.
    // rateOpen — dokument nie ma jeszcze podsumowania VAT; stawkę podaje kartoteka tylko pozycji bez kwoty VAT (z kwotą — wynika z faktury).
    public static DocumentLineData Line(DocumentLineData line, ProductDefaults product, string? direction, bool locked, bool rateOpen)
    {
        line = line with { AccountingCategoryId = line.AccountingCategoryId ?? product.AccountingCategory(direction) };
        if (locked) return line;
        if (rateOpen && line.VatRateId is null && line.VatAmount is null) line = line with { VatRateId = product.VatRateId };
        if (direction == "Sale") line = line with { GtuCodeId = line.GtuCodeId ?? product.GtuCodeId };
        // Opis z kartoteki dostaje tylko pozycja bez nazwy (nowa) — nazwana jest taka, jak na dokumencie.
        if (!string.IsNullOrWhiteSpace(line.Name)) return line;
        return line with
        {
            Name = product.Name,
            Unit = line.Unit ?? product.Unit,
            Gtin = line.Gtin ?? product.Gtin,
            Pkwiu = line.Pkwiu ?? product.Pkwiu,
            Cn = line.Cn ?? product.Cn,
            Pkob = line.Pkob ?? product.Pkob
        };
    }
}

// „Uzupełnij z kartoteki” (§4.7 B): pozycje powiązane z towarem i propozycje powiązań; niczego nie zapisuje.
public sealed record DocumentCatalogRequest(int[] DocumentIds)
{
    public const int MaxDocuments = 50;
}

// Line — miejsce pozycji od 1, ważne z RowVersion dokumentu. Match: null — pozycja jest już powiązana, inaczej podstawa propozycji
// (ProductMatches). Rate i ProductRate — tylko gdy stawka na dokumencie jest inna niż w kartotece.
public sealed record DocumentCatalogLine(int DocumentId, string RowVersion, int Line, string? Name, int ProductId, string Product, string? Match, string? Rate = null, string? ProductRate = null);

public static class ProductMatches
{
    public const string Gtin = "Gtin", Name = "Name";
}
