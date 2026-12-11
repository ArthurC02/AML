using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Aml.Contracts.Json;

public static class CaseJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequireEnums } },
        };
        o.MakeReadOnly();
        return o;
    }

    // A required enum missing on reading fails the read instead of reading as the enum's first value (NO_MATCH).
    private static void RequireEnums(JsonTypeInfo type)
    {
        foreach (var p in type.Properties)
            if (p.PropertyType.IsEnum && p.AssociatedParameter is { HasDefaultValue: false }) p.IsRequired = true;
    }
}
