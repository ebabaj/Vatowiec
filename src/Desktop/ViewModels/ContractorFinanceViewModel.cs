using System.ComponentModel;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-031: zakładka „Finanse” karty kontrahenta — warunki handlowe kierunku (sprzedaż/zakup), limity kupieckie
// i słownik sposobów płatności. Stabilizacja 3 (§12 krok 9): wydzielony z MainViewModel. Model powstaje przy wejściu
// na zakładkę i znika przy zmianie zakładki lub karty (dawne ResetFinance). Zakładkę, kontrahenta i prawo edycji
// podaje MainViewModel jawnie; model odrzuca odpowiedź API innej firmy, kontrahenta lub kierunku (502), jak dotąd.
public sealed class ContractorFinanceViewModel(
    IVatowiecApiClient api, Guid companyId, ScreenHost host, Func<bool> isOpen, Func<bool> canEditDetails,
    Func<int?> savedContractorId) : INotifyPropertyChanged
{
    private int financeDirectionIndex, financeOffset;
    private TradeTermsResponse? savedTerms;
    private FinanceConflictResponse? financeConflict;
    private string financeConflictKind = "";
    private bool publishingFinanceChoices;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int FinanceDirectionIndex
    {
        get => financeDirectionIndex;
        set
        {
            if (host.IsBusy() || value == financeDirectionIndex || value is not (0 or 1)) return;
            void Switch() { financeDirectionIndex = value; ClearFinanceDrafts(); host.ChangedAll(); _ = LoadFinance(); }
            if (HasFinanceChanges) host.RequestDiscard(Switch); else Switch();
        }
    }
    public string FinanceDirection => financeDirectionIndex == 0 ? "Sale" : "Purchase";
    public bool HasFinanceChanges => TradeTermsEditor?.IsDirty == true || CreditLimitEditor?.IsDirty == true || PaymentMethodEditor?.IsDirty == true;
    public bool CanEditFinance => isOpen() && canEditDetails();
    public bool CanSaveFinance => CanEditFinance && !HasFinanceConflict;
    public bool HasUnknownTradeCodes => TradeTermsEditor is { } terms &&
        ((terms.PaymentMethodCode.Length > 0 && !PaymentMethods.Any(x => x.Code == terms.PaymentMethodCode)) ||
         (terms.CurrencyCode.Length > 0 && !FinanceCurrencies.Any(x => x.Code == terms.CurrencyCode)));
    public bool CanSaveTradeTerms => CanSaveFinance && !HasUnknownTradeCodes;
    public string FinanceLookupWarning => HasUnknownTradeCodes
        ? "Zapisany kod jest nieznany lub słownik jest niedostępny. Zachowano wartość. Odśwież słowniki lub świadomie wybierz inną pozycję przed zapisem." : "";
    public bool IsCreditLimitEditing => CreditLimitEditor != null;
    public bool IsPaymentMethodEditing => PaymentMethodEditor != null;
    public TradeTermsEditor? TradeTermsEditor { get; private set; }
    public CreditLimitEditor? CreditLimitEditor { get; private set; }
    public PaymentMethodEditor? PaymentMethodEditor { get; private set; }
    public FinanceCurrency[] FinanceCurrencies { get; private set; } = [];
    private PaymentMethodResponse[] paymentMethods = [];
    public PaymentMethodResponse[] PaymentMethods { get => paymentMethods; private set { paymentMethods = value; ShowRows(); } }
    // ItemsSource and SelectedItem must refer to the same, stable collection.
    // Recreating the placeholder on every notification lets ComboBox write it back
    // during rebinding, replacing a saved code and making an untouched draft dirty.
    public PaymentMethodResponse[] TradePaymentChoices { get; private set; } = [];
    public FinanceCurrency[] TradeCurrencyChoices { get; private set; } = [];
    public FinanceCurrency[] LimitCurrencyChoices { get; private set; } = [];
    public PaymentMethodResponse? SelectedTradePayment
    {
        get => TradePaymentChoices.FirstOrDefault(x => x.Code == (TradeTermsEditor?.PaymentMethodCode ?? ""));
        set
        {
            if (host.IsBusy() || publishingFinanceChoices || !CanEditFinance || value == null || TradeTermsEditor == null) return;
            TradeTermsEditor.PaymentMethodCode = value.Code; NotifyTradeSelection();
        }
    }
    public FinanceCurrency? SelectedTradeCurrency
    {
        get => TradeCurrencyChoices.FirstOrDefault(x => x.Code == (TradeTermsEditor?.CurrencyCode ?? ""));
        set
        {
            if (host.IsBusy() || publishingFinanceChoices || !CanEditFinance || value == null || TradeTermsEditor == null) return;
            if (value.Code.Length > 0 && value.Code != TradeTermsEditor.CurrencyCode && !FinanceCurrencies.Any(x => x.Code == value.Code && x.IsActive)) return;
            TradeTermsEditor.CurrencyCode = value.Code; NotifyTradeSelection();
        }
    }
    public FinanceCurrency? SelectedLimitCurrency
    {
        get => LimitCurrencyChoices.FirstOrDefault(x => x.Code == CreditLimitEditor?.CurrencyCode);
        set
        {
            if (host.IsBusy() || publishingFinanceChoices || !CanEditFinance || value == null || CreditLimitEditor == null) return;
            if (value.Code != CreditLimitEditor.CurrencyCode && !FinanceCurrencies.Any(x => x.Code == value.Code && x.IsActive)) return;
            CreditLimitEditor.CurrencyCode = value.Code; Changed(nameof(SelectedLimitCurrency));
        }
    }
    private CreditLimitResponse[] creditLimits = [];
    public CreditLimitResponse[] CreditLimits { get => creditLimits; private set { creditLimits = value; ShowRows(); } }
    // ADR-092 §11.25: listy pokazują limity i sposoby płatności aktywne, wyłączone — na życzenie. Te same tablice do następnej zmiany (zaznaczenie).
    private bool showInactive;
    public bool ShowInactive { get => showInactive; set { if (showInactive == value) return; showInactive = value; ShowRows(); Changed(nameof(ShowInactive)); } }
    public CreditLimitResponse[] VisibleCreditLimits { get; private set; } = [];
    public PaymentMethodResponse[] VisiblePaymentMethods { get; private set; } = [];
    private void ShowRows()
    {
        VisibleCreditLimits = showInactive ? creditLimits : [.. creditLimits.Where(x => x.IsActive)];
        VisiblePaymentMethods = showInactive ? paymentMethods : [.. paymentMethods.Where(x => x.IsActive)];
        Changed(nameof(VisibleCreditLimits)); Changed(nameof(VisiblePaymentMethods)); Changed(nameof(CreditLimitPage));
    }
    public CreditLimitResponse? SelectedCreditLimit { get; set; }
    public PaymentMethodResponse? SelectedPaymentMethod { get; set; }
    public bool HasNextCreditLimits { get; private set; }
    public bool HasPreviousCreditLimits => financeOffset > 0;
    public string CreditLimitPage => $"Strona {financeOffset / 50 + 1} · {VisibleCreditLimits.Length} limitów" + (VisibleCreditLimits.Length < creditLimits.Length ? $", ukryte nieaktywne: {creditLimits.Length - VisibleCreditLimits.Length}" : "");
    public bool HasFinanceConflict => financeConflict != null;
    public string FinanceLocalSummary => financeConflictKind switch { "Terms" => TradeTermsEditor?.Summary() ?? "", "Limit" => CreditLimitEditor?.Summary() ?? "", _ => PaymentMethodEditor?.Summary() ?? "" };
    public string FinanceServerSummary => financeConflict?.Terms is { } t ? new TradeTermsEditor(t).Summary() : financeConflict?.Limit is { } l ? new CreditLimitEditor(l).Summary() : financeConflict?.Method is { } m ? new PaymentMethodEditor(m).Summary() : "";

    public Task LoadFinance() => host.Run(async () =>
    {
        if (!isOpen() || savedContractorId() is not { } contractorId) return;
        await ReadFinanceLookups();
        var row = await api.TradeTerms(companyId, contractorId, FinanceDirection); CheckTerms(row);
        savedTerms = row; TradeTermsEditor = new(row); CreditLimitEditor = null; PaymentMethodEditor = null; financeConflict = null;
        PublishTradeChoices(); PublishLimitChoices();
        await ReadCreditLimits(0);
    });
    private void NotifyTradeSelection()
    {
        Changed(nameof(SelectedTradePayment)); Changed(nameof(SelectedTradeCurrency));
        Changed(nameof(HasUnknownTradeCodes)); Changed(nameof(FinanceLookupWarning)); Changed(nameof(CanSaveTradeTerms));
    }
    private void PublishTradeChoices()
    {
        publishingFinanceChoices = true;
        try
        {
            TradePaymentChoices = [new(0, "", "Brak indywidualnego sposobu", true, ""), .. PaymentMethods];
            TradeCurrencyChoices = [new("", "Brak indywidualnej waluty", true), .. FinanceCurrencies.Where(x => x.IsActive)];
            if (TradeTermsEditor is { } terms)
            {
                if (terms.PaymentMethodCode.Length > 0 && !PaymentMethods.Any(x => x.Code == terms.PaymentMethodCode))
                    TradePaymentChoices = [.. TradePaymentChoices, new(0, terms.PaymentMethodCode, $"{terms.PaymentMethodCode} — kod niedostępny w słowniku", false, "")];
                if (terms.CurrencyCode.Length > 0 && !TradeCurrencyChoices.Any(x => x.Code == terms.CurrencyCode))
                    TradeCurrencyChoices = [.. TradeCurrencyChoices, FinanceCurrencies.FirstOrDefault(x => x.Code == terms.CurrencyCode) ?? new(terms.CurrencyCode, "kod niedostępny w słowniku", false)];
            }
            Changed(nameof(TradePaymentChoices)); Changed(nameof(TradeCurrencyChoices));
            Changed(nameof(TradeTermsEditor)); NotifyTradeSelection();
        }
        finally { publishingFinanceChoices = false; }
    }
    private void PublishLimitChoices()
    {
        publishingFinanceChoices = true;
        try
        {
            LimitCurrencyChoices = FinanceCurrencies.Where(x => x.IsActive).ToArray();
            if (CreditLimitEditor is { CurrencyCode.Length: > 0 } limit && !LimitCurrencyChoices.Any(x => x.Code == limit.CurrencyCode))
                LimitCurrencyChoices = [.. LimitCurrencyChoices, FinanceCurrencies.FirstOrDefault(x => x.Code == limit.CurrencyCode) ?? new(limit.CurrencyCode, "kod niedostępny w słowniku", false)];
            Changed(nameof(LimitCurrencyChoices)); Changed(nameof(SelectedLimitCurrency));
        }
        finally { publishingFinanceChoices = false; }
    }
    private async Task ReadFinanceLookups()
    {
        var value = await api.FinanceLookups(companyId);
        FinanceCurrencies = value.Currencies; PaymentMethods = value.PaymentMethods;
        PublishLimitChoices();
    }
    private async Task ReadCreditLimits(int offset)
    {
        var rows = await api.CreditLimits(companyId, savedContractorId()!.Value, FinanceDirection, offset);
        foreach (var row in rows) CheckLimit(row);
        CreditLimits = rows.Take(50).ToArray(); HasNextCreditLimits = rows.Length > 50; financeOffset = offset; SelectedCreditLimit = null;
    }
    public void RefreshFinance()
    { if (host.IsBusy()) return; if (HasFinanceChanges) host.RequestDiscard(() => _ = LoadFinance()); else _ = LoadFinance(); }
    public Task NextCreditLimits() => host.Run(() => ReadCreditLimits(financeOffset + 50));
    public Task PreviousCreditLimits() => host.Run(() => ReadCreditLimits(Math.Max(0, financeOffset - 50)));
    public Task SaveTradeTerms() => host.Run(async () =>
    {
        if (!CanSaveTradeTerms || TradeTermsEditor == null || savedContractorId() is not { } contractorId) return;
        try { var row = await api.SaveTradeTerms(companyId, contractorId, FinanceDirection, TradeTermsEditor.Request()); CheckTerms(row); savedTerms = row; TradeTermsEditor = new(row); PublishTradeChoices(); host.Report("Zapisano warunki i audyt. Szkic danych głównych pozostaje bez zmian."); }
        catch (ApiException ex) when (ex.Code == "finance_conflict" && ex.FinanceCurrent != null) { AcceptFinanceConflict(ex.FinanceCurrent, "Terms"); }
    });
    public void CancelTradeTerms()
    {
        if (host.IsBusy()) return;
        void Cancel() { TradeTermsEditor = savedTerms == null ? null : new(savedTerms); financeConflict = null; PublishTradeChoices(); host.ChangedAll(); }
        if (TradeTermsEditor?.IsDirty == true) host.RequestDiscard(Cancel); else Cancel();
    }
    public void NewCreditLimit()
    {
        if (host.IsBusy() || !CanSaveFinance) return;
        void Open() { CreditLimitEditor = new(); financeConflict = null; PublishLimitChoices(); host.ChangedAll(); }
        if (CreditLimitEditor?.IsDirty == true) host.RequestDiscard(Open); else Open();
    }
    public void EditCreditLimit()
    {
        if (host.IsBusy() || !CanSaveFinance || SelectedCreditLimit == null) return;
        var row = SelectedCreditLimit;
        void Open() { CreditLimitEditor = new(row); financeConflict = null; PublishLimitChoices(); host.ChangedAll(); }
        if (CreditLimitEditor?.IsDirty == true) host.RequestDiscard(Open); else Open();
    }
    public Task SaveCreditLimit() => host.Run(async () =>
    {
        if (!CanSaveFinance || CreditLimitEditor == null || savedContractorId() is not { } contractorId) return;
        try { var row = await api.SaveCreditLimit(companyId, contractorId, CreditLimitEditor.Request(FinanceDirection)); CheckLimit(row); CreditLimitEditor = null; await ReadCreditLimits(financeOffset); host.Report("Zapisano limit i audyt."); }
        catch (ApiException ex) when (ex.Code == "finance_conflict" && ex.FinanceCurrent != null) { AcceptFinanceConflict(ex.FinanceCurrent, "Limit"); }
    });
    public void CancelCreditLimit()
    {
        if (host.IsBusy()) return; void Cancel() { CreditLimitEditor = null; financeConflict = null; host.ChangedAll(); }
        if (CreditLimitEditor?.IsDirty == true) host.RequestDiscard(Cancel); else Cancel();
    }
    public void NewPaymentMethod()
    {
        if (host.IsBusy() || !CanSaveFinance) return; void Open() { PaymentMethodEditor = new(); financeConflict = null; host.ChangedAll(); }
        if (PaymentMethodEditor?.IsDirty == true) host.RequestDiscard(Open); else Open();
    }
    public void EditPaymentMethod()
    {
        if (host.IsBusy() || !CanSaveFinance || SelectedPaymentMethod == null) return; var row = SelectedPaymentMethod;
        void Open() { PaymentMethodEditor = new(row); financeConflict = null; host.ChangedAll(); }
        if (PaymentMethodEditor?.IsDirty == true) host.RequestDiscard(Open); else Open();
    }
    public Task SavePaymentMethod() => host.Run(async () =>
    {
        if (!CanSaveFinance || PaymentMethodEditor == null) return;
        try { var row = await api.SavePaymentMethod(companyId, PaymentMethodEditor.Request(), PaymentMethodEditor.Id == 0); if (row.Code != PaymentMethodEditor.Code) throw new ApiException(502, "Niezgodny kod sposobu płatności."); PaymentMethodEditor = null; await ReadFinanceLookups(); PublishTradeChoices(); host.Report("Zapisano sposób płatności i audyt."); }
        catch (ApiException ex) when (ex.Code == "finance_conflict" && ex.FinanceCurrent != null) { AcceptFinanceConflict(ex.FinanceCurrent, "Method"); }
    });
    public void CancelPaymentMethod()
    {
        if (host.IsBusy()) return; void Cancel() { PaymentMethodEditor = null; financeConflict = null; host.ChangedAll(); }
        if (PaymentMethodEditor?.IsDirty == true) host.RequestDiscard(Cancel); else Cancel();
    }
    private void AcceptFinanceConflict(FinanceConflictResponse current, string kind)
    {
        if (kind == "Terms") { if (current.Terms == null) throw new ApiException(502, "Brak wersji warunków."); CheckTerms(current.Terms); }
        if (kind == "Limit") { if (current.Limit == null || current.Limit.Id != CreditLimitEditor?.Id) throw new ApiException(502, "Niezgodny limit w konflikcie."); CheckLimit(current.Limit); }
        if (kind == "Method" && (current.Method == null || current.Method.Code != PaymentMethodEditor?.Code)) throw new ApiException(502, "Niezgodny sposób płatności w konflikcie.");
        financeConflict = current; financeConflictKind = kind; host.Report("Konflikt: porównaj wersje finansów. Nie nadpisano danych.");
    }
    public void ResolveFinanceConflict(bool keepLocal)
    {
        if (host.IsBusy() || financeConflict == null) return;
        if (financeConflict.Terms is { } t) { savedTerms = t; if (keepLocal) { TradeTermsEditor!.Id = t.Id; TradeTermsEditor.RowVersion = t.RowVersion; } else TradeTermsEditor = new(t); }
        if (financeConflict.Limit is { } l) { if (keepLocal) CreditLimitEditor!.RowVersion = l.RowVersion; else CreditLimitEditor = new(l); }
        if (financeConflict.Method is { } m) { if (keepLocal) PaymentMethodEditor!.RowVersion = m.RowVersion; else PaymentMethodEditor = new(m); }
        financeConflict = null; PublishTradeChoices(); PublishLimitChoices(); host.Report("Porównano wersje. Sprawdź pola i ponownie wybierz właściwy przycisk zapisu."); host.ChangedAll();
    }
    private void CheckTerms(TradeTermsResponse row)
    { if (savedContractorId() is not { } contractorId || row.CompanyId != companyId || row.ContractorId != contractorId || row.Direction != FinanceDirection) throw new ApiException(502, "Niezgodna firma, kontrahent lub kierunek warunków."); }
    private void CheckLimit(CreditLimitResponse row)
    { if (savedContractorId() is not { } contractorId || row.CompanyId != companyId || row.ContractorId != contractorId || row.Direction != FinanceDirection) throw new ApiException(502, "Niezgodna firma, kontrahent lub kierunek limitu."); }
    private void ClearFinanceDrafts()
    { TradeTermsEditor = null; CreditLimitEditor = null; PaymentMethodEditor = null; savedTerms = null; financeConflict = null; CreditLimits = []; SelectedCreditLimit = null; SelectedPaymentMethod = null; financeOffset = 0; HasNextCreditLimits = false; }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    internal void Refresh() => Changed(string.Empty);
}
