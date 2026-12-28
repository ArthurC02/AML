using System.Globalization;
using System.Text.Json;

namespace Aml.Infra.Platform;

internal static class PlatformAnswer
{
    public static T? Read<T>(JsonDocument answer, string operation)
    {
        try
        {
            return answer.Deserialize<T>(PlatformJson.Wire);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The platform's answer is not the {operation} JSON (at {e.Path ?? "$"}).");
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new InvalidDataException($"The platform's answer is not the {operation} JSON (a value out of its range).");
        }
    }

    public static string? Absent(JsonElement element, Type type, string path = "$")
    {
        if (element.ValueKind == JsonValueKind.Array)
            return type == typeof(string) || ElementType(type) is not { } itemType ? null : AbsentInItems(element, itemType, path);
        if (element.ValueKind != JsonValueKind.Object) return null;
        var info = PlatformJson.Wire.GetTypeInfo(Nullable.GetUnderlyingType(type) ?? type);
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        if (element.EnumerateObject().GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"{path}.{twice.Key}";
        var nullability = new System.Reflection.NullabilityInfoContext();
        return info.Properties.Where(p => p.AssociatedParameter is not null || p.Set is not null)
            .Select(property =>
            {
                var at = $"{path}.{property.Name}";
                if (Given(element, property.Name) is { } value) return Absent(value, property.PropertyType, at);
                return IsNeeded(property, nullability) ? at : null;
            }).FirstOrDefault(at => at is not null);
    }

    private static string? AbsentInItems(JsonElement list, Type itemType, string path) =>
        list.EnumerateArray().Select((item, i) => Absent(item, itemType, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static JsonElement? Given(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static bool IsNeeded(System.Text.Json.Serialization.Metadata.JsonPropertyInfo property, System.Reflection.NullabilityInfoContext nullability) =>
        property.AttributeProvider is System.Reflection.PropertyInfo p && nullability.Create(p).ReadState == System.Reflection.NullabilityState.NotNull;

    private static Type? ElementType(Type type) =>
        type.IsArray ? type.GetElementType()
        : type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    public static string? Invalid(object? value, string path = "$")
    {
        switch (value)
        {
            case null or string or Enum:
                return null;
            case System.Collections.IDictionary map:
                return Entries(map).Select(entry => InvalidEntry(entry.Value, $"{path}[{entry.Key}]")).FirstOrDefault(at => at is not null);
            case System.Collections.IEnumerable items:
                return items.Cast<object?>().Select((item, i) => InvalidEntry(item, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);
        }
        var info = PlatformJson.Wire.GetTypeInfo(value.GetType());
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        return info.Properties.Where(property => property.Get is not null)
            .Select(property => Invalid(property.Get!(value), $"{path}.{property.Name}")).FirstOrDefault(at => at is not null);
    }

    private static string? InvalidEntry(object? entry, string path) => entry is null ? path : Invalid(entry, path);

    private static IEnumerable<System.Collections.DictionaryEntry> Entries(System.Collections.IDictionary map)
    {
        foreach (System.Collections.DictionaryEntry entry in map) yield return entry;
    }

    public static void RequireSchemaVersion(JsonElement root, int current)
    {
        var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
        if (version != current)
            throw new InvalidDataException(version > current
                ? $"The platform answered schemaVersion {version.ToString(CultureInfo.InvariantCulture)}; this client reads {current.ToString(CultureInfo.InvariantCulture)} and refuses a newer one."
                : "The platform's answer has no valid schemaVersion.");
    }
}
