using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.Services;

/// <summary>
/// Katalogi raportów firmy na komputerze użytkownika: „Dokumenty\[Firma]\Raporty\…”
/// (decyzja właściciela 2026-12-11). Pliki raportów zapisuje program na komputerze użytkownika.
/// </summary>
public static class ReportFolders
{
    // Wyłącznie dla testów: obowiązuje tylko w przebiegu (async) testu.
    public static AsyncLocal<string?> DocumentsRootForTests { get; } = new();

    public const string ReportsFolderName = "Raporty";
    public const string JpkFolderName = "JPK";
    public const string EuSummaryFolderName = "VAT-UE";
    public const string TaxReturnsFolderName = "PIT";
    public const string KsefFolderName = "KSeF";
    public const string DeadlinesFolderName = "Terminy";
    public const string JpkPreviewsFolderName = "Podglądy";

    public static string DocumentsRoot => DocumentsRootForTests.Value
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>Nazwa katalogu firmy: nazwa z listy firm bez znaków niedozwolonych w nazwie katalogu.</summary>
    public static string CompanyFolderName(string companyName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = (companyName ?? "").Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var name = new string(chars).Trim().TrimEnd('.', ' ');
        return name.Length == 0 ? "Firma" : name;
    }

    public static string Reports(string companyName) => Path.Combine(DocumentsRoot, CompanyFolderName(companyName), ReportsFolderName);

    public static string Jpk(string companyName) => Path.Combine(Reports(companyName), JpkFolderName);

    /// <summary>Pliki VAT-UE i VAT-UEK (ADR-096).</summary>
    public static string EuSummary(string companyName) => Path.Combine(Reports(companyName), EuSummaryFolderName);

    /// <summary>Zeznania roczne PIT-28, PIT-36 i PIT-36L (ADR-103).</summary>
    public static string TaxReturns(string companyName) => Path.Combine(Reports(companyName), TaxReturnsFolderName);

    /// <summary>UPO faktur wysłanych do KSeF (ADR-099 §4).</summary>
    public static string Ksef(string companyName) => Path.Combine(Reports(companyName), KsefFolderName);

    /// <summary>Pliki ICS z terminami podatkowymi (ADR-100).</summary>
    public static string Deadlines(string companyName) => Path.Combine(Reports(companyName), DeadlinesFolderName);

    /// <summary>Katalog plików deklaracji o podanym formularzu: VAT-UE i VAT-UEK osobno, zeznania osobno, pozostałe w JPK.</summary>
    public static string For(string companyName, string? formCode) => EuSummaryForms.IsKnown(formCode) ? EuSummary(companyName)
        : TaxReturnForms.IsKnown(formCode) ? TaxReturns(companyName) : Jpk(companyName);

    /// <summary>Podglądy HTML deklaracji i UPO — katalog, w którym program sam nadpisuje i usuwa pliki.</summary>
    public static string JpkPreviews(string companyName) => Path.Combine(Jpk(companyName), JpkPreviewsFolderName);

    /// <summary>Tworzy (gdy trzeba) i zwraca katalog raportów firmy.</summary>
    public static string EnsureReports(string companyName) => Directory.CreateDirectory(Reports(companyName)).FullName;

    /// <summary>Tworzy (gdy trzeba) i zwraca katalog plików JPK firmy.</summary>
    public static string EnsureJpk(string companyName) => EnsureFor(companyName, null);

    public static string EnsureFor(string companyName, string? formCode) => Directory.CreateDirectory(For(companyName, formCode)).FullName;
}
