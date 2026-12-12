using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    private static BankAccountValidationResponse BankReply(params string[] bics) => new("ValidIban", "valid_iban", "Poprawny IBAN.",
        "39114021050000561640001001", true, "bank-iban-v3/test")
    { BankLookup = new("Found", "Dane banku pobrano z NBP EWIB", "11402105", "Bank demonstracyjny EWIB", bics) };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BankLookup_BlankFieldsAutoFillOnlyUnambiguousValues(int bicCount)
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors"],
            BankCheck = BankReply(new[] { "TESTPLPW", "TESTPLPW001" }.Take(bicCount).ToArray())
        };
        using var model = await OpenDetailForm(api); model.Card!.SelectedTab = 3; model.Card!.NewDetail();
        model.Card!.DetailEditor!.AccountNumber = "39-1140-2105-0000-5616-4000-1001";
        await model.Card!.ValidateBankAccount();
        Assert.Equal("39114021050000561640001001", model.Card!.DetailEditor.AccountNumber);
        Assert.Equal("Bank demonstracyjny EWIB", model.Card!.DetailEditor.BankName);
        Assert.Equal(bicCount == 1 ? "TESTPLPW" : null, model.Card!.DetailEditor.Bic);
        if (bicCount > 1) { Assert.Null(model.Card!.SelectedBankBic); Assert.False(model.Card!.CanApplyBankBic); }
        Assert.Empty(api.DetailWrites);
        model.Card!.DetailEditor.AccountNumber = "70506405335016096312945164";
        Assert.False(model.Card!.HasBicProposal); Assert.Empty(model.Card!.BankLookupMessage);
        model.Card!.ApplyBankNameProposal(); model.Card!.ApplyBankBicProposal();
    }
    [Fact]
    public async Task BankLookup_ChangingDraftDuringResponseNeverAppliesStaleBank()
    {
        var completion = new TaskCompletionSource<BankAccountValidationResponse>();
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"], PendingBankCheck = completion.Task };
        using var model = await OpenDetailForm(api); model.Card!.SelectedTab = 3; model.Card!.NewDetail();
        model.Card!.DetailEditor!.AccountNumber = "39114021050000561640001001";
        var work = model.Card!.ValidateBankAccount();
        model.Card!.DetailEditor.AccountNumber = "70506405335016096312945164";
        completion.SetResult(BankReply("TESTPLPW")); await work;
        Assert.Null(model.Card!.DetailEditor.BankName); Assert.Null(model.Card!.DetailEditor.Bic);
        Assert.Empty(model.Card!.BankLookupMessage); Assert.Empty(api.DetailWrites);
    }
    [Fact]
    public async Task BankLookup_UnavailableDoesNotBlockManualSaveOrReplaceFields()
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors"],
            BankCheck = BankReply() with { BankLookup = new("Unavailable", "NBP EWIB: timeout", "11402105", null, []) }
        };
        using var model = await OpenDetailForm(api); model.Card!.SelectedTab = 3; model.Card!.NewDetail();
        model.Card!.DetailEditor!.AccountNumber = "39114021050000561640001001";
        model.Card!.DetailEditor.BankName = "Własny bank"; model.Card!.DetailEditor.Bic = "MYOWNBIC";
        await model.Card!.ValidateBankAccount();
        Assert.Equal("Własny bank", model.Card!.DetailEditor.BankName); Assert.Equal("MYOWNBIC", model.Card!.DetailEditor.Bic);
        Assert.True(model.Card!.CanSaveDetail); await model.Card!.SaveDetail(); Assert.Single(api.DetailWrites);
    }
}
