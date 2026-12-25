using System.Net.Http.Json;
using System.Text.Json;
using Aml.Core.Cases.Codes;
using Aml.Core.SharedKernel;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CodeCatalog))]
public sealed class CodesApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    [Fact]
    public async Task Codes_and_schemas_are_published()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();

        var problems = await client.GetFromJsonAsync<JsonElement>("/api/v1/codes?kind=problem", ct);
        Assert.Contains(problems.GetProperty("codes").EnumerateArray(), c => c.GetProperty("code").GetString() == "INPUT_INCOMPLETE");
        // A value with detail attached is found by its key.
        var soft = await client.GetFromJsonAsync<JsonElement>("/api/v1/codes/" + Uri.EscapeDataString("SOFT_DIFFERENCE（Jaccard 0.40，DISSIMILAR）"), ct);
        Assert.Equal(("SOFT_DIFFERENCE", "EVIDENCE_DETAIL"), (soft.GetProperty("code").GetString(), soft.GetProperty("kind").GetString()));

        // A code of several kinds needs kind (pipeline-api-and-batch.md#rest-resources): without it a problem names the kinds.
        using var ambiguous = await client.GetAsync("/api/v1/codes/HIGH", ct);
        var problem = await ambiguous.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal((System.Net.HttpStatusCode.BadRequest, "/api/v1/codes/INVALID_REQUEST", "HIGH is a code of several kinds: EVIDENCE_STRENGTH, REVIEW_PRIORITY."),
            (ambiguous.StatusCode, problem.GetProperty("type").GetString(), problem.GetProperty("detail").GetString()));
        var priority = await client.GetFromJsonAsync<JsonElement>("/api/v1/codes/HIGH?kind=review_priority", ct);
        Assert.Equal(("REVIEW_PRIORITY", "高"), (priority.GetProperty("kind").GetString(), priority.GetProperty("name").GetString()));

        var schemas = await client.GetFromJsonAsync<JsonElement>("/api/v1/schemas", ct);
        Assert.Contains(schemas.GetProperty("names").EnumerateArray(), n => n.GetString() == "case-explanation");
        using var schema = await client.GetAsync("/api/v1/schemas/case-analysis", ct);
        Assert.Equal("application/schema+json", schema.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"aml:CaseAnalysis:v{StoredFormat.Version}", (await schema.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("$id").GetString());
    }
}
