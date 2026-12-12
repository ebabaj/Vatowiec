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

    public Task OpenCurrencies(bool settings = false) => Run(async () =>
    {
        if (api == null || profile == null || !CanViewRates) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenCurrencies(settings); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        ResetDataPortSettings(); Show(ActiveScreen.Currencies);
        currencies = new CurrenciesViewModel(api, profile.CompanyId, settings, Host, () => IsCurrencyScreen,
            () => selectedCompany?.Permissions.Contains("ManageCurrencies") == true,
            new(() => CurrencySort, () => CurrencyFilters), new(() => RateSort, () => RateFilters));
        await currencies.Reload();
    });

    public void CloseCurrencies()
    {
        if (busy || currencies?.CurrencyActivityPrompt == true) return;
        var closing = ClosingKey();
        void Close() { ResetCurrencyState(); ChangedAll(); _ = GoBack(closing); }
        if (currencies?.IsDirty == true) RequestDiscard(Close); else Close();
    }

    private void ResetCurrencyState() { Leave(ActiveScreen.Currencies); currencies = null; }
}
