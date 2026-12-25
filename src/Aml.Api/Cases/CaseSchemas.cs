using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Api.Cases;

public static class CaseSchemas
{
    // Served at GET /api/v1/schemas/{name}.
    public static readonly IReadOnlyDictionary<string, Type> Schemas = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["case-analysis"] = typeof(CaseAnalysis),
        ["case-explanation"] = typeof(CaseExplanation),
        ["analysis-lineage"] = typeof(AnalysisLineage),
        ["analysis-quality"] = typeof(AnalysisQuality),
        ["revision"] = typeof(AnalysisRecord),
        ["revision-line"] = typeof(RevisionLine),
        ["case-detail"] = typeof(CaseDetail),
        ["case-summary"] = typeof(CaseSummary),
        ["hit-summary"] = typeof(HitSummary),
        ["case-page"] = typeof(CasePage),
    };

    public static JsonNode Schema(Type type) => AmlJson.Options.GetJsonSchemaAsNode(type, new JsonSchemaExporterOptions
    {
        TransformSchemaNode = (ctx, node) =>
        {
            if (AmlJson.WritesAsString(ctx.TypeInfo.Type)) node = StringSchema(ctx.PropertyInfo?.IsGetNullable ?? Nullable.GetUnderlyingType(ctx.TypeInfo.Type) is not null);
            if (node is not JsonObject o) return node;
            var member = ctx.PropertyInfo?.AttributeProvider as MemberInfo;
            if (member?.GetCustomAttribute<DescriptionAttribute>() is { } d) o.Insert(0, "description", d.Description);
            if (member?.GetCustomAttribute<SensitivityAttribute>() is { } s) o["x-sensitivity"] = EnumCodes.Code(s.Level);
            // Read without its constructor (AmlJson.CoreMembers), so the exporter sees no default of a PartialDate's optional parts.
            if (ctx.PropertyInfo is { DeclaringType: var t, PropertyType: var pt } && t == typeof(PartialDate) && pt == typeof(int?)) o["default"] = null;
            if (ctx.PropertyInfo is null && ctx.Path.IsEmpty) o.Insert(0, "$id", $"aml:{type.Name}:v{StoredFormat.Version}");
            IdProperties(o, ctx.TypeInfo);
            RequireOnlyNonNullable(o);
            return o;
        },
    });

    private static JsonObject StringSchema(bool nullable) => new() { ["type"] = TypeOf(nullable) };

    private static JsonNode TypeOf(bool nullable) => nullable ? new JsonArray("string", "null") : "string";

    // The exporter passes over what holds an id: a list's items are left out, and a property with a default value gets
    // neither type nor description. A list's items are non-null strings: they list page ids and Profile keys, whose converters refuse a null.
    private static void IdProperties(JsonObject schema, JsonTypeInfo type)
    {
        if (schema["properties"] is not JsonObject props) return;
        foreach (var p in type.Properties)
            IdProperty(props[p.Name] as JsonObject, p);
    }

    private static void IdProperty(JsonObject? node, JsonPropertyInfo p)
    {
        if (node is null) return;
        if (AmlJson.ListsAsStrings(p.PropertyType) && !node.ContainsKey("items")) node["items"] = StringSchema(false);
        if (!AmlJson.WritesAsString(p.PropertyType) || node.ContainsKey("type")) return;
        node.Insert(0, "type", TypeOf(p.IsGetNullable));
        if ((p.AttributeProvider as MemberInfo)?.GetCustomAttribute<DescriptionAttribute>() is { } d) node.Insert(0, "description", d.Description);
    }

    // Options leave nulls out when writing (WhenWritingNull), so a nullable field may be absent.
    private static void RequireOnlyNonNullable(JsonObject schema)
    {
        if (schema["required"] is not JsonArray required || schema["properties"] is not JsonObject props) return;
        var kept = required.Select(r => (string)r!).Where(r => !IsNullable(props[r])).ToList();
        if (kept.Count == 0) schema.Remove("required");
        else schema["required"] = new JsonArray([.. kept.Select(k => (JsonNode)k)]);
    }

    private static bool IsNullable(JsonNode? property) =>
        (property?["type"] as JsonArray ?? property?["enum"] as JsonArray)?.Any(x => x is null || x.ToString() == "null") == true;
}
