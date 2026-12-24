namespace Vatowiec.SharedContracts;

// Nazwy i położenie plików deklaracji (ADR-072): wspólna reguła serwera i klienta. Nazwa pliku to sama nazwa, bez katalogu
// i znaków niedozwolonych w Windows, a rozszerzenie wynika z rodzaju pliku, nigdy z nazwy podanej z zewnątrz.
public static class DeclarationFileNames
{
    public const string Xml = ".xml", Pdf = ".pdf";
    public const int MaxLength = 260;
    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static string Extension(string kind) => kind == DeclarationFileKinds.UpoPdf ? Pdf : Xml;

    public static bool IsValid(string? name, string extension) => name is { Length: > 0 and <= MaxLength } && IsPart(name)
        && name.Length > extension.Length && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

    // Nazwa do zapisania na dysku: ostatni człon, bez znaków niedozwolonych, zawsze z podanym rozszerzeniem.
    public static string Safe(string? name, string extension, string fallback)
    {
        var last = (name ?? "").Split('/', '\\', ':')[^1];
        var text = new string([.. last.Where(x => !char.IsControl(x) && !Forbidden.Contains(x))]).Trim().TrimEnd('.', ' ');
        var dot = text.LastIndexOf('.');
        var stem = (dot >= 0 ? text[..dot] : text).Trim().TrimEnd('.', ' ');
        if (stem.Length == 0) stem = fallback;
        if (stem.Length > MaxLength - extension.Length) stem = stem[..(MaxLength - extension.Length)].TrimEnd('.', ' ');
        return stem + extension;
    }

    // Pełna ścieżka pliku XML: z literą dysku albo udział sieciowy (przekierowany katalog „Dokumenty”), bez „..”.
    public static bool IsXmlPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(Xml, StringComparison.OrdinalIgnoreCase)) return false;
        var rest = IsLocal(path) ? path[3..] : path.StartsWith(@"\\", StringComparison.Ordinal) ? path[2..] : null;
        return rest is not null && rest.Split('\\') is var parts && parts.All(IsPart);
    }

    public static bool IsLocal(string path) => path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';

    private static bool IsPart(string text) => text.Length > 0 && text[^1] is not ('.' or ' ') && !text.Any(x => char.IsControl(x) || Forbidden.Contains(x));
}
