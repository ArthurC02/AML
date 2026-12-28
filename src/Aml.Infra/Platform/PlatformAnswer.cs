using System.Globalization;
using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Infra.Platform;

internal static class PlatformAnswer
{
    public static T Read<T>(JsonDocument answer, PlatformOperation operation) where T : class
    {
        RequireSchemaVersion(answer.RootElement, operation.SchemaVersion);
        try
        {
            var read = answer.Deserialize<T>(PlatformJson.Wire)!;
            return NullItem(answer.RootElement, "$", operation.NullableItems) is { } at ? throw Refused(operation.Name, at) : read;
        }
        catch (JsonException e)
        {
            throw Refused(operation.Name, e.Path ?? "$");
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new PlatformUnavailableException($"The platform's {operation.Name} answer holds a value out of its range.");
        }
    }

    public static PlatformUnavailableException Refused(string operation, string at) => new($"The platform's {operation} answer holds no valid value at {at}.");

    public static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static string? NullItem(JsonElement value, string path, string? nullable) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Select(p => NullItem(p.Value, $"{path}.{p.Name}", nullable)).FirstOrDefault(at => at is not null),
        JsonValueKind.Array => value.EnumerateArray().Select((item, i) => item.ValueKind == JsonValueKind.Null && path != nullable
            ? $"{path}[{N(i)}]" : NullItem(item, $"{path}[{N(i)}]", nullable)).FirstOrDefault(at => at is not null),
        _ => null,
    };

    private static void RequireSchemaVersion(JsonElement root, int current)
    {
        var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
        if (version != current)
            throw new PlatformUnavailableException(version > current
                ? $"The platform answered schemaVersion {N(version)}; this client reads {N(current)} and refuses a newer one."
                : "The platform's answer has no valid schemaVersion.");
    }
}
