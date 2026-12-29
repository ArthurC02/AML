using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Hosting.Host;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(HostSetup))]
public sealed class ContractTests(ApiHost api) : IClassFixture<ApiHost>
{
    private static readonly string[] Tags = ["Cases", "Batches", "Profiles", "Sources", "Reference data"];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public async Task The_openapi_document_and_schemas_equal_their_snapshots_and_every_operation_is_described_in_one_business_area()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();

        var openApi = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!;
        var operations = openApi["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => (Route: $"{o.Key} {p.Key}", Op: o.Value!))).ToList();
        Assert.All(operations, AssertDescribed);
        Assert.Equal(operations.Count, operations.Select(o => (string?)o.Op["operationId"]).Distinct().Count());
        AssertBothShapesOfEachView(openApi, operations);
        AssertExamplesFitTheirSchemas(openApi, operations);

        openApi.AsObject().Remove("servers");
        var snapshots = new Dictionary<string, JsonNode> { ["openapi.json"] = openApi };
        var names = JsonNode.Parse(await client.GetStringAsync("/api/v1/schemas", ct))!["names"]!.AsArray().Select(n => (string)n!);
        foreach (var name in names)
            snapshots[$"schemas/{name}.json"] = JsonNode.Parse(await client.GetStringAsync($"/api/v1/schemas/{name}", ct))!;
        AssertPartOfTheCaseDetail(snapshots, ("case-analysis", "CaseAnalysis"), "result");
        AssertPartOfTheCaseDetail(snapshots, ("case-explanation", "CaseExplanation"), "explanation");

        await AssertSnapshotsAsync(Folder(), snapshots, ct);
    }

    private static void AssertPartOfTheCaseDetail(Dictionary<string, JsonNode> snapshots, (string Name, string Type) schema, string property)
    {
        Assert.True(snapshots.Remove($"schemas/{schema.Name}.json", out var own), $"{schema.Name} is not published");
        var detail = snapshots["schemas/case-detail.json"];
        var embedded = detail["properties"]!["effective"]!["properties"]![property]!;
        Assert.Equal(((string)detail["$id"]!).Replace("CaseDetail", schema.Type, StringComparison.Ordinal), (string?)own["$id"]);
        Assert.Equal("""["object","null"]""", own["type"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(Without(Resolved(detail, embedded), "description", "type"), Without(Resolved(own, own), "$id", "$schema", "definitions", "type")),
            $"{schema.Name} differs from case-detail's {property}");
    }

    private static JsonObject Without(JsonNode? node, params string[] keys)
    {
        var schema = node!.AsObject();
        foreach (var key in keys) schema.Remove(key);
        return schema;
    }

    private static JsonNode? Resolved(JsonNode root, JsonNode? node)
    {
        if (node is JsonArray items) return new JsonArray([.. items.Select(item => Resolved(root, item))]);
        if (node is not JsonObject o) return node?.DeepClone();
        var target = (string?)o["$ref"] is { } r ? (JsonObject)Resolved(root, r.Split('/').Skip(1).Aggregate(root, (at, key) => at[key]!))! : [];
        foreach (var (key, value) in o.Where(p => p.Key != "$ref")) target[key] = Resolved(root, value);
        return target;
    }

    private static void AssertDescribed((string Route, JsonNode Op) o)
    {
        Assert.False(string.IsNullOrEmpty((string?)o.Op["operationId"]), o.Route);
        Assert.False(string.IsNullOrEmpty((string?)o.Op["description"]), o.Route);
        var tags = o.Op["tags"]?.AsArray().Select(t => (string?)t).ToList() ?? [];
        Assert.True(tags.Count == 1 && Tags.Contains(tags[0]), $"{o.Route} has tags [{string.Join(", ", tags)}]");
    }

    private static void AssertBothShapesOfEachView(JsonNode openApi, List<(string Route, JsonNode Op)> operations)
    {
        foreach (var (operation, shapes) in new[] { ("getCase", new[] { "CaseDetail", "CaseSummary" }), ("getAlert", ["AlertExplanation", "AlertSummary"]), ("getProfile", ["ProfileView", "ProfileSummary"]) })
        {
            var oneOf = operations.Single(o => (string?)o.Op["operationId"] == operation).Op["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["oneOf"]!.AsArray();
            Assert.Equal(shapes.Select(s => $"#/components/schemas/{s}"), oneOf.Select(s => (string?)s!["$ref"]));
            Assert.All(shapes, name => Assert.NotNull(openApi["components"]!["schemas"]![name]));
        }
    }

    private static void AssertExamplesFitTheirSchemas(JsonNode openApi, List<(string Route, JsonNode Op)> operations)
    {
        var media = operations.SelectMany(o => o.Op["responses"]!.AsObject().Select(r => r.Value!["content"]?["application/json"])).OfType<JsonNode>().ToList();
        var examples = media.Where(m => m["example"] is not null).Select(m => (Schema: m["schema"]!, Value: m["example"]!))
            .Concat(media.SelectMany(m => (m["examples"]?.AsObject() ?? []).Select(e => (Schema: m["schema"]!, Value: e.Value!["value"]!)))).ToList();
        Assert.Equal(6, examples.Count);
        Assert.All(examples, e => Assert.Empty(Missing(openApi, e.Schema, e.Value, "$")));
    }

    [Fact]
    public async Task Every_operation_declares_the_problems_the_specification_lists()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        var openApi = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!;
        var operations = openApi["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => o.Value!)).ToList();
        var problems = operations.ToDictionary(o => (string)o["operationId"]!, o => o["responses"]!.AsObject().Where(r => r.Key[0] is '4' or '5').OrderBy(r => r.Key, StringComparer.Ordinal).ToList());

        var specification = await File.ReadAllLinesAsync(Path.Combine(Folder(), "../../../../../docs/feature/pipeline-api-and-batch.md"), ct);
        var listed = specification.SkipWhile(l => l != "### Declared problems").TakeWhile(l => l != "### Unknown fields")
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal)).Select(l => l.Trim('|', ' ').Replace("`", "", StringComparison.Ordinal)).Order(StringComparer.Ordinal);

        Assert.Equal(listed, problems.Select(p => $"{p.Key} | {string.Join(", ", p.Value.Select(r => r.Key))}").Order(StringComparer.Ordinal));
        Assert.DoesNotContain(problems.Values, p => p.Count == 0);
        Assert.All(problems.Values.SelectMany(p => p), r =>
        {
            var (type, media) = Assert.Single(r.Value!["content"]!.AsObject());
            Assert.Equal(("application/problem+json", "#/components/schemas/ProblemDetails"), (type, (string?)media!["schema"]!["$ref"]));
        });

        using var unknown = await client.GetAsync("/api/v1/codes/NO_SUCH_CODE", ct);
        var problem = JsonNode.Parse(await unknown.Content.ReadAsStringAsync(ct))!.AsObject();
        Assert.Equal(openApi["components"]!["schemas"]!["ProblemDetails"]!["properties"]!.AsObject().Select(p => p.Key).Order(StringComparer.Ordinal),
            problem.Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_request_schema_refuses_a_property_it_does_not_have()
    {
        using var client = api.CreateClient();
        var openApi = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken))!;
        var bodies = openApi["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject()).SelectMany(o => o.Value!["requestBody"]?["content"]?.AsObject().Select(c => c.Value!["schema"]!) ?? [])
            .Select(s => s["items"] ?? s).Select(s => (string?)s["$ref"] is { } r ? openApi["components"]!["schemas"]![r.Split('/')[^1]]! : s).ToList();

        Assert.Equal(6, bodies.Count);
        Assert.All(bodies, b => Assert.Equal("false", b["additionalProperties"]?.ToJsonString()));
    }

    internal static async Task AssertSnapshotsAsync(string folder, Dictionary<string, JsonNode> snapshots, CancellationToken ct)
    {
        var update = Environment.GetEnvironmentVariable("AML_UPDATE_SNAPSHOTS") == "1";
        Assert.False(update && Environment.GetEnvironmentVariable("CI") is not null, "AML_UPDATE_SNAPSHOTS is for local runs only.");
        var stale = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Except(snapshots.Keys).ToList()
            : [];
        if (update) stale.ForEach(f => File.Delete(Path.Combine(folder, f)));
        else Assert.True(stale.Count == 0, $"Snapshots with no published contract: {string.Join(", ", stale)}; run with AML_UPDATE_SNAPSHOTS=1.");
        foreach (var (file, node) in snapshots)
        {
            var path = Path.Combine(folder, file);
            var actual = node.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n";
            if (update)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, actual, ct);
            }
            Assert.True(File.Exists(path), $"{file} has no snapshot; run with AML_UPDATE_SNAPSHOTS=1.");
            Assert.Equal((await File.ReadAllTextAsync(path, ct)).ReplaceLineEndings("\n"), actual);
        }
    }

    private static List<string> Missing(JsonNode doc, JsonNode schema, JsonNode? value, string path)
    {
        if (schema["$ref"] is { } r) schema = doc["components"]!["schemas"]![((string)r!).Split('/')[^1]]!;
        if (schema["oneOf"] is JsonArray branches)
            return branches.Where(b => value is null || (string?)b!["type"] != "null")
                .Select(b => Missing(doc, b!, value, path)).FirstOrDefault(m => m.Count == 0) ?? [$"{path} fits no oneOf branch"];
        if (value is JsonArray items && schema["items"] is { } item)
            return [.. items.SelectMany((v, i) => Missing(doc, item, v, $"{path}[{i}]"))];
        if (value is not JsonObject o) return [];
        var missing = (schema["required"]?.AsArray() ?? []).Select(n => (string)n!).Where(n => !o.ContainsKey(n)).Select(n => $"{path}.{n}").ToList();
        foreach (var (name, v) in o)
            if (schema["properties"]?[name] is { } p) missing.AddRange(Missing(doc, p, v, $"{path}.{name}"));
        return missing;
    }

    private static string Folder([CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "Contracts");
}
