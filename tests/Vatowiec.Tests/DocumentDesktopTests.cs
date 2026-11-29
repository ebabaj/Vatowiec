using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Tests;

// ADR-049: ekrany DOKUMENTY i słowników w kliencie Avalonia (model widoku, bez serwera).
public sealed class DocumentDesktopTests
{
    [Fact]
    public async Task Documents_ListNewLineIndexesPolishNumbersAndSave()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        Assert.True(model.CanViewDocuments); Assert.True(model.CanEditDocuments);
        await model.OpenDocuments();
        var screen = Assert.IsType<DocumentsViewModel>(model.Documents);
        Assert.True(model.IsDocumentsScreen); Assert.False(model.IsBrowsingWorkspace);
        Assert.Equal("Dane fikcyjne", Assert.Single(screen.Rows).Counterparty);

        screen.New();
        var editor = Assert.IsType<DocumentEditor>(screen.Editor);
        Assert.Equal(1, editor.Kind?.Id);
        editor.AddLine(); editor.AddLine();
        editor.Lines[1].Name = "Druga"; editor.Lines[1].NetAmount = "1 234,50";
        editor.Descriptions.Add(new DescriptionRow(editor.Choices) { Kind = editor.Choices.DescriptionKinds[0], Line = editor.Choices.LineChoices[2], Value = "Opis drugiej" });
        editor.TotalAmount = "1518,44";
        Assert.True(screen.IsDirty); Assert.True(model.HasUnsavedChanges);
        // Usunięcie pierwszej pozycji przesuwa wskazanie opisu z pozycji 2 na 1.
        editor.RemoveLine(editor.Lines[0]);
        Assert.Equal(0, editor.Descriptions[0].Line.Id);
        await screen.Save();
        var saved = Assert.Single(api.SavedDocuments);
        Assert.NotNull(saved.OperationId); Assert.Null(saved.RowVersion);
        Assert.Equal(1234.50m, Assert.Single(saved.Data.Lines!).NetAmount);
        Assert.Equal(0, Assert.Single(saved.Data.Descriptions!).LineIndex);
        Assert.Equal(1518.44m, saved.Data.Header.TotalAmount);
        Assert.False(screen.Editor!.IsNew); Assert.False(screen.IsDirty);

        screen.Editor.TotalAmount = "12x";
        await screen.Save();
        Assert.Contains("wpisz liczbę", model.Message);
        Assert.Single(api.SavedDocuments);

        await screen.OpenId(7);
        Assert.Equal("FV 1/2026", screen.Editor!.Number);
        screen.Editor.Notes = "zmiana";
        await screen.Save();
        Assert.Equal("AAAAAAAAAAE=", api.SavedDocuments[^1].RowVersion);
        Assert.Null(api.SavedDocuments[^1].OperationId);
    }

    [Fact]
    public async Task Documents_ReadOnlyWithoutEditPermission()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] };
        var model = await TableViewTests.Open(api);
        Assert.False(model.CanEditDocuments);
        await model.OpenDocuments();
        model.Documents!.New();
        Assert.Null(model.Documents.Editor);
        var noAccess = await TableViewTests.Open(new WorkspaceTestApi());
        Assert.False(noAccess.CanViewDocuments);
        await noAccess.OpenDocuments();
        Assert.Null(noAccess.Documents);
    }

    [Fact]
    public async Task Dictionaries_BuildFieldsFromDefinitionsAndSaveInvariantDecimal()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries("VatRates");
        var screen = Assert.IsType<DocumentDictionariesViewModel>(model.DocumentDictionaries);
        Assert.Equal("VatRates", screen.Definition?.Name);
        screen.Selected = Assert.Single(screen.Rows);
        screen.Open();
        var rate = screen.Fields!.Single(x => x.Column.Name == "Rate");
        Assert.Equal("23,00", rate.Text);
        rate.Text = "12,5";
        Assert.True(screen.IsDirty);
        await screen.Save();
        var saved = Assert.Single(api.SavedDictionaryRows);
        Assert.Equal("12.5", saved.Values["Rate"]); Assert.Equal("true", saved.Values["IsActive"]);
        Assert.Equal("AAAAAAAAAAE=", saved.RowVersion);
    }
}
