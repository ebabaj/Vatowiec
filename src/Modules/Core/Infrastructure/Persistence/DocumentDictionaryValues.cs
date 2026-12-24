using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// Wartości wpisu słownika dokumentów tak, jak pokazuje je API słowników i zapisuje historia zmian (audit.DocumentChanges) — jedno miejsce dla API i importów.
public static class DocumentDictionaryValues
{
    public static Dictionary<string, string?> Of(DocumentDictionaryDefinition definition, object entity)
    {
        var type = entity.GetType();
        return definition.Columns.ToDictionary(c => c.Name, c => Format(type.GetProperty(c.Name)!.GetValue(entity)));
    }

    public static string? Format(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}
