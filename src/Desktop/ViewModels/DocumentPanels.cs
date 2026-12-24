using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Zakładki ewidencji dokumentu (Rejestr VAT — ADR-069, Księga — ADR-082, Ewidencja przychodów — ADR-085) — wspólne dla formularza
// i szczegółów pod listą. Brak odpowiedzi nie blokuje dokumentu; odmowa i błąd są zgłaszane, bo nie mogą wyglądać jak „brak wpisów”.
public sealed class DocumentPanels(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
    Func<string, Task<bool>>? confirm = null)
{
    // null — starsze API bez działań ewidencji.
    public async Task<DocumentVatRegisterViewModel?> Vat(int id, Action<VatDocumentRegister>? changed = null)
    {
        try
        {
            var panel = new DocumentVatRegisterViewModel(api, companyId, id, canEdit, run, report, changed) { Confirm = confirm };
            panel.Apply(await api.VatEntryState(companyId, id));
            await panel.LoadRegisters();
            return panel;
        }
        catch (ApiException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    public async Task<DocumentKpirViewModel?> Kpir(int id, DateOnly? issueDate)
    {
        try
        {
            var panel = new DocumentKpirViewModel(api, companyId, id, canEdit, run, report, issueDate);
            await panel.Apply(await api.KpirState(companyId, id));
            return panel;
        }
        catch (ApiException ex) { report("Nie wczytano zakładki „Księga”: " + ex.Message); }
        catch (NotSupportedException) { }
        return null;
    }

    public async Task<DocumentRevenueViewModel?> Revenue(int id, DateOnly? issueDate)
    {
        try
        {
            var panel = new DocumentRevenueViewModel(api, companyId, id, canEdit, run, report, issueDate);
            await panel.Apply(await api.RevenueState(companyId, id));
            return panel;
        }
        catch (ApiException ex) { report("Nie wczytano zakładki „Ewidencja przychodów”: " + ex.Message); }
        catch (NotSupportedException) { }
        return null;
    }
}
