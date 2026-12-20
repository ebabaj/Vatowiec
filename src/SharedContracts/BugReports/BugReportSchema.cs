using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vatowiec.SharedContracts.BugReports;

/// <summary>Niezgodność ze schematem: ścieżka pola (np. <c>diagnostics.error.code</c>) i rodzaj, bez wartości.</summary>
public sealed record BugReportViolation(string Path, string Kind);

/// <summary>
/// Sprawdza zgłoszenie według <c>report.schema.json</c>. Obsługuje tylko słowa kluczowe użyte w kontrakcie; nieznane
/// słowo jest błędem programu, a nie pominiętym warunkiem. Długości liczone w znakach Unicode (jak mb_strlen w PHP).
/// </summary>
public static class BugReportSchema
{
    private static readonly JsonObject Root = JsonNode.Parse(BugReportContract.Resource("report.schema.json"))!.AsObject();
    private static readonly string[] Known = ["$schema", "$id", "$defs", "$ref", "title", "type", "const", "enum", "pattern", "minLength", "maxLength",
        "minimum", "maximum", "maxItems", "items", "properties", "required", "additionalProperties", "x-freeText"];

    internal static JsonObject DiagnosticsSchema => Root["properties"]!["diagnostics"]!.AsObject();
    public static int MaxLength(string field) => Root["properties"]![field]!["maxLength"]!.GetValue<int>();
    public static int MinLength(string field) => Root["properties"]![field]!["minLength"]!.GetValue<int>();
    public static string[] FreeTextFields { get; } = [.. Root["properties"]!.AsObject().Where(x => x.Value!["x-freeText"] is not null).Select(x => x.Key)];

    public static BugReportViolation[] Validate(JsonNode? report)
    {
        var found = new List<BugReportViolation>();
        Check(report, Root, "", found);
        return [.. found];
    }

    /// <summary>Usuwa z informacji diagnostycznych wartości spoza zamkniętej listy pól i wzorów (ADR-090 §7.1).</summary>
    public static JsonObject KeepAllowed(JsonObject diagnostics)
    {
        var result = diagnostics.DeepClone().AsObject();
        Prune(result, DiagnosticsSchema);
        return result;
    }

    // Najpierw dzieci, potem sam element: jedna zła wartość nie usuwa całej grupy.
    private static bool Prune(JsonNode? node, JsonObject schema)
    {
        schema = Resolve(schema);
        if (node is JsonObject item && schema["properties"] is JsonObject properties)
        {
            foreach (var name in item.Select(x => x.Key).ToArray())
                if (properties[name] is not JsonObject child || !Prune(item[name], child)) item.Remove(name);
        }
        else if (node is JsonArray list && schema["items"] is JsonObject element)
        {
            for (var i = list.Count - 1; i >= 0; i--) if (!Prune(list[i], element)) list.RemoveAt(i);
            while (list.Count > schema["maxItems"]!.GetValue<int>()) list.RemoveAt(list.Count - 1);
        }
        if (node is JsonObject { Count: 0 } or JsonArray { Count: 0 }) return false;
        var found = new List<BugReportViolation>();
        Check(node, schema, "", found);
        return found.Count == 0;
    }

    internal static JsonObject Resolve(JsonObject schema) =>
        schema["$ref"]?.GetValue<string>() is { } reference ? Root["$defs"]![reference["#/$defs/".Length..]]!.AsObject() : schema;

    private static void Check(JsonNode? node, JsonObject schema, string path, List<BugReportViolation> found)
    {
        schema = Resolve(schema);
        foreach (var (word, _) in schema)
            if (!Known.Contains(word)) throw new InvalidOperationException("Nieobsługiwane słowo schematu zgłoszeń: " + word);
        switch (schema["type"]!.GetValue<string>())
        {
            case "object": CheckObject(node, schema, path, found); return;
            case "array":
                if (node is not JsonArray list) { found.Add(new(path, "type")); return; }
                if (list.Count > schema["maxItems"]!.GetValue<int>()) { found.Add(new(path, "maxItems")); return; }
                for (var i = 0; i < list.Count; i++) Check(list[i], schema["items"]!.AsObject(), string.Create(CultureInfo.InvariantCulture, $"{path}[{i}]"), found);
                return;
            case "integer":
                if (node is null || node.GetValueKind() != JsonValueKind.Number ||
                    !long.TryParse(node.ToJsonString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) { found.Add(new(path, "type")); return; }
                if (number < schema["minimum"]!.GetValue<int>()) found.Add(new(path, "minimum"));
                if (number > schema["maximum"]!.GetValue<int>()) found.Add(new(path, "maximum"));
                return;
            case "string":
                if (node is null || node.GetValueKind() != JsonValueKind.String) { found.Add(new(path, "type")); return; }
                CheckText(node.GetValue<string>(), schema, path, found);
                return;
            case var other: throw new InvalidOperationException("Nieobsługiwany typ schematu zgłoszeń: " + other);
        }
    }

    private static void CheckObject(JsonNode? node, JsonObject schema, string path, List<BugReportViolation> found)
    {
        if (node is not JsonObject item) { found.Add(new(path, "type")); return; }
        var properties = schema["properties"]!.AsObject();
        foreach (var required in schema["required"]?.AsArray() ?? [])
            if (!item.ContainsKey(required!.GetValue<string>())) found.Add(new(Join(path, required.GetValue<string>()), "required"));
        foreach (var (name, value) in item)
        {
            // Nazwa nieznanego pola też może zawierać dane — podajemy tylko miejsce.
            if (properties[name] is not JsonObject child) found.Add(new(path, "additionalProperties"));
            else Check(value, child, Join(path, name), found);
        }
    }

    private static void CheckText(string text, JsonObject schema, string path, List<BugReportViolation> found)
    {
        var length = Length(text);
        if (schema["minLength"] is { } least && length < least.GetValue<int>()) found.Add(new(path, "minLength"));
        if (schema["maxLength"] is { } most && length > most.GetValue<int>()) { found.Add(new(path, "maxLength")); return; }
        if (schema["const"] is { } constant && constant.GetValue<string>() != text) found.Add(new(path, "const"));
        if (schema["enum"] is JsonArray allowed && !allowed.Any(x => x!.GetValue<string>() == text)) found.Add(new(path, "enum"));
        // „$” pasuje też przed końcowym znakiem nowego wiersza — pola ze wzorem nie mogą go zawierać.
        if (schema["pattern"] is { } pattern && (text.Contains('\n') || !Regex.IsMatch(text, pattern.GetValue<string>(), RegexOptions.CultureInvariant)))
            found.Add(new(path, "pattern"));
    }

    public static int Length(string text) => text.EnumerateRunes().Count();
    private static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;
}
