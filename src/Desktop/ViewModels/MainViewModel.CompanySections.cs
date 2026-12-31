using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-110: działy Ustawień firmy. Nowe ustawienie firmy dopisz tutaj — lista po lewej, droga w zgłoszeniu i skróty z pulpitu korzystają z tego wykazu.
public static class CompanySections
{
    public const string TaxOffices = "TaxOffices", TaxForm = "TaxForm", VatDeduction = "VatDeduction", ClosedPeriods = "ClosedPeriods",
        Documents = "Documents", Currencies = "Currencies", Ksef = "Ksef", FakturaXl = "FakturaXl", DataPort = "DataPort", Sms = "Sms";

    public static readonly InstallationSections.Item[] All =
    [
        new(TaxOffices, "PODATKI", "Urzędy i JPK", "OpenTaxOffices", "Urzędy skarbowe firmy i rodzaj pliku JPK_VAT."),
        new(TaxForm, "PODATKI", "Forma opodatkowania", "OpenTaxForm", "Forma podatku dochodowego, zaliczki i status VAT — od wybranego miesiąca do następnego wpisu."),
        new(VatDeduction, "PODATKI", "Odliczanie VAT", "OpenVatDeduction", "Współczynnik z art. 90 — tylko dla firm, które mają jednocześnie sprzedaż opodatkowaną i zwolnioną z VAT."),
        new(ClosedPeriods, "PODATKI", "Zamknięte okresy", "OpenClosedPeriods", "Rozliczone miesiące, w których program nie pozwala już zmieniać ewidencji."),
        new(Documents, "FIRMA", "Dokumenty", "OpenDocumentSettings", "Wygląd formularza dokumentu i domyślna stawka VAT przy zakupie."),
        new(Currencies, "FIRMA", "Waluty", "OpenCompanyCurrencies", "Waluty, których używa ta firma.", true),
        new(Ksef, "POŁĄCZENIA", "KSeF", "OpenKsefSettings", "Logowanie do KSeF, pobieranie i wysyłka faktur."),
        new(FakturaXl, "POŁĄCZENIA", "FakturaXL", "OpenFakturaXlSettings", "Pobieranie dokumentów z konta FakturaXL i dodawanie do niego kosztów z KSeF."),
        new(DataPort, "POŁĄCZENIA", "DataPort", "OpenDataPortSection", "Komercyjny pośrednik danych GUS — zapytania tylko na Twoje polecenie."),
        new(Sms, "POŁĄCZENIA", "SMS-y", "OpenCompanySms", "Przypomnienia dla właściciela firmy, ile podatku ma zapłacić i do kiedy.")
    ];

    public static InstallationSections.Item Of(string key) => All.Single(x => x.Key == key);
}

public sealed partial class MainViewModel
{
    // Zostaje po otwarciu Walut, żeby powrót trafił na to samo miejsce listy.
    private string companySection = CompanySections.TaxOffices;

    public string CompanySection => companySection;
    public InstallationSections.Item CompanySectionItem => CompanySections.Of(companySection);
    private bool IsCompanyPart(string key) => IsDataPortSettings && companySection == key;
    public bool IsTaxOfficesPart => IsCompanyPart(CompanySections.TaxOffices);
    public bool IsTaxFormPart => IsCompanyPart(CompanySections.TaxForm);
    public bool IsVatDeductionPart => IsCompanyPart(CompanySections.VatDeduction);
    public bool IsClosedPeriodsPart => IsCompanyPart(CompanySections.ClosedPeriods);
    public bool IsTaxPart => IsTaxOfficesPart || IsTaxFormPart || IsVatDeductionPart || IsClosedPeriodsPart;
    public bool IsDocumentSettingsPart => IsCompanyPart(CompanySections.Documents);
    public bool IsKsefPart => IsCompanyPart(CompanySections.Ksef);
    public bool IsFakturaXlPart => IsCompanyPart(CompanySections.FakturaXl);
    public bool IsDataPortPart => IsCompanyPart(CompanySections.DataPort);
    public bool IsCompanySmsPart => IsCompanyPart(CompanySections.Sms);

    public SettingsSectionGroup[] CompanySectionGroups => !IsDataPortSettings ? [] :
        [.. CompanySections.All.Where(x => x.Key != CompanySections.Currencies || CanViewRates).GroupBy(x => x.Group).Select(g => new SettingsSectionGroup(g.Key, [.. g.Select(CompanyItem)]))];

    private SettingsSection CompanyItem(InstallationSections.Item item)
    {
        var (state, tone) = CompanyStateOf(item.Key);
        return new(item.Key, item.Title, new WorkspaceCommand(() => Fire(() => OpenCompanySection(item.Key)), () => !busy), item.Key == companySection, item.AutomationId, state, tone, item.OpensScreen, item.Hint);
    }

    private (string, SettingsTone) CompanyStateOf(string key)
    {
        var tax = taxSettings?.Settings;
        var today = PolishTime.Today(clock);
        var form = tax is null ? null : TaxYearSettingRules.EffectiveFor(tax.TaxYears, x => x.Period, today.Year * 100 + today.Month);
        return key switch
        {
            // Te same braki co w krokach na pulpicie (CompanyStartViewModel); firma zwolniona z VAT nie potrzebuje urzędu VAT ani JPK.
            CompanySections.TaxOffices when tax is not null && (string.IsNullOrWhiteSpace(tax.IncomeTaxOfficeCode) || form?.VatStatus != VatStatuses.Exempt &&
                (string.IsNullOrWhiteSpace(tax.VatTaxOfficeCode) || string.IsNullOrWhiteSpace(tax.JpkVatForm))) => ("uzupełnij", SettingsTone.Attention),
            CompanySections.TaxForm when tax is not null => form?.IncomeTaxForm switch
            {
                null => ("brak", SettingsTone.Attention),
                IncomeTaxForms.Scale => ("skala", SettingsTone.Neutral),
                IncomeTaxForms.Linear => ("liniowy", SettingsTone.Neutral),
                IncomeTaxForms.LumpSum => ("ryczałt", SettingsTone.Neutral),
                IncomeTaxForms.TaxCard => ("karta", SettingsTone.Neutral),
                IncomeTaxForms.Accounts => ("księgi", SettingsTone.Neutral),
                _ => ("", SettingsTone.Neutral)
            },
            CompanySections.Ksef => companyIntegrations?.KsefState ?? ("", SettingsTone.Neutral),
            CompanySections.FakturaXl when companyIntegrations?.IsFakturaXlConfigured == true => ("token zapisany", SettingsTone.Neutral),
            CompanySections.DataPort when companyIntegrations?.IsDataPortConfigured == true => ("klucz zapisany", SettingsTone.Neutral),
            CompanySections.Sms when companyIntegrations?.Sms.IsSwitchedOn is { } on => on ? ("włączone", SettingsTone.Good) : ("wyłączone", SettingsTone.Neutral),
            _ => ("", SettingsTone.Neutral)
        };
    }

    // Wpisany klucz też się liczy, bo po przejściu dalej znika z pola.
    private bool HasCompanyChanges => IsDataPortSettings && (taxSettings?.IsDirty == true || documentSettings?.IsDirty == true || companyIntegrations?.IsDirty == true || Secrets?.IsTyped() == true);

    private void DiscardCompanyChanges() { Secrets?.Clear(); taxSettings?.Discard(); documentSettings?.Discard(); companyIntegrations?.Discard(); }

    public Task OpenCompanySection(string key)
    {
        if (busy || !IsDataPortSettings) return Task.CompletedTask;
        var item = CompanySections.Of(key);
        if (key == companySection && !item.OpensScreen) return Task.CompletedTask;
        if (HasCompanyChanges)
        {
            RequestDiscard(() => { DiscardCompanyChanges(); _ = OpenCompanySection(key); });
            return Task.CompletedTask;
        }
        message = ""; Secrets?.Clear();
        companySection = key;
        if (item.OpensScreen) return OpenCurrencies(true);
        ChangedAll();
        return Task.CompletedTask;
    }

    // Zmiana w formularzu działu: dostępność zapisu, stan na liście i pytanie o porzucenie.
    private void CompanySettingsChanged()
    {
        if (!IsDataPortSettings) return;
        Changed(nameof(HasUnsavedChanges)); Changed(nameof(CompanySectionOperations));
    }

    // Ctrl+S: pierwszy dostępny zapis działu.
    public void SaveCompanySection() => SaveFirst(CompanySectionOperations);

    public WorkspaceOperation[] CompanySectionOperations => !IsDataPortSettings ? [] : [
        .. CompanyPartOf(),
        .. CompanySectionItem.OpensScreen ? [] : new[] { DocumentOperation("Odśwież", "RefreshCompanySettings", () => Fire(RefreshDataPortStatus), () => true, gap: true) },
        CloseOperation("CloseCompanySettings", CloseDataPortSettings, "Zamknij (Esc)")];

    private WorkspaceOperation[] CompanyPartOf() => companySection switch
    {
        CompanySections.Currencies => [DocumentOperation("Otwórz", "OpenCompanyScreen", () => Fire(() => OpenCompanySection(CompanySections.Currencies)), () => true)],
        CompanySections.TaxOffices => [DocumentOperation("Zapisz", "SaveTaxSettings", () => Fire(TaxSettings.Save), () => TaxSettings is { CanEdit: true, IsOfficesDirty: true })],
        CompanySections.TaxForm => [DocumentOperation("Dodaj wpis", "AddTaxYear", TaxSettings.AddTaxYear, () => TaxSettings.CanEdit, hint: "Nowa forma opodatkowania od podanego miesiąca. Każdy wpis zapisuje się osobno.")],
        CompanySections.VatDeduction => [DocumentOperation("Dodaj rok", "AddVatDeductionProportion", TaxSettings.AddVatDeductionProportionYear, () => TaxSettings.CanEdit, hint: "Każdy rok zapisuje się osobno.")],
        CompanySections.ClosedPeriods => [DocumentOperation("Zamknij okres", "ClosePeriods", () => Fire(TaxSettings.ClosePeriods), () => TaxSettings is { CanEdit: true, HasPeriodsToClose: true }, hint: "Najpierw wpisz miesiąc.")],
        CompanySections.Documents => [DocumentOperation("Zapisz", "SaveDocumentSettings", () => Fire(DocumentSettings.Save), () => DocumentSettings is { CanEdit: true, IsDirty: true })],
        CompanySections.Ksef when companyIntegrations is { } x => [
            DocumentOperation("Zapisz ustawienia", "SaveKsefSettings", () => { var token = TakeSecret("KsefToken"); Fire(() => x.SaveKsefSettings(token)); }, () => x.CanManageKsef && (x.IsKsefDirty || Secrets?.IsTyped("KsefToken") == true),
                hint: "Zapisuje pobieranie, wysyłkę i wpisany token."),
            DocumentOperation("Wczytaj certyfikat…", "LoadKsefCertificate", () => { var password = TakeSecret("KsefCertificatePassword"); Fire(() => x.SaveKsefCertificate(password)); }, () => x.CanManageKsef, gap: true,
                hint: "Najpierw wpisz hasło pliku, a potem wskaż plik .p12 albo plik .crt i jego plik .key."),
            DocumentOperation("Usuń certyfikat…", "DeleteKsefCertificate", x.RequestKsefCertificateDelete, () => x.CanDeleteKsefCertificate),
            DocumentOperation("Usuń token…", "DeleteKsefToken", x.RequestKsefDelete, () => x.CanDeleteKsefToken)],
        CompanySections.FakturaXl when companyIntegrations is { } x => [
            DocumentOperation("Zapisz token", "SaveFakturaXlToken", () => { var token = TakeSecret("FakturaXlToken"); Fire(() => x.SaveFakturaXlToken(token)); }, () => x.CanManageFakturaXl && Secrets?.IsTyped("FakturaXlToken") == true,
                hint: "Zastępuje zapisany token. Zapis nie odpytuje FakturaXL."),
            DocumentOperation("Usuń token…", "DeleteFakturaXlToken", () => { Secrets?.Clear(); x.RequestFakturaXlDelete(); }, () => x.CanDeleteFakturaXlToken, gap: true)],
        CompanySections.DataPort when companyIntegrations is { } x => [
            DocumentOperation("Zapisz klucz", "SaveDataPortKey", () => { var key = TakeSecret("DataPortKey"); Fire(() => x.SaveDataPortKey(key)); }, () => x.CanManageCompanyIntegrations && Secrets?.IsTyped("DataPortKey") == true,
                hint: "Zastępuje zapisany klucz. Zapis nie odpytuje usługi."),
            DocumentOperation("Usuń klucz…", "DeleteDataPortKey", () => { Secrets?.Clear(); x.RequestDataPortDelete(); }, () => x.CanDeleteDataPortKey, gap: true)],
        CompanySections.Sms when companyIntegrations?.Sms is { } x => [
            DocumentOperation("Zapisz", "SaveCompanySms", () => Fire(x.Save), () => x.CanManage && x.IsDirty, hint: "Zapisuje wszystkie ustawienia SMS razem z szablonami."),
            DocumentOperation("Podgląd SMS-a", "CompanySmsSample", () => Fire(x.ShowSample), () => x.CanManage, gap: true, hint: "Wypełnia szablon przykładowymi kwotami. Niczego nie wysyła."),
            DocumentOperation("Nowy szablon", "CompanySmsAddTemplate", x.AddTemplate, () => x.CanManage, hint: "Zaczyna od treści wybranego szablonu."),
            DocumentOperation("Usuń szablon", "CompanySmsRemoveTemplate", x.RemoveTemplate, () => x.CanEditTemplate)],
        _ => []
    };
}
