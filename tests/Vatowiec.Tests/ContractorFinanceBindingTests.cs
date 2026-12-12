using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    private static FakeApi SavedFinanceApi(bool editable = true)
    {
        var api = new FakeApi { Permissions = editable ? ["ViewProfile", "ViewContractors", "EditContractors"] : ["ViewProfile", "ViewContractors"] };
        api.termData["Sale"] = new(10, A, 4132, "Sale", new(30, "TRANSFER", "PLN"), "AAAAAAAAAAE=");
        api.termData["Purchase"] = new(11, A, 4132, "Purchase", new(45, "TRANSFER", "PLN"), "AAAAAAAAAAI=");
        return api;
    }
    private static async Task<MainViewModel> OpenSavedFinance(FakeApi api)
    {
        var model = await Open(api);
        model.SelectedContractor = new(4132, A, "DEMO", "Fikcyjny kontrahent testu wiązań", "PL");
        if (model.CanEditContractors) await model.EditContractor(); else await model.ShowContractor();
        return model;
    }
    private static void AssertSavedFinance(MainViewModel model, string days, string version)
    {
        Assert.Equal(days, model.Card!.Finance!.TradeTermsEditor!.Days);
        Assert.Equal("TRANSFER", model.Card!.Finance!.TradeTermsEditor.PaymentMethodCode); Assert.Equal("PLN", model.Card!.Finance!.TradeTermsEditor.CurrencyCode);
        Assert.Equal(version, model.Card!.Finance!.TradeTermsEditor.RowVersion);
        Assert.Equal("TRANSFER", model.Card!.Finance!.SelectedTradePayment!.Code); Assert.Equal("PLN", model.Card!.Finance!.SelectedTradeCurrency!.Code);
        Assert.Same(model.Card!.Finance!.TradePaymentChoices, model.Card!.Finance!.TradePaymentChoices); Assert.Same(model.Card!.Finance!.TradeCurrencyChoices, model.Card!.Finance!.TradeCurrencyChoices);
        Assert.Contains(model.Card!.Finance!.TradePaymentChoices, x => ReferenceEquals(x, model.Card!.Finance!.SelectedTradePayment));
        Assert.Contains(model.Card!.Finance!.TradeCurrencyChoices, x => ReferenceEquals(x, model.Card!.Finance!.SelectedTradeCurrency));
        Assert.False(model.Card!.Finance!.HasFinanceChanges); Assert.False(model.DiscardPrompt);
    }

    [Fact]
    public async Task SavedSale30AndPurchase45RestoreCodesWithoutDirtyDraftOrWrites()
    {
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Card!.Finance!.FinanceDirectionIndex = 1; AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        model.Card!.Finance!.FinanceDirectionIndex = 0; AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Card!.Finance!.RefreshFinance(); AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Card!.SelectedTab = 0; model.Card!.SelectedTab = 5; AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Card!.Finance!.SelectedTradeCurrency = null; model.Card!.Finance!.SelectedTradePayment = null;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Empty(api.TermWrites); Assert.Empty(api.Writes);
    }

    [Fact]
    public async Task ChoicePublicationIgnoresTransientPlaceholderCallbacksAndKeepsCodesAfterDictionaryRefresh()
    {
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api);
        // Model zakładki powstaje przy wejściu na nią (odświeżenie okna przed wczytaniem) — wtedy podpinamy obserwatora.
        ContractorFinanceViewModel? watched = null; var callbacks = 0;
        model.PropertyChanged += (_, _) =>
        {
            if (model.Card!.Finance is not { } finance || ReferenceEquals(finance, watched)) return;
            watched = finance;
            finance.PropertyChanged += (_, e) =>
            {
                // ComboBox can report its previous/placeholder selection during ItemsSource replacement.
                if (e.PropertyName is nameof(finance.TradePaymentChoices) or nameof(finance.TradeCurrencyChoices)) callbacks++;
                if (e.PropertyName == nameof(finance.TradePaymentChoices)) finance.SelectedTradePayment = finance.TradePaymentChoices[0];
                if (e.PropertyName == nameof(finance.TradeCurrencyChoices)) finance.SelectedTradeCurrency = finance.TradeCurrencyChoices[0];
            };
        };
        model.Card!.SelectedTab = 5; AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.True(callbacks > 0);
        model.Card!.Finance!.NewPaymentMethod(); model.Card!.Finance!.PaymentMethodEditor!.Name = "Testowy sposób"; await model.Card!.Finance!.SavePaymentMethod();
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Empty(api.TermWrites);
        // Selection is resolved by a stable code even if the UI passes a different instance.
        model.Card!.Finance!.SelectedTradeCurrency = new("PLN", "inna instancja tego samego kodu", true);
        model.Card!.Finance!.SelectedTradePayment = new(1, "TRANSFER", "inna instancja", true, "");
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
    }

    [Fact]
    public async Task DelayedLookupsDoNotPublishEmptyDefaultsOrMakeInitialLoadAnEdit()
    {
        var api = SavedFinanceApi(); var gate = new TaskCompletionSource<FinanceLookups>();
        api.PendingFinanceLookups = gate.Task;
        using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        Assert.True(model.IsBusy); Assert.Null(model.Card!.Finance!.TradeTermsEditor); Assert.Empty(model.Card!.Finance!.TradePaymentChoices);
        model.Card!.Finance!.SelectedTradePayment = new(0, "", "przejściowa pusta opcja", true, ""); model.Card!.Finance!.SelectedTradeCurrency = new("", "pusta", true);
        gate.SetResult(new([new("PLN", "złoty", true)], [new(1, "TRANSFER", "Przelew", true, "AAAAAAAAAAE=")]));
        await WaitFinanceIdle(model);
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Card!.Finance!.FinanceDirectionIndex = 1; await WaitFinanceIdle(model); AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        Assert.Empty(api.TermWrites);
    }
    private static async Task WaitFinanceIdle(MainViewModel model)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (model.IsBusy) await Task.Delay(5, timeout.Token);
    }

    [Fact]
    public async Task RealEditGuardsDirectionAndRetainsIndependentRowVersions()
    {
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        model.Card!.Finance!.SelectedTradeCurrency = model.Card!.Finance!.TradeCurrencyChoices.Single(x => x.Code == "EUR");
        Assert.True(model.Card!.Finance!.HasFinanceChanges); model.Card!.Finance!.FinanceDirectionIndex = 1;
        Assert.True(model.DiscardPrompt); Assert.Equal("Sale", model.Card!.Finance!.FinanceDirection);
        model.KeepEditing(); Assert.Equal("EUR", model.Card!.Finance!.SelectedTradeCurrency!.Code); Assert.Equal("AAAAAAAAAAE=", model.Card!.Finance!.TradeTermsEditor!.RowVersion);
        model.Card!.Finance!.FinanceDirectionIndex = 1; model.ConfirmDiscard(); AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        model.Card!.Finance!.FinanceDirectionIndex = 0; AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Empty(api.TermWrites);
    }

    [Fact]
    public async Task SaveAndReopenRetainsCodesAndNeverSavesMainDraftOrOtherDirection()
    {
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        model.Card!.Editor!.Name = "Niezapisana nazwa"; model.Card!.Finance!.TradeTermsEditor!.Notes = "Testowy zapis";
        await model.Card!.Finance!.SaveTradeTerms(); AssertSavedFinance(model, "30", "AAAAAAAAAAM=");
        var write = Assert.Single(api.TermWrites); Assert.Equal("AAAAAAAAAAE=", write.Request.RowVersion);
        Assert.Equal(new TradeTermsValues(30, "TRANSFER", "PLN", Notes: "Testowy zapis"), write.Request.Data);
        Assert.Empty(api.Writes); Assert.True(model.Card!.Editor.IsDirty);
        model.Card!.Finance!.FinanceDirectionIndex = 1; AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        model.Card!.SelectedTab = 0; model.Card!.SelectedTab = 5; AssertSavedFinance(model, "30", "AAAAAAAAAAM=");
    }

    [Fact]
    public async Task UnknownCodesAreExplicitPreservedAndCannotSilentlyBecomeNullOnSave()
    {
        var api = SavedFinanceApi(); api.FinanceLookupOverride = new([], []);
        using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        Assert.True(model.Card!.Finance!.HasUnknownTradeCodes); Assert.False(model.Card!.Finance!.CanSaveTradeTerms); Assert.Contains("Zachowano", model.Card!.Finance!.FinanceLookupWarning);
        Assert.Contains("niedostępny", model.Card!.Finance!.SelectedTradePayment!.Name); Assert.Contains("niedostępny", model.Card!.Finance!.SelectedTradeCurrency!.Name);
        await model.Card!.Finance!.SaveTradeTerms(); Assert.Empty(api.TermWrites);
        Assert.Equal("TRANSFER", model.Card!.Finance!.TradeTermsEditor!.Request().Data.PaymentMethodCode); Assert.Equal("PLN", model.Card!.Finance!.TradeTermsEditor.Request().Data.CurrencyCode);
        model.Card!.Finance!.SelectedTradePayment = model.Card!.Finance!.TradePaymentChoices.Single(x => x.Code == "");
        model.Card!.Finance!.SelectedTradeCurrency = model.Card!.Finance!.TradeCurrencyChoices.Single(x => x.Code == "");
        Assert.True(model.Card!.Finance!.HasFinanceChanges); Assert.False(model.Card!.Finance!.HasUnknownTradeCodes); Assert.True(model.Card!.Finance!.CanSaveTradeTerms);
    }

    [Fact]
    public async Task SavedCodesRenderReadOnlyAndLimitsStayIndependentOfTerms()
    {
        var api = SavedFinanceApi(false);
        api.limitData.Add(new(9, A, 4132, "Sale", "EUR", 2500m, true, "AAAAAAAAAAQ="));
        api.limitData.Add(new(10, A, 4132, "Purchase", "PLN", 10000m, true, "AAAAAAAAAAU="));
        using var model = await OpenSavedFinance(api); model.Card!.SelectedTab = 5;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.False(model.Card!.Finance!.CanSaveTradeTerms);
        model.Card!.Finance!.SelectedTradeCurrency = model.Card!.Finance!.TradeCurrencyChoices[0]; model.Card!.Finance!.SelectedTradePayment = model.Card!.Finance!.TradePaymentChoices[0];
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Equal(2500m, Assert.Single(model.Card!.Finance!.CreditLimits).Amount);
        model.Card!.Finance!.FinanceDirectionIndex = 1; AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        Assert.Equal(10000m, Assert.Single(model.Card!.Finance!.CreditLimits).Amount); await model.Card!.Finance!.SaveTradeTerms(); Assert.Empty(api.TermWrites);
    }
}
