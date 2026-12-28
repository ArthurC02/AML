using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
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
            RespectNullableAnnotations = true,
            TypeInfoResolver = AmlJson.Options.TypeInfoResolver!.WithAddedModifier(RequireNotNullable),
        };
        o.Converters.Clear();
        o.Converters.Add(new ExactEnums());
        foreach (var id in AmlJson.Ids) o.Converters.Add(id);
        o.MakeReadOnly();
        return o;
    }

    private static void RequireNotNullable(JsonTypeInfo type)
    {
        foreach (var property in type.Properties.Where(p => !p.IsGetNullable && (p.Set is not null || p.AssociatedParameter is not null))) property.IsRequired = true;
    }

    private static JsonSerializerOptions CreateOutbound()
    {
        var o = new JsonSerializerOptions(AmlJson.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }
}
