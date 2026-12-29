extern alias platform;

using System.Net;
using System.Text.Json.Nodes;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(PlatformRole), typeof(SearchClients))]
public sealed class PlatformRoleContractTests : PlatformRoleTestBase
{
    [Fact]
    public async Task Evidence_api_describes_the_contract_of_the_one_process_and_the_lookup()
    {
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock);
        await using var whole = new PlatformHost();
        using var client = evidence.CreateClient();
        using var wholeClient = whole.CreateClient();

        var described = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", Ct))!;
        var contract = JsonNode.Parse(await wholeClient.GetStringAsync("/openapi/v1.json", Ct))!;

        var (paths, schemas) = (described["paths"]!.AsObject(), described["components"]!["schemas"]!.AsObject());
        var lookup = new JsonObject { ["paths"] = new JsonObject { ["/v1/lookups"] = paths["/v1/lookups"]!.DeepClone() } };
        Assert.True(paths.Remove("/v1/lookups"));
        Assert.True(JsonNode.DeepEquals(contract["paths"], paths));
        foreach (var (name, schema) in contract["components"]!["schemas"]!.AsObject())
        {
            Assert.True(JsonNode.DeepEquals(schema, schemas[name]), name);
            schemas.Remove(name);
        }
        var request = schemas["LookupPersonsRequest"]!["properties"]!;
        Assert.Equal(("""["NATURAL_PERSON","LEGAL_PERSON"]""", """["JUDGMENT","WEB_PAGE"]"""), (request["subjectKind"]!["enum"]!.ToJsonString(), request["sources"]!["items"]!["enum"]!.ToJsonString()));
        lookup["schemas"] = schemas.DeepClone();
        await ContractTests.AssertSnapshotsAsync(LookupContract(), new() { ["openapi.json"] = lookup }, Ct);
    }

    private static string LookupContract([System.Runtime.CompilerServices.CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "LookupContract");

    [Fact]
    public async Task Every_operation_declares_the_problem_statuses_the_contract_documents()
    {
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock);
        using var client = evidence.CreateClient();
        var contract = Path.Combine(GoldenCaseFiles.Folder("GC-01"), "..", "..", "..", "docs", "feature", "platform-contract.md");
        var documented = File.ReadLines(contract).SkipWhile(l => l != "### Problem statuses").Skip(1).TakeWhile(l => !l.StartsWith('#'))
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal)).Select(l => l.Split('|')).Select(c => $"{c[1].Trim().Trim('`')}: {c[2].Trim()}");

        var described = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", Ct))!;

        var operations = described["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => o.Value!)).ToList();
        Assert.Equal(6, operations.Count);
        var problems = operations.Select(o => (Id: (string?)o["operationId"], Answers: o["responses"]!.AsObject().Where(r => r.Key[0] is '4' or '5').ToList())).ToList();
        Assert.Equal(documented.Order(StringComparer.Ordinal), problems.Select(o => $"{o.Id}: {string.Join(", ", o.Answers.Select(r => r.Key).Order(StringComparer.Ordinal))}").Order(StringComparer.Ordinal));
        Assert.All(problems.SelectMany(o => o.Answers), r => Assert.Equal(["application/problem+json"], r.Value!["content"]!.AsObject().Select(c => c.Key)));
    }

    [Theory]
    [InlineData("/v1/readings", "items texts text documentId textHash names publishedOn year month day digestOnly asOf")]
    [InlineData("/v1/documents", "urls waitSeconds includeText")]
    [InlineData("/v1/documents/lookup", "documentIds waitSeconds includeText")]
    [InlineData("/v1/searches", "query count waitSeconds includeText")]
    [InlineData("/v1/lookups", "nameForms subjectKind birthYear sources pageSize pageToken")]
    public async Task A_field_an_operation_does_not_take_is_refused_with_the_fields_it_takes(string path, string fields)
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler());
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync(path, CloudRoles.Json("{\"司徒標記\":1}"), Ct);

        var text = await answer.Content.ReadAsStringAsync(Ct);
        var problem = JsonNode.Parse(text)!;
        Assert.Equal((HttpStatusCode.BadRequest, "/api/v1/codes/INVALID_REQUEST", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]"""),
            (answer.StatusCode, (string?)problem["type"], problem["errors"]!.ToJsonString()));
        Assert.All(fields.Split(' '), f => Assert.Contains($"\"{f}\"", (string?)problem["fix"], StringComparison.Ordinal));
        Assert.DoesNotContain("司徒", problem.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), StringComparison.Ordinal);
    }
}
