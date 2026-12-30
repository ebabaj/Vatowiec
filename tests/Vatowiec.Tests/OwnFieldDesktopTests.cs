using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-089 §5: pola własne administratora w formularzach i tabelach — wpis ewidencji, zakładka dokumentu, środek trwały, kontrahent. Zapis tylko
// zmienionych pól, konflikt tego samego pola, puste pole bez zapisu zera. Atrapy API, dane fikcyjne.
public sealed class OwnFieldDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly OwnField Project = new(OwnFieldPlaces.Revenue, "projekt", "Projekt", OwnFieldKinds.Text);
    private static readonly OwnField Segment = new(OwnFieldPlaces.Contractor, "segment", "Segment", OwnFieldKinds.Choice, ["detal", "hurt"]);
    private static readonly OwnField Since = new(OwnFieldPlaces.Contractor, "od_kiedy", "Współpraca od", OwnFieldKinds.Date);
    private static string Own(OwnField x) => OwnColumns.Id(x.Name);

    [Fact]
    public void Columns_BelongToOneTable_AndKeepFieldDefinition()
    {
        OwnField[] fields = [JpkSchemaFixture.Bonus, JpkSchemaFixture.Fuel, Project, Segment, Since];
        var table = OwnColumns.With(TableCatalog.Contractors, fields);
        Assert.Equal(["Own:segment", "Own:od_kiedy"], table.Columns.Select(x => x.Id).Except(TableCatalog.Contractors.Columns.Select(x => x.Id)));
        Assert.Equal(table.Columns.Length, table.Columns.Select(x => x.Order).Distinct().Count());
        foreach (var field in new[] { Segment, Since })
        {
            var column = table.Columns.Single(x => x.Id == Own(field));
            var read = OwnColumns.Field(field.Place, column);
            Assert.Equal((field.Name, field.Label, field.Kind, field.Options), (read.Name, read.Label, read.Kind, read.Options));
        }
        Assert.Same(TableCatalog.Contractors, OwnColumns.With(TableCatalog.Contractors, [Project]));
        Assert.Same(TableCatalog.VatSaleEntries, OwnColumns.With(TableCatalog.VatSaleEntries, fields));
        Assert.Equal((12.5m, null), (OwnColumns.Cell([new("premia", 12.5m)], "Own:premia"), OwnColumns.Cell([new("premia")], "Own:premia")));
        Assert.Null(OwnColumns.Cell(null, "Own:premia"));

        // Edytor komórki: wybór z listy z pustą pozycją, data jak w zwykłej kolumnie daty.
        var editor = CellEditorSpec.For(table.Columns.Single(x => x.Id == Own(Segment)));
        Assert.Equal(CellEditorKinds.Choice, editor.Kind);
        Assert.Equal([null, "detal", "hurt"], editor.Choices!.Select(x => x.Value));
        Assert.NotEqual(CellEditorKinds.Choice, CellEditorSpec.For(table.Columns.Single(x => x.Id == Own(Since))).Kind);
    }

    // Pole dodane po zapisaniu układu jest widoczne; ukryte przez użytkownika nie wraca.
    [Fact]
    public void NewColumn_IsVisibleInSavedLayout_UntilUserHidesIt()
    {
        var table = OwnColumns.With(TableCatalog.Contractors, [Segment]);
        var before = new TableLayout(["Name", "Code"], [.. TableCatalog.Contractors.Columns.Select(x => x.Id)]);
        var layout = TableLayouts.Effective(table, [], before, null);
        Assert.Equal(["Name", "Code", Own(Segment)], layout.VisibleColumns.OrderBy(x => x == Own(Segment) ? 2 : x == "Code" ? 1 : 0));
        Assert.Contains(Own(Segment), TableLayouts.Effective(table, [], null, null).VisibleColumns);
        var hidden = layout with { VisibleColumns = ["Name"] };
        Assert.Equal(["Name"], TableLayouts.Effective(table, [], hidden, null).VisibleColumns);
        // Pole ukryte przez administratora znika z układu bez błędu.
        Assert.DoesNotContain(Own(Segment), TableLayouts.Effective(TableCatalog.Contractors, [], layout, null).VisibleColumns);
    }

    [Fact]
    public void ContractorQueries_UseParametersForOwnFields()
    {
        using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>().UseSqlServer().Options, new CompanyContext(Guid.NewGuid()));
        OwnField amount = new(OwnFieldPlaces.Contractor, "prog", "Próg", OwnFieldKinds.Amount);
        var columns = OwnColumns.With(TableCatalog.Contractors, [Segment, Since, amount]).Columns;
        var keys = ContractorTableQuery.Keys(db, columns);
        foreach (var filter in new TableFilter[] { new(Own(Segment), ["tajna-wartosc"], Empty: true), new(Own(Since), From: "2026-01-02"), new(Own(amount), From: "1234.5") })
        {
            var rows = TableFiltering.Apply(ContractorTableQuery.Search(ContractorTableQuery.Rows(db), [Own(Segment), Own(amount)], "tajne-szukanie", db), [filter], keys);
            var sql = TableSorting.Apply(rows, [new(filter.Column, true)], keys, ContractorTableQuery.UniqueKey).Take(101).ToQueryString();
            var query = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];
            Assert.Contains("OwnFieldValues", query);
            Assert.DoesNotContain("tajn", query);
            Assert.DoesNotContain("1234.5", query);
            Assert.DoesNotContain("2026-01-02", query);
        }
    }

    [Fact]
    public async Task RevenueCell_SavesOnlyOwnField_AndConflictShowsServerValue()
    {
        var api = new RevenueFakeApi();
        api.Own.Fields = [Project, JpkSchemaFixture.Fuel];
        var messages = new List<string>();
        var model = new RevenueViewModel(api, Company, true, action => action(), messages.Add, today: new DateOnly(2026, 12, 14));
        await model.Load();
        Assert.Contains(Own(Project), model.EditableColumns);
        Assert.DoesNotContain(Own(JpkSchemaFixture.Fuel), model.EditableColumns);
        Assert.Null(model.Rows[0].Cell(Own(Project)));

        await model.WriteCell(model.Rows[0], Own(Project), " Remont ");
        Assert.Equal("Remont", model.Rows[0].Cell(Own(Project)));
        Assert.Equal((OwnFieldPlaces.Revenue, 1, new OwnValueChange("projekt", null, new("projekt", Text: "Remont"))), (api.Own.Saves[0].Place, api.Own.Saves[0].Id, api.Own.Saves[0].Changes.Single()));
        Assert.Empty(api.Updated);
        Assert.Equal("Zapisano pole własne wpisu ewidencji.", messages[^1]);
        await model.WriteCell(model.Rows[0], Own(Project), "Remont"); // bez zmiany — bez zapisu
        Assert.Single(api.Own.Saves);

        api.Own.Values[(OwnFieldPlaces.Revenue, 1)] = [new("projekt", Text: "Wpis innej osoby")];
        Assert.Equal(OwnFieldTable.ConflictCode, (await Assert.ThrowsAsync<ApiException>(() => model.WriteCell(model.Rows[0], Own(Project), "Mój"))).Code);
        Assert.Equal("Wpis innej osoby", model.Rows[0].Cell(Own(Project)));
        await model.WriteCell(model.Rows[0], Own(Project), "");
        Assert.Null(model.Rows[0].Cell(Own(Project)));
        Assert.Null(api.Own.Saves[^1].Changes.Single().Value);
    }

    [Fact]
    public async Task DocumentEntry_SavesOwnFieldWithoutNewVersionOfEntry()
    {
        var api = new RevenueFakeApi { DocumentEntries = [new(1, 10, new(202611, new DateOnly(2026, 11, 28), [new(8.5m, 1_000)], ProofNumber: "FS 1/2026"), "v1", 1, "FS")] };
        api.Own.Fields = [Project];
        var messages = new List<string>();
        var model = new DocumentRevenueViewModel(api, Company, 10, true, action => action(), messages.Add);
        await model.Load();
        var row = Assert.Single(model.Entries);
        Assert.False(row.IsChanged);
        Assert.Single(row.OwnInputs).Text = "Remont";
        Assert.True(row.IsChanged);
        await model.SaveEntry(row);
        Assert.Equal((1, 0), (api.Own.Saves.Count, api.Updated.Count));
        Assert.Equal(("Remont", false), (model.Entries[0].OwnInputs[0].Text, model.Entries[0].IsChanged));

        // Pole własne i pole wpisu w jednym zapisie.
        model.Entries[0].OwnInputs[0].Text = "";
        model.Entries[0].Fields.Single(x => x.Column == "Notes").Text = "uwaga";
        await model.SaveEntry(model.Entries[0]);
        Assert.Equal((2, 1), (api.Own.Saves.Count, api.Updated.Count));
        Assert.Null(api.Own.Saves[^1].Changes.Single().Value);

        // Propozycja nie ma jeszcze pól własnych — wpis dostaje je po zapisie.
        await model.Propose();
        Assert.Empty(Assert.Single(model.ProposalEntries).OwnInputs);
    }

    [Fact]
    public async Task AssetCardAndList_OwnFields()
    {
        AssetEditor.PreviewDelay = TimeSpan.Zero;
        var api = new AssetFakeApi();
        api.Own.Fields = [JpkSchemaFixture.Fuel, JpkSchemaFixture.Mileage];
        var messages = new List<string>();
        var model = new AssetsViewModel(api, Company, true, action => action(), messages.Add) { Confirm = _ => Task.FromResult(true) };
        await model.Load();
        await model.WriteCell(model.Rows[0], "Own:przebieg", "1 234,5");
        Assert.Equal(1234.5m, model.Rows[0].Cell("Own:przebieg"));
        await Assert.ThrowsAsync<ArgumentException>(() => model.WriteCell(model.Rows[0], "Own:paliwo", "węgiel"));
        Assert.Single(api.Own.Saves);

        model.Current = model.Rows[0];
        await model.OpenCard();
        var card = model.Card!;
        Assert.Equal(("", "1 234,50"), (card.OwnInputs[0].Text, card.OwnInputs[1].Text.Replace('\u00a0', ' ').Replace('\u202f', ' ')));
        Assert.False(card.IsDirty);
        card.OwnInputs[0].Text = "prąd";
        Assert.True(card is { IsDirty: true, CanSave: true, CanAddEvent: false });
        await card.Save();
        Assert.Equal((0, 2, false), (api.Saves.Count, api.Own.Saves.Count, card.IsDirty)); // karta bez zmian — bez nowej wersji
        card.OwnInputs[1].Text = "dużo";
        await Assert.ThrowsAsync<ArgumentException>(card.Save);
        Assert.Equal((0, 2), (api.Saves.Count, api.Own.Saves.Count));

        // Nowa karta: pola wpisane od razu, zapis przy nadanym numerze.
        await model.Load();
        await model.NewCard();
        card = model.Card!;
        card.Name = "Regał";
        card.OwnInputs[0].Text = "benzyna";
        await card.Save();
        Assert.Equal((3, "benzyna"), (api.Own.Saves[^1].Id, api.Own.Saves[^1].Changes.Single().Value!.Text));
        Assert.False(card.IsDirty);
    }

    private static ContractorResponse Contractor(int id = 7, params OwnValue[] values) =>
        new(id, WorkspaceTestApi.A, "K7", "Fikcyjny kontrahent", "PL", RowVersion: "AAAAAAAAAAE=") { OwnValues = values };

    [Fact]
    public async Task ContractorCell_SavesOwnField_AndErrorStaysInCell()
    {
        var api = new WorkspaceTestApi { PendingSearch = Task.FromResult(new[] { Contractor() }) };
        api.Own.Fields = [Segment, Since];
        using var model = await TableViewTests.Open(api);
        Assert.Contains(Own(Segment), model.ContractorEditableColumns);
        Assert.Contains(Own(Segment), api.LastSearch!.VisibleColumns!);
        await model.WriteContractorCell(model.Contractors[0], Own(Segment), "hurt");
        Assert.Equal("hurt", TableCells.Cell(model.Contractors[0], Own(Segment)));
        Assert.Equal((OwnFieldPlaces.Contractor, 7), (api.Own.Saves.Single().Place, api.Own.Saves.Single().Id));
        Assert.Empty(api.FieldWrites);

        await model.WriteContractorCell(model.Contractors[0], Own(Since), "jutro");
        Assert.Equal(("Error", "jutro"), (model.ContractorCellStates["7|" + Own(Since)].Kind, model.ContractorCellStates["7|" + Own(Since)].Text));
        await model.WriteContractorCell(model.Contractors[0], Own(Since), "1.02.2026");
        Assert.Equal(new DateOnly(2026, 2, 1), TableCells.Cell(model.Contractors[0], Own(Since)));
        Assert.Equal("hurt", TableCells.Cell(model.Contractors[0], Own(Segment)));

        api.Own.Values[(OwnFieldPlaces.Contractor, 7)] = [new("segment", Text: "detal")];
        await model.WriteContractorCell(model.Contractors[0], Own(Segment), "");
        Assert.Equal("Error", model.ContractorCellStates["7|" + Own(Segment)].Kind);
        Assert.Equal("detal", Assert.Single(api.Own.Values[(OwnFieldPlaces.Contractor, 7)]).Text);
    }

    [Fact]
    public async Task ContractorCard_OwnFieldsInFormAndPreview()
    {
        var api = new WorkspaceTestApi { PendingSearch = Task.FromResult(new[] { Contractor() }) };
        api.Own.Fields = [Segment, Since];
        api.Own.Values[(OwnFieldPlaces.Contractor, 7)] = [new("od_kiedy", Date: new(2026, 1, 2))];
        using var model = await TableViewTests.Open(api);
        model.SelectedContractor = model.Contractors[0];
        await model.ShowContractor();
        var preview = Assert.Single(model.Card!.ContractorPreview, x => x.Title == "Pola własne");
        Assert.Equal(("Współpraca od", "02.01.2026"), (preview.Facts.Single().Label, preview.Facts.Single().Value));

        await model.EditContractor();
        var card = model.Card!;
        Assert.Equal(2, card.OwnInputs.Length);
        Assert.False(card.HasCardChanges);
        card.OwnInputs[0].Text = "detal";
        Assert.True(card.HasCardChanges);
        await card.SaveContractor();
        Assert.Equal((0, 1, false), (api.Writes, api.Own.Saves.Count, card.HasCardChanges)); // dane kontrahenta bez zmian — bez nowej wersji
        Assert.Equal("Zapisano pola własne kontrahenta.", model.Message);

        // Konflikt: w formularzu zostaje wartość z serwera.
        api.Own.Values[(OwnFieldPlaces.Contractor, 7)] = [new("segment", Text: "hurt")];
        card.OwnInputs[0].Text = "";
        await card.SaveContractor();
        Assert.Equal("hurt", card.OwnInputs[0].Text);
    }

    // ADR-089 §12: osobna sekcja ustawień — dodanie, zmiana w komórkach, ukrycie; nazwa w formułach tylko przy polach, z których korzysta plik JPK.
    [Fact]
    public async Task Settings_AddEditHideField_AndRefreshTables()
    {
        var (api, messages, places) = (new JpkDefinitionsFakeApi(), new List<string>(), new List<string>());
        var model = new OwnFieldsViewModel(api, async action =>
        {
            try { await action(); }
            catch (Exception error) when (error is ApiException or ArgumentException) { messages.Add(error.Message); }
        }, messages.Add)
        { FieldsChanged = x => { places.Add(x); return Task.CompletedTask; } };
        await model.Load();
        Assert.Contains("Nie ma jeszcze", model.StateText);
        model.Start();
        Assert.Equal((OwnFieldPlaces.Document, OwnFieldKinds.Text), (model.NewPlace.Code, model.NewKind.Code));
        model.NewLabel = "Cel — zakupu łączny";
        Assert.Equal(("cel_zakupu_laczny", false, ""), (model.NewName, model.IsNewInJpk, model.NewFormulaName));
        await model.SaveNew();
        Assert.Equal((false, 1, null), (model.IsForm, model.Rows.Length, model.Current!.Cell("Formula")));

        model.Start();
        model.NewPlace = OwnFieldsViewModel.PlaceChoices.Single(x => x.Code == OwnFieldPlaces.Asset);
        model.NewKind = OwnFieldsViewModel.KindChoices.Single(x => x.Code == OwnFieldKinds.Choice);
        model.NewLabel = "Paliwo";
        messages.Clear();
        await model.SaveNew();
        Assert.Contains("wartości listy", Assert.Single(messages));
        Assert.True(model.IsForm); // formularz zostaje z wpisanymi danymi
        model.NewOptions = "benzyna; prąd";
        await model.SaveNew();
        Assert.EndsWith("pole.paliwo", (string)model.Current!.Cell("Formula")!);
        Assert.Equal([OwnFieldPlaces.Document, OwnFieldPlaces.Asset], places);

        await model.WriteCell(model.Current, "Options", "benzyna; prąd; gaz");
        await model.WriteCell(model.Current, "Label", "Rodzaj paliwa");
        Assert.Equal((3, "Rodzaj paliwa"), (api.Fields[1].Field.Options!.Length, api.Fields[1].Field.Label));
        await model.Toggle();
        Assert.Equal((false, 1, "Pokaż pole"), (api.Fields[1].IsActive, model.Rows.Length, model.ToggleLabel));
        model.ShowHidden = true;
        Assert.Equal(2, model.Rows.Length);
    }

    [Theory]
    [InlineData("Nr rejestracyjny (nowy)", "nr_rejestracyjny_nowy")]
    [InlineData("  Żółć — łączna ", "zolc_laczna")]
    [InlineData("2027 limit", "limit")]
    public void FormulaName_FromLabel(string label, string expected) => Assert.Equal(expected, OwnFieldsViewModel.NameOf(label));
}

// Pola własne w pamięci: jak serwer — zapis zgłasza konflikt, gdy widziana wartość nie jest zapisaną.
internal sealed class OwnFieldFake
{
    public OwnField[] Fields = [];
    public readonly Dictionary<(string Place, int Id), OwnValue[]> Values = [];
    public readonly List<(string Place, int Id, OwnValueChange[] Changes)> Saves = [];

    public Task<OwnFieldsResponse> Read(string place, int? recordId = null) => Task.FromResult(new OwnFieldsResponse([.. Fields.Where(x => x.Place == place)],
        [.. Values.Where(x => x.Key.Place == place && (recordId is null || x.Key.Id == recordId)).SelectMany(x => x.Value.Select(v => new OwnRecordValue(x.Key.Id, v)))]));

    public Task<OwnFieldsResponse> Save(string place, int recordId, OwnValuesRequest value)
    {
        var current = Values.GetValueOrDefault((place, recordId)) ?? [];
        foreach (var x in value.Changes)
        {
            var saved = current.FirstOrDefault(v => v.Name == x.Name);
            if (saved is null ? x.Seen is not null : !saved.Same(x.Seen)) throw new ApiException(409, "Ktoś zmienił w tym czasie to pole.") { Code = OwnFieldTable.ConflictCode };
            current = [.. current.Where(v => v.Name != x.Name), .. x.Value is { } next ? [next] : Array.Empty<OwnValue>()];
        }
        Saves.Add((place, recordId, value.Changes));
        Values[(place, recordId)] = current;
        return Read(place, recordId);
    }

    public TableViewResponse View(string table)
    {
        var definition = OwnColumns.With(TableCatalog.Find(table)!, Fields);
        return new(table, definition.Available([]), TableCatalog.EffectiveColumns(definition, [], null, null), 50, "Factory", null, null);
    }
}

// Formularze i tabele z polami własnymi w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task OwnFields_InFormsAndTables_InRealWindow()
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "ViewDocuments", "EditDocuments"],
            ContractorRow = (company, id) => new(id, company, "KARTA", "Fikcyjny kontrahent karty", "PL", RowVersion: "AAAAAAAAAAE=")
        };
        api.Own.Fields = [JpkSchemaFixture.Fuel, JpkSchemaFixture.Mileage, new(OwnFieldPlaces.Revenue, "projekt", "Projekt", OwnFieldKinds.Text),
            new(OwnFieldPlaces.Contractor, "segment", "Segment", OwnFieldKinds.Choice, ["detal", "hurt"]), new(OwnFieldPlaces.Contractor, "od_kiedy", "Współpraca od", OwnFieldKinds.Date)];
        api.Own.Values[(OwnFieldPlaces.Revenue, 1)] = [new("projekt", Text: "Remont")];
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
            model.SelectedContractor = new(41, A, "KARTA", "Fikcyjny kontrahent karty", "PL");
            await model.EditContractor();
            var card = model.Card!;
            var segment = await Shown<ComboBox>(window, "OwnField_segment");
            segment.SelectedItem = "hurt";
            card.OwnInputs[1].Date = new(2026, 2, 3);
            Assert.Equal(("hurt", true), (card.OwnInputs[0].Text, card.HasCardChanges));
            var since = window.GetVisualDescendants().OfType<CalendarDatePicker>().Single(x => x.IsEffectivelyVisible && AutomationProperties.GetAutomationId(x) == "OwnField_od_kiedy");
            await Until(() => since.SelectedDate == new DateTime(2026, 2, 3) && since.Text?.Contains("2026") == true);
            await Task.Delay(100);
            Snapshot(window, "wlasne-kontrahent");
            await card.SaveContractor();
            Assert.Equal((1, "hurt"), (api.Own.Saves.Count, card.OwnInputs[0].Text));
            segment = await Shown<ComboBox>(window, "OwnField_segment");
            await Until(() => segment.SelectedItem as string == "hurt");
            await model.ShowContractor();
            await Shown<ItemsControl>(window, "ContractorPreview");
            Snapshot(window, "wlasne-podglad");
            model.CancelEditor();

            await model.OpenAssets();
            var screen = model.Assets!;
            var rows = await Shown<ListBox>(window, "AssetRows");
            await Until(() => rows.ItemCount == 2);
            screen.Current = screen.Rows[0];
            await screen.OpenCard();
            // Pole kwoty i tekstu to dwie kontrolki jednego pola — widoczna jest jedna.
            TextBox? Mileage() => window.GetVisualDescendants().OfType<TextBox>().SingleOrDefault(x => x.IsEffectivelyVisible && AutomationProperties.GetAutomationId(x) == "OwnField_przebieg");
            await Until(() => Mileage() is not null);
            Mileage()!.Text = "120500";
            Find<ComboBox>(window, "OwnField_paliwo").SelectedItem = "benzyna";
            Mileage()!.BringIntoView();
            await Until(() => screen.Card!.CanSave);
            Snapshot(window, "wlasne-srodek");
            await Until(() => Find<Button>(window, "AssetSave").IsEffectivelyEnabled);
            Click(window, "AssetSave");
            await Until(() => api.Own.Saves.Count == 2 && !screen.Card!.IsDirty);
            await Until(() => Find<Button>(window, "AssetBack").IsEffectivelyEnabled);
            Click(window, "AssetBack");
            await Until(() => screen.IsList && rows.ItemCount == 2);
            Assert.Equal((120500m, "benzyna"), (screen.Rows[0].Cell("Own:przebieg"), screen.Rows[0].Cell("Own:paliwo")));
            await ToLastColumn(rows, "Przebieg");
            Snapshot(window, "wlasne-srodki");

            await model.OpenRevenue();
            while (model.Revenue!.Period.To > 202611) await model.Revenue.Period.Previous();
            var entries = await Shown<ListBox>(window, "RevenueRows");
            await Until(() => entries.ItemCount == 1);
            Assert.Equal("Remont", model.Revenue.Rows[0].Cell("Own:projekt"));
            await ToLastColumn(entries, "Projekt");
            Snapshot(window, "wlasne-ewidencja");

            // Kolumna własna jest na końcu tabeli: przewinięcie w prawo pokazuje jej nagłówek.
            async Task ToLastColumn(ListBox list, string header)
            {
                var scroll = list.GetVisualAncestors().OfType<ScrollViewer>().First(x => x.Extent.Width > x.Viewport.Width + 1);
                scroll.Offset = new(scroll.Extent.Width - scroll.Viewport.Width, 0);
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && x.Text == header));
                await Task.Delay(100);
            }
        });
    }

    private sealed partial class FakeApi
    {
        public readonly OwnFieldFake Own = new();
        public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => Own.Read(place, recordId);
        public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => Own.Save(place, recordId, value);
        public Task<TableViewResponse> TableView(Guid companyId, string table) => Task.FromResult(Own.Fields.Length == 0 ? TableCatalog.Factory(table, []) : Own.View(table));
    }
}
