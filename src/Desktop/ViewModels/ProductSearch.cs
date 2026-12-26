using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.7 B: wybór towaru z kartoteki w pozycji dokumentu — szukanie po nazwie i symbolu, tylko pozycje aktywne.
public static class ProductSearch
{
    public const string Column = "ProductId";
    public const string PickMessage = "Wybierz towar z listy podpowiedzi (wpisz co najmniej 2 znaki nazwy albo symbolu).";

    // ADR-052: jawne zapisanie pozycji dokumentu w kartotece — nazwa, jednostka, stawka i kategoria VAT.
    public static async Task<CellChoice> Create(IVatowiecApiClient api, Guid companyId, string name, string? unit, string? vatRateId, string? vatCategoryId)
    {
        var values = new Dictionary<string, string?> { ["Name"] = name, ["Unit"] = unit, ["VatRateId"] = vatRateId, ["VatCategoryId"] = vatCategoryId, ["IsActive"] = "true" };
        return Choice(await api.SaveDocumentDictionaryRow(companyId, "Products", null, new DocumentDictionaryWriteRequest(values, OperationId: Guid.NewGuid())));
    }

    // Towar aktywny o dokładnie takiej nazwie — żeby ta sama pozycja nie trafiła do kartoteki drugi raz.
    public static async Task<CellChoice?> Named(IVatowiecApiClient api, Guid companyId, string name)
    {
        // Filtr i szukany tekst przyjmują najwyżej 200 znaków, nazwa pozycji może być dłuższa — całość porównujemy tutaj.
        var active = new TableFilter("IsActive", ["true"]);
        var found = await api.SearchDocumentDictionary(companyId, "Products", new(name.Length > 200 ? name[..200] : name, Limit: 100,
            Filters: name.Length > 200 ? [active] : [active, new TableFilter("Name", [name])]));
        return found.FirstOrDefault(x => string.Equals(x.Values.GetValueOrDefault("Name")?.Trim(), name, StringComparison.CurrentCultureIgnoreCase)) is { } row ? Choice(row) : null;
    }

    private static CellChoice Choice(DocumentDictionaryRow x) =>
        new(x.Id.ToString(CultureInfo.InvariantCulture), ProductDefaults.Text(x.Values.GetValueOrDefault("Code"), x.Values.GetValueOrDefault("Name") ?? $"Nr {x.Id}"));

    public static async Task<IReadOnlyList<CellChoice>> Find(IVatowiecApiClient api, Guid companyId, string text, CancellationToken token)
    {
        if (text.Trim().Length < 2) return [];
        var found = await api.SearchDocumentDictionary(companyId, "Products", new(text.Trim(), Limit: 20, Filters: [new TableFilter("IsActive", ["true"])]));
        token.ThrowIfCancellationRequested();
        return [.. found.Select(Choice)];
    }
}
