namespace Vatowiec.Desktop.Services;

// ADR-091 §9: w instalacji na jednym komputerze biblioteki leżą w lib\ (AppContext.BaseDirectory), a pliki widoczne dla
// użytkownika — część serwerowa (Server\), JpkViewer\ i licenses\ — obok pliku Vatowiec.Desktop.exe. W kompilacji
// deweloperskiej i w kliencie sieciowym oba katalogi są tym samym katalogiem.
public static class ProgramDirectory
{
    public static string Path { get; } = System.IO.Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } directory &&
        System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath)!.Equals("Vatowiec.Desktop", StringComparison.OrdinalIgnoreCase)
            ? directory
            : AppContext.BaseDirectory;
}
