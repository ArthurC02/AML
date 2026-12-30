using System.Text.Json;

namespace Aml.Infra.SharedKernel;

internal static class JsonFields
{
    internal static JsonElement? Field(this JsonElement of, string name, JsonValueKind kind) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == kind ? value : null;

    internal static string? Text(this JsonElement of, string name) => of.Field(name, JsonValueKind.String)?.GetString();
}
