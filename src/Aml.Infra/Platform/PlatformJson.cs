using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Contracts.Json;

namespace Aml.Infra.Platform;

/// <summary>The JSON every platform client writes and reads (platform-contract.md#operations).</summary>
internal static class PlatformJson
{
    /// <summary>AmlJson's options made strict, so what the checks see is what is used: case-exact names, no duplicate, an enum
    /// exactly one of its names, no quoted numeral, no unknown property (a new field comes with a new schemaVersion).</summary>
    public static readonly JsonSerializerOptions Wire = CreateWire();

    /// <summary>Non-ASCII left as UTF-8 (escaping would double a CJK body); safe, as the body is never embedded in HTML or script.</summary>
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
