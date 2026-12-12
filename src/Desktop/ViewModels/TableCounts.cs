using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-079 §9–§10 (uwaga właściciela 2026-12-12): liczba wierszy tabeli ekranu — na pasku stanu okna, nie pod tabelą.
// Ekran z tabelą podaje tekst i podpowiedź; okno pokazuje je dla aktywnego ekranu (MainViewModel.StatusCountText).
public interface ICountedTable
{
    string CountText { get; }
    string CountHint { get; }
}

public static class TableCounts
{
    // „Dokumenty: 12”, przy filtrach zawężających listę „Dokumenty: 3 z 12”. Bez liczby z serwera (lista porcjami,
    // starszy serwer) — liczba wczytanych wierszy, z „+”, gdy kolejne wczytują się przy przewijaniu.
    public static string Text(string noun, TableCountResponse? count, int loaded, bool hasMore) => count is { } c
        ? c.Matching == c.Total ? $"{noun}: {c.Total}" : $"{noun}: {c.Matching} z {c.Total}"
        : hasMore ? $"{noun}: {loaded}+" : $"{noun}: {loaded}";

    // scope — co liczy „wszystkie” (np. „w okresie 11.2026”), criteria — co zawęża listę (np. „szukanie, autofiltr”).
    public static string Hint(string what, string scope, string criteria, TableCountResponse? count, bool hasMore) =>
        count is { } c && c.Matching != c.Total
            ? $"{c.Matching} spełnia kryteria ({criteria}) z {c.Total} {scope}".TrimEnd()
            : $"{what} {scope}".TrimEnd() + (hasMore && count is null ? " — kolejne wczytują się przy przewijaniu" : "");

    // Tabela w pamięci: pasujące do autofiltru i wszystkie wczytane.
    public static TableCountResponse Local(int matching, int total) => new(matching, total);

    // Starsze API bez liczenia — pasek pokazuje liczbę wczytanych wierszy.
    public static async Task<TableCountResponse?> Read(Func<Task<TableCountResponse>> count)
    {
        try { return await count(); }
        catch (NotSupportedException) { return null; }
        catch (ApiException failure) when (failure.StatusCode is 404 or 405) { return null; }
    }
}

// Gotowy tekst liczby wierszy (ekran bez własnego modelu, np. kartoteka kontrahentów).
public sealed record CountView(string CountText, string CountHint) : ICountedTable;
