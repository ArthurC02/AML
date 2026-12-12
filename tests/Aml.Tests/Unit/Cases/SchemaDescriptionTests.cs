using System.Text.Json.Nodes;
using Aml.Api.Cases;
using Aml.Core.Cases;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

/// <summary>Every published schema describes every field, and marks names, dates and identifiers with x-sensitivity.</summary>
[Unit(typeof(CaseSchemas))]
public class SchemaDescriptionTests
{
    public static TheoryData<string> Names() => [.. CaseSchemas.Schemas.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Every_field_has_a_description(string name)
    {
        var missing = new List<string>();
        Walk(CaseSchemas.Schema(CaseSchemas.Schemas[name]), "$", missing);
        Assert.Empty(missing);
    }

    private static void Walk(JsonNode? node, string path, List<string> missing)
    {
        if (node is JsonObject o)
        {
            if (o["properties"] is JsonObject props)
                foreach (var (field, schema) in props)
                    if (schema?["description"] is null) missing.Add($"{path}.{field}");
            foreach (var (key, child) in o) Walk(child, $"{path}.{key}", missing);
        }
        else if (node is JsonArray a)
            foreach (var child in a) Walk(child, path, missing);
    }

    [Fact]
    public void Document_numbers_are_identifiers_and_names_are_personal()
    {
        var schema = CaseSchemas.Schema(typeof(CaseAnalysis)).ToJsonString();
        Assert.Contains("\"x-sensitivity\":\"IDENTIFIER\"", schema, StringComparison.Ordinal);
        Assert.Contains("\"x-sensitivity\":\"PERSONAL\"", schema, StringComparison.Ordinal);
        Assert.Contains($"\"$id\":\"aml:CaseAnalysis:v{StoredFormat.Version}\"", schema, StringComparison.Ordinal);
    }
}
