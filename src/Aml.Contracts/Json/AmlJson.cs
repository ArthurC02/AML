using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Contracts.Json;

public static class AmlJson
{
    /// <summary>Each id type written as its text, also as a map key; every options instance that can meet one carries these.</summary>
    public static readonly IReadOnlyList<JsonConverter> Ids = [new PageIdText(), new ProfileKeyText(), new Text<CaseId>(t => new(t)), new Text<SearchId>(t => new(t)),
        new Text<TriggerEventId>(t => new(t)), new Text<JobId>(t => new(t)), new Text<BatchId>(t => new(t)), new Text<IdempotencyKey>(t => new(t)),
        new Text<ProfileId>(t => new(t))];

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
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequireValues, CoreMembers } },
        };
        foreach (var id in Ids) o.Converters.Add(id);
        o.MakeReadOnly();
        return o;
    }

    private static readonly (Type Type, string Member)[] InProcessOnly =
        [(typeof(Evidence), nameof(Evidence.OrganisationNames)), (typeof(SourceProfile), nameof(SourceProfile.DeathDateCandidates))];

    private static readonly (Type Type, string Member)[] DefaultLeftOut =
        [(typeof(Document), nameof(Document.IssuingCountryAmbiguous)), (typeof(Document), nameof(Document.TypeAsWritten))];

    /// <summary>The members of Core's records that are never written or read, and those left out at their default (false,
    /// null); every options instance that meets them carries it, the hosts' HTTP options included.</summary>
    public static void CoreMembers(JsonTypeInfo type)
    {
        foreach (var p in type.Properties.Where(p => Names(InProcessOnly, type, p)).ToList()) type.Properties.Remove(p);
        foreach (var p in type.Properties.Where(p => Names(DefaultLeftOut, type, p))) p.ShouldSerialize = (_, value) => value is not (null or false);
    }

    private static bool Names((Type Type, string Member)[] members, JsonTypeInfo type, JsonPropertyInfo p) =>
        members.Contains((type.Type, (p.AttributeProvider as MemberInfo)?.Name ?? ""));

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

    // An id that checks nothing reads and writes as the string it replaced: any text, and a null left to the serializer as a null string was.
    private sealed class Text<T>(Func<string, T> of) : JsonConverter<T> where T : class
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String ? of(reader.GetString()!) : throw new JsonException($"Not a {typeof(T).Name}.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());

        public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => of(reader.GetString()!);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WritePropertyName(value.ToString()!);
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
