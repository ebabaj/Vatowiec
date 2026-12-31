using System.Windows.Input;

namespace Vatowiec.Desktop.ViewModels;

// ADR-110: krótki stan działu widoczny na liście bez otwierania go.
public enum SettingsTone { Neutral, Good, Attention }

/// <summary>Dział ustawień na liście po lewej. OpensScreen — dział ma własny ekran z tabelą na całą szerokość.</summary>
public sealed record SettingsSection(string Key, string Title, ICommand Command, bool IsSelected, string AutomationId,
    string State = "", SettingsTone Tone = SettingsTone.Neutral, bool OpensScreen = false, string? Hint = null);

public sealed record SettingsSectionGroup(string Title, SettingsSection[] Sections);

// ADR-110: klucze, hasła i tokeny wpisuje się w polach okna i nie trafiają one do modeli widoku. Pole czyści się przy każdym odczycie.
public interface ISecretFields
{
    string Take(string automationId);
    bool IsTyped(string? automationId = null);
    void Clear();
}

// Wartości formularza zapamiętane przy odczycie z serwera; różnica oznacza niezapisane zmiany.
public sealed class SettingsSnapshot(Func<string?[]> read)
{
    private string?[]? saved;
    public void Accept() => saved = read();
    public void Forget() => saved = null;
    public bool IsDirty => saved is { } values && !values.SequenceEqual(read(), StringComparer.Ordinal);
}

// ADR-110: wiersz z własnym „Zapisz” (rok, współczynnik). Nowy wiersz jest niezapisany od początku.
public abstract class SettingsRow : EditorRow
{
    private SettingsSnapshot? snapshot;
    protected abstract string?[] Values();
    public abstract bool IsNew { get; }
    public bool IsDirty => IsNew || snapshot?.IsDirty == true;
    protected void Saved() => (snapshot = new(Values)).Accept();
    // Ten sam wpis w tej samej wersji.
    internal abstract bool IsSameAs(SettingsRow other);

    // Zapis jednego wiersza odświeża całą listę — niezapisane zmiany w pozostałych wierszach zostają.
    internal static void Replace<T>(System.Collections.ObjectModel.ObservableCollection<T> rows, IEnumerable<T> fresh, T? saved, Action changed) where T : SettingsRow
    {
        T[] kept = saved is null ? [] : [.. rows.Where(x => x != saved && x.IsDirty)];
        rows.Clear();
        foreach (var row in kept.Where(x => x.IsNew).Concat(fresh.Select(x => kept.FirstOrDefault(k => !k.IsNew && k.IsSameAs(x)) ?? x)))
        {
            if (!kept.Contains(row)) row.PropertyChanged += (_, _) => changed();
            rows.Add(row);
        }
    }
}

public sealed partial class MainViewModel
{
    // Podaje okno; bez niego (testy modelu) klucz jest pusty.
    public ISecretFields? Secrets { get; set; }
    private string TakeSecret(string automationId) => Secrets?.Take(automationId) ?? "";
}
