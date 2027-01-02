using System.Net;
using System.Text;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseSearchJob))]
public sealed class GeminiSearchCaseTests : SearchJobTestBase
{
    private static readonly string GeminiAnswer = GeminiStandIn.Answer(
        [(GeminiStandIn.Redirect + "1", "news.example.test"), (GeminiStandIn.Redirect + "2", "blog.example.org"), (GeminiStandIn.Redirect + "3", "intranet")]);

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
        var searches = Job(new(new GeminiWebSearch(new HttpClient(web), GeminiStandIn.Settings, WebStub.Dns(), _clock)));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        var done = await RunUntilSettledAsync(Worker(searches), run);

        Assert.Equal((SearchRunStatus.Completed, 2, "gemini"), (done.Status, done.Revision, done.Provider));
        Assert.Equal([("ALLOWED", "PINNED"), ("NOT_ALLOWED", null), ("LINK_UNRESOLVED", null), ("DUPLICATE_URL", null), ("NOT_ALLOWED", null), ("LINK_UNRESOLVED", null)],
            done.Results!.Select(Outcome));
        Assert.Equal([Page, "https://blog.example.org/x", null, Page, "https://blog.example.org/x", null], done.Results!.Select(r => r.Url));
        Assert.Equal("URL_NOT_ALLOWED", done.Results![2].Rule);
        Assert.Equal(["<div>suggestions</div>", "<div>suggestions</div>"], done.Queries!.Select(q => q.SearchSuggestions));
        Assert.Equal((8, 2), (web.RequestedUrls.Count, web.RequestedUrls.Count(u => u.Host == "gemini.example.test")));
    }
}
