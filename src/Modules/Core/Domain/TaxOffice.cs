namespace Vatowiec.Core.Domain;

// ADR-067: publiczny słownik urzędów skarbowych MF (TKodUS) w Vatowiec_System (ADR-048) — bez danych firm.
// Kod nieobecny w nowszej wersji słownika MF dostaje IsActive = false; nie usuwamy go.
public sealed class TaxOffice
{
    public string Code { get; init; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public string SourceVersion { get; set; } = "";
}
