using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;

namespace Aml.Infra.IdentityAdjudication.MatchWeights;

public static class FellegiSunterParameterJson
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new ExactCode<Strength>(), new ExactCode<EvidenceGroup>() },
    };

    extension(FellegiSunterParameters set)
    {
        public string ToJson() => JsonSerializer.Serialize(set, Json);

        public static FellegiSunterParameters FromJson(string json)
        {
            FellegiSunterParameters? read;
            try
            {
                read = JsonSerializer.Deserialize<FellegiSunterParameters>(json, Json);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"Not a Fellegi-Sunter parameter set: {ex.Message}", ex);
            }
            return (read ?? throw new InvalidOperationException("Not a Fellegi-Sunter parameter set: the file is empty.")).Validated();
        }
    }

    private sealed class ExactCode<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) throw new JsonException();
            var code = reader.GetString();
            return Enum.GetValues<T>().Where(v => EnumCodes.Code(v) == code).Select(v => (T?)v).FirstOrDefault() ?? throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(EnumCodes.Code(value));
    }
}
