using System.Text.Json;
using System.Text.Json.Serialization;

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
        };
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }
}
