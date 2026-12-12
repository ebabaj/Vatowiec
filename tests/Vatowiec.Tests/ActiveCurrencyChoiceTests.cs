using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.Desktop.Converters;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public async Task ArchiveTransport_UsesExistingCurrencyDtoAndCompanyRouteWithoutChangingOrdinaryDictionary()
    {
        var paths = new List<string>(); var data = ActiveRateApi().CurrencyData!;
        using var client = new VatowiecApiClient(new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method); paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(Json(paths.Count == 1 ? data : data.Where(x => x.Code == "USD").ToArray()));
        }))
        { BaseAddress = new("https://localhost") });
        Assert.Equal(4, (await client.Currencies(A)).Length);
        Assert.Equal("USD", Assert.Single(await client.CurrenciesWithRates(A)).Code);
        Assert.Equal(new[] { $"/api/v1/companies/{A}/currencies", $"/api/v1/companies/{A}/currencies?withRatesOnly=true" }, paths);
    }

    private static FinanceLookups ActiveFinanceLookups() => new([
        new("PLN", "złoty", true), new("EUR", "euro", true), new("USD", "dolar", false), new("JPY", "jen", false)],
        [new(1, "TRANSFER", "Przelew", true, "AAAAAAAAAAE=")]);

    [Fact]
    public async Task FinanceCurrencyChoices_OnlyActiveForNewValuesAndSavedInactiveIsPreservedWithoutDirtyBinding()
    {
        var api = SavedFinanceApi(); api.FinanceLookupOverride = ActiveFinanceLookups();
        api.termData["Sale"] = api.termData["Sale"] with { Data = new(30, "TRANSFER", "USD") };
        api.limitData.Add(new(9, A, 4132, "Sale", "USD", 2500m, true, "AAAAAAAAAAQ="));
        using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        Assert.Equal(new[] { "", "PLN", "EUR", "USD" }, model.Card!.Finance!.TradeCurrencyChoices.Select(x => x.Code));
        var usd = model.Card!.Finance!.SelectedTradeCurrency!; Assert.False(usd.IsActive); Assert.Contains("nieaktywna", usd.ToString());
        var choices = model.Card!.Finance!.TradeCurrencyChoices;
        model.Card!.Finance!.SelectedTradeCurrency = null; model.Card!.Finance!.SelectedTradeCurrency = usd;
        Assert.Same(choices, model.Card!.Finance!.TradeCurrencyChoices); Assert.False(model.Card!.Finance!.HasFinanceChanges);
        model.Card!.Finance!.NewCreditLimit(); Assert.Equal(new[] { "PLN", "EUR" }, model.Card!.Finance!.LimitCurrencyChoices.Select(x => x.Code));
        model.Card!.Finance!.SelectedLimitCurrency = usd; Assert.Equal("", model.Card!.Finance!.CreditLimitEditor!.CurrencyCode);
        model.Card!.Finance!.SelectedCreditLimit = model.Card!.Finance!.CreditLimits.Single(); model.Card!.Finance!.EditCreditLimit();
        Assert.Equal("USD", model.Card!.Finance!.SelectedLimitCurrency!.Code); Assert.False(model.Card!.Finance!.SelectedLimitCurrency.IsActive);
        Assert.False(model.Card!.Finance!.CreditLimitEditor!.IsDirty); Assert.Equal(2500m, model.Card!.Finance!.CreditLimitEditor.Request("Sale").Amount);
        var finance = model.Card!.Finance!;
        finance.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(finance.LimitCurrencyChoices)) finance.SelectedLimitCurrency = new("PLN", "rebind", true); };
        model.Card!.Finance!.NewPaymentMethod(); model.Card!.Finance!.PaymentMethodEditor!.Name = "Testowy sposób"; await model.Card!.Finance!.SavePaymentMethod();
        Assert.Equal("USD", model.Card!.Finance!.CreditLimitEditor.CurrencyCode); Assert.False(model.Card!.Finance!.CreditLimitEditor.IsDirty);
        model.Card!.Finance!.SelectedLimitCurrency = null; Assert.Equal("USD", model.Card!.Finance!.CreditLimitEditor.CurrencyCode);
        model.Card!.Finance!.SelectedLimitCurrency = model.Card!.Finance!.LimitCurrencyChoices.Single(x => x.Code == "EUR");
        model.Card!.Finance!.SelectedLimitCurrency = usd; Assert.Equal("EUR", model.Card!.Finance!.CreditLimitEditor.CurrencyCode);
        model.Card!.Finance!.CancelCreditLimit(); Assert.True(model.DiscardPrompt); model.ConfirmDiscard();
        Assert.Equal("USD", model.Card!.Finance!.TradeTermsEditor!.CurrencyCode); Assert.False(model.Card!.Finance!.TradeTermsEditor.IsDirty);
        model.Card!.Finance!.SelectedTradeCurrency = model.Card!.Finance!.TradeCurrencyChoices.Single(x => x.Code == "EUR");
        model.Card!.Finance!.SelectedTradeCurrency = usd; Assert.Equal("EUR", model.Card!.Finance!.TradeTermsEditor.CurrencyCode);
        model.Card!.SelectedTab = 0; Assert.True(model.DiscardPrompt); model.KeepEditing();
        Assert.Equal("EUR", model.Card!.Finance!.TradeTermsEditor.CurrencyCode);
        Assert.Empty(api.TermWrites); Assert.Empty(api.Writes);
        var converter = new FinanceCurrencyLabelConverter();
        Assert.Equal("USD (nieaktywna)", converter.Convert(["USD", model.Card!.Finance!.FinanceCurrencies], typeof(string), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SavedInactiveTradeCurrency_SurvivesSavingOtherFieldsAndReopening()
    {
        var api = SavedFinanceApi(); api.FinanceLookupOverride = ActiveFinanceLookups();
        api.termData["Sale"] = api.termData["Sale"] with { Data = new(30, "TRANSFER", "USD") };
        using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        Assert.False(model.Card!.Finance!.HasUnknownTradeCodes); Assert.True(model.Card!.Finance!.CanSaveTradeTerms);
        model.Card!.Finance!.TradeTermsEditor!.Notes = "Zmieniono wyłącznie uwagi"; await model.Card!.Finance!.SaveTradeTerms();
        Assert.Equal("USD", Assert.Single(api.TermWrites).Request.Data.CurrencyCode);
        model.Card!.SelectedTab = 0; model.Card!.SelectedTab = 5;
        Assert.Equal("USD", model.Card!.Finance!.SelectedTradeCurrency!.Code); Assert.False(model.Card!.Finance!.SelectedTradeCurrency.IsActive);
        Assert.False(model.Card!.Finance!.HasFinanceChanges); Assert.False(model.DiscardPrompt);
        Assert.Empty(api.Writes);
    }

    [Fact]
    public async Task FinanceActiveCurrencyChoices_AreStableOnRefreshAndDoNotCreateFalseChanges()
    {
        var api = SavedFinanceApi(); api.FinanceLookupOverride = ActiveFinanceLookups();
        using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        Assert.Equal(new[] { "", "PLN", "EUR" }, model.Card!.Finance!.TradeCurrencyChoices.Select(x => x.Code));
        var choices = model.Card!.Finance!.TradeCurrencyChoices;
        model.Card!.Finance!.TradeTermsEditor!.Notes = "zmiana"; Assert.Same(choices, model.Card!.Finance!.TradeCurrencyChoices);
        model.Card!.Finance!.CancelTradeTerms(); model.ConfirmDiscard();
        model.Card!.Finance!.RefreshFinance(); Assert.False(model.Card!.Finance!.HasFinanceChanges); Assert.Equal("PLN", model.Card!.Finance!.SelectedTradeCurrency!.Code);
        model.Card!.Finance!.NewCreditLimit(); Assert.Same(model.Card!.Finance!.LimitCurrencyChoices, model.Card!.Finance!.LimitCurrencyChoices);
        Assert.Equal(new[] { "PLN", "EUR" }, model.Card!.Finance!.LimitCurrencyChoices.Select(x => x.Code));
        Assert.False(model.Card!.Finance!.HasFinanceChanges); Assert.Empty(api.TermWrites); Assert.Empty(api.Writes);
    }

    private static FakeApi ActiveRateApi()
    {
        var api = BulkApi(); api.CurrencyData = api.CurrencyData!.Select(x => x with { IsActive = x.Code is "PLN" or "EUR" }).ToArray();
        api.CurrenciesWithRatesData = api.CurrencyData.Where(x => x.Code == "USD").ToArray();
        api.StoredRates = [new(1, A, "USD", "NBP", "A", "001/A/NBP/2026", new(2026, 1, 2), null, 4.1m, null, null, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")];
        return api;
    }

    [Fact]
    public async Task RateChoices_ActiveEurOnlyAndArchiveFindsUsdWithoutImportOrChangingOtherFilters()
    {
        var api = ActiveRateApi(); using var model = await Open(api); await model.OpenCurrencies();
        Assert.Equal(new[] { "", "EUR" }, model.Currencies!.RateCurrencyChoices.Select(x => x.Code));
        Assert.Equal("", model.Currencies!.SelectedRateCurrency!.Code); Assert.Single(model.Currencies!.RateRows); Assert.Equal(0, api.ArchiveCurrencyReads);
        model.Currencies!.RateTableFilter = 1; model.Currencies!.RateFromFilter = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        model.Currencies!.RateToFilter = new(2026, 1, 31, 0, 0, 0, TimeSpan.Zero); model.Currencies!.RateDescending = false;
        var stable = model.Currencies!.RateCurrencyChoices; await model.Currencies!.LoadRates(); Assert.Same(stable, model.Currencies!.RateCurrencyChoices);
        await model.Currencies!.ShowInactiveCurrencies(true);
        Assert.Equal(new[] { "", "EUR", "USD" }, model.Currencies!.RateCurrencyChoices.Select(x => x.Code));
        var usd = model.Currencies!.RateCurrencyChoices.Single(x => x.Code == "USD"); Assert.Contains("nieaktywna", usd.ToString());
        model.Currencies!.SelectedRateCurrency = usd; await model.Currencies!.LoadRates();
        Assert.Equal("USD", api.LastRateQuery.Code); Assert.Equal("A", api.LastRateQuery.Table);
        Assert.Equal(new DateOnly(2026, 1, 1), api.LastRateQuery.From); Assert.Equal(new DateOnly(2026, 1, 31), api.LastRateQuery.To);
        Assert.False(api.LastRateQuery.Descending); Assert.Equal("USD", Assert.Single(model.Currencies!.RateRows).CurrencyCode);
        await model.Currencies!.ShowInactiveCurrencies(false); Assert.Equal("USD", model.Currencies!.RateCurrencyFilter!.Code);
        model.Currencies!.SelectedRateCurrency = model.Currencies!.RateCurrencyChoices[0]; await model.Currencies!.LoadRates();
        Assert.Null(api.LastRateQuery.Code); Assert.Single(model.Currencies!.RateRows);
        Assert.Equal(new[] { "", "EUR" }, model.Currencies!.RateCurrencyChoices.Select(x => x.Code));
        model.Currencies!.ShowCurrencySettings(true); Assert.Equal(4, model.Currencies!.CurrencyRows.Length); Assert.Contains(model.Currencies!.CurrencyRows, x => x.Code == "USD" && !x.IsActive);
        Assert.Empty(api.ActivityWrites);
    }

    [Fact]
    public async Task ActivityRefresh_PreservesExplicitCurrencyDateTableAndSortFiltersDuringChoiceRebinding()
    {
        var api = ActiveRateApi(); using var model = await Open(api); await model.OpenCurrencies(true);
        model.Currencies!.SelectedRateCurrency = model.Currencies!.RateCurrencyChoices.Single(x => x.Code == "EUR");
        model.Currencies!.RateTableFilter = 3; model.Currencies!.RateDescending = false;
        var date = DateTimeOffset.Now.Date; model.Currencies!.RateFromFilter = date; model.Currencies!.RateToFilter = date;
        model.Currencies!.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Vatowiec.Desktop.ViewModels.CurrenciesViewModel.RateCurrencyChoices)) { model.Currencies!.SelectedRateCurrency = model.Currencies!.RateCurrencyChoices[0]; model.Currencies!.RateCurrencyFilter = null; }
        };
        api.CurrencyData = api.CurrencyData!.Select(x => x.Code == "EUR" ? x with { IsActive = false } : x).ToArray();
        await model.Currencies!.RefreshCurrencies();
        Assert.Equal("EUR", model.Currencies!.SelectedRateCurrency!.Code); Assert.False(model.Currencies!.SelectedRateCurrency.IsActive);
        Assert.Equal("EUR", model.Currencies!.RateCurrencyFilter!.Code); Assert.Equal(3, model.Currencies!.RateTableFilter);
        Assert.Equal(date, model.Currencies!.RateFromFilter); Assert.Equal(date, model.Currencies!.RateToFilter); Assert.False(model.Currencies!.RateDescending);
        Assert.False(model.HasUnsavedChanges);
    }
}
