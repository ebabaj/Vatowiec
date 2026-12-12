namespace Vatowiec.Tests;

// Stabilizacja 3 (przegląd §7.2): próba na plikach właściciela spoza repozytorium (np. VATOWIEC_JPK_SAMPLE). Bez ustawionej
// zmiennej test jest widoczny jako pominięty z powodem — wcześniej kończył się bez żadnej asercji i liczył jako zaliczony.
// preservedVatSql: dodatkowo wymaga VATOWIEC_PRESERVED_VAT_SQL=1 (jak PreservedVatSqlFact).
public sealed class LocalSampleFactAttribute : FactAttribute
{
    public LocalSampleFactAttribute(string variable, bool preservedVatSql = false)
    {
        if (preservedVatSql && Environment.GetEnvironmentVariable("VATOWIEC_PRESERVED_VAT_SQL") != "1")
            Skip = "Osobne niedestrukcyjne testy po jawnej migracji reguł; VATOWIEC_PRESERVED_VAT_SQL=1.";
        else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
            Skip = $"Lokalna próba na plikach właściciela spoza repozytorium; ustaw {variable}.";
    }
}
