using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-067: słownik urzędów skarbowych MF, parametry podatkowe firmy, słowniki kartoteki, TP i kontakty.
public sealed class TaxProfileTests
{
    [Fact]
    public void TaxOfficeCatalog_LoadsOfficialMfDictionary()
    {
        var offices = TaxOfficeCatalog.Load();
        Assert.Equal(400, offices.Count);
        Assert.Equal(offices.Count, offices.Select(x => x.Code).Distinct().Count());
        Assert.All(offices, x =>
        {
            Assert.True(TaxOfficeCatalog.IsCodeFormat(x.Code));
            Assert.False(string.IsNullOrWhiteSpace(x.Name));
            Assert.Equal(TaxOfficeCatalog.CurrentVersion, x.SourceVersion);
            Assert.True(x.IsActive);
        });
        Assert.Equal("URZĄD SKARBOWY KRAKÓW-PODGÓRZE", offices.Single(x => x.Code == "1210").Name);
        Assert.Equal("1210", Assert.Single(offices, x => TaxOfficeCatalog.Matches(x, "podgorze")).Code);
        Assert.Contains(offices, x => TaxOfficeCatalog.Matches(x, "12") && x.Code == "1210");
        Assert.Contains(offices, x => TaxOfficeCatalog.Matches(x, "bolesławcu"));
        Assert.Throws<InvalidOperationException>(() => TaxOfficeCatalog.Load("nieistniejacy"));
    }

    [Fact]
    public void DesktopSearchKey_IgnoresPolishLettersAndCase()
    {
        Assert.Equal(CompanyTaxSettingsViewModel.TaxOfficeSearchKey("KRAKÓW-PODGÓRZE"), CompanyTaxSettingsViewModel.TaxOfficeSearchKey("krakow-podgorze"));
        Assert.Equal("BOLESLAWCU", CompanyTaxSettingsViewModel.TaxOfficeSearchKey(" Bolesławcu "));
        Assert.Equal("", CompanyTaxSettingsViewModel.TaxOfficeSearchKey("  "));
    }

    [Fact]
    public void CompanyProfile_TaxSettingsAcceptOnlyFourDigitCodes()
    {
        var profile = new CompanyProfile(Guid.NewGuid(), "Fikcyjna firma");
        profile.SetTaxSettings("1210", null, JpkVatForm.Monthly);
        Assert.Equal("1210", profile.VatTaxOfficeCode);
        Assert.Null(profile.IncomeTaxOfficeCode);
        Assert.Equal(JpkVatForm.Monthly, profile.JpkVatForm);
        Assert.Throws<ArgumentException>(() => profile.SetTaxSettings("121", null, null));
        Assert.Throws<ArgumentException>(() => profile.SetTaxSettings(null, "12A0", null));
        Assert.Equal("JPK_V7K (kwartalnie)", JpkVatForms.Label(JpkVatForms.Quarterly));
        Assert.Equal("(nie ustawiono)", JpkVatForms.Label(null));
        Assert.Equal(JpkVatForms.All, Enum.GetNames<JpkVatForm>());
    }

    [Fact]
    public void Permission_TaxSettingsIsNewFlagWithDescription()
    {
        Assert.Equal(8192, (int)CompanyPermission.ManageCompanyTaxSettings);
        var (name, _) = CompanyPermissionCatalog.Describe(CompanyPermission.ManageCompanyTaxSettings);
        Assert.Equal("Parametry podatkowe firmy", name);
    }

    [Fact]
    public void ContractorDictionaries_SystemItemsAndNames()
    {
        Assert.Equal(1, ContactPosition.OwnerId);
        Assert.Equal(2, ContactPosition.JpkContactId);
        Assert.Equal(1, LegalForm.NaturalPersonId);
        Assert.Equal(["contact-positions", "legal-forms"], ContractorDictionaries.All);
        Assert.NotNull(ContractorDictionaries.ValidateName(" "));
        Assert.NotNull(ContractorDictionaries.ValidateName(new string('x', 101)));
        Assert.Null(ContractorDictionaries.ValidateName("Księgowa"));
        Assert.True(new ContractorDictionaryItemResponse(1, "OWNER", "Właściciel", true, "").IsSystem);
        Assert.False(new ContractorDictionaryItemResponse(7, null, "Księgowa", false, "").IsSystem);
        Assert.Equal("Księgowa (wyłączone)", new ContractorDictionaryItemResponse(7, null, "Księgowa", false, "").ToString());
    }

    [Fact]
    public void Contractor_RelatedPartyAndLegalFormAreEditableCells()
    {
        var contractor = new Contractor("FIX", "Fikcyjny", "PL");
        Assert.False(contractor.IsRelatedParty);
        contractor.SetTaxProfile(true, LegalForm.NaturalPersonId);
        Assert.True(contractor.IsRelatedParty);
        Assert.Equal(LegalForm.NaturalPersonId, contractor.LegalFormId);
        Assert.Contains("IsRelatedParty", ContractorFields.Editable);
        Assert.Contains("LegalForm", ContractorFields.Editable);
        var columns = TableCatalog.Contractors.Columns.Select(x => x.Id).ToArray();
        Assert.Contains("IsRelatedParty", columns);
        Assert.Contains("LegalForm", columns);
    }

    // ADR-069 §7.3: znacznik „VAT według daty otrzymania” — komórka tabeli i historia; bez zaznaczenia migawka jest taka jak dawniej (skrót idempotencji).
    [Fact]
    public void Contractor_VatByReceiptIsEditableCell_AndSnapshotKeepsOldShapeWhenUnset()
    {
        var contractor = new Contractor("FIX", "Fikcyjny operator", "PL");
        var before = Vatowiec.Core.Infrastructure.Contractors.ContractorSnapshots.Json(contractor);
        Assert.DoesNotContain("VatByReceipt", before);
        Assert.EndsWith("\"IsActive\":true,\"IsRelatedParty\":false,\"LegalFormId\":null}", before);
        contractor.SetVatByReceipt(true);
        Assert.Contains("\"VatByReceipt\":true", Vatowiec.Core.Infrastructure.Contractors.ContractorSnapshots.Json(contractor));
        Assert.Contains("VatByReceipt", ContractorFields.Editable);
        Assert.Contains(TableCatalog.Contractors.Columns, x => x.Id == "VatByReceipt");
        var row = new ContractorResponse(1, Guid.Empty, "FIX", "Fikcyjny operator", "PL", null, true, "") { VatByReceipt = true };
        Assert.True(ContractorFields.With(row, "Name", "Inna nazwa").VatByReceipt);
        Assert.False(ContractorFields.With(row, "VatByReceipt", "false").VatByReceipt);
        Assert.Equal("true", ContractorFields.Value(row, "VatByReceipt"));
    }

    [Fact]
    public void Contacts_FirstNameBirthDateAndPositionFromDictionary()
    {
        var columns = TableCatalog.ContractorContacts.Columns.Select(x => x.Id).ToArray();
        Assert.Equal(["Name", "FirstName", "Position", "Email", "Phone", "Street", "BuildingNo", "ApartmentNo", "PostalCode", "City",
            "CountryCode", "BirthDate", "Notes", "OwnerShare", "TaxOfficeCode", "TaxId"], columns);
        Assert.Equal("Nazwisko / nazwa kontaktu", TableCatalog.ContractorContacts.Columns[0].Label);
        // Kolumna „Position” pokazuje nazwę ze słownika (PositionId), „OwnerShare” — udział na dziś (OwnerTerms); pozostałe to pola DetailValues.
        Assert.All(columns.Where(x => x is not ("Position" or "OwnerShare")), x => Assert.NotNull(typeof(DetailValues).GetProperty(x)));
        Assert.Null(typeof(DetailValues).GetProperty("Position"));
        Assert.NotNull(typeof(DetailValues).GetProperty("PositionId"));
    }
}
