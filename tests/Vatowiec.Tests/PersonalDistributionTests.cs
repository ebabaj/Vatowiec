using Vatowiec.Core.Infrastructure.Personal;
using System.Runtime.Versioning;

namespace Vatowiec.Tests;

[SupportedOSPlatform("windows")]
public sealed class PersonalDistributionTests
{
    [Theory]
    [InlineData("001,002", "001,002", false)]
    [InlineData("002,001", "001,002", false)]
    [InlineData("001,002", "001", true)]
    public void SchemaIsUpdatedOnlyWhenItsHistoryIsTheBeginningOfTheKnownOne(string available, string applied, bool pending) =>
        Assert.Equal(pending, PersonalInstallation.Pending(available.Split(','), applied.Split(',')));

    [Theory]
    [InlineData("001", "001,002")]
    [InlineData("001,002", "001,003")]
    [InlineData("001,002", "002")]
    public void NewerOrForeignSchemaIsRejectedWithoutChanges(string available, string applied)
    {
        var error = Assert.Throws<PersonalSetupException>(() => PersonalInstallation.Pending(available.Split(','), applied.Split(',')));
        Assert.Contains("Niczego nie zmieniono", error.Message);
    }

    [Theory]
    [InlineData("Zakład Łukasz Próbny sp. z o.o.", "Vatowiec_Zaklad_Lukasz_Probny_sp_z_o_o")]
    [InlineData("System", "Vatowiec_Firma")] // nazwa bazy systemowej jest zastrzeżona
    [InlineData("???", "Vatowiec_Firma")]
    public void FirstCompanyDatabaseHasTheSameNamingRuleAsInNetwork(string company, string database) =>
        Assert.Equal(database, PersonalInstallation.CompanyDatabaseName(company));
}
