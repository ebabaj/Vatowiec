using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-076: panel „Wyślij do MF” na ekranie RAPORTY → Deklaracje — wybór sposobu, kwota przychodu, potwierdzenie PRODUKCJI,
// zapis pliku metadanych do podpisu w Raporty\JPK, wskazanie podpisanego pliku i anulowanie. Atrapa API, dane fikcyjne.
public sealed class DeclarationSubmissionDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecSubmissionTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> opened = [];
    private readonly List<string> messages = [];
    private readonly FakeApi api = new();

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        DeclarationSubmissionViewModel.LauncherForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private DeclarationSubmissionViewModel Panel()
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        DeclarationSubmissionViewModel.LauncherForTests.Value = opened.Add;
        return new(api, Guid.NewGuid(), "Firma: Test", DeclarationsDesktopTests.FakeApi.Item(7, null), f => f(), messages.Add);
    }

    [Fact]
    public async Task Signature_SavesMetadataForSigning_ThenAcceptsSignedFile()
    {
        var panel = Panel();
        await panel.Load();
        Assert.True(panel.IsTest);
        Assert.False(panel.AuthDataAvailable); // firma nie jest osobą fizyczną
        panel.UseAuthData = true;
        Assert.False(panel.UseAuthData);
        Assert.True(panel.CanCreate);

        await panel.Create();
        var request = Assert.Single(api.Created);
        Assert.Equal((DeclarationSubmissionMethods.Signature, (decimal?)null, false), (request.Method, request.Amount, request.ConfirmProduction));
        var saved = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "JPK", "JPK_metadane_do_podpisu.xml");
        Assert.Equal(saved, panel.LastSavedPath);
        Assert.Equal("<InitUpload/>", await File.ReadAllTextAsync(saved)); // bajt w bajt z serwera
        Assert.True(panel.CanSign);
        Assert.True(panel.CanCancel);

        panel.OpenSigningPage();
        Assert.Equal(DeclarationSubmissionViewModel.TrustedProfileUrl, Assert.Single(opened));

        await panel.Sign("podpisany.xml", Encoding.UTF8.GetBytes("<InitUpload><ds:Signature/></InitUpload>"));
        Assert.Equal(("podpisany.xml", "AAAAAAAAAAE="), (api.Signed[0].FileName, api.Signed[0].RowVersion));
        Assert.Equal(DeclarationSubmissionStatuses.Ready, panel.Current!.Status);
        Assert.False(panel.CanSign);
        Assert.Contains("Jan Testowy", messages[^1], StringComparison.Ordinal);

        await panel.Cancel();
        Assert.Equal([1], api.Cancelled);
        Assert.Null(panel.Current);
    }

    [Fact]
    public async Task AuthData_RequiresAmount_ProductionRequiresConfirmation()
    {
        api.Production = true;
        api.NaturalPerson = true;
        var panel = Panel();
        await panel.Load();
        Assert.True(panel.IsProduction);
        Assert.Equal(123456.70m, DeclarationSubmissionViewModel.ParseAmount(panel.Amount)); // zapamiętana kwota roku zeznania
        panel.UseAuthData = true;
        Assert.True(panel.UseAuthData);
        Assert.False(panel.CanCreate); // bez potwierdzenia PRODUKCJI
        panel.ConfirmProduction = true;
        panel.Amount = "abc";
        Assert.False(panel.CanCreate);
        panel.Amount = "98 765,43";
        Assert.True(panel.CanCreate);

        await panel.Create();
        var request = Assert.Single(api.Created);
        Assert.Equal((DeclarationSubmissionMethods.AuthData, (decimal?)98765.43m, true), (request.Method, request.Amount, request.ConfirmProduction));
        Assert.Null(panel.LastSavedPath); // dane autoryzujące — bez pliku do podpisu
        Assert.False(panel.ConfirmProduction); // potwierdzenie tylko dla jednej wysyłki
    }

    [Theory]
    [InlineData("1 234,56", "1234.56")]
    [InlineData("1.234,56", "1234.56")]
    [InlineData("1234.56", "1234.56")]
    [InlineData("0", "0")]
    [InlineData("", null)]
    [InlineData("-5", null)]
    [InlineData("12a", null)]
    public void Amount_IsParsedInPolishFormat(string text, string? expected) =>
        Assert.Equal(expected is null ? null : decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), DeclarationSubmissionViewModel.ParseAmount(text));

    // Stabilizacja 2 (decyzja właściciela 2026-12-12): przerwana wysyłka z wynikiem nieustalonym — zakończenie jako niewysłanej
    // dopiero po wygaśnięciu sesji MF, z opisem ustalenia i potwierdzeniem.
    [Fact]
    public async Task UnresolvedSubmission_CanBeClosedAsUnsent_OnlyAfterSessionExpiry_WithNoteAndConfirmation()
    {
        var panel = Panel();
        await panel.Load();
        await panel.Create();
        api.Interrupt(1, DateTimeOffset.UtcNow.AddMinutes(10));
        await panel.Refresh();
        Assert.False(panel.CanAbandonSubmission); // sesja MF otwarta — usługa może jeszcze dokończyć wysyłkę
        Assert.Contains("przesyła plik", panel.CurrentText, StringComparison.Ordinal);

        api.Interrupt(1, DateTimeOffset.UtcNow.AddMinutes(-1));
        await panel.Refresh();
        Assert.True(panel.CanAbandonSubmission);
        Assert.Contains("nie jest ustalony", panel.CurrentText, StringComparison.Ordinal);
        Assert.False(panel.CanCancel);
        await panel.Abandon();
        Assert.Empty(api.Abandoned); // bez opisu i potwierdzenia nic nie wysyłamy
        panel.AbandonNote = "  ";
        panel.AbandonConfirmed = true;
        Assert.False(panel.CanAbandon);
        panel.AbandonNote = " Infolinia: nie wpłynęła ";
        Assert.True(panel.CanAbandon);
        await panel.Abandon();
        Assert.Equal(("Infolinia: nie wpłynęła", "AAAAAAAAAAE="), (api.Abandoned[0].Note, api.Abandoned[0].RowVersion));
        Assert.Null(panel.Current);
        Assert.False(panel.CanAbandonSubmission);
        Assert.Contains("niewysłaną", messages[^1], StringComparison.Ordinal);
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public bool Production, NaturalPerson;
        public readonly List<DeclarationSubmissionRequest> Created = [];
        public readonly List<DeclarationSignedRequest> Signed = [];
        public readonly List<int> Cancelled = [];
        public readonly List<DeclarationSubmissionAbandonRequest> Abandoned = [];
        private readonly List<DeclarationSubmissionResponse> submissions = [];

        private DeclarationSubmissionResponse Submission(int id, string method, string status) => new(id, 7,
            Production ? DeclarationGatewayEnvironments.Production : DeclarationGatewayEnvironments.Test, method, status, null, null, null, null,
            "JPK.xml", 1, null, null, null, null, null, 0, null, "Tester", DateTimeOffset.UtcNow, "AAAAAAAAAAE=");

        public Task<DeclarationSubmissionOptionsResponse> DeclarationSubmissionOptions(Guid companyId, int id) => Task.FromResult(
            new DeclarationSubmissionOptionsResponse(id, Production ? DeclarationGatewayEnvironments.Production : DeclarationGatewayEnvironments.Test,
                true, null, NaturalPerson, "1234563218", "Jan", "Testowy", new DateOnly(1980, 5, 17), 2024, true, 123456.70m,
                NaturalPerson ? [] : ["Dane autoryzujące są tylko dla osoby fizycznej."], [.. submissions.AsEnumerable().Reverse()]));

        public Task<DeclarationSubmissionResponse> CreateDeclarationSubmission(Guid companyId, int id, DeclarationSubmissionRequest value)
        {
            Created.Add(value);
            var row = Submission(submissions.Count + 1, value.Method,
                value.Method == DeclarationSubmissionMethods.Signature ? DeclarationSubmissionStatuses.ToSign : DeclarationSubmissionStatuses.Ready);
            submissions.Add(row);
            return Task.FromResult(row);
        }

        public Task<DeclarationSubmissionFileResponse> DeclarationSubmissionInitUpload(Guid companyId, int submissionId) =>
            Task.FromResult(new DeclarationSubmissionFileResponse("JPK_metadane_do_podpisu.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes("<InitUpload/>"))));

        public Task<DeclarationSubmissionResponse> SignDeclarationSubmission(Guid companyId, int submissionId, DeclarationSignedRequest value)
        {
            Signed.Add(value);
            var index = submissions.FindIndex(x => x.Id == submissionId);
            submissions[index] = submissions[index] with { Status = DeclarationSubmissionStatuses.Ready, SignerName = "Jan Testowy", SignatureVerified = true };
            return Task.FromResult(submissions[index]);
        }

        public Task<DeclarationSubmissionResponse> CancelDeclarationSubmission(Guid companyId, int submissionId, DeclarationSubmissionCancelRequest value)
        {
            Cancelled.Add(submissionId);
            var index = submissions.FindIndex(x => x.Id == submissionId);
            submissions[index] = submissions[index] with { Status = DeclarationSubmissionStatuses.Cancelled };
            return Task.FromResult(submissions[index]);
        }

        public void Interrupt(int submissionId, DateTimeOffset sessionExpires)
        {
            var index = submissions.FindIndex(x => x.Id == submissionId);
            submissions[index] = submissions[index] with
            {
                Status = DeclarationSubmissionStatuses.Sending,
                ReferenceNumber = "ref1",
                SessionExpiresAtUtc = sessionExpires,
                Error = "Wynik poprzedniej próby wysyłki nie jest ustalony."
            };
        }

        public Task<DeclarationSubmissionResponse> AbandonDeclarationSubmission(Guid companyId, int submissionId, DeclarationSubmissionAbandonRequest value)
        {
            Abandoned.Add(value);
            var index = submissions.FindIndex(x => x.Id == submissionId);
            submissions[index] = submissions[index] with { Status = DeclarationSubmissionStatuses.Failed, Error = "Zakończono ręcznie jako niewysłaną: " + value.Note };
            return Task.FromResult(submissions[index]);
        }

        public void Dispose() { }
        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    }
}
