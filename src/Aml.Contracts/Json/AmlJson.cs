using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Contracts.Json;

public static class AmlJson
{
    /// <summary>Each id type written as its text, also as a map key; every options instance that can meet one carries these.</summary>
    public static readonly IReadOnlyList<JsonConverter> Ids = [new PageIdText(), new ProfileKeyText()];

    public static readonly JsonSerializerOptions Options = Create();

    /// <summary>For schema generators, which see a type with its own converter as any value.</summary>
    public static bool WritesAsString(Type type) => Ids.Any(c => c.CanConvert(Nullable.GetUnderlyingType(type) ?? type));

    /// <summary>A list of such ids, whose items the generators leave out altogether.</summary>
    public static bool ListsAsStrings(Type type) =>
        type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)) is { } list
        && WritesAsString(list.GetGenericArguments()[0]);

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequireValues } },
        };
        foreach (var id in Ids) o.Converters.Add(id);
        o.MakeReadOnly();
        return o;
    }

    // A required enum or id missing fails the read instead of reading as its default (an enum's first value, NO_MATCH; no page or Profile).
    private static void RequireValues(JsonTypeInfo type)
    {
        foreach (var p in type.Properties.Where(RequiresValue))
            p.IsRequired = true;
    }

    private static bool RequiresValue(JsonPropertyInfo p) =>
        (p.PropertyType.IsEnum || p.PropertyType == typeof(PageId) || p.PropertyType == typeof(ProfileKey)) && p.AssociatedParameter is { HasDefaultValue: false };

    private sealed class PageIdText : JsonConverter<PageId>
    {
        public override PageId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            Parse(reader.TokenType == JsonTokenType.String ? reader.GetString() : null);

        public override void Write(Utf8JsonWriter writer, PageId value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());

        public override PageId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Parse(reader.GetString());

        public override void WriteAsPropertyName(Utf8JsonWriter writer, PageId value, JsonSerializerOptions options) => writer.WritePropertyName(value.ToString());

        private static PageId Parse(string? text) => PageId.TryParse(text, out var id) ? id : throw new JsonException("Not a page id.");
    }

    // Read as ProfileKey.Of reads any text: a stored key of today's shape reads back as the same text.
    private sealed class ProfileKeyText : JsonConverter<ProfileKey>
    {
        public override ProfileKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String ? ProfileKey.Of(reader.GetString()!) : throw new JsonException("Not a Profile key.");

        public override void Write(Utf8JsonWriter writer, ProfileKey value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());

        public override ProfileKey ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ProfileKey.Of(reader.GetString()!);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, ProfileKey value, JsonSerializerOptions options) => writer.WritePropertyName(value.ToString());
    }
}
