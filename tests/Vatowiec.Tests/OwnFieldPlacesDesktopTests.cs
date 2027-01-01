using Vatowiec.Core.Application.Legacy;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-089 §12: pola własne dokumentów, pozycji, towarów, wierszy ewidencji VAT i pozycji karty kontrahenta oraz cel i miejsce ze starego programu
// (ADR-080 §10.15). Zapis jest osobny — nie zmienia wersji rekordu ani jego treści. Atrapy API, dane fikcyjne.
public sealed class OwnFieldPlacesDesktopTests
{
    static OwnFieldPlacesDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static readonly OwnField Purpose = new(OwnFieldPlaces.Document, "cel", "Cel", OwnFieldKinds.Text);
    private static readonly OwnField Budget = new(OwnFieldPlaces.Document, "budzet", "Budżet", OwnFieldKinds.Amount);
    private static readonly OwnField LinePlace = new(OwnFieldPlaces.DocumentLine, "miejsce", "Miejsce", OwnFieldKinds.Text);
    private static string Own(OwnField x) => OwnColumns.Id(x.Name);

    private static DocumentListItem Item(int id) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");
    private static DocumentResponse Content() => new(7, WorkspaceTestApi.A,
        new DocumentData(new DocumentHeaderData(1, Number: "FV 7/2026", IssueDate: new(2026, 11, 2), CurrencyCode: "PLN"),
            Lines: [new(1, Name: "Usługa A", NetAmount: 60m), new(2, Name: "Usługa B", NetAmount: 40m)]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
    { LineIds = [71, 72] };

    private static async Task<(MainViewModel Model, WorkspaceTestApi Api, DocumentsViewModel Screen)> Documents()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], DocumentList = [Item(7), Item(9)] };
        foreach (var id in new[] { 7, 9 }) api.DocumentContents[id] = Content() with { Id = id };
        api.Own.Fields = [Purpose, Budget, LinePlace];
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        screen.Selected = screen.Rows[0];
        await screen.Details.Loading;
        return (model, api, screen);
    }

    [Fact]
    public async Task DocumentCells_SaveOwnFields_WithoutTouchingDocument()
    {
        var (model, api, screen) = await Documents();
        using var _m = model;
        Assert.Contains(Own(Purpose), screen.EditableColumns);
        Assert.DoesNotContain(Own(LinePlace), screen.EditableColumns); // pole pozycji nie trafia na listę dokumentów
        await screen.WriteCell(screen.Rows[0], Own(Purpose), " Remont biura ", null);
        await screen.WriteCell(screen.Rows[0], Own(Budget), "1 250,50", null);
        Assert.Equal(("Remont biura", 1250.5m), (screen.Rows[0].OwnCell(Purpose), screen.Rows[0].OwnCell(Budget)));
        Assert.Equal((2, 0, "AAAAAAAAAAE="), (api.Own.Saves.Count, api.DocumentPatches.Count, screen.Rows[0].RowVersion));

        await screen.WriteCell(screen.Rows[0], Own(Budget), "dużo", null);
        Assert.Contains(screen.CellStates!.Values, x => x.Kind == "Validation" && x.Text == "dużo");
        Assert.Equal(2, api.Own.Saves.Count);

        // Zmiana innej osoby zostaje, a wpisany tekst nie znika.
        api.Own.Values[(OwnFieldPlaces.Document, 7)] = [new("cel", Text: "Wpis innej osoby")];
        await screen.WriteCell(screen.Rows[0], Own(Purpose), "Mój", null);
        Assert.Contains(screen.CellStates!.Values, x => x.Kind == "Conflict" && x.Text == "Mój");
        Assert.Equal("Wpis innej osoby", Assert.Single(api.Own.Values[(OwnFieldPlaces.Document, 7)]).Text);
    }

    [Fact]
    public async Task DocumentCells_ForMarkedRows_ReplaceOtherValueOnlyWithConsent()
    {
        var (model, api, screen) = await Documents();
        using var _m = model;
        await screen.WriteCell(screen.Rows[1], Own(Purpose), "Zostaje", null);
        var agree = false;
        screen.Confirm = _ => Task.FromResult(agree);
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        await screen.WriteCell(screen.Rows[0], Own(Purpose), "Remont", null, true);
        Assert.Equal(["Remont", "Zostaje"], screen.Rows.Select(x => x.OwnCell(Purpose)));
        agree = true;
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        await screen.WriteCell(screen.Rows[0], Own(Purpose), "Budowa", null, true);
        Assert.Equal(["Budowa", "Budowa"], screen.Rows.Select(x => x.OwnCell(Purpose)));
        Assert.Empty(api.DocumentPatches);
    }

    [Fact]
    public async Task DocumentLines_SaveToTheirOwnLine_AlsoAfterChangeOfDocument()
    {
        var (model, api, screen) = await Documents();
        using var _m = model;
        await screen.WriteDetail(screen.Details.Lines[1], Own(LinePlace), "Magazyn", null);
        Assert.Equal((OwnFieldPlaces.DocumentLine, 72), (api.Own.Saves.Single().Place, api.Own.Saves.Single().Id));
        Assert.Equal((null, "Magazyn"), (screen.Details.Lines[0].Cell(Own(LinePlace)), screen.Details.Lines[1].Cell(Own(LinePlace))));

        // Zapis treści zakłada pozycje od nowa: zmiana wpisana zaraz po nim trafia do pozycji w tym samym miejscu, z nowym numerem.
        await screen.WriteDetail(screen.Details.Lines[0], "Name", "Usługa C", null);
        api.DocumentContents[7] = api.DocumentContents[7] with { LineIds = [81, 82] };
        await screen.Details.Refresh(7);
        screen.Details.MarkedLines = [screen.Details.Lines[0], screen.Details.Lines[1]];
        screen.Confirm = _ => Task.FromResult(true);
        await screen.WriteDetail(screen.Details.Lines[0], Own(LinePlace), "Biuro", null, true);
        Assert.Equal([81, 82], api.Own.Saves.Skip(1).Select(x => x.Id).Order());

        // Wiersz „dodaj pozycję” nie ma jeszcze pozycji, do której dałoby się coś zapisać.
        var saves = api.Own.Saves.Count;
        await screen.WriteDetail(screen.Details.Lines[^1], Own(LinePlace), "Biuro", null);
        Assert.Equal(saves, api.Own.Saves.Count);
    }

    [Fact]
    public async Task DocumentForm_OwnFieldsOnly_DoNotSaveDocument_AndContentChangeKeepsLineSources()
    {
        var (model, api, screen) = await Documents();
        using var _m = model;
        await screen.Open();
        var editor = screen.Editor!;
        Assert.Equal(2, editor.OwnInputs.Length);
        Assert.False(editor.IsDirty);
        editor.OwnInputs[0].Text = "Remont";
        editor.SetLineCell(editor.Lines[1], Own(LinePlace), "Magazyn");
        Assert.True(editor.IsDirty);
        await screen.Save();
        Assert.Empty(api.SavedDocuments);
        Assert.Equal([(OwnFieldPlaces.Document, 7), (OwnFieldPlaces.DocumentLine, 72)], api.Own.Saves.Select(x => (x.Place, x.Id)));

        editor = screen.Editor!;
        editor.Lines[0].Name = "Usługa zmieniona";
        await screen.Save();
        // Serwer przenosi pola własne na nowe pozycje według wskazanych pozycji źródłowych.
        Assert.Equal([71, 72], Assert.Single(api.SavedDocuments).LineSources!);
        Assert.Equal(2, api.Own.Saves.Count);
    }

    [Fact]
    public async Task DocumentForm_WrongOwnValue_StopsWholeSave()
    {
        var (model, api, screen) = await Documents();
        using var _m = model;
        await screen.Open();
        screen.Editor!.Lines[0].Name = "Usługa zmieniona";
        screen.Editor.OwnInputs[1].Text = "dużo";
        await screen.Save();
        Assert.Empty(api.SavedDocuments); Assert.Empty(api.Own.Saves);
        Assert.True(screen.Editor.IsDirty);
    }

    [Fact]
    public async Task Product_OwnFieldInCellAndForm()
    {
        OwnField shelf = new(OwnFieldPlaces.Product, "regal", "Regał", OwnFieldKinds.Text);
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], ProductCount = 2 };
        api.Own.Fields = [shelf];
        using var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("Products");
        var screen = model.DocumentDictionaries!;
        Assert.Contains(Own(shelf), model.DictionaryColumns.Select(x => x.Id));
        Assert.Contains(Own(shelf), screen.EditableColumns);
        await screen.WriteCell((DictionaryTableRow)screen.Rows[0], Own(shelf), "A-12", null, false);
        Assert.Equal((OwnFieldPlaces.Product, 1, "A-12"), (api.Own.Saves.Single().Place, api.Own.Saves.Single().Id, TableCells.Cell(screen.Rows[0], Own(shelf))));
        Assert.Empty(api.SavedDictionaryRows);

        // Kopia towaru zapisuje pola własne przy nowym wpisie (ADR-092 §11.33); oryginał się nie zmienia.
        screen.Selected = screen.Rows[0]; screen.Duplicate();
        Assert.Equal("A-12", screen.OwnInputs.Single().Text);
        screen.Fields!.Single(x => x.Column.Name == "Code").Text = "T99";
        await screen.Save();
        Assert.Equal("T99", api.SavedDictionaryRows.Single().Values["Code"]);
        Assert.Equal((2, "A-12"), (api.Own.Saves[^1].Id, api.Own.Saves[^1].Changes.Single().Value?.Text));

        screen.Definition = DocumentDictionaries.Find("VatRates");
        Assert.DoesNotContain(screen.EditableColumns, OwnColumns.Is); // słownik konfiguracyjny nie ma pól własnych
    }

    [Fact]
    public async Task VatEntryCell_SavesOwnField()
    {
        OwnField note = new(OwnFieldPlaces.VatEntry, "sprawa", "Sprawa", OwnFieldKinds.Text);
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], VatEntryRows = [LinkedDocumentDesktopTests.Entry(1, 7)] };
        api.Own.Fields = [note];
        using var model = await TableViewTests.Open(api);
        await model.OpenVatRegisters();
        var screen = model.VatRegisters!;
        Assert.Contains(Own(note), screen.EditableColumns);
        await screen.WriteCell(screen.Rows[0], Own(note), "S/12");
        Assert.Equal((OwnFieldPlaces.VatEntry, 1, "S/12"), (api.Own.Saves.Single().Place, api.Own.Saves.Single().Id, screen.Rows[0].Cell(Own(note))));
    }

    [Fact]
    public async Task ContractorAddressCell_SavesOwnFieldOfThatTab()
    {
        OwnField ramp = new(OwnFieldPlaces.Address, "rampa", "Rampa", OwnFieldKinds.Choice, ["tak", "nie"]);
        OwnField birthday = new(OwnFieldPlaces.Contact, "imieniny", "Imieniny", OwnFieldKinds.Date);
        var api = new WorkspaceTestApi { PendingSearch = Task.FromResult(new[] { new ContractorResponse(7, WorkspaceTestApi.A, "K7", "Fikcyjny kontrahent", "PL", RowVersion: "AAAAAAAAAAE=") }) };
        api.Own.Fields = [ramp, birthday];
        using var model = await TableViewTests.Open(api);
        model.SelectedContractor = model.Contractors[0];
        await model.EditContractor();
        var card = model.Card!;
        card.SelectedTab = 1;
        Assert.Contains(Own(ramp), card.DetailEditableColumns);
        Assert.DoesNotContain(Own(birthday), card.DetailEditableColumns);
        var id = card.DetailTableRows[0].Detail.Id;
        await card.WriteDetailCell(card.DetailTableRows[0], Own(ramp), "tak");
        Assert.Equal((OwnFieldPlaces.Address, id), (api.Own.Saves.Single().Place, api.Own.Saves.Single().Id));
        Assert.Equal("tak", card.DetailTableRows.Single(x => x.Detail.Id == id).Cell(Own(ramp)));
        Assert.Empty(api.DetailWrites);
        await card.WriteDetailCell(card.DetailTableRows[0], Own(ramp), "może");
        Assert.Equal("Error", card.DetailCellStates.Single().Value.Kind);
    }

    private static LegacyPackage Package(LegacyFixture data) => LegacyPackage.Read(data.Zip());

    [Fact]
    public void Legacy_PurposeAndPlace_AreReadFromTheirRecords()
    {
        var package = Package(LegacyFixture.Company().Set("KD", 0, "CEL", "Remont").Set("KD", 1, "MIEJSCE", "Hala 2").Set("DK", 0, "CEL", "własna firma").Set("DK", 1, "CEL", "Serwis")
            .Add("KTLG", ("KOD_TU", "P1"), ("NAZWA", "Usługa A")).Add("KTLG", ("KOD_TU", "P2"), ("NAZWA", "Usługa B"))
            .Add("RVP", ("NR_DOK", "S00001"), ("LP", "1"), ("KOD_TU", "P1"), ("NETTO", "400.00")).Add("RVP", ("NR_DOK", "S00001"), ("LP", "2"), ("KOD_TU", "P2"), ("NETTO", "600.00"), ("MIEJSCE", "Magazyn")));
        LegacyOwnValue[] Read(string key) => LegacyOwnValues.Read(package, LegacyOwnValues.Source(key)!);
        Assert.Equal([new("S00001", "Remont")], Read("KD.CEL"));
        Assert.Equal([new("Z00001", "Hala 2")], Read("KD.MIEJSCE"));
        Assert.Equal([new("0001", "Serwis")], Read("DK.CEL")); // karta własnej firmy zostaje bez zmian
        Assert.Equal([new("S00001", "Magazyn", 2, "Usługa B")], Read("RVP.MIEJSCE"));
        Assert.Empty(LegacyOwnValues.Read(Package(LegacyFixture.Company()), LegacyOwnValues.Sources[0])); // stary program bez tych pól
    }

    // Zakładka „Słowniki”: pole wskazuje użytkownik; „nie przenoś” to też decyzja, a brak decyzji nie daje się zatwierdzić.
    [Fact]
    public void Legacy_MappingEditor_ChoosesOwnFieldOrLeaves()
    {
        LegacyMappingRow row = new(LegacyMappingKinds.OwnField, "KD.CEL", "Dokument — cel", "Cel transakcji", 3, null, null, null, null, "Wybierz pole własne albo „nie przenoś”.", null);
        LegacyMappingView view = new([row], [], [], [], [], []) { OwnFields = [new("KD.CEL", "cel", "Cel"), new("DK.CEL", "cel_kontrahenta", "Cel kontrahenta")] };
        var editor = new LegacyMappingEditor(row, view);
        Assert.True(editor.IsOwnField);
        Assert.Null(editor.Target);
        Assert.Equal([LegacyMappingEditor.NoOwnFieldText, "Cel"], editor.OwnFields.Select(x => x.Text));
        editor.OwnField = editor.OwnFields[1];
        Assert.Equal(new LegacyTarget(OwnField: "cel"), editor.Target);
        editor.OwnField = editor.OwnFields[0];
        Assert.Equal(new LegacyTarget(), editor.Target);
        Assert.True(new LegacyMappingEditor(row, view with { OwnFields = [] }).HasNoOwnFields);
    }
}

internal static class OwnFieldTestCells
{
    public static object? OwnCell(this DocumentListItem row, OwnField field) => TableCells.Cell(row, OwnColumns.Id(field.Name));
}
