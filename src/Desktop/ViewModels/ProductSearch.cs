using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.7 B: wybór towaru z kartoteki w pozycji dokumentu — szukanie po nazwie i symbolu, tylko pozycje aktywne.
public static class ProductSearch
{
    public const string Column = "ProductId";
    public const string PickMessage = "Wybierz towar z listy podpowiedzi (wpisz co najmniej 2 znaki nazwy albo symbolu).";

    public static async Task<IReadOnlyList<CellChoice>> Find(IVatowiecApiClient api, Guid companyId, string text, CancellationToken token)
    {
        if (text.Trim().Length < 2) return [];
        var found = await api.SearchDocumentDictionary(companyId, "Products", new(text.Trim(), Limit: 20, Filters: [new TableFilter("IsActive", ["true"])]));
        token.ThrowIfCancellationRequested();
        return [.. found.Select(x => new CellChoice(x.Id.ToString(CultureInfo.InvariantCulture), ProductDefaults.Text(x.Values.GetValueOrDefault("Code"), x.Values.GetValueOrDefault("Name") ?? $"Nr {x.Id}")))];
    }
}
