using System.Text;
using Vatowiec.Core.Application;

namespace Vatowiec.Tests;

public sealed class JpkDeclarationReaderTests
{
    [Fact]
    public void Read_TakesHeaderTaxIdAndDeclarationAmounts()
    {
        var result = JpkDeclarationReader.Read(Encoding.UTF8.GetBytes(DeclarationSqlTests.Jpk));
        var info = Assert.IsType<JpkDeclarationInfo>(result.Info);
        Assert.Equal(("JPK_V7M", "3", (byte?)1, (int?)202610, "1111111111", "1271", "Program testowy", true),
            (info.FormCode, info.FormVariant, info.Purpose, info.Period, info.TaxId, info.TaxOfficeCode, info.SystemName, info.HasDeclaration));
        Assert.Equal((20m, 150m, 0m, 0m), (info.PreviousSurplus, info.TaxDue, info.Surplus, info.CarryForward));
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 13, 37, 57, TimeSpan.Zero), info.CreatedAt);
    }

    [Fact]
    public void Read_QuarterlyFileWithoutDeclaration_HasNoAmounts()
    {
        var xml = DeclarationSqlTests.Jpk.Replace("JPK_V7M (3)", "JPK_V7K (3)", StringComparison.Ordinal);
        xml = xml[..xml.IndexOf("<tns:Deklaracja>", StringComparison.Ordinal)] + "</tns:JPK>";
        var info = Assert.IsType<JpkDeclarationInfo>(JpkDeclarationReader.Read(Encoding.UTF8.GetBytes(xml)).Info);
        Assert.Equal(("JPK_V7K", false, (decimal?)null), (info.FormCode, info.HasDeclaration, info.TaxDue));
    }

    [Theory]
    [InlineData("nie xml", "nie jest poprawnym XML")]
    [InlineData("<Faktura/>", "To nie jest plik JPK")]
    [InlineData("<JPK><Naglowek><KodFormularza kodSystemowy=\"JPK_FA (4)\">JPK_FA</KodFormularza></Naglowek></JPK>", "Obsługiwane są tylko")]
    public void Read_RejectsOtherFiles(string xml, string message) =>
        Assert.Contains(message, Assert.Single(JpkDeclarationReader.Read(Encoding.UTF8.GetBytes(xml)).Errors));
}
