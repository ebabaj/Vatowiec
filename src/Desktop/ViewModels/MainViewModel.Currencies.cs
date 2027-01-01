using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// Stabilizacja 3 (§12 krok 2): wyłącznie nawigacja do ekranu walut i kursów; stan i akcje ekranu w CurrenciesViewModel.
public sealed partial class MainViewModel
{
    private CurrenciesViewModel? currencies;
    private ScreenHost? screenHost;
    public CurrenciesViewModel? Currencies => currencies;
    public bool IsCurrencyScreen => IsWorkspace && screen == ActiveScreen.Currencies;
    public bool CanViewRates => IsWorkspace && selectedCompany?.Permissions.Contains("ViewExchangeRates") == true;

    // Usługi okna dla wydzielonych modeli ekranów (ScreenHost) — te same co dla ekranów w MainViewModel.
    private ScreenHost Host => screenHost ??= new(Run, Report, ChangedAll, () => busy, () => DiscardPrompt, RequestDiscard);

    // ADR-110 §5: dział „Waluty” Ustawień firmy — ten sam ekran walut, ale z listą działów po lewej. Modele pozostałych działów zostają w pamięci.
    private bool currenciesInSettings;
    public bool IsCompanyCurrencies => IsCurrencyScreen && currenciesInSettings;
    public string? CurrencyTitle => IsCompanyCurrencies ? "Ustawienia firmy — Waluty" : currencies?.CurrencyScreenTitle;

    private Task ShowCompanyCurrencies()
    {
        if (api == null || profile == null || !IsDataPortSettings || !CanViewRates) return Task.CompletedTask;
        Show(ActiveScreen.Currencies); currenciesInSettings = true;
        currencies = NewCurrencies(api, profile.CompanyId, true);
        return currencies.Reload();
    }

    // Przejście do innego działu i zamknięcie ustawień: najpierw pytanie o niezapisaną walutę.
    private void LeaveCompanyCurrencies(Action next)
    {
        if (busy || currencies?.CurrencyActivityPrompt == true) return;
        void Leave() { ResetCurrencyState(); Show(ActiveScreen.CompanySettings); next(); }
        if (currencies?.IsDirty == true) RequestDiscard(Leave); else Leave();
    }

    private CurrenciesViewModel NewCurrencies(IVatowiecApiClient client, Guid company, bool settings) => new(client, company, settings, Host, () => IsCurrencyScreen,
        () => selectedCompany?.Permissions.Contains("ManageCurrencies") == true,
        new(() => CurrencySort, () => CurrencyFilters), new(() => RateSort, () => RateFilters));

    public Task OpenCurrencies(bool settings = false) => Run(async () =>
    {
        if (api == null || profile == null || !CanViewRates) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenCurrencies(settings); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        ResetDataPortSettings(); Show(ActiveScreen.Currencies);
        currencies = NewCurrencies(api, profile.CompanyId, settings);
        await currencies.Reload();
    });

    public void CloseCurrencies()
    {
        if (currenciesInSettings) { LeaveCompanyCurrencies(CloseDataPortSettings); return; } // ADR-110 §2.4: „Zamknij” zamyka całe ustawienia
        if (busy || currencies?.CurrencyActivityPrompt == true) return;
        var closing = ClosingKey();
        void Close() { ResetCurrencyState(); ChangedAll(); _ = GoBack(closing); }
        if (currencies?.IsDirty == true) RequestDiscard(Close); else Close();
    }

    private void ResetCurrencyState() { Leave(ActiveScreen.Currencies); currencies = null; currenciesInSettings = false; }
}
