using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Vatowiec.Core.Application;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-103: ekran RAPORTY → „Zeznania roczne” — widoczne pozycje, wpis w komórce z wersją, blokady, zapis pliku w Raporty\PIT i Deklaracje. Atrapa API, dane fikcyjne.
public sealed class TaxReturnDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecTaxReturnTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> messages = [], questions = [];
    private readonly TaxReturnFakeApi api = new();
    private bool answer = true;

    public TaxReturnDesktopTests() => DeclarationsViewModel.PendingDelay = TimeSpan.Zero;

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private TaxReturnViewModel Screen(bool canEdit = true)
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        return new(api, Guid.NewGuid(), "Firma: Test", canEdit, Run, messages.Add) { Confirm = text => { questions.Add(text); return Task.FromResult(answer); } };
    }

    private async Task Run(Func<Task> action)
    {
        try { await action(); }
        catch (ApiException error) { messages.Add(error.Message); }
    }

    private static TaxReturnTableRow Row(TaxReturnViewModel screen, string key) => screen.Rows.Single(x => x.Item.Key == key);

    [Fact]
    public async Task ShowsFilledAndMissing_ThenAll_AndExplainsLocks()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Equal((TaxReturnForms.Scale, 5, false), (screen.FormCode, screen.ContactId, screen.HasManyOwners));
        Assert.Contains("PIT-36 za 2026 r.", screen.Header);
        Assert.Equal(["P_6", "P_88", "P_91"], screen.Rows.Select(x => x.Item.Key));
        Assert.Equal("P_6", screen.Current!.Item.Key); // zaczynamy od pozycji do uzupełnienia
        Assert.NotNull(TaxReturnViewModel.CellMissing(screen.Current, "Value"));
        Assert.Contains("zakładce „Uwagi”", screen.FooterText);
        Assert.False(screen.CanGenerate);

        screen.ShowsAll = true;
        Assert.Equal(["P_6", "P_38", "P_88", "P_91", "P_414"], screen.Rows.Select(x => x.Item.Key));
        Assert.Contains("PIT/Z", TaxReturnViewModel.CellLock(Row(screen, "P_38"), "Value"));
        Assert.Contains("wylicza program", TaxReturnViewModel.CellLock(Row(screen, "P_91"), "Value"));
        Assert.Null(TaxReturnViewModel.CellLock(Row(screen, "P_88"), "Value"));
        var column = TableCatalog.TaxReturn.Columns.Single(x => x.Id == "Value");
        Assert.Equal(["(brak)", "1 — indywidualnie", "2 — wspólnie z małżonkiem"], TaxReturnViewModel.CellEditor(Row(screen, "P_6"), column)!.Choices!.Select(x => x.Label));
        Assert.Equal(CellEditorKinds.Decimal, TaxReturnViewModel.CellEditor(Row(screen, "P_88"), column)!.Kind);
    }

    [Fact]
    public async Task Cells_SaveWithVersion_KeepOtherRows_AndRestoreProgramValue()
    {
        var screen = Screen();
        await screen.Load();
        var kept = Row(screen, "P_91");
        await screen.WriteCell(Row(screen, "P_6"), "Value", "1");
        Assert.Equal(("P_6", "1", (string?)null), (api.Saved[0].Key, api.Saved[0].Value, api.Saved[0].Seen));
        Assert.Same(kept, Row(screen, "P_91")); // wiersze bez zmian zostają, więc nie ginie kursor
        Assert.Equal("1 — indywidualnie", Row(screen, "P_6").Cell("Value"));

        await screen.WriteCell(Row(screen, "P_88"), "Value", (string?)Row(screen, "P_88").Cell("Value")); // zatwierdzenie bez zmiany
        await screen.WriteCell(Row(screen, "P_88"), "Value", null); // kwoty z programu nie da się wyczyścić
        await screen.WriteCell(Row(screen, "P_91"), "Value", "5");
        Assert.Single(api.Saved);

        await screen.WriteCell(Row(screen, "P_88"), "Value", "1500.5");
        Assert.Equal(("wpisane", true), ((string?)Row(screen, "P_88").Cell("Source"), Row(screen, "P_88").Cell("ProgramValue") is not null));
        screen.Current = Row(screen, "P_88");
        Assert.True(screen.CanRestore);
        await screen.Restore();
        Assert.Equal(((string?)null, "v2"), (api.Saved[^1].Value, api.Saved[^1].Seen));
        Assert.Equal("z programu", Row(screen, "P_88").Cell("Source"));

        api.Conflict = true;
        await screen.WriteCell(Row(screen, "P_88"), "Value", "7");
        Assert.Contains("Ktoś zmienił", messages[^1]);
        Assert.Single(screen.CellStates);
        Assert.Empty(Screen(false).EditableColumns);
    }

    [Fact]
    public async Task Generate_SavesInPitFolder_AndDeclarationsTreatItAsEDeclaration()
    {
        var screen = Screen();
        await screen.Load();
        await screen.WriteCell(Row(screen, "P_6"), "Value", "1");
        Assert.Contains("pouczenie", screen.GenerateHint);
        screen.InstructionsAccepted = true;
        await screen.Generate();
        var folder = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "PIT");
        Assert.True(File.Exists(Path.Combine(folder, "PIT-36_1.xml")));
        Assert.Contains("Strona wysyłki MF", screen.ResultText);
        Assert.False(screen.InstructionsAccepted);
        (screen.InstructionsAccepted, answer) = (true, false);
        await screen.Generate();
        Assert.Contains("Zastąpić", Assert.Single(questions));
        answer = true;
        await screen.Generate();
        Assert.Equal((false, true), (File.Exists(Path.Combine(folder, "PIT-36_1.xml")), File.Exists(Path.Combine(folder, "PIT-36_2.xml"))));

        var declarations = new DeclarationsViewModel(api, Guid.NewGuid(), "Firma: Test", true, Run, messages.Add);
        await declarations.Load();
        declarations.Selected = declarations.Rows[0];
        Assert.Equal(("2026", false, folder), (declarations.Rows[0].PeriodText, declarations.CanOpenSubmission, declarations.Folder));
        await declarations.AddFromFile("obce.xml", Encoding.UTF8.GetBytes("<Deklaracja><Naglowek><KodFormularza kodSystemowy=\"PIT36L (21)\">PIT-36L</KodFormularza></Naglowek></Deklaracja>"), null, true);
        Assert.Equal(Path.Combine(folder, "obce.xml"), api.Added.Single().FilePath);
    }

    [Fact]
    public async Task Owners_HaveOwnReturn_AndFiledReturnForcesCorrection()
    {
        api.Owners = [new(5, "Jan Fikcyjny", []), new(6, "Anna Fikcyjna", [])];
        api.Filed = ["PIT-36/2026"];
        var screen = Screen();
        await screen.Load();
        Assert.Equal((true, true, false), (screen.HasManyOwners, screen.IsCorrection, screen.CanChooseCorrection));
        Assert.StartsWith("Korekta zeznania PIT-36", screen.Header);
        screen.Owner = screen.OwnerChoices[1];
        Assert.Equal((6, (string?)null), (api.Previews[^1].ContactId, api.Previews[^1].Form));
        Assert.Equal((3, TaxReturnForms.Scale), (api.Previews.Count + 1, screen.FormCode)); // jeden odczyt na jeden wybór
        screen.Form = TaxReturnViewModel.FormChoices.Single(x => x.Code == TaxReturnForms.Linear);
        Assert.Equal(TaxReturnForms.Linear, api.Previews[^1].Form);
    }
}

internal sealed class TaxReturnFakeApi : WorkspaceTestApi, IVatowiecApiClient
{
    public List<TaxReturnRequest> Previews { get; } = [];
    public List<TaxReturnFieldRequest> Saved { get; } = [];
    public List<DeclarationAddRequest> Added { get; } = [];
    public List<DeclarationResponse> Stored { get; } = [];
    public IncomeTaxOwner[] Owners { get; set; } = [new(5, "Jan Fikcyjny", [])];
    public string[] Filed { get; set; } = [];
    public bool Conflict { get; set; }
    private readonly Dictionary<string, string> entered = [];
    private int files, version;

    private TaxReturnRow Row(string key, string part, string name, string? own, string source, JpkFieldType type = JpkFieldType.Number, string? note = null, JpkSchemaValue[]? values = null, bool missing = false)
    {
        var mine = entered.GetValueOrDefault(key);
        return new(key, key[2..], part, name, mine ?? own, mine is null ? source : TaxReturnSources.Entered, mine is null ? null : own, source is not (TaxReturnSources.Computed or TaxReturnSources.Unsupported),
            missing && mine is null, note, type, type == JpkFieldType.Number ? 2 : null, null, values, name + " (opis ze wzoru)", mine is null ? null : $"v{version}");
    }

    Task<TaxReturnResponse> IVatowiecApiClient.TaxReturnPreview(Guid companyId, TaxReturnRequest value)
    {
        Previews.Add(value);
        TaxReturnRow[] rows = [
            Row("P_6", "Sposób opodatkowania", "Wybór sposobu opodatkowania", null, TaxReturnSources.Empty, JpkFieldType.Integer, values: [new("1", "indywidualnie"), new("2", "wspólnie z małżonkiem")], missing: true),
            Row("P_38", "Oświadczenia i wybory", "Przedłużenie terminu", null, TaxReturnSources.Unsupported, note: "Tę pozycję wypełnia się z załącznikiem PIT/Z."),
            Row("P_88", "Podatnik — działalność gospodarcza", "Przychód z pozarolniczej działalności gospodarczej", "100000.00", TaxReturnSources.Book),
            Row("P_91", "Podatnik — działalność gospodarcza", "Należna zaliczka", "11400.00", TaxReturnSources.Computed),
            Row("P_414", "Dodatkowy zwrot ulgi na dzieci", "Kwota składek na ubezpieczenia", null, TaxReturnSources.Empty)];
        string[] errors = rows[0].IsMissing ? ["Uzupełnij pozycję 6 „Wybór sposobu opodatkowania”."] : [];
        return Task.FromResult(new TaxReturnResponse(value.Year, value.Form ?? TaxReturnForms.Scale, Owners, value.ContactId ?? Owners[0].ContactId, rows, errors, ["Nie ma spisu z natury na 31 grudnia 2026 r."],
            11_400m, 1_400m, null, Filed, null, value.IsCorrection || Filed.Length > 0, Stored.Count, false, errors.Length > 0 ? null : "odcisk"));
    }

    Task IVatowiecApiClient.SaveTaxReturnField(Guid companyId, TaxReturnFieldRequest value)
    {
        if (Conflict) throw new ApiException(409, "Ktoś zmienił tę pozycję.") { Code = "tax_return_changed" };
        Saved.Add(value); version++;
        if (value.Value is null) entered.Remove(value.Key); else entered[value.Key] = value.Value;
        return Task.CompletedTask;
    }

    Task<TaxReturnGenerateResponse> IVatowiecApiClient.GenerateTaxReturn(Guid companyId, TaxReturnRequest value)
    {
        if (Stored.Count > 0 && !value.ReplaceUnsent) throw new ApiException(409, "Jest niewysłane zeznanie. Zastąpić je nowym?") { Code = "tax_return_unsent_exists" };
        Stored.Clear();
        var content = Encoding.UTF8.GetBytes($"<Deklaracja>{++files}</Deklaracja>");
        var saved = EuSummaryFakeApi.Declaration(files, value.Form!, $"PIT-36_{files}.xml", Convert.ToHexString(SHA256.HashData(content)), 202612) with { FileAvailable = true };
        Stored.Add(saved);
        return Task.FromResult(new TaxReturnGenerateResponse(saved, saved.FileName!, Convert.ToBase64String(content), []));
    }

    Task<DeclarationResponse[]> IVatowiecApiClient.Declarations(Guid companyId) => Task.FromResult(Stored.ToArray());
    Task<DeclarationResponse> IVatowiecApiClient.AddDeclaration(Guid companyId, DeclarationAddRequest value) { Added.Add(value); return Task.FromResult(Stored[0]); }
    Task<DeclarationResponse> IVatowiecApiClient.WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value) => Task.FromResult<DeclarationResponse>(null!);
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task TaxReturn_TableCellAndClose_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenTaxReturns();
            var rows = await Shown<ListBox>(window, "TaxReturnRows");
            await Until(() => rows.ItemCount == 3 && rows.SelectedItem is TaxReturnTableRow);
            Snapshot(window, "zeznania-roczne");
            var screen = model.TaxReturn!;
            await screen.WriteCell(screen.Rows[0], "Value", "1");
            await Until(() => screen.NeedsInstructions);
            screen.ShowsAll = true; screen.Tab = TaxReturnViewModel.RemarksTab;
            await Until(() => rows.ItemCount == 5);
            Snapshot(window, "zeznania-roczne-wszystkie");
            Click(window, "TaxReturnClose");
            await Until(() => model.IsDashboard);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly TaxReturnFakeApi Returns = new();
        public Task<TaxReturnResponse> TaxReturnPreview(Guid companyId, TaxReturnRequest value) => ((IVatowiecApiClient)Returns).TaxReturnPreview(companyId, value);
        public Task SaveTaxReturnField(Guid companyId, TaxReturnFieldRequest value) => ((IVatowiecApiClient)Returns).SaveTaxReturnField(companyId, value);
    }
}
