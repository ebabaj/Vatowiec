using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-083: ekran Ustawienia instalacji → Wydruki — wczytanie, zmiana treści (stan niezapisany bez różnicy końców linii),
// zapis z wersją, przywrócenie domyślnego, podgląd i praca z plikiem. Atrapa API, bez sieci; dane fikcyjne.
public sealed class PrintTemplatesDesktopTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "vatowiec-print-templates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    [Fact]
    public async Task EditSaveResetPreviewAndFiles()
    {
        PrintTemplatesViewModel.FolderForTests.Value = folder;
        PdfPrinter.RendererForTests.Value = html => new(Encoding.UTF8.GetBytes("PDF " + html));
        var api = new FakeApi();
        var model = new PrintTemplatesViewModel(api);
        await model.Load();
        Assert.Equal(PrintKindCodes.Kpir, model.Current!.Code);
        Assert.Equal(2, model.Kinds.Length);
        Assert.False(model.IsDirty);
        Assert.False(model.CanReset);
        Assert.Contains("domyślny", model.StateText);

        // Różnica samych końców linii nie jest zmianą.
        model.Content = "<p>{{ firma.nazwa }}</p>\r\n<p>x</p>";
        Assert.False(model.IsDirty);
        model.Content = "<p>{{ firma.nazwa | upcase }}</p>";
        Assert.True(model.IsDirty);
        Assert.Contains("niezapisane", model.StateText);

        var preview = await model.Preview();
        Assert.Equal("<p>{{ firma.nazwa | upcase }}</p>", api.Previewed);
        Assert.Equal(".pdf", Path.GetExtension(preview!.Path));
        Assert.Equal("PDF <html>PODGLĄD</html>", await File.ReadAllTextAsync(preview.Path));
        File.Delete(preview.Path);

        Assert.Contains("Zapisano szablon", await model.Save());
        Assert.Equal((PrintKindCodes.Kpir, "<p>{{ firma.nazwa | upcase }}</p>", (string?)null), api.Saved);
        Assert.False(model.IsDirty);
        Assert.True(model.CanReset);
        Assert.True(model.CurrentKind!.IsCustomized);

        // Plik: zapis treści i opisu zmiennych, wczytanie (bez BOM) do pola bez zapisu.
        var path = await model.Export();
        Assert.Equal(Path.Combine(folder, "kpir.liquid"), path);
        Assert.True(File.Exists(Path.Combine(folder, "kpir.zmienne.txt")));
        Assert.Contains("Wczytano", model.Import(new PickedFile("kpir.liquid", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("<p>Jan Przykładowy</p>")).ToArray(), null)));
        Assert.Equal("<p>Jan Przykładowy</p>", model.Content);
        Assert.True(model.IsDirty);
        Assert.Contains("UTF-8", model.Import(new PickedFile("zly.txt", [0xC3, 0x28], null)));
        Assert.Equal("<p>Jan Przykładowy</p>", model.Content);

        Assert.Contains("Przywrócono", await model.Reset());
        Assert.Equal((PrintKindCodes.Kpir, "1"), api.Reset);
        Assert.False(model.CanReset);
        Assert.Equal(FakeApi.Default, model.Content);

        // Stopka wydruków: zapis od razu, bez wpływu na szablon; błąd zapisu zostawia poprzedni stan.
        (bool, bool) Shown() => (model.ShowsProgram, model.ShowsPrintDate);
        Assert.Equal((true, true), Shown());
        Assert.Contains("data i godzina wydruku, bez nazwy programu", await model.SetFooter(program: false));
        Assert.Equal((false, true), Shown());
        Assert.Contains("bez nazwy programu oraz bez daty i godziny", await model.SetFooter(date: false));
        Assert.Equal((false, false), Shown());
        Assert.False(model.IsDirty);
        await model.Load();
        Assert.Equal((false, false), Shown());
        api.FooterFails = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => model.SetFooter(program: true));
        Assert.Equal((false, false), Shown());
        api.FooterFails = false;
        Assert.Contains("bez daty i godziny", await model.SetFooter(program: true));
        Assert.Equal((true, false), Shown());
        Assert.Contains("z datą i godziną", await model.SetFooter(date: true));
        Assert.Equal((true, true), Shown());

        await model.Open(PrintKindCodes.KpirInventory);
        Assert.Equal("Spis z natury", model.CurrentKind!.Name);
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public const string Default = "<p>{{ firma.nazwa }}</p>\n<p>x</p>";
        private readonly Dictionary<string, (string Content, int Version)?> custom = new() { ["kpir"] = null, ["kpir-inventory"] = null };
        public string? Previewed;
        public (string, string?, string?)? Saved;
        public (string, string)? Reset;

        private PrintFooterSetting footer = new(true, true, true);
        public bool FooterFails;

        public Task<PrintFooterSetting> PrintFooter() => Task.FromResult(footer);
        public Task<PrintFooterSetting> SavePrintFooter(PrintFooterSetting value) =>
            FooterFails ? throw new HttpRequestException() : Task.FromResult(footer = footer with { Program = value.Program ?? footer.Program, Date = value.Date ?? footer.Date });

        private static string Name(string code) => code == "kpir" ? "Księga przychodów i rozchodów" : "Spis z natury";

        private PrintTemplateResponse Response(string code) => custom[code] is { } c
            ? new(code, Name(code), "Opis wydruku", "ZMIENNE: firma.nazwa", c.Content, Default, true, c.Version.ToString(), DateTimeOffset.UnixEpoch, "admin")
            : new(code, Name(code), "Opis wydruku", "ZMIENNE: firma.nazwa", Default, Default, false, null, null, null);

        public Task<PrintTemplateSummary[]> PrintTemplates() => Task.FromResult(custom.Keys
            .Select(code => new PrintTemplateSummary(code, Name(code), "Opis wydruku", custom[code] != null, null, null)).ToArray());

        public Task<PrintTemplateResponse> PrintTemplate(string code) => Task.FromResult(Response(code));

        public Task<PrintTemplateResponse> SavePrintTemplate(string code, PrintTemplateWriteRequest value)
        {
            Saved = (code, value.Content, value.RowVersion);
            custom[code] = (value.Content!, 1);
            return Task.FromResult(Response(code));
        }

        public Task<PrintTemplateResponse> ResetPrintTemplate(string code, string rowVersion)
        {
            Reset = (code, rowVersion);
            custom[code] = null;
            return Task.FromResult(Response(code));
        }

        public Task<string> PreviewPrintTemplate(string code, string content)
        {
            Previewed = content;
            return Task.FromResult("<html>PODGLĄD</html>");
        }

        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
