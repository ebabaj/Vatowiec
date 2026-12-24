using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080 §10.12: towary i usługi starego programu oraz kraj kontrahenta zatwierdzany z listy kontrahentów. Przenosi się tylko to, co zaznaczy użytkownik.
public sealed partial class LegacyImportViewModel
{
    private LegacyProductView? products;
    private LegacyProductEditor? product;
    // Pozycje zatwierdzone pod tabelą: treść, z którą zostaną przeniesione. Pamięta je ekran — do przeniesienia albo zamknięcia.
    private readonly Dictionary<string, LegacyProductTarget> approved = new(StringComparer.Ordinal);

    public LegacyProductEditor? Product => product;
    public bool HasProduct => product is not null;

    private static string TypeText(string? type) => type switch { "Goods" => "towar", "Service" => "usługa", _ => "" };
    private static string? OptionText(LegacyOption[] options, int? id) => id is null ? null : options.FirstOrDefault(o => o.Id == id)?.Text ?? $"{id}";

    private string ProductState(LegacyProductRow x) => x.State != LegacyProductStates.Moved && approved.ContainsKey(x.Key) ? "zatwierdzony" : LegacyProductStates.Label(x.State);

    private LegacyImportRow ProductRow(LegacyProductRow x) => new(x, column =>
    {
        var target = approved.GetValueOrDefault(x.Key) ?? x.Proposal;
        return column switch
        {
            "State" => ProductState(x),
            "Key" => x.Key,
            "Name" => target.Name,
            "Code" => target.Code,
            "Type" => TypeText(target.Type),
            "Unit" => target.Unit,
            "Rate" => OptionText(products!.VatRates, target.VatRateId) ?? (x.OldRate is { } rate ? $"„{rate}” — do wyboru" : null),
            "Gtu" => OptionText(products!.GtuCodes, target.GtuCodeId),
            "Active" => target.IsActive ? "tak" : "nie",
            _ => string.Join(" ", x.Questions.Select(q => q.Text).Append(x.Remark).OfType<string>()) is { Length: > 0 } text ? text : null
        };
    });

    private string ProductsFooter => products is not { } x ? "" : string.Join(" · ", LegacyProductStates.All.Select(s => (Label: LegacyProductStates.Label(s), Count: x.Rows.Count(r => r.State == s && !(s != LegacyProductStates.Moved && approved.ContainsKey(r.Key)))))
        .Append((Label: "zatwierdzony", Count: x.Rows.Count(r => r.State != LegacyProductStates.Moved && approved.ContainsKey(r.Key)))).Where(s => s.Count > 0).Select(s => $"{s.Label}: {Count(s.Count)}"))
        + (x.Rows.Length == 0 ? "Stary program nie ma towarów ani usług (poza wpisami zastępczymi)." : " · Przenoszą się tylko zaznaczone wiersze.");

    public bool CanApproveProduct => canImport && product?.CanApprove == true;

    // Zatwierdzenie odpowiada na pytania programu: pozycja z pytaniami przenosi się dopiero z treścią zatwierdzoną przez użytkownika.
    public Task ApproveProduct()
    {
        if (!CanApproveProduct) return Task.CompletedTask;
        approved[product!.Row.Key] = product.Target;
        Arrange(MarkedItems);
        report("Zatwierdzono. Pozycja przeniesie się z tą treścią po kliknięciu „Przenieś zaznaczone”.");
        return Task.CompletedTask;
    }

    private LegacyProductRow[] ProductsToMove => [.. MarkedRows<LegacyProductRow>().Where(x => x.State == LegacyProductStates.Ready || (x.State == LegacyProductStates.Decision && approved.ContainsKey(x.Key)))];
    public bool CanMoveProducts => canImport && ProductsToMove.Length > 0;

    public Task MoveProducts() => !CanMoveProducts || Batch is not { } batch || products is null ? Task.CompletedTask : run(async () =>
    {
        var items = ProductsToMove;
        var waiting = MarkedRows<LegacyProductRow>().Count(x => x.State == LegacyProductStates.Decision && !approved.ContainsKey(x.Key));
        var result = await api.MoveLegacyProducts(companyId, batch.Id, new(products!.PlanToken, [.. items.Select(x => new LegacyProductMoveItem(x.Key, approved.GetValueOrDefault(x.Key)))]));
        products = result.View;
        foreach (var x in products.Rows.Where(r => r.State == LegacyProductStates.Moved)) approved.Remove(x.Key);
        Arrange(MarkedItems);
        report($"Przeniesiono do kartoteki towarów i usług: {Count(result.Created)}."
            + (waiting > 0 ? $" Zaznaczonych „do decyzji” bez zatwierdzenia: {Count(waiting)} — sprawdź je pod tabelą i kliknij „Zatwierdź”." : ""));
    });

    // --- Kraj kontrahenta (zamiast przechodzenia do zakładki „Słowniki”) ---

    public bool CanApproveCountry => canImport && contractor?.CountryDecision is not null;

    // Odpowiednik kraju dotyczy wszystkich kontrahentów starego programu z tym samym krajem — tak jak zatwierdzenie w zakładce „Słowniki”.
    public Task ApproveCountry() => !CanApproveCountry || Batch is not { } batch ? Task.CompletedTask : run(async () =>
    {
        var (key, code) = (contractor!.Row.CountryKey!, contractor.CountryDecision!);
        var waiting = contractors?.Rows.Count(x => x.CountryKey == key) ?? 0;
        mappings = await api.SaveLegacyMappings(companyId, batch.Id, [new(LegacyMappingKinds.Country, key, new(CountryCode: code), null)]);
        (contractors, documents, vatCheck) = (null, null, null);
        ForgetLedger();
        Arrange(MarkedItems);
        report(waiting > 1 ? $"Zatwierdzono kraj {code}. Dotyczy wszystkich kontrahentów z tym krajem w starym programie: {Count(waiting)}." : $"Zatwierdzono kraj {code}.");
    });
}
