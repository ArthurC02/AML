using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Api.Cases;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseSchemas))]
public class SchemaTests
{
    public static TheoryData<string> Cases() => ["GC-01", "GC-02", "GC-03", "GC-11", "GC-12"];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Result_and_explanation_validate_against_their_schema_and_round_trip(string gc)
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var explanation = ExplanationBuilder.Build(input, analysis);

        foreach (var (value, type) in new (object, Type)[] { (analysis, typeof(CaseAnalysis)), (explanation, typeof(CaseExplanation)) })
        {
            var json = JsonSerializer.Serialize(value, type, AmlJson.Options);
            Assert.Empty(SchemaCheck.Errors(CaseSchemas.Schema(type), JsonNode.Parse(json), "$"));
            Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize(json, type, AmlJson.Options), type, AmlJson.Options));
        }
    }
}

internal static class SchemaCheck
{
    private sealed record Place(string Path, JsonNode? Root)
    {
        public Place Under(string step) => this with { Path = Path + step };
    }

    public static List<string> Errors(JsonNode? schema, JsonNode? value, string path) => Errors(schema, value, new Place(path, schema));

    private static List<string> Errors(JsonNode? schema, JsonNode? value, Place at)
    {
        if (schema is JsonObject { } r && (string?)r["$ref"] is { } pointer)
        {
            schema = pointer.TrimStart('#', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Aggregate(at.Root, (n, part) => n?[part]);
            if (schema is not JsonObject) return [$"{at.Path}: unresolved $ref {pointer}"];
        }
        if (schema is not JsonObject s) return [];
        if (s["type"] is { } t && WrongType(t, value) is { } wrong) return [$"{at.Path}: {wrong}"];
        var errors = new List<string>();
        if (s["enum"] is JsonArray values && !values.Any(v => JsonNode.DeepEquals(v, value))) errors.Add($"{at.Path}: {value} not in enum");
        if (value is JsonObject o) errors.AddRange(ErrorsInside(s, o, at));
        if (value is JsonArray items) errors.AddRange(items.SelectMany((item, i) => Errors(s["items"], item, at.Under($"[{i}]"))));
        return errors;
    }

    private static string? WrongType(JsonNode type, JsonNode? value)
    {
        var types = type is JsonArray a ? a.Select(x => (string)x!).ToList() : [(string)type!];
        return types.Contains(Kind(value)) || Kind(value) == "integer" && types.Contains("number") ? null : $"{Kind(value)} is not {string.Join("|", types)}";
    }

    private static List<string> ErrorsInside(JsonObject s, JsonObject o, Place at)
    {
        var errors = new List<string>();
        if (s["required"] is JsonArray required)
            errors.AddRange(required.Select(r => (string)r!).Where(r => !o.ContainsKey(r)).Select(r => $"{at.Path}.{r}: required"));
        var props = s["properties"] as JsonObject;
        foreach (var (name, child) in o)
        {
            var sub = props?[name] ?? s["additionalProperties"];
            if (sub is null && props is not null) errors.Add($"{at.Path}.{name}: not in schema");
            errors.AddRange(Errors(sub, child, at.Under($".{name}")));
        }
        return errors;
    }

    private static string Kind(JsonNode? v) => v?.GetValueKind() switch
    {
        null or JsonValueKind.Null => "null",
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => v.ToJsonString().Contains('.', StringComparison.Ordinal) ? "number" : "integer",
    };
}
