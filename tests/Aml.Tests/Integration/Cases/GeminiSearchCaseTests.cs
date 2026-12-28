using System.Net;
using System.Text;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseSearchJob))]
public sealed class GeminiSearchCaseTests : SearchJobTestBase
{
    private const string GeminiAnswer = """
        {"candidates":[{"content":{"parts":[{"text":"不使用"}]},"finishReason":"STOP","groundingMetadata":{
          "searchEntryPoint":{"renderedContent":"<div>建議</div>"},
          "groundingChunks":[{"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/1","title":"news.example.test"}},
            {"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/2","title":"blog.example.org"}},
            {"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/3","title":"intranet"}}],
          "groundingSupports":[{"segment":{"startIndex":0,"endIndex":2,"text":"起訴"},"groundingChunkIndices":[0]}]}}]}
        """;

    private static (HttpStatusCode Status, string Type, byte[] Body) GeminiWeb(Uri u) => (u.Host, u.Segments[^1]) switch
    {
        ("gemini.example.test", _) => (HttpStatusCode.OK, "application/json", Encoding.UTF8.GetBytes(GeminiAnswer)),
        (_, "1") => (HttpStatusCode.Found, "location:" + Page, []),
        (_, "2") => (HttpStatusCode.Found, "location:https://blog.example.org/x", []),
        _ => (HttpStatusCode.Found, "location:http://10.0.0.7/x", []),
    };

    [Fact]
    public async Task A_search_run_through_gemini_stores_the_resolved_urls_filtered_by_the_allowlist()
    {
        var web = new WebStub(GeminiWeb);
        var searches = Job(new(new GeminiWebSearch(new HttpClient(web), new("test-key", "test-model", new Uri("https://gemini.example.test/"), TimeSpan.FromSeconds(10)), WebStub.Dns(), _clock)));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        var done = await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal((SearchRunStatus.Completed, 2, "gemini"), (done.Status, done.Revision, done.Provider));
        Assert.Equal([("ALLOWED", "PINNED"), ("NOT_ALLOWED", null), ("LINK_UNRESOLVED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null), ("LINK_UNRESOLVED", null)],
            done.Results!.Select(Outcome));
        Assert.Equal([Page, "https://blog.example.org/x", null, Page, "https://blog.example.org/x", null], done.Results!.Select(r => r.Url));
        Assert.Equal("URL_NOT_ALLOWED", done.Results![2].Rule);
        Assert.Equal(["<div>建議</div>", "<div>建議</div>"], done.Queries!.Select(q => q.SearchSuggestions));
        Assert.Equal((8, 2), (web.RequestedUrls.Count, web.RequestedUrls.Count(u => u.Host == "gemini.example.test")));
    }
}
