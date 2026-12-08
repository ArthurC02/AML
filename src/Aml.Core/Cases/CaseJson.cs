using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Aml.Core.Cases;

public static class CaseJson
{
    // Raised when an existing column or the stored JSON format changes; the PoC database is then rebuilt, since old formats
    // are never read. An added optional field read as null on records stored before it (evidenceScore), or a nullable
    // column from an add-only script, leaves it as it is (pipeline-api-and-batch.md#persistence).
    public const int SchemaVersion = 14;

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

    // An enum a record's constructor takes without a default (an identity decision, an evidence's status or direction) is
    // always written; one missing on reading fails the read instead of reading as the enum's first value (NO_MATCH, EXACT).
    private static void RequireEnums(JsonTypeInfo type)
    {
        foreach (var p in type.Properties)
            if (p.PropertyType.IsEnum && p.AssociatedParameter is { HasDefaultValue: false }) p.IsRequired = true;
    }
}
