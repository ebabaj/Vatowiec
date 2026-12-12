using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-057 krok 4: edycja w komórce — kontrakt pola i model klienta (atrapa API).
public sealed class TableCellEditTests
{
    private static readonly ContractorResponse Row = new(7, WorkspaceTestApi.A, "K7", "Stara nazwa", "PL", "1234563218", true, "AAAAAAAAAAE=",
        Regon: "000000023", Pesel: "00000000017")
    { ParentName = "Grupa" };

    [Fact]
    public void Fields_CanonicalValue_AndFullRequestWithOneChange()
    {
        Assert.Equal("true", ContractorFields.Value(Row, "IsActive"));
        Assert.Null(ContractorFields.Value(Row with { Krs = "" }, "Krs"));
        var request = ContractorFields.With(Row, "TaxId", "  ");
        Assert.Null(request.TaxId); Assert.Equal(("K7", "Stara nazwa", "000000023", "00000000017"), (request.Code, request.Name, request.Regon, request.Pesel));
        Assert.False(ContractorFields.With(Row, "IsActive", "false").IsActive);
        Assert.Throws<ArgumentException>(() => ContractorFields.With(Row, "ParentName", "x"));
        Assert.DoesNotContain("00000000017", new ContractorFieldWriteRequest("Pesel", "00000000017", null, "AA==").ToString());
        // ADR-062: komórki adresu rejestrowego edytowalne; rodzaj adresu, preferencja i aktywność — w karcie.
        Assert.True(ContractorFields.IsEditable("AddressCity")); Assert.True(ContractorFields.IsEditable("Code"));
        Assert.False(ContractorFields.IsEditable("AddressIsDefault")); Assert.False(ContractorFields.IsEditable("AddressIsActive"));
        Assert.Equal("Testowo", ContractorFields.Value(Row with { RegisteredAddress = new(null, null, null, null, null, "Testowo", null, "PL", true, true) }, "AddressCity"));
    }

    [Fact]
    public async Task CellWrite_ReplacesRow_MarksWarning_ErrorKeepsValue_ConflictChoices()
    {
        var api = new WorkspaceTestApi { PendingSearch = Task.FromResult(new[] { Row }) };
        using var model = await TableViewTests.Open(api);
        var row = Assert.Single(model.Contractors);
        Assert.DoesNotContain("Pesel", model.ContractorEditableColumns); // PESEL tylko z osobnym prawem
        Assert.Contains("Name", model.ContractorEditableColumns);

        // Zapis z ostrzeżeniem (z prawem AcceptWarnings): wiersz z serwera, adres/nadrzędny z listy, znacznik ostrzeżenia.
        api.FieldWrite = r => new(row with { Name = r.Value!, RowVersion = "AAAAAAAAAAI=" }, "NIP: ostrzeżenie testowe");
        await model.WriteContractorCell(row, "Name", "  Nowa nazwa ");
        var sent = Assert.Single(api.FieldWrites);
        Assert.Equal(("Name", "Nowa nazwa", "Stara nazwa", "AAAAAAAAAAE="), (sent.Field, sent.Value, sent.Seen, sent.RowVersion));
        row = Assert.Single(model.Contractors);
        Assert.Equal(("Nowa nazwa", "AAAAAAAAAAI=", "Grupa"), (row.Name, row.RowVersion, row.ParentName));
        Assert.Equal(new TableCellState("Warning", null, "NIP: ostrzeżenie testowe"), model.ContractorCellStates["7|Name"]);

        // Ta sama wartość — bez wywołania API.
        await model.WriteContractorCell(row, "Name", "Nowa nazwa"); Assert.Single(api.FieldWrites);

        // Odrzucenie: wartość zostaje w komórce z komunikatem.
        api.FieldWrite = _ => throw new ApiException(422, "Brak prawa do zapisu mimo ostrzeżenia.") { Code = "field_warning_denied" };
        await model.WriteContractorCell(row, "Regon", "000000024");
        Assert.Equal(new TableCellState("Error", "000000024", "Brak prawa do zapisu mimo ostrzeżenia."), model.ContractorCellStates["7|Regon"]);
        Assert.Equal("000000023", Assert.Single(model.Contractors).Regon);
        // Powrót do zapisanej wartości kasuje błąd bez zapisu.
        await model.WriteContractorCell(row, "Regon", "000000023"); Assert.False(model.ContractorCellStates.ContainsKey("7|Regon"));

        // Konflikt pola: okno porównania; „Zapisz moją” ponawia z wartością serwera jako widzianą.
        var server = row with { Code = "K7-SERWER", RowVersion = "AAAAAAAAAAM=" };
        api.FieldWrite = _ => throw new ApiException(409, "Inna osoba zmieniła to pole.")
        { Code = "contractor_field_conflict", FieldConflict = new("Code", "K7-SERWER", "kolega", DateTimeOffset.UtcNow, server) };
        await model.WriteContractorCell(row, "Code", "K7-MOJ");
        var conflict = model.ContractorFieldConflict!;
        Assert.True(model.HasContractorFieldConflict);
        Assert.Equal(("Kod", "K7", "K7-MOJ", "K7-SERWER"), (conflict.Field, conflict.Before, conflict.Mine, conflict.Server));
        Assert.StartsWith("kolega, ", conflict.ChangedBy);
        Assert.Equal("Conflict", model.ContractorCellStates["7|Code"].Kind); // ADR-079: osobny stan konfliktu
        api.FieldWrite = r => new(server with { Code = r.Value!, RowVersion = "AAAAAAAAAAQ=" });
        await model.KeepMineFieldValue();
        var retry = api.FieldWrites[^1];
        Assert.Equal(("K7-MOJ", "K7-SERWER", "AAAAAAAAAAM="), (retry.Value, retry.Seen, retry.RowVersion));
        Assert.Equal("K7-MOJ", Assert.Single(model.Contractors).Code);
        Assert.False(model.HasContractorFieldConflict); Assert.Equal("Saved", model.ContractorCellStates["7|Code"].Kind); // ADR-079: „zapisano” — krótko

        // „Zostaw z serwera”: wiersz z serwera, bez kolejnego zapisu.
        row = Assert.Single(model.Contractors);
        api.FieldWrite = _ => throw new ApiException(409, "Inna osoba zmieniła to pole.")
        { Code = "contractor_field_conflict", FieldConflict = new("Name", "Inna", null, null, row with { Name = "Inna", RowVersion = "AAAAAAAAAAU=" }) };
        await model.WriteContractorCell(row, "Name", "Moja");
        var writes = api.FieldWrites.Count;
        model.KeepServerFieldValue();
        Assert.Equal(writes, api.FieldWrites.Count);
        Assert.Equal("Inna", Assert.Single(model.Contractors).Name);
        Assert.False(model.ContractorCellStates.ContainsKey("7|Name")); Assert.Null(model.ContractorFieldConflict);
    }

    [Fact]
    public async Task WithoutEditRight_NoEditableColumns_AndPeselOnlyWithRight()
    {
        var readOnly = new WorkspaceTestApi { Editable = false };
        using (var model = await TableViewTests.Open(readOnly)) Assert.Empty(model.ContractorEditableColumns);
        var pesel = new WorkspaceTestApi { AdditionalPermissions = ["ManageContractorPesel"] };
        using (var model = await TableViewTests.Open(pesel)) Assert.Contains("Pesel", model.ContractorEditableColumns);
    }
}
