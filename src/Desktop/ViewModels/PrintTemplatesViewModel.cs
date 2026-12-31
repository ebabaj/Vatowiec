using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-083: Ustawienia instalacji → Wydruki. Administrator instalacji zmienia szablon wydruku (HTML + Liquid) bez
// ponownej kompilacji programu: edycja w polu albo w zewnętrznym edytorze (zapis do pliku i wczytanie z pliku),
// podgląd na danych przykładowych, zapis (serwer sprawdza składnię i próbne wypełnienie) i przywrócenie domyślnego.
public sealed class PrintTemplatesViewModel(IVatowiecApiClient api) : INotifyPropertyChanged
{
    public const long MaxFileBytes = 1_000_000;
    public const string FolderName = "Szablony wydruków";

    // Wyłącznie dla testów: katalog zamiast „Dokumenty\VATowiec\Szablony wydruków”.
    public static AsyncLocal<string?> FolderForTests { get; } = new();

    private PrintTemplateSummary[] kinds = [];
    private PrintTemplateResponse? current;
    private string content = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public PrintTemplateSummary[] Kinds => kinds;
    public PrintTemplateResponse? Current => current;
    public PrintTemplateSummary? CurrentKind => current is null ? null : kinds.FirstOrDefault(x => x.Code == current.Code);
    public bool IsLoaded => current != null;
    public string Content
    {
        get => content;
        set
        {
            var next = value ?? "";
            if (next == content) return;
            content = next;
            Changed(); Changed(nameof(IsDirty)); Changed(nameof(StateText));
        }
    }
    // „Wydruk z programu VATowiec, data i godzina” na wszystkich wydrukach (ADR-111 §8) — zapis od razu, niezależnie od szablonu.
    public bool ShowsFooter { get; private set; } = true;
    public string Variables => current?.Variables ?? "";
    public string Description => current?.Description ?? "";
    // Porównanie bez różnicy końców linii (serwer zapisuje \n, pole tekstowe może oddać \r\n).
    public bool IsDirty => current != null && Normalize(content) != Normalize(current.Content);
    public bool CanReset => current is { IsCustomized: true, RowVersion: not null };
    public string StateText => current is not { } t ? ""
        : (t.IsCustomized ? $"Szablon zmieniony w tej instalacji{(t.UpdatedAtUtc is { } at ? " " + at.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "")}{(t.UpdatedBy is { } by ? " — " + by : "")}."
            : "Szablon domyślny programu.") + (IsDirty ? " Są niezapisane zmiany." : "");

    public static string Folder => FolderForTests.Value
        ?? Path.Combine(ReportFolders.DocumentsRoot, "VATowiec", FolderName);

    public async Task Load(string? code = null)
    {
        kinds = await api.PrintTemplates();
        ShowsFooter = (await api.PrintFooter()).Show;
        Changed(nameof(ShowsFooter));
        var chosen = code ?? current?.Code ?? kinds.FirstOrDefault()?.Code;
        Changed(nameof(Kinds));
        if (chosen != null) await Open(chosen);
    }

    public async Task Open(string code)
    {
        Apply(await api.PrintTemplate(code));
    }

    public async Task<string> SetFooter(bool show)
    {
        try { ShowsFooter = (await api.SavePrintFooter(new(show))).Show; }
        finally { Changed(nameof(ShowsFooter)); }
        return ShowsFooter ? "Na następnych wydrukach będzie napis „Wydruk z programu VATowiec” z datą i godziną."
            : "Na następnych wydrukach nie będzie napisu „Wydruk z programu VATowiec” z datą i godziną.";
    }

    public async Task<string> Save()
    {
        if (current is not { } t) return "";
        var saved = await api.SavePrintTemplate(t.Code, new(Normalize(content), t.RowVersion));
        Apply(saved);
        await RefreshKinds();
        return $"Zapisano szablon wydruku „{saved.Name}”. Następne wydruki w całej instalacji użyją tego szablonu.";
    }

    public async Task<string> Reset()
    {
        if (current is not { RowVersion: { } version } t) return "";
        var restored = await api.ResetPrintTemplate(t.Code, version);
        Apply(restored);
        await RefreshKinds();
        return $"Przywrócono domyślny szablon wydruku „{restored.Name}”. Poprzednia treść została w historii zmian.";
    }

    // Podgląd treści z pola (także niezapisanej) na danych przykładowych — plik PDF, taki jak późniejszy wydruk (ADR-111).
    public async Task<PrintedFile?> Preview()
    {
        if (current is not { } t) return null;
        var html = await api.PreviewPrintTemplate(t.Code, Normalize(content));
        return await PrintFiles.Save(Path.Combine(Path.GetTempPath(), "VATowiec", "Podgląd wydruków", $"Podgląd_{t.Code}"), html);
    }

    // Kopia treści z pola do pliku — do pracy w zewnętrznym edytorze; obok opis zmiennych.
    public async Task<string?> Export()
    {
        if (current is not { } t) return null;
        var directory = Directory.CreateDirectory(Folder).FullName;
        var path = Path.Combine(directory, t.Code + ".liquid");
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(directory, t.Code + ".zmienne.txt"), t.Variables, new UTF8Encoding(false));
        return path;
    }

    // Wczytanie pliku do pola (bez zapisu) — zapis tylko przyciskiem „Zapisz szablon”.
    public string Import(PickedFile file)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(file.Content); }
        catch (DecoderFallbackException) { return "Plik nie jest tekstem w kodowaniu UTF-8 — szablonu nie wczytano."; }
        Content = text.TrimStart('﻿');
        return $"Wczytano plik {file.Name} do pola szablonu. Sprawdź podgląd i zapisz szablon.";
    }

    private async Task RefreshKinds()
    {
        kinds = await api.PrintTemplates();
        Changed(nameof(Kinds)); Changed(nameof(CurrentKind));
    }

    private void Apply(PrintTemplateResponse value)
    {
        current = value;
        content = value.Content;
        foreach (var name in new[] { nameof(Current), nameof(CurrentKind), nameof(IsLoaded), nameof(Content), nameof(Variables), nameof(Description),
                     nameof(IsDirty), nameof(CanReset), nameof(StateText) })
            Changed(name);
    }

    private static string Normalize(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n');

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
