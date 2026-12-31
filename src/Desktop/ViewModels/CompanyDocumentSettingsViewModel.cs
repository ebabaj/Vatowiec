using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-079 §13: pole nagłówka formularza dokumentu z ptaszkiem „widoczne w nagłówku”.
public sealed class DocumentHeaderFieldChoice(DocumentHeaderField definition, bool visible) : INotifyPropertyChanged
{
    private bool visible = visible;
    public string Id => definition.Id;
    public string Label => definition.Label;
    public bool IsVisible
    {
        get => visible;
        set { if (visible == value) return; visible = value; PropertyChanged?.Invoke(this, new(nameof(IsVisible))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

// ADR-079 §13 (decyzja właściciela 2026-12-13): Ustawienia firmy → Dokumenty — miejsca po przecinku ilości i ceny oraz pola
// widoczne w nagłówku formularza dokumentu, jedno ustawienie dla wszystkich użytkowników firmy. Zależności jawne jak
// w CompanyTaxSettingsViewModel; zapis — prawo „Parametry podatkowe firmy” albo administrator instalacji (sprawdza serwer).
public sealed class CompanyDocumentSettingsViewModel(Func<Func<Task>, Task> run, Action<string> report, Func<bool> isScreenOpen, Func<bool> isBusy)
    : INotifyPropertyChanged
{
    public static readonly int[] QuantityChoices = [.. Enumerable.Range(0, DocumentHeaderFields.MaxQuantityDecimals + 1)];
    public static readonly int[] PriceChoices = [.. Enumerable.Range(0, DocumentHeaderFields.MaxPriceDecimals + 1)];
    private IVatowiecApiClient? api;
    private Guid? companyId;
    private CompanyDocumentSettingsResponse? settings;
    private SettingsSnapshot? saved;
    private int quantityDecimals = DocumentHeaderFields.DefaultDecimals, priceDecimals = DocumentHeaderFields.DefaultDecimals;

    public event PropertyChangedEventHandler? PropertyChanged;
    public DocumentHeaderFieldChoice[] Fields { get; private set; } = [];
    public bool HasSettings => isScreenOpen() && settings is not null;
    public bool CanEdit => HasSettings && !isBusy() && settings!.CanEdit;
    public bool IsDirty => saved?.IsDirty == true;
    public void Discard() { if (settings is { } value) Accept(value); ChangedAll(); }
    public string Permission => settings is null ? "Ustawień nie pobrano." : settings.CanEdit
        ? "Ustawienia obowiązują wszystkich użytkowników tej firmy. Każda zmiana trafia do historii zmian."
        : "Zmiana wymaga prawa „Parametry podatkowe firmy” albo roli administratora instalacji.";
    public int QuantityDecimals { get => quantityDecimals; set { quantityDecimals = value; Changed(); Changed(nameof(Example)); } }
    public int PriceDecimals { get => priceDecimals; set { priceDecimals = value; Changed(); Changed(nameof(Example)); } }
    // ADR-092 §11.24: stawka podpowiadana przy zakupie od polskiego dostawcy, gdy nie wynika z kartoteki towarów i usług.
    public Choice[] VatRates { get; private set; } = [];
    public Choice? DefaultPurchaseRate { get => defaultPurchaseRate; set { if (value is null) return; defaultPurchaseRate = value; Changed(); } }
    private Choice? defaultPurchaseRate;
    public string Example
    {
        get
        {
            var pl = System.Globalization.CultureInfo.GetCultureInfo("pl-PL");
            return $"Przykład: ilość {1.5m.ToString(DocumentHeaderFields.NumberFormat(quantityDecimals, DocumentHeaderFields.MaxQuantityDecimals), pl)}, " +
                $"cena {1234.5m.ToString(DocumentHeaderFields.NumberFormat(priceDecimals, DocumentHeaderFields.MaxPriceDecimals), pl)}; " +
                $"cena 0,12345 pokaże się w całości: {0.12345m.ToString(DocumentHeaderFields.NumberFormat(priceDecimals, DocumentHeaderFields.MaxPriceDecimals), pl)}.";
        }
    }

    public async Task Read(IVatowiecApiClient client, Guid company)
    {
        api = client; companyId = company; settings = null; saved?.Forget();
        try { Accept(await client.DocumentSettings(company)); }
        catch (NotSupportedException) { }
        catch (ApiException ex) when (ex.StatusCode is 403 or 404) { settings = null; }
        ChangedAll();
    }

    private void Accept(CompanyDocumentSettingsResponse value)
    {
        settings = value;
        quantityDecimals = value.QuantityDecimals; priceDecimals = value.PriceDecimals;
        VatRates = [.. value.VatRates.Where(x => x.IsActive || x.Id == value.DefaultPurchaseVatRateId).Select(x => new Choice(x.Id, x.Name is { Length: > 0 } name ? name : x.Code))];
        defaultPurchaseRate = VatRates.FirstOrDefault(x => x.Id == value.DefaultPurchaseVatRateId);
        Fields = [.. DocumentHeaderFields.All.Select(f => new DocumentHeaderFieldChoice(f, !value.HiddenFields.Contains(f.Id, StringComparer.Ordinal)))];
        foreach (var field in Fields) field.PropertyChanged += (_, _) => Changed(nameof(IsDirty));
        (saved ??= new(() => [$"{quantityDecimals}/{priceDecimals}", defaultPurchaseRate?.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture), .. Hidden()])).Accept();
    }

    private string[] Hidden() => [.. Fields.Where(f => !f.IsVisible).Select(f => f.Id)];

    // Zapis z wersją profilu firmy. Konflikt wersji przez zmianę innych parametrów (np. urzędu) — ponowienie na świeżej
    // wersji; gdy ktoś zmienił te same ustawienia dokumentów — nic nie nadpisujemy, pokazujemy jego wartości.
    public Task Save() => run(async () =>
    {
        if (!CanEdit || api is null || companyId is not { } company || settings is not { } seen) return;
        var request = new CompanyDocumentSettingsRequest(quantityDecimals, priceDecimals, Hidden(), seen.RowVersion, defaultPurchaseRate?.Id);
        try { Accept(await api.SaveDocumentSettings(company, request)); }
        catch (ApiException ex) when (ex.Code == "document_settings_stale")
        {
            var fresh = await api.DocumentSettings(company);
            if (fresh.QuantityDecimals != seen.QuantityDecimals || fresh.PriceDecimals != seen.PriceDecimals || fresh.DefaultPurchaseVatRateId != seen.DefaultPurchaseVatRateId ||
                !fresh.HiddenFields.Order().SequenceEqual(seen.HiddenFields.Order()))
            {
                Accept(fresh); ChangedAll();
                report("Ktoś w międzyczasie zmienił ustawienia dokumentów. Pokazano aktualne — niczego nie nadpisano.");
                return;
            }
            Accept(await api.SaveDocumentSettings(company, request with { RowVersion = fresh.RowVersion }));
        }
        ChangedAll();
        report("Zapisano ustawienia dokumentów firmy. Otwarte dokumenty pokażą je po ponownym otwarciu.");
    });

    public void Reset() { settings = null; saved?.Forget(); api = null; companyId = null; Fields = []; VatRates = []; defaultPurchaseRate = null; ChangedAll(); }

    internal void Refresh() => ChangedAll();
    private void ChangedAll()
    {
        foreach (var name in new[] { nameof(Fields), nameof(HasSettings), nameof(CanEdit), nameof(Permission), nameof(QuantityDecimals), nameof(PriceDecimals), nameof(Example), nameof(VatRates), nameof(DefaultPurchaseRate), nameof(IsDirty) })
            Changed(name);
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
