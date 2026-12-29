using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace Vatowiec.Desktop;

// ADR-079 §16: zapis tekstu do schowka systemu — jedno miejsce dla tabel i okien. Prawda oznacza, że schowek ma nową wartość;
// fałsz — że jest niedostępny (zwykle trzyma go inny program) i może w nim zostać wartość skopiowana wcześniej.
internal static class ClipboardText
{
    public static async Task<bool> Write(TopLevel? window, string text)
    {
        if (window?.Clipboard is not { } clipboard) return false;
        try { if (text.Length == 0) await clipboard.ClearAsync(); else await clipboard.SetTextAsync(text); }
        catch (Exception error) when (IsUnavailable(error)) { return false; }
        // Wartość jest już w schowku; utrwalenie sprawia tylko, że zostaje w nim po zamknięciu programu.
        try { await clipboard.FlushAsync(); }
        catch (Exception error) when (IsUnavailable(error)) { }
        return true;
    }

    private static bool IsUnavailable(Exception error) => error is System.Runtime.InteropServices.ExternalException or InvalidOperationException
        or TimeoutException or UnauthorizedAccessException or NotSupportedException;
}
