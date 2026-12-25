using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Contracts.Json;

namespace Aml.Infra.Platform;

internal static class PlatformJson
{
    public static readonly JsonSerializerOptions Wire = CreateWire();

    public static readonly JsonSerializerOptions Outbound = CreateOutbound();

    private static JsonSerializerOptions CreateWire()
    {
        var o = new JsonSerializerOptions(AmlJson.Options)
        {
            PropertyNameCaseInsensitive = false,
            AllowDuplicateProperties = false,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        o.Converters.Clear();
        o.Converters.Add(new ExactEnums());
        foreach (var id in AmlJson.Ids) o.Converters.Add(id);
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    private static JsonSerializerOptions CreateOutbound()
    {
        var o = new JsonSerializerOptions(AmlJson.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }
}
