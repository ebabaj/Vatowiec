using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed record CompanyStartAction(string Caption, string Id, Func<Task> Run, bool IsPrimary = false, string? Hint = null);
public sealed record CompanyStartStep(string Id, string Title, string Text, bool Done, CompanyStartAction[] Actions)
{
    public bool IsPending => !Done;
    public bool HasActions => Actions.Length > 0;
}

// Przejścia do ekranów podaje okno firmy. null — użytkownik nie ma prawa do tego ekranu, więc przycisku nie ma.
public sealed record CompanyStartNavigation
{
    public Func<Task>? OwnCompany { get; init; }
    public Func<Task>? TaxOffices { get; init; }
    public Func<Task>? TaxForm { get; init; }
    public Func<Task>? Integrations { get; init; }
    public Func<Task>? AddDocument { get; init; }
    public Func<Task>? Ksef { get; init; }
    public Func<Task>? JpkImport { get; init; }
    public Func<Task>? FakturaXl { get; init; }
    public Func<Task>? LegacyImport { get; init; }
}

// ADR-092 §11.20 (właściciel 2026-12-25: „Zero informacji od czego zacząć, żeby firma działała”): lista pierwszych kroków na pulpicie.
// Tylko czyta i prowadzi do właściwych ekranów — niczego nie zapisuje, nie zgaduje i nie blokuje. Kroku, którego danych nie udało się
// odczytać (brak prawa albo odpowiedzi serwera), nie pokazuje, zamiast twierdzić, że czegoś brakuje.
public sealed class CompanyStartViewModel(IVatowiecApiClient api, Guid companyId, bool canViewDocuments, CompanyStartNavigation open, Func<DateOnly> today)
    : INotifyPropertyChanged
{
    private int reads;

    public event PropertyChangedEventHandler? PropertyChanged;
    public Guid CompanyId => companyId;
    public CompanyStartStep[] Steps { get; private set; } = [];
    public bool IsVisible => Steps.Any(x => x.IsPending);
    public string Title { get; private set; } = "";
    public string Text { get; private set; } = "";

    public async Task Load()
    {
        var read = ++reads;
        var firm = canViewDocuments ? Try(async () => (Views: await api.DocumentPartyViews(companyId, new([OwnCompanyData.ContractorId])), Read: true)) : null;
        var taxes = Try(() => api.TaxSettings(companyId));
        var documents = canViewDocuments ? Try(() => api.CountDocuments(companyId, new())) : null;
        var ksef = Try(() => api.KsefSettings(companyId));
        var steps = new List<CompanyStartStep>();
        if (firm != null && await firm is (var views, true)) steps.Add(Firm(OwnCompanyData.Missing(views.FirstOrDefault(x => x.ContractorId == OwnCompanyData.ContractorId))));
        if (await taxes is { } settings && settings.CompanyId == companyId) { steps.Add(IncomeTax(settings)); steps.Add(Vat(settings)); }
        var count = documents == null ? null : await documents;
        var token = await ksef;
        if (count != null) steps.Add(Documents(count.Total > 0, token is { CanLogIn: false }));
        if (read != reads) return; // nowszy odczyt już trwa albo jest gotowy
        // Firma, która już pracuje, widzi tylko to, czego jej brakuje; pusta — całą drogę ze zrobionymi krokami.
        var working = count is { Total: > 0 };
        Title = working ? "Do uzupełnienia w tej firmie" : "Od czego zacząć";
        Text = working ? "Bez tych danych część ewidencji, zaliczek albo plików JPK nie powstanie." :
            "Wykonaj te kroki, a firma będzie gotowa do pracy. Możesz je robić w dowolnej kolejności, ale dane firmy uzupełnij przed pierwszym dokumentem.";
        // Wyróżniony jest jeden przycisk: pierwszego kroku, który został do zrobienia.
        var next = steps.FirstOrDefault(x => x.IsPending && x.HasActions);
        Steps = [.. steps.Where(x => x.IsPending || !working).Select(x => x != next ? x : x with { Actions = [x.Actions[0] with { IsPrimary = true }, .. x.Actions[1..]] })];
        Changed(string.Empty);
    }

    private CompanyStartStep Firm(string[] missing) => new("Firm", "Dane Twojej firmy",
        missing.Length == 0 ? "NIP, nazwa i adres są wpisane." :
            $"Brakuje: {string.Join(", ", missing)}. Program podaje te dane na dokumentach i w plikach JPK." +
            (missing.Contains("NIP") ? " NIP wpisz przed pierwszym dokumentem — później nie da się go już zmienić." : ""),
        missing.Length == 0, missing.Length == 0 ? [] : Actions((open.OwnCompany, "Uzupełnij dane firmy", "StartOwnCompany", null)));

    private CompanyStartStep IncomeTax(CompanyTaxSettingsResponse settings)
    {
        var date = today();
        var current = TaxYearSettingRules.EffectiveFor(settings.TaxYears, x => x.Period, date.Year * 100 + date.Month);
        var office = !string.IsNullOrWhiteSpace(settings.IncomeTaxOfficeCode);
        var done = current != null && office;
        var text = current == null
            ? "Podaj formę opodatkowania. Od niej zależy, czy prowadzisz księgę przychodów i rozchodów, czy ewidencję przychodów (ryczałt)."
            : $"Forma opodatkowania: {IncomeTaxForms.Label(current.IncomeTaxForm)}.";
        if (!office) text += " Brakuje urzędu skarbowego dla PIT/CIT.";
        return new("IncomeTax", "Podatek dochodowy", text + Reader(settings, done), done, done ? [] :
            Actions((current == null ? open.TaxForm : null, "Podaj formę opodatkowania", "StartTaxForm", null), (office ? null : open.TaxOffices, "Wybierz urząd skarbowy", "StartIncomeTaxOffice", null)));
    }

    private CompanyStartStep Vat(CompanyTaxSettingsResponse settings)
    {
        var date = today();
        if (TaxYearSettingRules.EffectiveFor(settings.TaxYears, x => x.Period, date.Year * 100 + date.Month)?.VatStatus == VatStatuses.Exempt)
            return new("Vat", "VAT", "Firma jest zwolniona z VAT.", true, []);
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(settings.VatTaxOfficeCode)) missing.Add("urzędu skarbowego dla VAT");
        if (string.IsNullOrWhiteSpace(settings.JpkVatForm)) missing.Add("rodzaju pliku JPK_VAT (miesięczny albo kwartalny)");
        var done = missing.Count == 0;
        return new("Vat", "VAT", done ? "Urząd skarbowy i rodzaj pliku JPK_VAT są wybrane." :
            $"Brakuje: {string.Join(" i ", missing)}. Firma zwolniona z VAT zaznacza zwolnienie przy formie opodatkowania." + Reader(settings, done), done,
            done ? [] : Actions((open.TaxOffices, "Ustaw VAT", "StartVat", null)));
    }

    private static string Reader(CompanyTaxSettingsResponse settings, bool done) =>
        done || settings.CanEdit ? "" : " Zmienia to administrator instalacji albo osoba z prawem do parametrów podatkowych firmy.";

    private CompanyStartStep Documents(bool any, bool withoutToken) => new("Documents", "Pierwsze dokumenty",
        any ? "Firma ma już dokumenty." : "Dodaj dokument w tabeli albo pobierz dokumenty, które już masz w innym miejscu.", any, any ? [] :
        Actions((open.AddDocument, "Dodaj dokument", "StartAddDocument", "Nowy wiersz na liście dokumentów"),
            withoutToken
                ? (open.Integrations, "Podłącz KSeF", "StartKsef", "Ustawienia firmy → Integracje zewnętrzne → KSeF: wczytaj certyfikat albo wpisz token, a program sam będzie pobierał faktury")
                : (open.Ksef, "Faktury z KSeF", "StartKsef", "Faktury pobrane z KSeF, do dodania do dokumentów"),
            (open.JpkImport, "Importuj z JPK", "StartJpkImport", "Pliki JPK_V7 i JPK_FA z innego programu"),
            (open.FakturaXl, "Pobierz z FakturaXL", "StartFakturaXl", null),
            (open.LegacyImport, "Przenieś ze starego VATowca", "StartLegacyImport", null)));

    private static CompanyStartAction[] Actions(params (Func<Task>? Run, string Caption, string Id, string? Hint)[] items) =>
        [.. items.Where(x => x.Run != null).Select(x => new CompanyStartAction(x.Caption, x.Id, x.Run!, Hint: x.Hint))];

    private static async Task<T?> Try<T>(Func<Task<T>> read)
    {
        try { return await read(); }
        catch (Exception ex) when (MainViewModel.IsExpected(ex) || ex is NotSupportedException) { return default; }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
