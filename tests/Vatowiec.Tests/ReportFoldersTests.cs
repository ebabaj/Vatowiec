using Vatowiec.Desktop.Services;

namespace Vatowiec.Tests;

public sealed class ReportFoldersTests
{
    [Theory]
    [InlineData("Madlin Sp. z o.o.", "Madlin Sp. z o.o")]
    [InlineData("A/B: \"firma\"?", "A_B_ _firma__")]
    [InlineData("  ", "Firma")]
    public void CompanyFolderName_RemovesCharactersNotAllowedInFolderNames(string company, string expected)
        => Assert.Equal(expected, ReportFolders.CompanyFolderName(company));

    [Fact]
    public void Jpk_IsUnderDocumentsCompanyReports_AndIsCreatedOnDemand()
    {
        var root = ReportFolders.DocumentsRootForTests.Value = Path.Combine(Path.GetTempPath(), "VatowiecReportFoldersTest", Guid.NewGuid().ToString("N"));
        try
        {
            var path = ReportFolders.Jpk("Przyklad");
            Assert.Equal(Path.Combine(root, "Przyklad", "Raporty", "JPK"), path);
            Assert.False(Directory.Exists(path));
            Assert.Equal(path, ReportFolders.EnsureJpk("Przyklad"));
            Assert.True(Directory.Exists(path));
        }
        finally
        {
            ReportFolders.DocumentsRootForTests.Value = null;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
