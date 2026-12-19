using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Vatowiec.Core.Application;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-089 §4: ekran Ustawienia instalacji → Pliki JPK — lista, nowy wzór z przeniesieniem ustawień, edycja komórek, pola własne, próbny plik i zatwierdzenie.
// Atrapa API trzyma definicje w pamięci i sprawdza je tym samym czytnikiem schematu i walidatorem co serwer. Wzory są wymyślone (JpkSchemaFixture).
public sealed class JpkDefinitionsDesktopTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-4000-8000-000000000001");

    private static (JpkDefinitionsViewModel Model, JpkDefinitionsFakeApi Api, List<string> Messages) Screen()
    {
        var (api, messages) = (new JpkDefinitionsFakeApi(), new List<string>());
        var model = new JpkDefinitionsViewModel(api, async action =>
        {
            try { await action(); }
            catch (Exception error) when (error is ApiException or ArgumentException) { messages.Add(error.Message); }
        }, messages.Add, [new(Company, "Firma A", ["ViewDocuments"]), new(Guid.NewGuid(), "Firma bez dokumentów", ["ViewProfile"])], today: new(2026, 12, 19));
        return (model, api, messages);
    }

    private static JpkDefinitionRow Row(JpkDefinitionsViewModel model, string column, string value) => model.Rows.Single(x => (string?)x.Cell(column) == value);
    private static void Section(JpkDefinitionsViewModel model, string code) => model.SelectedSection = model.VisibleSections.Single(x => x.Code == code);

    [Fact]
    public async Task ProgramDefinition_IsReadOnlyAndExplainsFields()
    {
        var (model, _, _) = Screen();
        await model.Load();
        Assert.Equal(("JpkDefinitions", JpkDefinitionDefaults.All.Length, true, false), (model.TableId, model.Rows.Length, model.IsFileList, model.CanDelete));
        model.Current = Row(model, "SystemCode", "JPK_PKPIR (3)");
        Assert.Equal("wzór programu, obowiązuje", model.Current.Cell("State"));
        await model.Open();
        Assert.Equal((JpkDefinitionsViewModel.General, false, false), (model.Section, model.IsDraft, model.CanTry));
        Assert.Empty(model.EditableColumns);
        Assert.Contains("tylko do odczytu", model.StateText);
        Assert.DoesNotContain(model.VisibleSections, x => x.Code == JpkDefinitionsViewModel.Changes);
        Assert.Equal("tak", Row(model, "Field", "Składa się co rok").Cell("Value"));

        Section(model, JpkDefinitionsViewModel.Fields);
        Assert.Equal(model.Details!.Schema.Fields.Length, model.Rows.Length);
        model.Current = Row(model, "Path", "PKPIRWiersz/K_17");
        Assert.Contains("PKPIRWiersz/K_17", model.FieldText);
        Assert.Contains(model.Rows, x => (string?)x.Cell("State") == JpkFieldStates.Label(JpkFieldStates.Automatic));
        // Zmiana w tabeli wzoru programu nie przechodzi, nawet gdyby ktoś ją wywołał.
        await model.WriteCell(model.Current!, "Value", "1");
        Assert.Empty(model.CellStates);
        model.ToggleHelp();
        Assert.True(model.IsHelpShown);
        Assert.Contains("SŁOWNIK", model.HelpText);
        Assert.Contains("wpis.", model.HelpText);

        await model.Back();
        Assert.Equal("JPK_PKPIR (3)", model.Current!.Cell("SystemCode"));
    }

    [Fact]
    public async Task NewVersionOfSchema_CarriesSettingsAndAsksOnlyForDifferences()
    {
        var (model, api, messages) = Screen();
        await model.Load();
        model.SelectedSection = JpkDefinitionsViewModel.Lists[1];
        model.StartField();
        model.NewLabel = "Premia — cyfrowa łączna";
        Assert.Equal("premia_cyfrowa_laczna", model.NewName);
        model.NewPlace = JpkDefinitionsViewModel.PlaceChoices.Single(x => x.Code == OwnFieldPlaces.Kpir);
        model.NewName = "premia";
        model.NewLabel = "Premia cyfrowa";
        Assert.Equal(("premia", true), (model.NewName, model.NewFormulaName.EndsWith("wpis.pole.premia", StringComparison.Ordinal)));
        await model.SaveNewField();
        Assert.Equal((false, 1, "wpis.pole.premia"), (model.IsFieldForm, model.Rows.Length, model.Current!.Cell("Formula")));

        model.SelectedSection = JpkDefinitionsViewModel.Lists[0];
        model.StartUpload();
        Assert.Equal((false, false), (model.CanCreate, model.IsTableShown));
        model.PickSchema(new(JpkSchemaFixture.LedgerName, JpkSchemaFixture.Ledger(), null));
        Assert.Equal((true, "JPK_PKPIR (3)"), (model.CanCreate, model.StartFrom.Code)); // ten sam plik we wcześniejszej wersji
        await model.CreateFromSchema();
        Assert.Equal((JpkDefinitionsViewModel.Fields, true, true), (model.Section, model.IsDraft, model.OnlyOpen));
        Assert.Equal(["PKPIRWiersz/K_17", "PKPIRWiersz/K_18"], model.Rows.Select(x => x.Cell("Path")));
        Assert.Contains("Różnice wzoru: 2", messages[^1]);
        Assert.Contains("PKPIRWiersz/K_18", model.ProblemsText);
        Section(model, JpkDefinitionsViewModel.Changes);
        Assert.Equal(["zmienione", "nowe"], model.Rows.Select(x => x.Cell("Change")));

        // Nowe pole: wartość z pola własnego, brak wstrzymuje plik.
        Section(model, JpkDefinitionsViewModel.Fields);
        JpkDefinitionRow Bonus() => Row(model, "Path", "PKPIRWiersz/K_18");
        Assert.Equal(CellEditorKinds.Choice, model.CellEditor(Bonus(), new("Missing", "Gdy pusto", "Text", 1))!.Kind);
        await model.WriteCell(Bonus(), "Value", "wpis.pole.premja");
        Assert.Contains("premja", (string)Bonus().Cell("Problem")!);
        await model.WriteCell(Bonus(), "Value", "wpis.pole.premia");
        await model.WriteCell(Bonus(), "Missing", JpkMissing.Label(JpkMissing.Block));
        await model.WriteCell(Bonus(), "Text", "Uzupełnij premię.");
        Assert.Equal(new JpkField("PKPIRWiersz/K_18", "wpis.pole.premia", JpkMissing.Block, "Uzupełnij premię."), model.Details!.Definition.Field("PKPIRWiersz/K_18"));
        Assert.Equal((null, JpkFieldStates.Label(JpkFieldStates.New)), (Bonus().Cell("Problem"), Bonus().Cell("State")));

        // Dane ogólne: miesiąc obowiązywania nie jest podpowiadany; zła treść zostaje w komórce z komunikatem.
        Section(model, JpkDefinitionsViewModel.General);
        JpkDefinitionRow From() => Row(model, "Field", "Obowiązuje od miesiąca");
        Assert.Null(From().Cell("Value"));
        Assert.Contains("miesiąc", model.ProblemsText);
        messages.Clear();
        await model.WriteCell(From(), "Value", "styczeń");
        Assert.Contains("01.2027", Assert.Single(messages));
        Assert.Single(model.CellStates);
        await model.WriteCell(From(), "Value", "01.2027");
        await model.WriteCell(Row(model, "Field", "Składa się co miesiąc"), "Value", "tak");
        Assert.Equal((202701, true), (model.Details.Definition.FromPeriod, model.Details.Definition.Modes.Contains(JpkModes.Monthly)));
        await model.WriteCell(Row(model, "Field", "Składa się co miesiąc"), "Value", "nie");
        Assert.Equal("", model.ProblemsText);
        Assert.False(model.CanApprove);

        // Próbny plik, dopiero potem zatwierdzenie; pytanie mówi, czego program nie sprawdził.
        Section(model, JpkDefinitionsViewModel.Trial);
        Assert.Equal(("Firma A", true, true, false), (Assert.Single(model.Companies).Label, model.CanTry, model.HasTrialStock, model.IsVat));
        model.TrialOpening = "abc";
        messages.Clear();
        await model.Try();
        Assert.Contains("Spis na początek", Assert.Single(messages));
        (model.TrialOpening, model.TrialClosing) = ("0", "10,50");
        await model.Try();
        Assert.Equal((Company, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 30), 10.50m), (api.Tried!.CompanyId, api.Tried.Ledger!.From!.Value, api.Tried.Ledger.To!.Value, api.Tried.Ledger.Input!.Closing!.Value));
        Assert.Equal((1, true, true), (model.Rows.Length, model.HasTrialFile, model.CanApprove));
        Assert.Contains("Różnice od pliku", model.TrialResult);
        Assert.Contains("nie znaczy, że jest poprawny podatkowo", model.ApproveQuestion);
        await model.Approve();
        Assert.Equal((JpkDefinitionStatuses.Approved, false), (model.Details.Summary.Status, model.IsDraft));
        Assert.Empty(model.EditableColumns);

        // Zmiana po próbie wymagałaby nowej; obowiązującą definicję poprawia kopia, a wycofanie przywraca wzór programu.
        await model.Back();
        Assert.Equal("wzór programu, zastąpiony własnym", Row(model, "SystemCode", "JPK_PKPIR (3)").Cell("State"));
        Assert.Contains("Wycofać obowiązującą definicję", model.DeleteQuestion);
        await model.Delete();
        Assert.Empty(api.Own);
    }

    [Fact]
    public async Task WhollyNewFile_MissingTypesRowsChecksAndDictionary()
    {
        var (model, api, messages) = Screen();
        api.Fields.AddRange([new(1, JpkSchemaFixture.Fuel, true, "1"), new(2, JpkSchemaFixture.Mileage, true, "1"), new(3, new(OwnFieldPlaces.File, "nr_sprawy", "Numer sprawy", OwnFieldKinds.Text), true, "1")]);
        await model.Load();
        model.StartUpload();
        model.PickSchema(new(JpkSchemaFixture.FleetName, JpkSchemaFixture.Fleet(), null));
        Assert.Equal("", model.StartFrom.Code);
        await model.CreateFromSchema();
        // Brakujący schemat typów: nazwa i adres, a wybrane pliki zostają w formularzu.
        Assert.Contains("TypyFloty.xsd — http://jpk.example.pl", Assert.Single(messages));
        Assert.Equal((true, JpkSchemaFixture.FleetName), (model.IsUpload, model.MainSchemaText));
        model.AddSchema(new(JpkSchemaFixture.TypesName, JpkSchemaFixture.Types(), null));
        await model.CreateFromSchema();
        Assert.Equal((JpkDefinitionsViewModel.General, true, false), (model.Section, model.IsDraft, model.OnlyOpen));
        Assert.Equal("JPK_FLOTA (1)", model.Details!.Summary.SystemCode);

        Section(model, JpkDefinitionsViewModel.Fields);
        Assert.Equal(3, model.CellEditor(Row(model, "Path", "Pojazd"), new("Source", "Źródło", "Text", 1))!.Choices!.Count(x => x.Value is "ksiega" or "srodki" or ""));
        await model.WriteCell(Row(model, "Path", "Pojazd"), "Source", "srodki");
        Assert.Equal("srodki", model.Details.Definition.Field("Pojazd")!.Source);
        model.Current = Row(model, "Path", "Pojazd/Paliwo");
        Assert.Contains("B — benzyna", model.FieldText);
        messages.Clear();
        await model.WriteCell(Row(model, "Path", "Naglowek/WariantFormularza"), "Value", "2");
        Assert.Contains("narzuca wzór", Assert.Single(messages));

        // Słowniczek i sprawdzenie dodawane wierszami.
        Section(model, JpkDefinitionsViewModel.Dictionaries);
        Assert.Equal((true, false), (model.CanEditRows, model.CanEditRow));
        await model.AddRow();
        await model.WriteCell(model.Rows[0], "Name", "paliwa");
        await model.WriteCell(model.Rows[0], "From", "benzyna");
        await model.WriteCell(model.Rows[0], "To", "B");
        await model.AddRow();
        Assert.Equal(("paliwa", 2), (model.Current!.Cell("Name"), model.Rows.Length));
        await model.DeleteRow();
        Assert.Equal(new JpkDictionaryItem("benzyna", "B"), Assert.Single(Assert.Single(model.Details.Definition.Dictionaries).Items));
        Section(model, JpkDefinitionsViewModel.Checks);
        await model.AddRow();
        await model.WriteCell(model.Rows[0], "Condition", "PUSTE(pole.nr_sprawy)");
        await model.WriteCell(model.Rows[0], "Text", "Podaj numer sprawy.");
        await model.WriteCell(model.Rows[0], "Blocks", "true");
        Assert.Equal(new JpkCheck("PUSTE(pole.nr_sprawy)", "Podaj numer sprawy.", true), Assert.Single(model.Details.Definition.Checks));

        // Pole własne pliku użyte w definicji pojawia się przy próbie.
        Section(model, JpkDefinitionsViewModel.Trial);
        Assert.Equal(("Numer sprawy", false), (Assert.Single(model.TrialInputs).Label, model.HasTrialStock));

        // Schemat: pliki ze skrótem.
        Section(model, JpkDefinitionsViewModel.Schema);
        Assert.Contains(model.Rows, x => (string?)x.Cell("Field") == "Schemat typów" && (string?)x.Cell("Value") == JpkSchemaFixture.TypesName);

        // Ktoś zmienił szkic na innym stanowisku: komunikat i świeża treść.
        api.ChangeElsewhere(model.Details.Summary.Id!.Value, x => x with { Notes = "z innego stanowiska" });
        Section(model, JpkDefinitionsViewModel.General);
        messages.Clear();
        await model.WriteCell(Row(model, "Field", "Nazwa"), "Value", "Pojazdy");
        Assert.Contains("Ktoś zmienił", Assert.Single(messages));
        Assert.Equal("z innego stanowiska", model.Details.Definition.Notes);
    }

    [Fact]
    public async Task OwnFields_EditHideAndChoiceOptions()
    {
        var (model, api, messages) = Screen();
        api.Fields.Add(new(1, JpkSchemaFixture.Fuel, true, "1"));
        await model.Load();
        model.SelectedSection = JpkDefinitionsViewModel.Lists[1];
        await model.WriteCell(model.Rows[0], "Options", "benzyna; prąd; gaz");
        await model.WriteCell(model.Rows[0], "Label", "Rodzaj paliwa");
        Assert.Equal((3, "Rodzaj paliwa"), (api.Fields[0].Field.Options!.Length, api.Fields[0].Field.Label));
        await model.ToggleField();
        Assert.Equal((false, "Pokaż pole"), (api.Fields[0].IsActive, model.ToggleFieldLabel));
        model.StartField();
        model.NewKind = JpkDefinitionsViewModel.KindChoices.Single(x => x.Code == OwnFieldKinds.Choice);
        model.NewLabel = "Stan";
        messages.Clear();
        await model.SaveNewField();
        Assert.Contains("wartości listy", Assert.Single(messages));
        Assert.True(model.IsFieldForm); // formularz zostaje z wpisanymi danymi
    }

    [Theory]
    [InlineData("Nr rejestracyjny (nowy)", "nr_rejestracyjny_nowy")]
    [InlineData("  Żółć — łączna ", "zolc_laczna")]
    [InlineData("2027 limit", "limit")]
    public void FormulaName_FromLabel(string label, string expected) => Assert.Equal(expected, JpkDefinitionsViewModel.NameOf(label));
}

internal sealed class JpkDefinitionsFakeApi : IVatowiecApiClient
{
    public readonly Dictionary<int, JpkDefinitionDetails> Own = [];
    public readonly List<OwnFieldItem> Fields = [];
    public JpkDefinitionTrialRequest? Tried;
    private int version, next = 1;

    private static JpkDefinitionSummary Summary(int? id, JpkDefinition x, string status, bool replaced = false) =>
        new(id, x.SystemCode, x.SchemaVersion, x.Name, x.FromPeriod, x.ToPeriod, x.Modes, status, replaced, id is null ? null : DateTimeOffset.UnixEpoch, id is null ? null : "Administrator");

    private JpkDefinitionDetails Details(int? id, JpkDefinition x, JpkSchemaInfo schema, string status, JpkSchemaChange[] changes, JpkSchemaFileInfo[] files, bool tested) => new(Summary(id, x, status), x, schema, null,
        changes, JpkDefinitionValidator.Validate(x, schema.Fields, [.. Fields.Where(f => f.IsActive).Select(f => f.Field)]), files, tested, id is null ? null : $"{++version}");

    private JpkDefinitionDetails Change(int id, JpkDefinition x, string status, bool tested) => Own[id] = Details(id, x, Own[id].Schema, status, Own[id].Changes, Own[id].Files, tested);
    public void ChangeElsewhere(int id, Func<JpkDefinition, JpkDefinition> change) => Change(id, change(Own[id].Definition), Own[id].Summary.Status, false);

    public Task<JpkDefinitionsResponse> JpkDefinitions() => Task.FromResult(new JpkDefinitionsResponse([.. Own.Values.Select(x => x.Summary), .. JpkDefinitionDefaults.All.Select(x =>
        Summary(null, x.Definition, JpkDefinitionStatuses.BuiltIn, Own.Values.Any(o => o.Summary.Status == JpkDefinitionStatuses.Approved && o.Definition.Kind == x.Definition.Kind)))], [.. Fields]));
    public Task<JpkDefinitionDetails> JpkDefinition(int id) => Task.FromResult(Own[id]);
    public Task<JpkDefinitionDetails> BuiltInJpkDefinition(string code)
    {
        var x = JpkDefinitionDefaults.All.Single(d => d.Definition.SystemCode == code);
        return Task.FromResult(Details(null, x.Definition, x.Schema.Info, JpkDefinitionStatuses.BuiltIn, [], [new("wzor.xsd", "00", "wbudowany w program", null, null, true)], true));
    }

    public Task<JpkDefinitionDetails> CreateJpkDefinition(JpkDefinitionCreateRequest value)
    {
        var from = value.SourceCode is { } code ? JpkDefinitionDefaults.All.Single(x => x.Definition.SystemCode == code) : null;
        static byte[] Bytes(JpkSchemaUpload x) => Convert.FromBase64String(x.ContentBase64);
        JpkSchemaInfo schema;
        try { schema = value.Schema is { } file ? JpkSchema.Load(Bytes(file), (value.Others ?? []).ToDictionary(x => x.FileName, Bytes)).Info : from!.Schema.Info; }
        catch (JpkSchemaException error) { throw new ApiException(400, error.Message) { Code = "jpk_schema_invalid" }; }
        var empty = new JpkDefinition(schema.FormCode, schema.SystemCode, schema.SchemaVersion, schema.Variant, schema.Namespace, schema.SystemCode, 0, SharedContracts.JpkDefinition.NoEnd, [JpkModes.OnDemand], true, false, [], [], []);
        var definition = from is null ? empty : from.Definition with { SystemCode = schema.SystemCode, Variant = schema.Variant, Namespace = schema.Namespace, FromPeriod = value.Schema is null ? from.Definition.FromPeriod : 0 };
        var id = next++;
        Own[id] = Details(id, definition, schema, JpkDefinitionStatuses.Draft, value.Schema is null || from is null ? [] : JpkSchema.Compare(from.Schema.Info.Fields, schema.Fields),
            [.. (value.Others ?? []).Prepend(value.Schema ?? new("wzor.xsd", "")).Select((x, i) => new JpkSchemaFileInfo(x.FileName, "AB", value.Source, DateTimeOffset.UnixEpoch, "Administrator", i == 0))], false);
        return Task.FromResult(Own[id]);
    }

    public Task<JpkDefinitionDetails> SaveJpkDefinition(int id, JpkDefinitionWriteRequest value) => value.RowVersion != Own[id].RowVersion
        ? throw new ApiException(409, "Ktoś zmienił tę definicję. Odśwież ją i ponów zmianę.") { Code = "jpk_definition_stale" } : Task.FromResult(Change(id, value.Definition, JpkDefinitionStatuses.Draft, false));
    public Task<JpkDefinitionDetails> ApproveJpkDefinition(int id, JpkDefinitionVersionRequest value) => Task.FromResult(Change(id, Own[id].Definition, JpkDefinitionStatuses.Approved, true));
    public Task DeleteJpkDefinition(int id, string rowVersion)
    {
        Assert.Equal(Own[id].RowVersion, rowVersion);
        Own.Remove(id);
        return Task.CompletedTask;
    }
    public Task<JpkDefinitionTrial> TryJpkDefinition(int id, JpkDefinitionTrialRequest value)
    {
        Tried = value;
        var x = Change(id, Own[id].Definition, Own[id].Summary.Status, true);
        return Task.FromResult(new JpkDefinitionTrial(true, [], [], 2, "PROBA_JPK.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes("<JPK/>")), "JPK_PKPIR (3), wzór programu", [new("zmieniony", "wiersz 1: K_18")], 1, x.RowVersion!));
    }
    public Task<OwnFieldItem> CreateOwnField(OwnFieldWriteRequest value)
    {
        Fields.Add(new(Fields.Count + 1, value.Field, value.IsActive, "1"));
        return Task.FromResult(Fields[^1]);
    }
    public Task<OwnFieldItem> SaveOwnField(int id, OwnFieldWriteRequest value)
    {
        var at = Fields.FindIndex(x => x.Id == id);
        Assert.Equal(Fields[at].RowVersion, value.RowVersion);
        return Task.FromResult(Fields[at] = new(id, value.Field, value.IsActive, value.RowVersion + "1"));
    }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task JpkDefinitions_NewSchemaFieldsAndOwnField_InRealWindow()
    {
        var api = new FakeApi { InstallationAdmin = true };
        return InRealWindow(api, "installation-admin", async (window, model) =>
        {
            var picked = new PickedFile(JpkSchemaFixture.LedgerName, JpkSchemaFixture.Ledger(), null);
            model.FilePicker = _ => Task.FromResult(new FilePickResult(picked, null));
            await model.OpenGusSettings();
            await Shown<Button>(window, "OpenJpkDefinitions");
            InstallationSecurityUiTests.Click(window, "OpenJpkDefinitions");
            var rows = await Shown<ListBox>(window, "JpkDefinitionRows");
            await InstallationSecurityUiTests.Until(() => rows.ItemCount == JpkDefinitionDefaults.All.Length);
            Snapshot(window, "jpk-lista");
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsUpload");
            await Shown<StackPanel>(window, "JpkDefinitionsUploadForm");
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsPickMain");
            var screen = model.JpkDefinitions!;
            await InstallationSecurityUiTests.Until(() => screen.CanCreate);
            Snapshot(window, "jpk-nowy-wzor");
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsCreate");
            await InstallationSecurityUiTests.Until(() => screen.IsDraft && rows.ItemCount == 2);
            Assert.Contains(model.JpkDefinitionTableColumns, x => x.Id == "Condition");
            Assert.Equal(1, InstallationSecurityUiTests.Find<TabStrip>(window, "JpkDefinitionsSections").SelectedIndex);
            screen.Current = screen.Rows[^1];
            Snapshot(window, "jpk-pola");
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsHelp");
            Snapshot(window, "jpk-pomoc");
            var sections = InstallationSecurityUiTests.Find<TabStrip>(window, "JpkDefinitionsSections");
            sections.SelectedIndex = 0;
            await InstallationSecurityUiTests.Until(() => screen.Section == JpkDefinitionsViewModel.General && rows.ItemCount == 10);
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsHelp");
            Snapshot(window, "jpk-dane-ogolne");
            sections.SelectedIndex = 5;
            await InstallationSecurityUiTests.Until(() => screen.IsTrial);
            Snapshot(window, "jpk-proba");
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsBack");
            await InstallationSecurityUiTests.Until(() => screen.IsFileList && rows.ItemCount == JpkDefinitionDefaults.All.Length + 1);
            sections.SelectedIndex = 1;
            await InstallationSecurityUiTests.Until(() => screen.IsOwnFieldList);
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsAddField");
            await Shown<StackPanel>(window, "JpkDefinitionsFieldForm");
            screen.NewLabel = "Premia cyfrowa";
            Snapshot(window, "jpk-pole-wlasne");
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsSaveField");
            await InstallationSecurityUiTests.Until(() => screen.IsOwnFieldList && rows.ItemCount == 1);
            InstallationSecurityUiTests.Click(window, "JpkDefinitionsClose");
            await InstallationSecurityUiTests.Until(() => model.IsGusSettings && model.JpkDefinitions == null);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly JpkDefinitionsFakeApi Definitions = new();
        public Task<JpkDefinitionsResponse> JpkDefinitions() => Definitions.JpkDefinitions();
        public Task<JpkDefinitionDetails> JpkDefinition(int id) => Definitions.JpkDefinition(id);
        public Task<JpkDefinitionDetails> BuiltInJpkDefinition(string code) => Definitions.BuiltInJpkDefinition(code);
        public Task<JpkDefinitionDetails> CreateJpkDefinition(JpkDefinitionCreateRequest value) => Definitions.CreateJpkDefinition(value);
        public Task<JpkDefinitionDetails> SaveJpkDefinition(int id, JpkDefinitionWriteRequest value) => Definitions.SaveJpkDefinition(id, value);
        public Task<OwnFieldItem> CreateOwnField(OwnFieldWriteRequest value) => Definitions.CreateOwnField(value);
    }
}
