using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Contracts.Json;

public static class AmlJson
{
    /// <summary>Each id type written as its text, also as a map key; every options instance that can meet one carries these.</summary>
    public static readonly IReadOnlyList<JsonConverter> Ids = [new PageIdText(), new ProfileKeyText(), new Text<CaseId>(t => new(t)), new Text<SearchId>(t => new(t)),
        new Text<TriggerEventId>(t => new(t)), new Text<JobId>(t => new(t)), new Text<BatchId>(t => new(t)), new Text<IdempotencyKey>(t => new(t)),
        new Text<ProfileId>(t => new(t)), new Text<LookupId>(t => new(t)),
        new Text<JudgmentId>(t => JudgmentId.TryParse(t, out var id) ? id! : throw new JsonException("Not a judgment id."))];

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

    /// <summary>The members of Core's records that are never written or read, those left out at their default (false, null),
    /// and how a PartialDate is read; every options instance that meets them carries it, the hosts' HTTP options included.</summary>
    public static void CoreMembers(JsonTypeInfo type)
    {
        foreach (var p in type.Properties.Where(p => Names(InProcessOnly, p)).ToList()) type.Properties.Remove(p);
        foreach (var p in type.Properties.Where(p => Names(DefaultLeftOut, p))) p.ShouldSerialize = (_, value) => value is not (null or false);
        if (type.Type == typeof(PartialDate)) DateReadWhole(type);
    }

    // Parts kept as read, the whole checked as the constructor checks it (a missing year throws there first); IsRequired serves the schemas only.
    private static void DateReadWhole(JsonTypeInfo type)
    {
        foreach (var p in type.Properties)
            p.Set = BackingField(p) is { } field ? Setter(field) : p.Set;
        type.Properties.Single(p => Member(p) == nameof(PartialDate.Year)).IsRequired = true;
        type.OnDeserialized = read => _ = read is PartialDate d ? new PartialDate(d.Year, d.Month, d.Day) : default;
    }

    private static FieldInfo? BackingField(JsonPropertyInfo p) =>
        typeof(PartialDate).GetField($"<{Member(p)}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);

    // Compiled once a member, as FieldInfo.SetValue made a stored Case's dates 1.6 times slower to read.
    private static Action<object, object?> Setter(FieldInfo field)
    {
        var method = new DynamicMethod(field.Name, null, [typeof(object), typeof(object)], typeof(AmlJson).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Unbox, typeof(PartialDate));
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Unbox_Any, field.FieldType);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Action<object, object?>>();
    }

    private static string Member(JsonPropertyInfo p) => (p.AttributeProvider as MemberInfo)?.Name ?? "";

    private static bool Names((Type Type, string Member)[] members, JsonPropertyInfo p) =>
        p.AttributeProvider is MemberInfo { DeclaringType: { } type } member && members.Contains((type, member.Name));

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
