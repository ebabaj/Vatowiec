using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Vatowiec.SharedContracts.Diagnostics;

/// <summary>Jedna ramka stosu: nazwa metody oraz plik względem katalogu repozytorium i wiersz (tylko kod VATowca).</summary>
public sealed record StackFrameInfo(string Method, string? File = null, int? Line = null);

/// <summary>
/// ADR-090: typy wyjątków i stos wywołań wyłącznie z nazw zapisanych w kodzie. Treść wyjątku (może zawierać dane
/// z formularza) ani ścieżki komputera nigdy stąd nie wychodzą.
/// </summary>
public static partial class SafeStackTrace
{
    public const int MaxFrames = 30;
    private const int MaxTypes = 5;

    /// <summary>Od wyjątku zewnętrznego do przyczyny.</summary>
    public static string[] Types(Exception error) => [.. Chain(error).Take(MaxTypes).Select(x => TypeName(x.GetType()))];

    /// <summary>Ramki od miejsca powstania błędu; najpierw przyczyna, potem wyjątki, które ją opakowały.</summary>
    public static StackFrameInfo[] Frames(Exception error) =>
        [.. Chain(error).Reverse().SelectMany(x => new StackTrace(x, fNeedFileInfo: true).GetFrames()).Select(Describe)
            .OfType<StackFrameInfo>().Distinct().Take(MaxFrames)];

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (Exception? at = error; at is not null; at = at.InnerException) yield return at;
    }

    private static StackFrameInfo? Describe(StackFrame frame)
    {
        if (frame.GetMethod() is not { DeclaringType: { } type } method) return null;
        // Ramki samego mechanizmu async/await nie mówią nic o miejscu błędu.
        if (type.Namespace is "System.Runtime.CompilerServices" or "System.Runtime.ExceptionServices" or "System.Threading.Tasks") return null;
        if (MethodName(type, method.Name) is not { } name) return null;
        var own = type.Assembly.GetName().Name?.StartsWith("Vatowiec.", StringComparison.Ordinal) == true;
        return own && RepositoryFile(frame.GetFileName()) is { } file && frame.GetFileLineNumber() is > 0 and var line ? new(name, file, line) : new(name);
    }

    // Typy i metody kompilatora wracają do nazw z kodu: „<Zapisz>d__5.MoveNext”, „<>c.<Zapisz>b__3_0”, „<Zapisz>g__Krok|2_1”.
    private static string? MethodName(Type type, string source)
    {
        while (type is { DeclaringType: { } outer } && type.Name.StartsWith('<'))
        {
            if (source == "MoveNext" && StateMachine().Match(type.Name) is { Success: true } state) source = state.Groups[1].Value;
            type = outer;
        }
        var lambda = false;
        if (GeneratedName().Match(source) is { Success: true } generated)
        {
            lambda = generated.Groups[2].Value.StartsWith("b__", StringComparison.Ordinal);
            source = generated.Groups[1].Value + (LocalFunction().Match(generated.Groups[2].Value) is { Success: true } local ? "." + local.Groups[1].Value : "");
        }
        var name = $"{TypeName(type)}.{source}{(lambda ? " (lambda)" : "")}";
        return name.Length <= 240 && AllowedName().IsMatch(name) ? name : null;
    }

    private static string TypeName(Type type)
    {
        var name = type.Name.Split('`')[0];
        for (var outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType) name = outer.Name.Split('`')[0] + "." + name;
        return string.IsNullOrEmpty(type.Namespace) ? name : type.Namespace + "." + name;
    }

    // Pełna ścieżka zawiera katalogi komputera, na którym powstał program — zostaje część od „src/”.
    public static string? RepositoryFile(string? path)
    {
        if (path is null) return null;
        var normalized = path.Replace('\\', '/');
        var start = normalized.LastIndexOf("/src/", StringComparison.Ordinal);
        if (start < 0) return null;
        var relative = normalized[(start + 1)..];
        return relative.Length <= 200 && RepositoryPath().IsMatch(relative) ? relative : null;
    }

    [GeneratedRegex(@"^<(.+)>d[0-9_`]*\z")]
    private static partial Regex StateMachine();
    [GeneratedRegex(@"^<([A-Za-z_][A-Za-z0-9_.]*)>(.*)\z")]
    private static partial Regex GeneratedName();
    [GeneratedRegex(@"^g__([A-Za-z_][A-Za-z0-9_]*)\|")]
    private static partial Regex LocalFunction();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*(\.\.c?ctor)?( \(lambda\))?\z")]
    private static partial Regex AllowedName();
    [GeneratedRegex(@"^src(/[A-Za-z0-9_-][A-Za-z0-9_.-]*){1,12}\.cs\z")]
    private static partial Regex RepositoryPath();
}
