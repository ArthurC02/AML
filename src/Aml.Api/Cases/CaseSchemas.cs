using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;

namespace Aml.Api.Cases;

public static class CaseSchemas
{
    // Served at GET /api/schemas/{name}.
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

    public static JsonNode Schema(Type type) => CaseJson.Options.GetJsonSchemaAsNode(type, new JsonSchemaExporterOptions
    {
        TransformSchemaNode = (ctx, node) =>
        {
            if (node is not JsonObject o) return node;
            var member = ctx.PropertyInfo?.AttributeProvider as MemberInfo;
            if (member?.GetCustomAttribute<DescriptionAttribute>() is { } d) o.Insert(0, "description", d.Description);
            if (member?.GetCustomAttribute<SensitivityAttribute>() is { } s) o["x-sensitivity"] = EnumCodes.Code(s.Level);
            if (ctx.PropertyInfo is null && ctx.Path.IsEmpty) o.Insert(0, "$id", $"aml:{type.Name}:v{StoredFormat.Version}");
            RequireOnlyNonNullable(o);
            return o;
        },
    });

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
