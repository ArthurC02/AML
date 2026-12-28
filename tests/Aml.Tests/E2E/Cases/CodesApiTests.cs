using System.Net;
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

        Assert.Contains((await client.GetNodeAsync("/api/v1/codes?kind=problem"))["codes"]!.AsArray(), c => c.At("code") == "INPUT_INCOMPLETE");
        var soft = await client.GetNodeAsync("/api/v1/codes/" + Uri.EscapeDataString("SOFT_DIFFERENCE（Jaccard 0.40，DISSIMILAR）"));
        Assert.Equal(("SOFT_DIFFERENCE", "EVIDENCE_DETAIL"), (soft.At("code"), soft.At("kind")));
        var ambiguous = await client.GetAsync("/api/v1/codes/HIGH", ct).JsonAsync(HttpStatusCode.BadRequest);
        Assert.Equal(("/api/v1/codes/INVALID_REQUEST", "HIGH is a code of several kinds: EVIDENCE_STRENGTH, REVIEW_PRIORITY."), (ambiguous.At("type"), ambiguous.At("detail")));
        var priority = await client.GetNodeAsync("/api/v1/codes/HIGH?kind=review_priority");
        Assert.Equal(("REVIEW_PRIORITY", "高"), (priority.At("kind"), priority.At("name")));

        Assert.Contains("case-explanation", (await client.GetNodeAsync("/api/v1/schemas")).Texts("names"));
        using var schema = await client.GetAsync("/api/v1/schemas/case-analysis", ct);
        Assert.Equal("application/schema+json", schema.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"aml:CaseAnalysis:v{StoredFormat.Version}", (await Task.FromResult(schema).JsonAsync()).At("$id"));
    }
}
