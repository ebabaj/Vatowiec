using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-075: ekran RAPORTY → „Plik JPK_VAT” — podpowiedzi z podglądu, pola deklaracji w żądaniu, pouczenia, zapis pliku
// w Raporty\JPK ze ścieżką w tabeli deklaracji, pytanie o zastąpienie niewysłanego pliku (ta sama operacja). Atrapa API.
public sealed class JpkVatDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecJpkVatTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> messages = [];
    private readonly FakeApi api = new();

    public JpkVatDesktopTests() => DeclarationsViewModel.PendingDelay = TimeSpan.Zero;

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        JpkViewerRunner.ExecutableForTests.Value = null;
        DeclarationsViewModel.LauncherForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private JpkVatFileViewModel Screen(bool canEdit = true)
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        JpkViewerRunner.ExecutableForTests.Value = Path.Combine(root, "brak", "JpkViewer.exe");
        DeclarationsViewModel.LauncherForTests.Value = _ => { };
        return new JpkVatFileViewModel(api, Guid.NewGuid(), "Firma: Test", canEdit, f => f(), messages.Add, new DateOnly(2026, 11, 20));
    }

    [Fact]
    public async Task Load_UsesSuggestions_AndGenerateSavesFileWithPathInDeclarations()
    {
        var screen = Screen();
        Assert.Equal("2026-10", screen.Month); // poprzedni miesiąc
        await screen.Load();
        Assert.Equal(202610, api.Previews[0].Period);
        Assert.Null(api.Previews[0].Input);
        Assert.Equal("120", screen.PreviousSurplus);
        Assert.True(screen.Flags.Single(x => x.Code == "P_64").IsChecked);
        Assert.Equal(["P_19", "P_20", "P_51"], screen.Amounts.Select(x => x.Field));
        Assert.False(screen.CanGenerate); // bez pouczeń
        Assert.Contains("pouczeniami", screen.GenerateHint, StringComparison.Ordinal);

        screen.PreviousSurplus = "1 000";
        screen.InstructionsAccepted = true;
        Assert.Null(screen.GenerateHint);
        api.PendingBeforeGenerate = 1;
        await screen.Generate();

        Assert.Equal(2, api.Generated.Count);
        Assert.Single(api.Generated.Select(x => x.OperationId).Distinct());
        var sent = api.Generated[^1];
        Assert.Equal((202610, true, true, 1000L, true, false), (sent.Period, sent.IncludeRecords, sent.IncludeDeclaration, sent.Input!.PreviousSurplus,
            sent.InstructionsAccepted, sent.ReplaceUnsent));
        Assert.Equal(["P_64"], sent.Input.Flags!);
        var path = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "JPK", "JPK_V7M_202610_zlozenie_20261120-101500.xml");
        Assert.Equal("<JPK/>", await File.ReadAllTextAsync(path));
        var field = Assert.Single(api.Fields);
        Assert.Equal((7, DeclarationFields.FilePath, path), (field.Id, field.Value.Field, field.Value.Value));
        Assert.Contains("JPK_V7M/2026/10/1", screen.ResultText, StringComparison.Ordinal);
        Assert.Contains("brak programu JpkViewer", screen.ResultText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_AfterDataChanged_ShowsNewPreviewAndWaitsForUser()
    {
        var screen = Screen();
        await screen.Load();
        screen.InstructionsAccepted = true;
        api.Data = 1;
        await screen.Generate();
        Assert.Contains("Podgląd jest już przeliczony", messages[^1], StringComparison.Ordinal);
        Assert.Equal((1, 2, 0), (api.Generated.Count, api.Previews.Count, api.Fields.Count));
        await screen.Generate();
        Assert.Single(api.Fields);
        Assert.NotEqual(api.Generated[0].OperationId, api.Generated[1].OperationId);
    }

    [Fact]
    public async Task Generate_WithUnsentFile_AsksThenReplacesWithSameOperation()
    {
        var screen = Screen();
        await screen.Load();
        screen.InstructionsAccepted = true;
        api.UnsentExists = true;
        // Zastępowany niewysłany plik leży w Raporty\JPK razem z podglądem HTML; plik innego okresu zostaje.
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        var old = Path.Combine(folder, "JPK_V7M_202610_zlozenie_20261119-090000.xml");
        var other = Path.Combine(folder, "JPK_V7M_202609_zlozenie_20261019-090000.xml");
        foreach (var file in new[] { old, other }) { await File.WriteAllTextAsync(file, "<stary/>"); await File.WriteAllTextAsync(Path.ChangeExtension(file, ".html"), "<html/>"); }
        var preview = await JpkPreviews.Save("Firma: Test", old, "<stary/>"u8.ToArray(), "<html/>"u8.ToArray());
        api.Declarations.Add(FakeApi.Declaration(5, old, 202610, DeclarationsDesktopTests.Sha("<stary/>")));
        api.Declarations.Add(FakeApi.Declaration(6, other, 202609, DeclarationsDesktopTests.Sha("<stary/>")));
        await screen.Generate();
        Assert.True(screen.ConfirmReplace);
        Assert.Empty(api.Fields);
        Assert.True(File.Exists(old));

        await screen.Replace();
        Assert.False(screen.ConfirmReplace);
        Assert.Equal(2, api.Generated.Count);
        Assert.Equal(api.Generated[0].OperationId, api.Generated[1].OperationId);
        Assert.True(api.Generated[1].ReplaceUnsent);
        Assert.Single(api.Fields);
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(preview));
        Assert.True(File.Exists(Path.ChangeExtension(old, ".html"))); // HTML obok XML mógł zapisać użytkownik
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(Path.ChangeExtension(other, ".html")));
        Assert.Contains("Usunięto z dysku", screen.ResultText, StringComparison.Ordinal);
    }

    // ADR-075 §13: termin zwrotu 60 dni tylko dla miesięcy wzoru (2); po zmianie miesiąca na nowszy wybór znika, a chwilowy brak wyboru w liście go nie kasuje.
    [Fact]
    public async Task RefundTerms_FollowTheMonth()
    {
        var screen = Screen();
        Assert.DoesNotContain(screen.RefundTerms, x => x.Code == "P_57");
        screen.Month = "2026-01";
        await screen.Load();
        Assert.Equal(202601, api.Previews[^1].Period);
        screen.Refund = "50";
        screen.RefundTerm = screen.RefundTerms.Single(x => x.Code == "P_57");
        screen.RefundTerm = null!;
        await screen.Recalculate();
        Assert.Equal((50L, "P_57"), (api.Previews[^1].Input!.Refund, api.Previews[^1].Input!.RefundTerm));
        screen.Month = "2026-02";
        Assert.Null(screen.RefundTerm.Code);
        Assert.Equal([null, "P_540", "P_55", "P_56", "P_560", "P_58"], screen.RefundTerms.Select(x => x.Code));
    }

    [Fact]
    public async Task WithoutEditRights_HintExplainsDisabledButton()
    {
        var screen = Screen(canEdit: false);
        await screen.Load();
        Assert.False(screen.CanGenerate);
        Assert.Contains("prawa do edycji", screen.GenerateHint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Correction_ChoosesSuggestedParts_AndBadAmountStopsBeforeApi()
    {
        api.Purpose = 2;
        var screen = Screen();
        await screen.Load();
        Assert.True(screen.IsCorrection);
        Assert.True(screen.IncludeRecords);
        Assert.False(screen.IncludeDeclaration);
        Assert.True(screen.CanGenerate); // sama ewidencja — bez pouczeń

        screen.Refund = "12,50";
        await screen.Recalculate();
        Assert.Single(api.Previews);
        Assert.Contains("pełnych złotych", messages[^1], StringComparison.Ordinal);
    }

    // Uwaga właściciela 2026-12-13: status VAT wszystkich dostawców miesiąca pliku — każdy po kolei, z odstępem; dostawca, którego
    // nie da się sprawdzić, jest pominięty z wyjaśnieniem; limit zapytań (429) — przerwa i ponowienie; wynik inny niż „Czynny” — uwaga.
    [Fact]
    public async Task SupplierStatus_ChecksEachSupplierOnChosenDayAndFlagsInactive()
    {
        (VatSupplierCheckViewModel.Spacing, VatSupplierCheckViewModel.RateLimitPause) = (TimeSpan.Zero, TimeSpan.Zero);
        api.Suppliers = [
            new(1, "ALFA", "Fikcyjna Alfa", "PL", "1234563218", null, "AAAAAAAAAAE=", 3, "MfStatus", null, null),
            new(2, null, "Fikcyjna Beta", "PL", "1234563218", null, "AAAAAAAAAAE=", 1, "MfStatus", null, null),
            new(3, null, "Fikcyjna Gamma", "US", null, null, "AAAAAAAAAAE=", 1, null, "Kontrahent spoza Polski bez numeru VAT UE — nie można sprawdzić w VIES.", null)];
        api.RateLimitedChecks = 1;
        var screen = Screen();
        screen.Month = "2026-10";
        await screen.ShowSuppliers();
        var suppliers = screen.Suppliers;
        Assert.True(suppliers.IsVisible);
        Assert.Equal(3, suppliers.Rows.Count);
        suppliers.StateDate = new DateTime(2026, 10, 31);
        await suppliers.CheckAll();
        Assert.Equal([1, 1, 2], api.Checks.Select(x => x.Id));
        Assert.All(api.Checks, x => Assert.Equal(new DateOnly(2026, 10, 31), x.Value.StateDate));
        Assert.Equal("Czynny", suppliers.Rows[0].Status); Assert.Null(suppliers.Rows[0].Warning);
        Assert.Equal("Zwolniony", suppliers.Rows[1].Status); Assert.Contains("nie jest czynnym", suppliers.Rows[1].Warning, StringComparison.Ordinal);
        Assert.Equal("nie można sprawdzić", suppliers.Rows[2].Status); Assert.Contains("VIES", suppliers.Rows[2].Warning, StringComparison.Ordinal);
        Assert.Contains("Z uwagą: 1", messages[^1], StringComparison.Ordinal);
        // Ponownie — sprawdzeni na ten dzień są pomijani.
        await suppliers.CheckAll();
        Assert.Equal(3, api.Checks.Count);
        Assert.Contains("już sprawdzeni", messages[^1], StringComparison.Ordinal);
        // ID zaznaczonego wiersza na pasku stanu = ID kontrahenta.
        Assert.Equal("ID: 2", MainViewModel.RecordIdText(suppliers.Rows[1]));
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly List<JpkVatFileRequest> Previews = [];
        public readonly List<JpkVatFileRequest> Generated = [];
        public readonly List<(int Id, DeclarationFieldRequest Value)> Fields = [];
        public int PendingBeforeGenerate;
        public int Data; // zmiana ewidencji na innym stanowisku
        public bool UnsentExists;
        public byte Purpose = 1;
        public readonly List<DeclarationResponse> Declarations = [];

        public static DeclarationResponse Declaration(int id, string path, int period, string sha) => new(id, "JPK_V7M", "3", period, 1, $"JPK_V7M/{id}",
            "1234563218", "1271", "VATowiec", false, Path.GetFileName(path), path, "PC", sha, 10, null, "Tester", DateTimeOffset.UtcNow, DeclarationStatuses.Created,
            null, null, null, null, null, null, null, null, null, null, null, null, 23m, null, null, null, null, true, "AAAAAAAAAAE=");

        Task<DeclarationResponse[]> IVatowiecApiClient.Declarations(Guid companyId) => Task.FromResult(Declarations.ToArray());

        public Task<JpkVatPreviewResponse> JpkVatPreview(Guid companyId, JpkVatFileRequest value)
        {
            Previews.Add(value);
            return Task.FromResult(new JpkVatPreviewResponse("JPK_V7M", value.Period, Purpose, true, true, Purpose == 1, Purpose == 2 ? 3 : null,
                Purpose == 2 ? "JPK_V7M/2026/10/1" : null, new JpkVatDeclarationInput(PreviousSurplus: 120, Flags: ["P_64"]), "nadwyżka z deklaracji",
                [new("P_19", 100), new("P_20", 23), new("P_51", 23)], [], 1, 0, 23m, 0m, 0, [], [], Fingerprint: "ODCISK" + Data));
        }

        public Task<JpkVatGenerateResponse> GenerateJpkVat(Guid companyId, JpkVatFileRequest value)
        {
            Generated.Add(value);
            if (value.Fingerprint != "ODCISK" + Data) throw new ApiException(409, "Dane pliku zmieniły się od ostatniego podglądu.") { Code = "jpk_vat_changed" };
            if (PendingBeforeGenerate-- > 0) throw new ApiException(409, "Przygotowuję bazę plików za rok 2026.") { Code = "file_store_pending" };
            if (UnsentExists && !value.ReplaceUnsent) throw new ApiException(409, "Jest niewysłany plik. Zastąpić go nowym?") { Code = "jpk_vat_unsent_exists" };
            if (value.ReplaceUnsent) Declarations.RemoveAll(x => x.Period == value.Period && x.Status == DeclarationStatuses.Created);
            var declaration = new DeclarationResponse(7, "JPK_V7M", "3", 202610, 1, "JPK_V7M/2026/10/1", "1234563218", "1271", "VATowiec", false,
                "JPK_V7M_202610_zlozenie_20261120-101500.xml", null, "PC", "AB", 10, null, "Tester", DateTimeOffset.UtcNow, DeclarationStatuses.Created,
                null, null, null, null, null, null, null, null, null, null, null, null, 23m, null, null, null, null, true, "AAAAAAAAAAE=");
            return Task.FromResult(new JpkVatGenerateResponse(declaration, declaration.FileName!, Convert.ToBase64String(Encoding.UTF8.GetBytes("<JPK/>")), []));
        }

        public Task<DeclarationResponse> WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value)
        {
            Fields.Add((id, value));
            return Task.FromResult<DeclarationResponse>(null!);
        }

        // Status VAT dostawców (uwaga właściciela 2026-12-13): fikcyjni dostawcy i atrapa sprawdzenia.
        public VatSupplierItem[] Suppliers = [];
        public readonly List<(int Id, VerificationRequest Value)> Checks = [];
        public int RateLimitedChecks;
        public Task<VatSupplierItem[]> VatSuppliers(Guid companyId, int from, int to) => Task.FromResult(Suppliers);
        public Task<VerificationResponse> Verify(Guid companyId, int id, VerificationRequest value)
        {
            Checks.Add((id, value));
            if (RateLimitedChecks-- > 0) throw new ApiException(429, "Za dużo zapytań.");
            var now = DateTimeOffset.UtcNow;
            var status = id == 2 ? "Zwolniony" : "Czynny";
            return Task.FromResult(new VerificationResponse(Guid.NewGuid(), companyId, id, null, "MF", value.Operation, "Production", "1234563218", null, null,
                value.StateDate, now, now, "Information", "Completed", null, $"Status VAT: {status}.", "REF-1", new(VatStatus: status), "test", "test", true));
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
