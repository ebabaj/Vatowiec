using System.Text.Json;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-112: naprawa numeru tego samego podmiotu — reguły bez bazy, pytanie w imporcie i zakładka karty. Numery wymyślone.
public sealed class ContractorNumberRepairTests
{
    private static ContractorNumbers N(string? tax, string? vat) => new(tax, vat);

    [Theory]
    [InlineData("DE", "123456789", null, null, "DE123456789", "Classification")]
    [InlineData("DE", "DE 123-456-789", null, null, "DE123456789", "Classification")]
    [InlineData("GR", "123456789", null, null, "EL123456789", "Classification")]
    [InlineData("DE", null, "DE123456789", "123456789", null, "Classification")]
    [InlineData("DE", "123456789", null, null, "DE123456780", "Identifier")]
    [InlineData("DE", "123456789", null, "123456789", "DE123456780", "Identifier")]   // doszedł inny numer
    [InlineData("DE", null, null, null, "DE123456789", "Identifier")]                 // nie było z czym porównać
    [InlineData("PL", "1234563218", null, "1234563225", null, "Identifier")]
    public void Kind_SeparatesPlaceFromNumber(string country, string? tax, string? vat, string? newTax, string? newVat, string kind) =>
        Assert.Equal(kind, ContractorNumberRepair.Kind(country, N(tax, vat), N(newTax, newVat)));

    [Fact]
    public void Plan_KeepsBlockedDocuments_AndThoseOutsideScope()
    {
        var (old, next) = (N("123456789", null), N(null, "DE123456789"));
        NumberRepairSource[] documents =
        [
            new(1, new(2026, 10, 1), old, null), new(2, new(2026, 11, 1), old, "okres zamknięty"), new(3, null, old, null), new(4, new(2026, 12, 1), next, "okres zamknięty"), new(5, new(2026, 12, 31), old, null)
        ];
        int[] Changed(string scope, DateOnly? from = null) => [.. ContractorNumberRepair.Plan(documents, next, scope, from).Where(x => x.Changes).Select(x => x.Source.Id)];
        Assert.Empty(Changed(NumberRepairScopes.Card));
        Assert.Equal([1, 3, 5], Changed(NumberRepairScopes.All));
        Assert.Equal([5], Changed(NumberRepairScopes.FromDate, new(2026, 12, 31)));
        var plan = ContractorNumberRepair.Plan(documents, next, NumberRepairScopes.FromDate, new(2026, 11, 1));
        Assert.Equal(["wystawiony przed wskazaną datą", "okres zamknięty", "brak daty wystawienia", null, null], plan.Select(x => x.Why)); // dokument z nowym numerem nie jest „zachowany”
    }

    [Theory]
    [InlineData("DE", "123 456 789", "DE123456789")]
    [InlineData("DE", "DE123456789", "DE123456789")]
    [InlineData("GR", "123456789", "EL123456789")]
    [InlineData("PL", "1234563218", null)] // ADR-063: polskiego numeru VAT UE program nie wylicza
    [InlineData("US", "123456789", null)]
    [InlineData("DE", "", null)]
    public void VatEuPrefix_IsOnlyForEuCountries(string country, string number, string? expected) => Assert.Equal(expected, ContractorNumberRepair.WithVatEuPrefix(country, number));

    [Fact]
    public void LockedMessage_LeadsToRepair_ButNotForIdWew()
    {
        Assert.Contains("Napraw numer…", ContractorIdentity.LockedMessage(["TaxId"]));
        Assert.DoesNotContain("Napraw numer…", ContractorIdentity.LockedMessage(["KsefIdWew"]));
        Assert.Contains("nowego kontrahenta", ContractorIdentity.LockedMessage(["KsefIdWew"]));
    }

    [Fact]
    public void History_DescribesRepair()
    {
        var change = new ContractorChangeEvent(Guid.NewGuid(), DateTimeOffset.UnixEpoch, "operator", "ContractorNumberRepair", null,
            JsonSerializer.Serialize(new { Kind = "Identifier", Scope = "FromDate", From = new DateOnly(2026, 11, 1), Changed = 3, Kept = 2, Reason = "Literówka" }));
        var empty = new Dictionary<int, string>();
        var row = Assert.Single(ContractorChangeText.Rows(change, new(empty, empty, empty, new Dictionary<string, string>(), empty), false));
        Assert.Equal("Naprawa numeru", row.Subject);
        foreach (var text in new[] { "dokumenty od wskazanej daty", "01.11.2026", "Zmienione dokumenty: 3", "dawnym numerem: 2", "Literówka" }) Assert.Contains(text, row.After);
    }

    // --- Import ze starego VATowca: numer z kraju UE bez prefiksu ---

    private static LegacyContractor[] Read(params (string Key, string Number, string Country)[] rows)
    {
        var data = LegacyFixture.Company();
        foreach (var x in rows) data.Add("DK", ("DST_KLI", x.Key), ("NAZWA", "Firma " + x.Key), ("NAZWA_SKR", "F" + x.Key), ("NIPBK", x.Number), ("KK", x.Country));
        var validator = new TaxIdentifierValidator([new PolishNipChecksum()]);
        return LegacyContractors.Read(LegacyPackage.Read(data.Zip()), new Dictionary<string, string>(), (field, value, country) =>
        {
            if (field is not ("TaxId" or "VatEuId")) return (value, null);
            var x = validator.Assess(field, value, country, TaxSchemeSeed.Rules(), new(2026, 12, 1));
            return (x.Normalized, x.Status == "Invalid" ? x.Message : null);
        }, _ => true, false, new Dictionary<string, string>());
    }

    private static LegacyContractorPlan Plan(LegacyContractor source, LegacyContractorChoice? decision = null, params LegacyKnownContractor[] known) => Assert.Single(LegacyContractorPlanner.Plan([source], known, [],
        decision is null ? new Dictionary<string, LegacyContractorChoice>() : new() { [source.Key] = decision }));

    [Fact]
    public void Import_AsksWhetherEuNumberWithoutPrefix_IsVatEuNumber()
    {
        var sources = Read(("0011", "123456789", "DE"), ("0012", "DE123456780", "DE"), ("0013", "12", "DE"), ("0014", "123456789", "US"), ("0015", "1234563218", "PL")).Where(x => x.Key != LegacyRows.OwnCompany).ToDictionary(x => x.Key);
        Assert.Equal(("123456789", null, "DE123456789"), (sources["0011"].TaxId, sources["0011"].VatEuId, sources["0011"].SuggestedVatEuId));
        Assert.Equal((null, "DE123456780", null), (sources["0012"].TaxId, sources["0012"].VatEuId, sources["0012"].SuggestedVatEuId));
        Assert.All(new[] { "0013", "0014", "0015" }, key => Assert.Null(sources[key].SuggestedVatEuId)); // nie pasuje do wzoru, spoza UE, polski
        Assert.All(new[] { "0012", "0013", "0014", "0015" }, key => Assert.Equal(LegacyContractorStates.Ready, Plan(sources[key]).State));

        var asked = Plan(sources["0011"]);
        Assert.Equal(LegacyContractorStates.Decision, asked.State);
        Assert.Null(asked.Choice);
        Assert.Equal(new LegacyContractorChoice(LegacyContractorActions.Create, Code: "F0011", IsVatEu: true), asked.Proposal);
        Assert.Contains("DE123456789", asked.Remark);
        Assert.Equal([true, false], asked.Options.Where(x => x.Action == LegacyContractorActions.Create).Select(x => x.IsVatEu));
        foreach (var isVatEu in new[] { true, false })
            Assert.Equal((LegacyContractorStates.Ready, (bool?)isVatEu), (Plan(sources["0011"], new(LegacyContractorActions.Create, IsVatEu: isVatEu)) is var x ? x.State : "", x.Choice!.IsVatEu));
        // Decyzja sprzed tej zmiany nie mówi, czym jest numer — wraca do użytkownika.
        Assert.Equal(LegacyContractorStates.Decision, Plan(sources["0011"], new(LegacyContractorActions.Create)).State);
        // Kontrahent o tym numerze VAT UE jest już w Vatowcu: łączy się bez pytania.
        Assert.Equal(new LegacyContractorChoice(LegacyContractorActions.Link, 7), Plan(sources["0011"], null, new LegacyKnownContractor(7, "JEST", "Inna nazwa", null, "DE123456789", null)).Choice);
    }

    // --- Karta ---

    private sealed class RepairApi : WorkspaceTestApi, IVatowiecApiClient
    {
        public ContractorNumberRepairRequest? Saved;
        public int Previews;
        public string Kind = NumberRepairKinds.Classification;
        public Task<ContractorNumberRepairStart> NumberRepairStart(Guid companyId, int contractorId) => Task.FromResult(new ContractorNumberRepairStart("123456789", null, null, "DE123456789", 3, 0));
        public Task<ContractorNumberRepairPreview> NumberRepairPreview(Guid companyId, int contractorId, ContractorNumberRepairRequest value)
        {
            Previews++;
            return Task.FromResult(new ContractorNumberRepairPreview(Kind, "123456789", null, value.TaxId, value.VatEuId, 2, 1,
                [new(1, "FS", "1/2026", new(2026, 10, 1), null, "nr podatkowy 123456789", true, null), new(2, "FS", "2/2026", null, null, "nr podatkowy 123456789", false, "okres zamknięty")], ["JPK_V7: bez zmian."], ["VAT UE: nie potwierdzono."], "token" + Previews));
        }
        public Task<ContractorNumberRepairResult> RepairNumber(Guid companyId, int contractorId, ContractorNumberRepairRequest value) { Saved = value; return Task.FromResult(new ContractorNumberRepairResult(2, 1, 0)); }
    }

    [Fact]
    public async Task Card_SavesOnlyWhatWasPreviewed_WithConfirmations()
    {
        var api = new RepairApi { ContractorHasDocuments = true, Kind = NumberRepairKinds.Identifier };
        using var model = await TableViewTests.Open(api);
        model.SelectedContractor = model.Contractors[0]; await model.ShowContractor();
        var card = model.Card!;
        bool Has(string id) => model.WorkspaceOperations.Any(x => x.AutomationId == id);
        Assert.True(Has("NumberRepair")); Assert.False(Has("NumberRepairSave"));
        card.SelectedTab = ContractorCardViewModel.NumberRepairTab;
        for (var i = 0; i < 100 && card.NumberRepair?.VatEuId is not { Length: > 0 }; i++) await Task.Delay(20);
        var repair = card.NumberRepair!;
        Assert.True(Has("NumberRepairSave")); Assert.False(Has("NumberRepair")); Assert.False(Has("VerifyGus"));
        Assert.Equal(("", "DE123456789"), (repair.TaxId, repair.VatEuId)); Assert.Contains("DE123456789", repair.SuggestionText);
        Assert.False(repair.IsDirty); Assert.False(card.HasCardChanges);

        await repair.Save(); Assert.Null(api.Saved); // bez podglądu nie ma zapisu
        await repair.Preview(); Assert.True(repair.CanSave); Assert.Equal(2, repair.Documents.Length - 1); // i „… kolejny dokument”
        repair.VatEuId = "DE123456780"; Assert.False(repair.CanSave); Assert.True(card.HasCardChanges);
        repair.Scope = repair.Scopes.Single(x => x.Code == NumberRepairScopes.FromDate); await repair.Preview();
        Assert.Equal(1, api.Previews); Assert.False(repair.CanSave); // brak daty
        repair.From = new DateTime(2026, 11, 1); await repair.Preview();
        await repair.Save(); Assert.Null(api.Saved);
        repair.SameEntity = true; repair.Reason = "Literówka na umowie"; await repair.Save(); Assert.Null(api.Saved); // jeszcze ostrzeżenie
        repair.AcceptWarnings = true; await repair.Save();
        Assert.Equal(("DE123456780", "FromDate", new DateOnly(2026, 11, 1), "token2", true, "Literówka na umowie", true),
            (api.Saved!.VatEuId, api.Saved.Scope, api.Saved.From!.Value, api.Saved.PlanToken, api.Saved.SameEntity, api.Saved.Reason, api.Saved.AcceptWarnings));
        Assert.DoesNotContain("DE123456780", api.Saved.ToString());
        Assert.Null(card.NumberRepair); Assert.False(card.IsNumberRepairTab); Assert.Contains("Poprawiono numer", model.Message); Assert.False(card.HasCardChanges);
    }
}
