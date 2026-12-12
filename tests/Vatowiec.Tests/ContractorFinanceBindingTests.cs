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
        Assert.Equal(days, model.Finance!.TradeTermsEditor!.Days);
        Assert.Equal("TRANSFER", model.Finance!.TradeTermsEditor.PaymentMethodCode); Assert.Equal("PLN", model.Finance!.TradeTermsEditor.CurrencyCode);
        Assert.Equal(version, model.Finance!.TradeTermsEditor.RowVersion);
        Assert.Equal("TRANSFER", model.Finance!.SelectedTradePayment!.Code); Assert.Equal("PLN", model.Finance!.SelectedTradeCurrency!.Code);
        Assert.Same(model.Finance!.TradePaymentChoices, model.Finance!.TradePaymentChoices); Assert.Same(model.Finance!.TradeCurrencyChoices, model.Finance!.TradeCurrencyChoices);
        Assert.Contains(model.Finance!.TradePaymentChoices, x => ReferenceEquals(x, model.Finance!.SelectedTradePayment));
        Assert.Contains(model.Finance!.TradeCurrencyChoices, x => ReferenceEquals(x, model.Finance!.SelectedTradeCurrency));
        Assert.False(model.Finance!.HasFinanceChanges); Assert.False(model.DiscardPrompt);
    }

    [Fact]
    public async Task SavedSale30AndPurchase45RestoreCodesWithoutDirtyDraftOrWrites()
    {
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api); model.SelectedTab = 5;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Finance!.FinanceDirectionIndex = 1; AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        model.Finance!.FinanceDirectionIndex = 0; AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Finance!.RefreshFinance(); AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.SelectedTab = 0; model.SelectedTab = 5; AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Finance!.SelectedTradeCurrency = null; model.Finance!.SelectedTradePayment = null;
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
            if (model.Finance is not { } finance || ReferenceEquals(finance, watched)) return;
            watched = finance;
            finance.PropertyChanged += (_, e) =>
            {
                // ComboBox can report its previous/placeholder selection during ItemsSource replacement.
                if (e.PropertyName is nameof(finance.TradePaymentChoices) or nameof(finance.TradeCurrencyChoices)) callbacks++;
                if (e.PropertyName == nameof(finance.TradePaymentChoices)) finance.SelectedTradePayment = finance.TradePaymentChoices[0];
                if (e.PropertyName == nameof(finance.TradeCurrencyChoices)) finance.SelectedTradeCurrency = finance.TradeCurrencyChoices[0];
            };
        };
        model.SelectedTab = 5; AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.True(callbacks > 0);
        model.Finance!.NewPaymentMethod(); model.Finance!.PaymentMethodEditor!.Name = "Testowy sposób"; await model.Finance!.SavePaymentMethod();
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Empty(api.TermWrites);
        // Selection is resolved by a stable code even if the UI passes a different instance.
        model.Finance!.SelectedTradeCurrency = new("PLN", "inna instancja tego samego kodu", true);
        model.Finance!.SelectedTradePayment = new(1, "TRANSFER", "inna instancja", true, "");
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
    }

    [Fact]
    public async Task DelayedLookupsDoNotPublishEmptyDefaultsOrMakeInitialLoadAnEdit()
    {
        var api = SavedFinanceApi(); var gate = new TaskCompletionSource<FinanceLookups>();
        api.PendingFinanceLookups = gate.Task;
        using var model = await OpenSavedFinance(api); model.SelectedTab = 5;
        Assert.True(model.IsBusy); Assert.Null(model.Finance!.TradeTermsEditor); Assert.Empty(model.Finance!.TradePaymentChoices);
        model.Finance!.SelectedTradePayment = new(0, "", "przejściowa pusta opcja", true, ""); model.Finance!.SelectedTradeCurrency = new("", "pusta", true);
        gate.SetResult(new([new("PLN", "złoty", true)], [new(1, "TRANSFER", "Przelew", true, "AAAAAAAAAAE=")]));
        await WaitFinanceIdle(model);
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        model.Finance!.FinanceDirectionIndex = 1; await WaitFinanceIdle(model); AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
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
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api); model.SelectedTab = 5;
        model.Finance!.SelectedTradeCurrency = model.Finance!.TradeCurrencyChoices.Single(x => x.Code == "EUR");
        Assert.True(model.Finance!.HasFinanceChanges); model.Finance!.FinanceDirectionIndex = 1;
        Assert.True(model.DiscardPrompt); Assert.Equal("Sale", model.Finance!.FinanceDirection);
        model.KeepEditing(); Assert.Equal("EUR", model.Finance!.SelectedTradeCurrency!.Code); Assert.Equal("AAAAAAAAAAE=", model.Finance!.TradeTermsEditor!.RowVersion);
        model.Finance!.FinanceDirectionIndex = 1; model.ConfirmDiscard(); AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        model.Finance!.FinanceDirectionIndex = 0; AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Empty(api.TermWrites);
    }

    [Fact]
    public async Task SaveAndReopenRetainsCodesAndNeverSavesMainDraftOrOtherDirection()
    {
        var api = SavedFinanceApi(); using var model = await OpenSavedFinance(api); model.SelectedTab = 5;
        model.Editor!.Name = "Niezapisana nazwa"; model.Finance!.TradeTermsEditor!.Notes = "Testowy zapis";
        await model.Finance!.SaveTradeTerms(); AssertSavedFinance(model, "30", "AAAAAAAAAAM=");
        var write = Assert.Single(api.TermWrites); Assert.Equal("AAAAAAAAAAE=", write.Request.RowVersion);
        Assert.Equal(new TradeTermsValues(30, "TRANSFER", "PLN", Notes: "Testowy zapis"), write.Request.Data);
        Assert.Empty(api.Writes); Assert.True(model.Editor.IsDirty);
        model.Finance!.FinanceDirectionIndex = 1; AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        model.SelectedTab = 0; model.SelectedTab = 5; AssertSavedFinance(model, "30", "AAAAAAAAAAM=");
    }

    [Fact]
    public async Task UnknownCodesAreExplicitPreservedAndCannotSilentlyBecomeNullOnSave()
    {
        var api = SavedFinanceApi(); api.FinanceLookupOverride = new([], []);
        using var model = await OpenSavedFinance(api); model.SelectedTab = 5;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE=");
        Assert.True(model.Finance!.HasUnknownTradeCodes); Assert.False(model.Finance!.CanSaveTradeTerms); Assert.Contains("Zachowano", model.Finance!.FinanceLookupWarning);
        Assert.Contains("niedostępny", model.Finance!.SelectedTradePayment!.Name); Assert.Contains("niedostępny", model.Finance!.SelectedTradeCurrency!.Name);
        await model.Finance!.SaveTradeTerms(); Assert.Empty(api.TermWrites);
        Assert.Equal("TRANSFER", model.Finance!.TradeTermsEditor!.Request().Data.PaymentMethodCode); Assert.Equal("PLN", model.Finance!.TradeTermsEditor.Request().Data.CurrencyCode);
        model.Finance!.SelectedTradePayment = model.Finance!.TradePaymentChoices.Single(x => x.Code == "");
        model.Finance!.SelectedTradeCurrency = model.Finance!.TradeCurrencyChoices.Single(x => x.Code == "");
        Assert.True(model.Finance!.HasFinanceChanges); Assert.False(model.Finance!.HasUnknownTradeCodes); Assert.True(model.Finance!.CanSaveTradeTerms);
    }

    [Fact]
    public async Task SavedCodesRenderReadOnlyAndLimitsStayIndependentOfTerms()
    {
        var api = SavedFinanceApi(false);
        api.limitData.Add(new(9, A, 4132, "Sale", "EUR", 2500m, true, "AAAAAAAAAAQ="));
        api.limitData.Add(new(10, A, 4132, "Purchase", "PLN", 10000m, true, "AAAAAAAAAAU="));
        using var model = await OpenSavedFinance(api); model.SelectedTab = 5;
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.False(model.Finance!.CanSaveTradeTerms);
        model.Finance!.SelectedTradeCurrency = model.Finance!.TradeCurrencyChoices[0]; model.Finance!.SelectedTradePayment = model.Finance!.TradePaymentChoices[0];
        AssertSavedFinance(model, "30", "AAAAAAAAAAE="); Assert.Equal(2500m, Assert.Single(model.Finance!.CreditLimits).Amount);
        model.Finance!.FinanceDirectionIndex = 1; AssertSavedFinance(model, "45", "AAAAAAAAAAI=");
        Assert.Equal(10000m, Assert.Single(model.Finance!.CreditLimits).Amount); await model.Finance!.SaveTradeTerms(); Assert.Empty(api.TermWrites);
    }
}
