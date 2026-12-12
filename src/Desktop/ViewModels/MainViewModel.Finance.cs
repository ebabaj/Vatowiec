namespace Vatowiec.Desktop.ViewModels;

// ADR-031: zakładka „Finanse” karty kontrahenta. Stan i akcje — ContractorFinanceViewModel (Stabilizacja 3, §12
// krok 9); tu tylko zakładka i model, który powstaje przy wejściu na nią (EnterTab) i znika przy zmianie zakładki
// lub karty (ResetDetails).
public sealed partial class MainViewModel
{
    private ContractorFinanceViewModel? finance;
    public ContractorFinanceViewModel? Finance => finance;
    public bool IsFinanceTab => tab == 5;
    private bool HasFinanceChanges => finance?.HasFinanceChanges == true;

    private void OpenFinanceTab() =>
        finance = tab == 5 && api is not null && profile is not null
            ? new ContractorFinanceViewModel(api, profile.CompanyId, Host, () => IsFinanceTab, () => CanEditDetails,
                () => editor is { IsNew: false } saved ? saved.Id : null)
            : null;
}
