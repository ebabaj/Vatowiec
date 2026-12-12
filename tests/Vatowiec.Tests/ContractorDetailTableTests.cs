using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-060: pozycje karty kontrahenta na wspólnej tabeli — edycja w komórce przez zapis pozycji z wersją,
// konflikt na poziomie pola, sortowanie w pamięci, brak edycji w podglądzie.
public sealed partial class DesktopTests
{
    private static readonly string[] EditPermissions = ["ViewProfile", "ViewContractors", "EditContractors"];
    private static DetailResponse Address(int id, string street, string city, string? apartment = null, string version = "AAAAAAAAAAE=") =>
        new(id, A, 1, "addresses", new() { AddressTypeId = 1, Street = street, BuildingNo = "1", ApartmentNo = apartment, City = city }, version);

    private static async Task<MainViewModel> OpenAddresses(FakeApi api, bool edit = true)
    {
        var model = await Open(api);
        model.SelectedContractor = new ContractorResponse(1, A, "TEST", "Fikcyjny kontrahent", "PL");
        if (edit) await model.EditContractor(); else await model.ShowContractor();
        model.Card!.SelectedTab = 1;
        return model;
    }

    [Fact]
    public async Task AddressCell_SavesOnlyThatFieldWithRowVersion()
    {
        var address = Address(5, "Fikcyjna", "Testowo");
        var api = new FakeApi { Permissions = EditPermissions, DetailData = [address] };
        using var model = await OpenAddresses(api);
        var row = Assert.Single(model.Card!.DetailTableRows);
        Assert.Contains("BuildingNo", model.Card!.DetailEditableColumns);
        Assert.DoesNotContain("AddressType", model.Card!.DetailEditableColumns);

        await model.Card!.WriteDetailCell(row, "BuildingNo", " 12A ");

        var write = Assert.Single(api.DetailWrites);
        Assert.Equal(5, write.Id);
        Assert.Equal(address.RowVersion, write.RowVersion);
        Assert.Equal("12A", write.Data.BuildingNo);
        Assert.Equal("Fikcyjna", write.Data.Street);
        Assert.Empty(model.Card!.DetailCellStates);
    }

    [Fact]
    public async Task AddressCell_ConflictOnOtherFieldRetriesOnFreshVersion_SameFieldKeepsMyValue()
    {
        var address = Address(5, "Fikcyjna", "Testowo");
        var api = new FakeApi { Permissions = EditPermissions, DetailData = [address] };
        using var model = await OpenAddresses(api);
        var row = Assert.Single(model.Card!.DetailTableRows);

        // Ktoś zmienił ulicę — mój numer lokalu zapisuje się na świeżej wersji, ulica z serwera zostaje.
        var other = Address(5, "Zmieniona przez kogoś", "Testowo", version: "AAAAAAAAAAI=");
        api.DetailSaveErrors.Enqueue(new ApiException(409, "Konflikt") { Code = "detail_conflict", DetailCurrent = other });
        await model.Card!.WriteDetailCell(row, "ApartmentNo", "3");
        Assert.Equal(2, api.DetailWrites.Count);
        Assert.Equal(other.RowVersion, api.DetailWrites[1].RowVersion);
        Assert.Equal("Zmieniona przez kogoś", api.DetailWrites[1].Data.Street);
        Assert.Equal("3", api.DetailWrites[1].Data.ApartmentNo);
        Assert.Empty(model.Card!.DetailCellStates);

        // Ktoś zmienił ten sam numer lokalu — niczego nie nadpisujemy, wartość zostaje w komórce z komunikatem.
        var same = Address(5, "Fikcyjna", "Testowo", apartment: "7", version: "AAAAAAAAAAM=");
        api.DetailSaveErrors.Enqueue(new ApiException(409, "Konflikt") { Code = "detail_conflict", DetailCurrent = same });
        await model.Card!.WriteDetailCell(model.Card!.DetailTableRows[0], "ApartmentNo", "9");
        Assert.Equal(3, api.DetailWrites.Count);
        var state = model.Card!.DetailCellStates[MainViewModel.CellKey(model.Card!.DetailTableRows[0], "ApartmentNo")];
        Assert.Equal("Error", state.Kind);
        Assert.Equal("9", state.Text);
        Assert.Contains("7", state.Message);
    }

    [Fact]
    public async Task AddressCell_InvalidDateIsNotSent_PreviewEditsCellsWithEditRight()
    {
        var api = new FakeApi { Permissions = EditPermissions, DetailData = [Address(5, "Fikcyjna", "Testowo")] };
        using (var model = await OpenAddresses(api))
        {
            await model.Card!.WriteDetailCell(model.Card!.DetailTableRows[0], "ValidFrom", "32.13.2026");
            Assert.Empty(api.DetailWrites);
            Assert.Equal("Error", Assert.Single(model.Card!.DetailCellStates).Value.Kind);
            await model.Card!.WriteDetailCell(model.Card!.DetailTableRows[0], "ValidFrom", "01.02.2026");
            Assert.Equal(new DateOnly(2026, 2, 1), Assert.Single(api.DetailWrites).Data.ValidFrom);
            Assert.Empty(model.Card!.DetailCellStates);
        }
        using var preview = await OpenAddresses(new FakeApi { Permissions = EditPermissions, DetailData = [Address(5, "Fikcyjna", "Testowo")] }, edit: false);
        Assert.Single(preview.Card!.DetailTableRows);
        // ADR-062 (decyzja właściciela 2026-12-05): komórki pozycji edytuje się także w podglądzie karty — z prawem edycji.
        Assert.Contains("City", preview.Card!.DetailEditableColumns); Assert.True(preview.IsContractorReadOnly);
    }

    [Fact]
    public async Task AddressTable_SortsAndFiltersInMemory()
    {
        var api = new FakeApi { Permissions = EditPermissions, DetailData = [Address(1, "A", "Warszawa"), Address(2, "B", "Kraków"), Address(3, "C", "Gdańsk")] };
        using var model = await OpenAddresses(api);
        await model.ChangeSort(model.DetailTableId, "City", false);
        Assert.Equal(new[] { 3, 2, 1 }, model.Card!.DetailTableRows.Select(x => x.Detail.Id));
        await model.ApplyFilter(model.DetailTableId, "City", new TableFilter("City", Values: ["Kraków"]));
        Assert.Equal(2, Assert.Single(model.Card!.DetailTableRows).Detail.Id);
        Assert.Contains("1 z 3", model.Card!.DetailRowsStatus);
    }
}
