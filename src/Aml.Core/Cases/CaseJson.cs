using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aml.Core.Cases;

public static class CaseJson
{
    // Bumped on every schema change; the PoC database is then rebuilt, since old formats are never read.
    public const int SchemaVersion = 13;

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
