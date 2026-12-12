using System.Globalization;
using System.Text.Json;

namespace Aml.Infra.Platform;

/// <summary>A platform answer read with the strict reading and walked for the first value it lacks (platform-contract.md#operations).</summary>
internal static class PlatformAnswer
{
    /// <summary>A defect is named by its path only: a parser's message may quote the text.</summary>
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
            // A value its type refuses to hold (a date with month 13): its constructor's message may quote the value.
            throw new InvalidDataException($"The platform's answer is not the {operation} JSON (a value out of its range).");
        }
    }

    /// <summary>The path of the first non-nullable value absent or null (which <see cref="Read{T}"/> would fill with a default),
    /// or a key given twice in different casings (of which the case-exact reading would take one silently).</summary>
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
        // Only what is read: a property set by its constructor or a setter, not one computed from them (a date's precision).
        return info.Properties.Where(p => p.AssociatedParameter is not null || p.Set is not null)
            .Select(property => Absent(element, property, nullability, path)).FirstOrDefault(at => at is not null);
    }

    private static string? AbsentInItems(JsonElement list, Type itemType, string path) =>
        list.EnumerateArray().Select((item, i) => Absent(item, itemType, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static string? Absent(JsonElement element, System.Text.Json.Serialization.Metadata.JsonPropertyInfo property,
        System.Reflection.NullabilityInfoContext nullability, string path)
    {
        if (element.TryGetProperty(property.Name, out var value) && value.ValueKind != JsonValueKind.Null)
            return Absent(value, property.PropertyType, $"{path}.{property.Name}");
        return property.AttributeProvider is System.Reflection.PropertyInfo p && nullability.Create(p).ReadState == System.Reflection.NullabilityState.NotNull
            ? $"{path}.{property.Name}" : null;
    }

    private static Type? ElementType(Type type) =>
        type.IsArray ? type.GetElementType()
        : type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    /// <summary>The path of the first null entry of a list or map, which the rules would meet later.</summary>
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
        // Only the properties the wire carries, by their wire names; a type read by a converter of its own (a date) has none.
        var info = PlatformJson.Wire.GetTypeInfo(value.GetType());
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        return info.Properties.Where(property => property.Get is not null)
            .Select(property => Invalid(property.Get!(value), $"{path}.{property.Name}")).FirstOrDefault(at => at is not null);
    }

    private static string? InvalidEntry(object? entry, string path) => entry is null ? path : Invalid(entry, path);

    // Through IDictionary's own enumerator: a generic dictionary's plain one gives key-value pairs, not entries.
    private static IEnumerable<System.Collections.DictionaryEntry> Entries(System.Collections.IDictionary map)
    {
        foreach (System.Collections.DictionaryEntry entry in map) yield return entry;
    }

    /// <summary>A newer version is not half-read.</summary>
    public static void RequireSchemaVersion(JsonElement root, int current)
    {
        // TryGetInt32 would throw on a string, not refuse it.
        var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
        if (version != current)
            throw new InvalidDataException(version > current
                ? $"The platform answered schemaVersion {version.ToString(CultureInfo.InvariantCulture)}; this client reads {current.ToString(CultureInfo.InvariantCulture)} and refuses a newer one."
                : "The platform's answer has no valid schemaVersion.");
    }
}
