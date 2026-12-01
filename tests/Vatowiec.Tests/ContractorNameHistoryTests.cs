using Vatowiec.Core.Domain;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-050: reguła „nazwa i adres na dzień”, walidacja wpisu i przebieg zakładki „Historia nazwy”.
public sealed class ContractorNameHistoryTests
{
    private static ContractorName Name(int id, DateOnly from, string name)
    {
        var entry = new ContractorName(1, from, name);
        typeof(ContractorName).GetProperty(nameof(ContractorName.Id))!.SetValue(entry, id);
        return entry;
    }

    [Fact]
    public void NameOn_TakesLatestEntryNotAfterDay_AndEarliestBeforeAllEntries()
    {
        var names = new[] { Name(1, ContractorName.Always, "Stara"), Name(2, new(2026, 6, 1), "Nowa"), Name(3, new(2027, 1, 1), "Przyszła") };
        Assert.Equal("Stara", ContractorHistory.NameOn(names, new(2026, 5, 31))!.Name);
        Assert.Equal("Nowa", ContractorHistory.NameOn(names, new(2026, 6, 1))!.Name);
        Assert.Equal("Nowa", ContractorHistory.NameOn(names, new(2026, 12, 31))!.Name);
        Assert.Equal("Przyszła", ContractorHistory.NameOn(names, new(2030, 1, 1))!.Name);
        var later = new[] { Name(4, new(2026, 6, 1), "Jedyna") };
        Assert.Equal("Jedyna", ContractorHistory.NameOn(later, new(2020, 1, 1))!.Name);
        Assert.Null(ContractorHistory.NameOn([], new(2026, 1, 1)));
    }

    [Fact]
    public void AddressOn_UsesValidFrom_NullMeansAlways_ThenActiveDefaultAndOldest()
    {
        ContractorAddress Address(int id, int type, DateOnly? from, bool isDefault = false, bool active = true, string street = "")
        {
            var a = new ContractorAddress(1, type) { ValidFrom = from, IsDefault = isDefault, IsActive = active, Street = street };
            typeof(ContractorAddress).GetProperty(nameof(ContractorAddress.Id))!.SetValue(a, id);
            return a;
        }
        var addresses = new[]
        {
            Address(1, 1, null, street: "Bez daty"),
            Address(2, 1, new(2026, 4, 1), street: "Kwiecień"),
            Address(3, 1, new(2026, 4, 1), isDefault: true, street: "Kwiecień domyślny"),
            Address(4, 2, new(2026, 1, 1), street: "Korespondencyjny")
        };
        Assert.Equal("Bez daty", ContractorHistory.AddressOn(addresses, 1, new(2026, 3, 31))!.Street);
        Assert.Equal("Kwiecień domyślny", ContractorHistory.AddressOn(addresses, 1, new(2026, 4, 1))!.Street);
        Assert.Equal("Korespondencyjny", ContractorHistory.AddressOn(addresses, 2, new(2025, 1, 1))!.Street); // przed jedynym — najwcześniejszy
        Assert.Null(ContractorHistory.AddressOn(addresses, 3, new(2026, 1, 1)));
    }

    [Fact]
    public void NewContractor_HasFirstNameFromAlways_AndRenameBeforeSaveUpdatesIt()
    {
        var contractor = new Contractor("K1", "Pierwsza", "PL");
        var entry = Assert.Single(contractor.Names);
        Assert.Equal((ContractorName.Always, "Pierwsza"), (entry.ValidFrom, entry.Name));
        contractor.Rename(new string('X', 512));
        Assert.Equal(512, Assert.Single(contractor.Names).Name.Length);
        Assert.Throws<ArgumentException>(() => contractor.Rename(new string('X', 513)));
        Assert.Throws<ArgumentException>(() => new ContractorName(1, new(1899, 12, 31), "Za wcześnie"));
    }

    [Fact]
    public void Validation_RequiresNameUpTo512AndDateFrom1900()
    {
        Assert.Empty(ContractorNameValidation.Validate(new(2026, 1, 1), new string('A', 512)));
        Assert.Contains("Name", ContractorNameValidation.Validate(new(2026, 1, 1), " ").Keys);
        Assert.Contains("Name", ContractorNameValidation.Validate(new(2026, 1, 1), new string('A', 513)).Keys);
        Assert.Contains("ValidFrom", ContractorNameValidation.Validate(new(1899, 12, 31), "A").Keys);
        Assert.Contains("Name", ContractorValidation.Validate(new ContractorWriteRequest(0, "K", new string('A', 513), "PL", true, null)).Keys);
        Assert.DoesNotContain("Name", ContractorValidation.Validate(new ContractorWriteRequest(0, "K", new string('A', 512), "PL", true, null)).Keys);
    }

    [Fact]
    public async Task ViewModel_PreviewsAffectedDocuments_RequiresConfirmation_ThenSavesAndRefreshes()
    {
        var api = new NamesApi();
        var messages = new List<string>();
        var refreshed = 0;
        var model = new ContractorNameHistoryViewModel(api, Guid.NewGuid(), 7, true, action => action(), messages.Add, () => { refreshed++; return Task.CompletedTask; });
        await model.Load();
        Assert.Single(model.Items);
        model.StartNew();
        Assert.Equal("Stara", model.EditName);
        model.EditName = "Nowa";
        model.EditDate = new DateTime(2026, 6, 1);
        Assert.True(model.IsDirty);

        await model.Save(); // podgląd: jeden dokument, bez zapisu
        Assert.True(model.HasImpact);
        Assert.Equal(0, api.Writes);
        await model.Save(); // bez zaznaczenia potwierdzenia — nadal bez zapisu
        Assert.Equal(0, api.Writes);
        model.ConfirmDocuments = true;
        await model.Save();
        Assert.Equal(1, api.Writes);
        Assert.True(api.LastWrite!.ConfirmDocuments);
        Assert.NotNull(api.LastWrite.OperationId);
        Assert.False(model.IsEditing);
        Assert.Equal(2, model.Items.Length);
        Assert.Equal(1, refreshed);

        // Zmiana daty po podglądzie wymaga nowego podglądu.
        model.Selected = model.Items.Single(x => x.Name == "Stara");
        model.StartEdit();
        model.EditName = "Stara (poprawka)";
        await model.Save();
        Assert.True(model.HasImpact);
        model.ConfirmDocuments = true;
        model.EditDate = new DateTime(2026, 1, 1);
        Assert.False(model.HasImpact);
        Assert.False(model.ConfirmDocuments);
    }

    private sealed class NamesApi : IVatowiecApiClient
    {
        private readonly List<ContractorNameItem> items = [new(1, 7, ContractorNameItem.Always, "Stara", true, "AAAAAAAAAAE=")];
        public int Writes;
        public ContractorNameWriteRequest? LastWrite;
        public Task<ContractorNameItem[]> ContractorNames(Guid companyId, int contractorId) => Task.FromResult(items.ToArray());
        public Task<ContractorNameImpactResponse> ContractorNameImpact(Guid companyId, int contractorId, ContractorNameImpactRequest value) =>
            Task.FromResult(new ContractorNameImpactResponse(1, [new(10, "FS", "FV/1", new(2026, 7, 1), "Stara", value.Name)]));
        public Task<ContractorNameItem> SaveContractorName(Guid companyId, int contractorId, int? nameId, ContractorNameWriteRequest value)
        {
            Writes++; LastWrite = value;
            var item = new ContractorNameItem(items.Count + 1, contractorId, value.ValidFrom, value.Name, false, "AAAAAAAAAAI=");
            items.Add(item);
            return Task.FromResult(item);
        }
        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => Task.CompletedTask;
        public void Dispose() { }
    }
}
