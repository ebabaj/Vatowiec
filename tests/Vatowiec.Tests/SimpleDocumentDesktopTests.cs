using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.18: prosty formularz dokumentu — kontrahent jednym polem, zapis razem z ewidencjami, seria dokumentów. Dane fikcyjne.
public sealed class SimpleDocumentDesktopTests
{
    private const int Sale = 1, Purchase = 2, Seller = 11, Buyer = 12;

    private static DocumentEditor Editor(DocumentData? saved = null)
    {
        var choices = new DocumentChoices(new DocumentLookups(
            [new(Sale, "FS", "Faktura sprzedaży", "Sale", null, null, null, true), new(Purchase, "FZ", "Faktura zakupu", "Purchase", null, null, null, true),
                new(3, "WEW", "Dowód wewnętrzny", "Internal", null, null, null, true)],
            [new(Seller, "Seller", "Sprzedawca", true), new(Buyer, "Buyer", "Nabywca", true)], [new(1, "COR", "Korekta", true)], [], [],
            [new(1, "23", 23m, "23%", true)], [new(1, "KR", "Transakcja krajowa", true)], [], [], [new(5, "KPIR-SPRZEDAZ", "Sprzedaż", true)], [], [new("CASH", "Gotówka", 1, true), new("TRANSFER", "Przelew", 6, true)], ["PLN"]));
        var editor = saved is null ? new DocumentEditor(choices, null, Sale) : new DocumentEditor(choices, new DocumentResponse(7, Guid.Empty, saved, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AA=="));
        editor.UsePartyLoader(_ => Task.FromResult<DocumentPartyView[]>([]));
        editor.UseRegisters([Register(1, "Sprzedaż", "Sale"), Register(2, "Zakup (100%)", "Purchase"), Register(3, "Nieużywany", "Sale", false)]);
        return editor;
    }
    private static DocumentDictionaryRow Register(int id, string name, string side, bool active = true) =>
        new(id, new() { ["Code"] = $"R{id}", ["Name"] = name, ["Kind"] = side, ["IsActive"] = active ? "true" : "false" }, "AA==");
    private static (int Role, int Contractor)[] Parties(DocumentEditor editor) => [.. editor.Data().Parties!.Select(x => (x.PartyRoleId, x.ContractorId)).Order()];

    [Fact]
    public void Counterparty_SetsBothSides_AndFollowsKind()
    {
        var editor = Editor();
        Assert.True(editor.PicksCounterparty);
        editor.SetCounterparty(8, "Fikcyjna Alfa · 1234563218");
        Assert.Equal([(Seller, 0), (Buyer, 8)], Parties(editor));
        Assert.Equal("Fikcyjna Alfa · 1234563218", editor.CounterpartyText);
        // Sprzedaż → zakup: ten sam kontrahent jest teraz sprzedawcą.
        editor.Kind = editor.Choices.Kinds[1];
        Assert.Equal([(Seller, 8), (Buyer, 0)], Parties(editor));
        Assert.Equal((8, "Fikcyjna Alfa · 1234563218"), (editor.CounterpartyId, editor.CounterpartyText));
        editor.SetCounterparty(9, "Fikcyjna Beta");
        Assert.Equal([(Seller, 9), (Buyer, 0)], Parties(editor));
        editor.CounterpartyText = "";
        Assert.Equal([(Buyer, 0)], Parties(editor));
        editor.Kind = editor.Choices.Kinds[2]; // dokument wewnętrzny nie ma kontrahenta
        Assert.False(editor.PicksCounterparty);
    }

    // Zgłoszenie właściciela 2026-12-25: nowy dokument od razu pokazuje własną firmę; zmiana rodzaju przestawia ją na właściwą stronę.
    [Fact]
    public void NewDocument_StartsWithOwnCompany_ThatFollowsKind()
    {
        var editor = Editor();
        editor.StartWithOwnCompany();
        Assert.Equal([(Seller, 0)], Parties(editor)); Assert.True(editor.Seller.IsOwnCompany); Assert.False(editor.IsDirty);
        editor.Kind = editor.Choices.Kinds[1];
        Assert.Equal([(Buyer, 0)], Parties(editor));
        editor.Kind = editor.Choices.Kinds[2];
        Assert.Empty(Parties(editor));
        editor.Kind = editor.Choices.Kinds[0];
        Assert.Equal([(Seller, 0)], Parties(editor));
        editor.SetCounterparty(8, "Fikcyjna Alfa");
        editor.Kind = editor.Choices.Kinds[1];
        Assert.Equal([(Seller, 8), (Buyer, 0)], Parties(editor));
        // Strona wpisana ręcznie nie jest ruszana.
        var other = Editor(); other.StartWithOwnCompany();
        other.Parties.Add(new PartyRow(other.Choices) { Role = other.Choices.PartyRoles[1], Contractor = other.Choices.Contractor(8) });
        other.Kind = other.Choices.Kinds[1];
        Assert.Equal([(Seller, 0), (Buyer, 8)], Parties(other));
    }

    // Przegląd 98c977d, R19: pole kontrahenta pokazuje tego, kto jest w dokumencie, także po zmianie na zakładce „Strony”.
    [Fact]
    public void Counterparty_ShowsPartyChangedOnPartiesTab()
    {
        var editor = Editor();
        editor.SetCounterparty(8, "Fikcyjna Alfa · 1234563218");
        var buyer = editor.Parties.Single(x => x.Role!.Id == Buyer);
        buyer.Contractor = editor.Choices.Contractor(9, "Fikcyjna Beta");
        Assert.Equal([(Seller, 0), (Buyer, 9)], Parties(editor));
        Assert.Equal((9, "Fikcyjna Beta"), (editor.CounterpartyId, editor.CounterpartyText));
        editor.IsSimple = true;
        Assert.Equal("Fikcyjna Beta", editor.CounterpartyText);
        editor.SetCounterparty(8, "Fikcyjna Alfa · 1234563218");
        Assert.Equal((8, "Fikcyjna Alfa · 1234563218"), (buyer.Contractor!.Id, editor.CounterpartyText));
    }

    // Strony wpisane na zakładce „Strony” (np. samofakturowanie) należą do użytkownika — zmiana rodzaju ich nie zamienia.
    [Fact]
    public void Kind_LeavesPartiesEnteredByHand()
    {
        var editor = Editor();
        editor.Parties.Add(new PartyRow(editor.Choices) { Role = editor.Choices.PartyRoles[0], Contractor = editor.Choices.Contractor(8) });
        editor.Kind = editor.Choices.Kinds[1];
        Assert.Equal([(Seller, 8)], Parties(editor));
    }

    [Fact]
    public void SwitchingForms_KeepsData_AndSkipsBlankLines()
    {
        var editor = Editor();
        editor.IsSimple = true;
        Assert.Single(editor.Lines); Assert.False(editor.IsDirty); Assert.Empty(editor.Data().Lines!);
        editor.Lines[0].VatCategory = editor.Choices.VatCategories[1]; editor.Lines[0].VatRate = editor.Choices.VatRates[1];
        editor.Lines[0].GrossAmount = "123";
        Assert.Equal(("100,00", "23,00"), (editor.Lines[0].NetAmount, editor.Lines[0].VatAmount));
        Assert.Equal("123,00", editor.TotalAmount); Assert.Single(editor.VatSummaries);
        editor.AddLine();
        editor.IsSimple = false;
        Assert.Equal("100,00", Assert.Single(editor.Lines).NetAmount);
        editor.Lines[0].Quantity = "1";
        editor.IsSimple = true;
        Assert.Contains("szczegóły pozycji", editor.HiddenNotice);
        Assert.Equal("123,00", editor.TotalAmount);
        // Wartość nieczytelna nie znika jako „pusty wiersz” — zapis wskaże błąd.
        editor.AddLine(); editor.Lines[1].VatAmount = "12x"; editor.DropBlankLines();
        Assert.Equal(2, editor.Lines.Count); Assert.Throws<ArgumentException>(() => editor.Data());
    }

    [Fact]
    public void Entry_OnlyForNewSimpleDocument_WithUserChoice()
    {
        var editor = Editor();
        Assert.Equal(["(nie teraz)", "Sprzedaż"], editor.EntryRegisters.Select(x => x.Label));
        editor.IsSimple = true;
        Assert.Null(editor.Entry);
        editor.EntryRegister = editor.EntryRegisters[1];
        Assert.Equal(new DocumentEntryChoice(1), editor.Entry);
        editor.Kind = editor.Choices.Kinds[1]; // rejestr sprzedaży nie pasuje do zakupu
        Assert.Equal(["(nie teraz)", "Zakup (100%)"], editor.EntryRegisters.Select(x => x.Label));
        Assert.Null(editor.Entry);
        editor.Lines[0].AccountingCategory = editor.Choices.AccountingCategories[1];
        Assert.Equal(new DocumentEntryChoice(), editor.Entry);
        editor.IsSimple = false;
        Assert.Null(editor.Entry);
        var saved = Editor(new DocumentData(new DocumentHeaderData(Sale), Lines: [new(1, AccountingCategoryId: 5)]));
        saved.IsSimple = true;
        Assert.Null(saved.Entry); Assert.Single(saved.Lines);
        // Zapisana pusta pozycja (np. z importu) nie znika przy przełączaniu formularza.
        var blank = new DocumentEditor(saved.Choices, saved.Response! with { Data = new(new DocumentHeaderData(Sale), Lines: [new(1), new(2)]), LineIds = [51, 52] });
        blank.IsSimple = true; blank.IsSimple = false;
        Assert.Equal(2, blank.Lines.Count); Assert.False(blank.IsDirty);
    }

    private static async Task<(WorkspaceTestApi Api, MainViewModel Model, DocumentsViewModel Screen)> Open(params string[] more)
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments", .. more] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        return (api, model, model.Documents!);
    }

    [Fact]
    public async Task NewDocument_IsSimple_SavesWithEntries_AndStartsNext()
    {
        var (api, model, screen) = await Open();
        screen.New();
        var editor = screen.Editor!;
        Assert.True(editor.IsSimple); Assert.False(screen.IsDirty);
        Assert.Equal(["SaveDocument", "SaveDocumentAndNew", "SwitchDocumentForm"], model.DocumentOperations.Take(3).Select(x => x.AutomationId));
        editor.Number = "FIX/1"; editor.EntryRegister = editor.EntryRegisters[1];
        editor.CounterpartyText = "Fikcyjna";
        await screen.Save();
        Assert.Equal(DocumentEditor.PendingNotice, model.Message); Assert.Empty(api.SavedDocuments);
        editor.SetCounterparty(8, "Fikcyjna Alfa");
        editor.Lines[0].NetAmount = "100";
        await screen.SaveAndNew();
        var saved = Assert.Single(api.SavedDocuments);
        Assert.Equal((new DocumentEntryChoice(1), 1, "FIX/1"), (saved.Entry, saved.Data.Lines!.Length, saved.Data.Header.Number));
        var next = screen.Editor!;
        Assert.True(next.IsNew); Assert.True(next.IsSimple); Assert.NotEqual(editor.OperationId, next.OperationId);
        Assert.Equal(("", "", editor.EntryRegister), (next.Number, next.CounterpartyText, next.EntryRegister));
        Assert.Contains("Zapisano dokument", model.Message);
        // Zwykły zapis zostawia zapisany dokument w tym samym formularzu; ewidencji nie wpisuje się drugi raz.
        next.Number = "FIX/2";
        await screen.Save();
        Assert.False(screen.Editor!.IsNew); Assert.True(screen.Editor.IsSimple); Assert.False(screen.CanSaveAndNew);
        screen.Editor.Number = "FIX/2a";
        await screen.Save();
        Assert.Null(api.SavedDocuments[^1].Entry);
    }

    [Fact]
    public async Task FormChoice_IsRemembered_ForNewDocuments_AndSavedOpenInFull()
    {
        var (_, _, screen) = await Open();
        await screen.OpenId(7);
        Assert.True(screen.Editor!.IsFull);
        screen.SwitchForm(); // przełączenie zapisanego dokumentu nie zmienia wyboru dla nowych
        Assert.True(screen.Editor.IsSimple);
        screen.New(); screen.SwitchForm();
        Assert.True(screen.Editor.IsFull); Assert.Empty(screen.Editor.Lines);
        screen.New();
        Assert.True(screen.Editor.IsFull);
        screen.SwitchForm(); screen.New();
        Assert.True(screen.Editor.IsSimple);
    }

    [Theory]
    [InlineData("Fikcyjna Gamma 2000", "Fikcyjna Gamma 2000", "")]
    [InlineData("123-456-32-18", "", "1234563218")]
    public async Task UnknownContractor_IsCreatedInPlace_AndChosenAfterReturn(string typed, string name, string taxId)
    {
        var (api, model, screen) = await Open("EditContractors", "ViewContractors");
        api.ContractorSave = x => new ContractorResponse(31, WorkspaceTestApi.A, x.Code, x.Name, x.CountryCode, x.TaxId, RowVersion: "AAAAAAAAAAE=");
        screen.New(); screen.Editor!.Number = "FIX/3";
        screen.Editor.CounterpartyText = typed;
        Assert.True(screen.CanCreateContractor);
        screen.NewContractor();
        Assert.True(model.IsCardFromDocument); Assert.True(model.Card!.Editor!.IsNew);
        Assert.Equal((name, taxId), (model.Card.Editor.Name, model.Card.Editor.TaxId));
        // Rezygnacja: dokument bez zmian.
        model.CancelEditor(); if (model.DiscardPrompt) model.ConfirmDiscard();
        Assert.False(model.IsCardFromDocument); Assert.Null(screen.Editor.CounterpartyId); Assert.Equal(typed, screen.Editor.CounterpartyText);
        screen.NewContractor();
        model.Card!.Editor!.Name = "Fikcyjna Gamma";
        await model.Card.SaveContractor();
        if (model.Card.Editor!.IsNew) await model.Card.AcceptIdentifierWarning();
        model.CancelEditor();
        Assert.Same(screen, model.Documents);
        Assert.Equal((31, "Fikcyjna Gamma", "FIX/3"), (screen.Editor.CounterpartyId, screen.Editor.CounterpartyText, screen.Editor.Number));
        // Karta otwarta potem do podglądu nie zmienia kontrahenta dokumentu.
        await model.OpenContractorFromDocument(9, false); model.CancelEditor();
        Assert.Equal(31, screen.Editor.CounterpartyId);
    }

    // Przegląd 98c977d, R20: każde pole nagłówka i płatności, którego prosty formularz nie pokazuje, jest wymienione w uwadze.
    [Theory]
    [InlineData("Author", "wystawcę")]
    [InlineData("IssuePlace", "miejsce wystawienia")]
    [InlineData("PeriodFrom", "okres")]
    [InlineData("PeriodTo", "okres")]
    [InlineData("KsefNumber", "numer KSeF")]
    [InlineData("KsefAssignedAt", "datę nadania numeru KSeF")]
    [InlineData("Notes", "uwagi")]
    [InlineData("PaymentAmount", "płatności")]
    [InlineData("PaymentTerm", "płatności")]
    public void HiddenNotice_NamesDataNotShown(string field, string text)
    {
        var date = new DateOnly(2026, 11, 2);
        var header = new DocumentHeaderData(Sale, Number: "FS 1", IssueDate: date);
        DocumentPaymentData[] payments = [new("DUE", date)];
        switch (field)
        {
            case "Author": header = header with { AuthorContractorId = 8 }; break;
            case "IssuePlace": header = header with { IssuePlace = "Miasto" }; break;
            case "PeriodFrom": header = header with { PeriodFrom = date }; break;
            case "PeriodTo": header = header with { PeriodTo = date }; break;
            case "KsefNumber": header = header with { KsefNumber = "fikcyjny" }; break;
            case "KsefAssignedAt": header = header with { KsefAssignedAt = DateTimeOffset.UnixEpoch }; break;
            case "Notes": header = header with { Notes = "x" }; break;
            case "PaymentAmount": payments = [payments[0] with { Amount = 10m }]; break;
            case "PaymentTerm": payments = [payments[0] with { TermCount = 14, TermUnit = "dni" }]; break;
        }
        var editor = Editor(new DocumentData(header, Payments: payments));
        editor.IsSimple = true;
        Assert.Equal($"Dokument ma też: {text}. Zobaczysz je po wybraniu „Wszystkie pola”.", editor.HiddenNotice);
        Assert.False(editor.IsDirty);
    }

    // ADR-049 §7.3: forma płatności bez terminu (np. z KSeF) jest widoczna i zmienia się w swoim wierszu, bez drugiego, sprzecznego wiersza.
    [Fact]
    public void PaymentMethodWithoutTerm_IsShownAndEditedInItsRow()
    {
        DocumentEditor Open(params DocumentPaymentData[] payments)
        {
            var editor = Editor(new DocumentData(new DocumentHeaderData(Sale, Number: "FS 1", IssueDate: new(2026, 11, 2)), Payments: payments));
            editor.IsSimple = true;
            return editor;
        }
        TextChoice Method(DocumentEditor editor, string? code) => editor.Choices.PaymentMethods.Single(x => x.Code == code);
        var editor = Open(new DocumentPaymentData("METHOD", PaymentMethodCode: "TRANSFER"));
        Assert.Equal(("TRANSFER", "", false), (editor.HeaderMethod.Code, editor.HiddenNotice, editor.IsDirty));
        editor.HeaderMethod = Method(editor, "CASH");
        Assert.Equal([new("METHOD", PaymentMethodCode: "CASH")], editor.Data().Payments!);
        editor.HeaderMethod = Method(editor, null);
        Assert.Empty(editor.Data().Payments ?? []);
        // Termin ma pierwszeństwo, a zapłata z własną formą nie zastępuje formy dokumentu.
        editor = Open(new DocumentPaymentData("PAID", new(2026, 11, 3), PaymentMethodCode: "CASH"), new DocumentPaymentData("METHOD", PaymentMethodCode: "TRANSFER"));
        Assert.Equal("TRANSFER", editor.HeaderMethod.Code);
        Assert.Contains("płatności", editor.HiddenNotice);
        editor = Open(new DocumentPaymentData("DUE", new(2026, 11, 16), PaymentMethodCode: "CASH"));
        Assert.Equal("CASH", editor.HeaderMethod.Code);
    }

    [Fact]
    public void HiddenNotice_NamesHeaderFieldsHiddenByCompany()
    {
        var editor = Editor(new DocumentData(new DocumentHeaderData(Sale, Number: "FS 1", InternalNumber: "1/2026", IssueDate: new(2026, 11, 2))));
        editor.IsSimple = true;
        Assert.Equal("", editor.HiddenNotice);
        editor.Choices.Display = DocumentDisplaySettings.Default with { Hidden = new HashSet<string> { "InternalNumber", "IssueDate" } };
        Assert.Contains("numer ewidencyjny, datę wystawienia", editor.HiddenNotice);
    }
}
