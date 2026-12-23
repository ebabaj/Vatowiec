using System.Text.Json;
using Vatowiec.Core.Application;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.9: karta kontrahenta według makiety właściciela (panel rejestrów, historia nazwy i zmian) i firma u góry menu. Dane fikcyjne.
public sealed class ContractorCardLayoutTests
{
    private const string TaxId = "1234563218";
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 9, 42, 0, TimeSpan.Zero);
    private static readonly RegistryPanel.Card Card = new(TaxId, "PL" + TaxId, "Hurtownia Próbna Sp. z o.o.",
        new() { AddressTypeId = 1, Street = "ul. Magazynowa", BuildingNo = "21", PostalCode = "00-610", City = "Testowo", CountryCode = "PL" });
    private static readonly RegistryData GusData = new(Name: "HURTOWNIA PRÓBNA SPÓŁKA Z OGRANICZONĄ ODPOWIEDZIALNOŚCIĄ", Street: "Magazynowa", BuildingNo: "21", PostalCode: "00610", City: "TESTOWO");

    private static VerificationResponse Result(string operation, string outcome, RegistryData? data = null, string environment = "Production", string status = "Completed", int minutes = 0, string? taxId = TaxId) =>
        new(Guid.NewGuid(), Guid.Empty, 1, null, "X", operation, environment, taxId, operation == "Vies" ? "PL" + taxId : null, null, null, Now.AddMinutes(minutes), Now.AddMinutes(minutes),
            outcome, status, null, "Komunikat.", null, data ?? new(), "a", "r", true);

    [Fact]
    public void Registries_AllPositive_IsGreen_WithAccountsAndAgreement()
    {
        var panel = RegistryPanel.Create([Result("MfTaxpayer", "Positive", new(VatStatus: "Czynny", AccountCount: 2)), Result("Gus", "Positive", GusData), Result("Vies", "Positive")], Card)!;
        Assert.True(panel.IsPositive); Assert.StartsWith("Wynik sprawdzenia w rejestrach — 07.12.2026", panel.Title);
        Assert.Equal(["podatnik VAT czynny · 2 rachunki na wykazie", "nazwa i adres zgodne z kartoteką", $"numer PL{TaxId} aktywny w VAT UE"], panel.Lines.Select(x => x.Text));
        Assert.All(panel.Lines, x => Assert.Equal("✓", x.Mark));
        Assert.Null(RegistryPanel.Create([], Card));
    }

    [Fact]
    public void Registries_TestEnvironment_NoAnswer_OtherNumber_AreNeverConfirmation()
    {
        var test = RegistryPanel.Create([Result("Vies", "Positive", environment: "Test")], Card)!;
        Assert.False(test.IsPositive); Assert.Contains("TEST — bez potwierdzenia", test.Lines[0].Text);
        // Rejestr nie odpowiedział: nie jest to wynik negatywny; wcześniejszy wynik zostaje z informacją o próbie.
        var silent = RegistryPanel.Create([Result("Vies", "Unknown", status: "Timeout")], Card)!;
        Assert.False(silent.IsNegative); Assert.False(silent.IsPositive); Assert.Contains("nie uzyskano odpowiedzi", silent.Lines[0].Text);
        var retried = RegistryPanel.Create([Result("Vies", "Positive"), Result("Vies", "Unknown", status: "Timeout", minutes: 5)], Card)!;
        Assert.Contains("bez odpowiedzi", retried.Lines[0].Text); Assert.Contains("aktywny", retried.Lines[0].Text);
        var other = RegistryPanel.Create([Result("MfTaxpayer", "Positive", new(VatStatus: "Czynny"), taxId: "5260250274")], Card)!;
        Assert.True(other.IsWarning); Assert.Contains("inny numer niż w kartotece", other.Lines[0].Text);
        Assert.True(RegistryPanel.Create([Result("Vies", "Negative"), Result("MfTaxpayer", "Positive", new(VatStatus: "Czynny"))], Card)!.IsNegative);
        var renamed = RegistryPanel.Create([Result("Gus", "Positive", GusData with { Name = "Inna nazwa" })], Card)!;
        Assert.True(renamed.IsWarning); Assert.Contains("inna nazwa: Inna nazwa · adres zgodny", renamed.Lines[0].Text);
    }

    [Theory]
    [InlineData(1, "1 dokument")]
    [InlineData(3, "3 dokumenty")]
    [InlineData(12, "12 dokumentów")]
    [InlineData(22, "22 dokumenty")]
    [InlineData(58, "58 dokumentów")]
    public void Count_UsesPolishForms(int count, string text) => Assert.Equal(text, RegistryPanel.Count(count, "dokument", "dokumenty", "dokumentów"));

    private static readonly ContractorChangeNames Names = new(new Dictionary<int, string> { [1] = "Adres rejestrowy" }, new Dictionary<int, string>(), new Dictionary<int, string> { [2] = "S.A." },
        new Dictionary<string, string>(), new Dictionary<int, string>());

    [Fact]
    public void Changes_DescribeEachField_AndHidePeselWithoutRight()
    {
        static string Json(object value) => JsonSerializer.Serialize(value);
        var main = new ContractorChangeEvent(Guid.NewGuid(), Now, "operator", "Contractor",
            Json(new { Name = "A", TaxId = (string?)null, Pesel = "00000000017", IsActive = true, LegalFormId = (int?)null }),
            Json(new { Name = "B", TaxId, Pesel = (string?)null, IsActive = false, LegalFormId = 2 }));
        var rows = ContractorChangeText.Rows(main, Names, withPesel: false);
        Assert.Equal([("Nazwa", "A", "B"), ("NIP / nr podatkowy", null, TaxId), ("Forma działalności", null, "S.A."), ("Status", "aktywny", "nieaktywny")], rows.Select(x => (x.Field, x.Before, x.After)));
        Assert.All(rows, x => Assert.Equal("Dane główne", x.Subject));
        Assert.Contains(ContractorChangeText.Rows(main, Names, withPesel: true), x => x.Field == "PESEL" && x.Before == "00000000017");
        var address = new ContractorChangeEvent(Guid.NewGuid(), Now, "operator", "ContractorAddress", null, Json(new { AddressTypeId = 1, Street = "ul. Próbna", BuildingNo = "7", PostalCode = "00-001", City = "Testowo" }));
        Assert.Equal(("Adres — Adres rejestrowy", "Dodano", "ul. Próbna 7, 00-001 Testowo"), ContractorChangeText.Rows(address, Names, false).Select(x => (x.Subject, x.Field, x.After)).Single());
        // Nieznany rodzaj rekordu: sam fakt zmiany, bez treści.
        var unknown = Assert.Single(ContractorChangeText.Rows(new(Guid.NewGuid(), Now, "operator", "Nowy", "{}", Json(new { Tajne = 1 })), Names, true));
        Assert.Equal(("Inne dane", "Zmieniono", null), (unknown.Subject, unknown.Field, unknown.After));
    }

    [Fact]
    public async Task Card_ShowsCode_Registries_NameHistoryAndChanges()
    {
        var api = new WorkspaceTestApi
        {
            NameItems = [new(5, 1, new(2024, 3, 1), "Dane fikcyjne", true, "AAAAAAAAAAE=", 58), new(4, 1, ContractorNameItem.Always, "Dawne dane fikcyjne", false, "AAAAAAAAAAE=", 213)],
            ChangeItems = [.. Enumerable.Range(0, 250).Select(i => new ContractorChangeItem(Guid.NewGuid(), Now.AddMinutes(-i), i % 2 == 0 ? "anna" : "jan", "Dane główne", "Nazwa", "A" + i, "B" + i))]
        };
        api.VerificationHistory.Add(Result("Vies", "Positive") with { ContractorId = 1, CompanyId = WorkspaceTestApi.A });
        using var model = await TableViewTests.Open(api);
        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor();
        var card = model.Card!;
        Assert.Equal("FIXTURE", card.CardCode); Assert.True(card.HasCardCode); Assert.True(card.HasRegistries);
        Assert.Equal("123-456-32-18", card.ContractorPreview[1].Facts[0].Value);

        card.SelectedTab = ContractorCardViewModel.NameHistoryTab; await Until(() => card.HistoryRows.Length == 2);
        Assert.Equal("ContractorNames", model.CardHistoryTableId);
        Assert.Equal(["58 dokumentów", "213 dokumentów"], card.HistoryRows.Select(x => x.Cell("Documents")));
        Assert.Equal("od zawsze", card.HistoryRows[1].Cell("ValidFrom"));
        await model.ChangeSort("ContractorNames", "Documents", false); await model.ChangeSort("ContractorNames", "Documents", false);
        Assert.Equal([213, 58], card.HistoryRows.Select(x => x.Name!.Documents!.Value));
        Assert.Contains(model.WorkspaceOperations, x => x.AutomationId == "NameHistoryNew");
        Assert.Equal("CancelContractor", model.WorkspaceOperations[^1].AutomationId);
        card.SelectedHistoryRow = card.HistoryRows.Single(x => x.Name!.Id == 4); await card.CorrectName();
        Assert.True(card.IsNameEditing); Assert.Equal("Dawne dane fikcyjne", card.NameHistory!.EditName);
        Assert.Contains(model.WorkspaceOperations, x => x.AutomationId == "NameHistorySave");
        card.CancelName(); Assert.False(card.IsNameEditing);

        card.SelectedTab = ContractorCardViewModel.ChangesTab; await Until(() => card.HistoryRows.Length == 250); // dwie porcje po 200
        Assert.Equal("ContractorChanges", model.CardHistoryTableId); Assert.StartsWith("250 zmian", card.HistoryNote);
        Assert.Equal(["anna", "jan"], (await model.ColumnValues("ContractorChanges", "Actor", null)).Values.Select(x => x.Value));
    }

    [Fact]
    public async Task MenuCompany_SwitchesCompany_AndAsksAboutUnsavedChanges()
    {
        var api = new WorkspaceTestApi(); using var model = await TableViewTests.Open(api);
        await model.LoadMenuCompanies();
        Assert.Equal([("Firma A", true), ("Firma B", false)], model.MenuCompanies.Select(x => (x.Company.Name, x.IsCurrent)));
        await model.SwitchCompany(Guid.NewGuid()); // firmy nie ma na świeżej liście — otwarta zostaje dotychczasowa
        Assert.Equal("Firma A", model.CurrentCompany); Assert.Contains("Nie masz już dostępu", model.Message);
        model.SelectedContractor = model.Contractors[0]; await model.EditContractor(); model.Card!.Editor!.Name = "Niezapisana zmiana";
        await model.SwitchCompany(WorkspaceTestApi.B);
        Assert.True(model.DiscardPrompt); Assert.Equal("Firma A", model.CurrentCompany);
        model.ConfirmDiscard(); await Until(() => model.CurrentCompany == "Firma B" && !model.IsBusy);
        Assert.Null(model.Card); Assert.Empty(model.Contractors); Assert.True(model.MenuCompanies.Single(x => x.IsCurrent).Company.CompanyId == WorkspaceTestApi.B);
    }

    // Karta z wynikami trzech rejestrów, dwiema nazwami i trzema zmianami — zrzuty okna (WorkspaceUiTests).
    internal static void FillHistory(WorkspaceTestApi api)
    {
        api.VerificationHistory.Clear();
        var gus = new RegistryData(Name: "Dane fikcyjne", Street: "Fikcyjna", BuildingNo: "12A", ApartmentNo: "4", PostalCode: "00-001", City: "Testowo");
        api.VerificationHistory.AddRange(new[] { Result("MfTaxpayer", "Positive", new(VatStatus: "Czynny", AccountCount: 2)), Result("Gus", "Positive", gus) }.Select(x => x with { CompanyId = WorkspaceTestApi.A }));
        api.NameItems = [new(5, 1, new(2024, 3, 1), "Dane fikcyjne", true, "AAAAAAAAAAE=", 58), new(4, 1, ContractorNameItem.Always, "Dawne dane fikcyjne Sp. j.", false, "AAAAAAAAAAE=", 213)];
        api.ChangeItems = [new(Guid.NewGuid(), Now, "anna", "Dane główne", "Nazwa", "Dawne dane", "Dane fikcyjne"), new(Guid.NewGuid(), Now, "anna", "Adres — Adres rejestrowy", "Nr lokalu", null, "4"),
            new(Guid.NewGuid(), Now.AddDays(-9), "jan", "Rachunek — 00 0000", "Status", "nieaktywny", "aktywny")];
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
