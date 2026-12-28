using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.Search.Platform;

namespace Aml.Tests.Unit.Search;

[Unit(typeof(PlatformSearch))]
public class PlatformSearchTests
{
    private const string Query = "\"司徒標記\" (詐欺 OR 洗錢)";
    private const string Url = "https://news.example.test/a";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);

    private static PlatformSearch Client(PlatformStub platform, Action<int?, TimeSpan>? observe = null) =>
        new(new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0)), PlatformSearch.Contract, observe);

    private static string Answer(string results) =>
        $$"""{"schemaVersion":1,"results":{{results.Replace("{id}", DocumentId.Of(Url).ToString(), StringComparison.Ordinal)}},"allowedHosts":["news.example.test"],"searchSuggestions":"<div></div>"}""";

    private static readonly string Two = Answer("""[{"rank":1,"outcome":"ALLOWED","url":"https://news.example.test/a","title":"標題","documentId":"{id}"},{"rank":2,"outcome":"LINK_UNRESOLVED","unresolved":"HTTP_STATUS:404"}]""");

    private static Task<GroundingAnswer> Search(string answer, int count = 10) =>
        Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).SearchAsync(Query, count, TestContext.Current.CancellationToken);

    [Fact]
    public async Task SearchWeb_posts_only_the_query_and_the_count_and_reads_the_results()
    {
        var observed = new List<int?>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Two);

        var answer = await Client(platform, (status, _) => observed.Add(status)).SearchAsync(Query, 10, TestContext.Current.CancellationToken);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/searches"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal($$"""{"query":"{{Query.Replace("\"", "\\\"", StringComparison.Ordinal)}}","count":10}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal([new FoundResult(1, Url, "標題", null, SearchResultOutcome.Allowed, DocumentId.Of(Url)), new FoundResult(2, null, null, "HTTP_STATUS:404", SearchResultOutcome.LinkUnresolved)], answer.Results);
        Assert.Equal("news.example.test", Assert.Single(answer.AllowedHosts));
        Assert.Equal("<div></div>", answer.SearchSuggestions);
        Assert.Equal([(int?)200], observed);
    }

    [Fact]
    public async Task A_document_the_platform_could_not_submit_is_taken_as_said() =>
        Assert.Equal([new FoundResult(1, Url, null, null, SearchResultOutcome.NotSubmitted)], (await Search(Answer($$"""[{"rank":1,"outcome":"NOT_SUBMITTED","url":"{{Url}}"}]"""))).Results);

    [Theory]
    [InlineData("""{"schemaVersion":2,"results":[],"allowedHosts":[]}""", "schemaVersion 2")]
    [InlineData("""{"schemaVersion":1,"results":null,"allowedHosts":[]}""", "no valid value at $.results.")]
    [InlineData("""{"schemaVersion":1,"results":{},"allowedHosts":[]}""", "no valid value at $.results.")]
    [InlineData("""{"schemaVersion":1,"results":[]}""", "no valid value at $.")]
    [InlineData("""{"schemaVersion":1,"results":[],"allowedHosts":["News.Example.Test"]}""", "no valid value at $.allowedHosts")]
    public Task An_answer_that_is_not_the_contract_s_is_refused_whole(string answer, string message) => RefusedAsync(answer, message);

    private static async Task RefusedAsync(string answer, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<InvalidDataException>(() => Search(answer))).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("""[{"outcome":"URL_REFUSED"}]""", "no valid value at $.results[0].")]
    [InlineData("""[{"rank":1}]""", "no valid value at $.results[0].")]
    [InlineData("[null]", "no valid value at $.results[0]")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED","url":7}]""", "no valid value at $.results[0].url.")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED","snippet":"摘要"}]""", "no valid value at $.results[0].snippet.")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED","Url":"https://news.example.test/a"}]""", "no valid value at $.results[0].Url.")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED","title":"a","title":"b"}]""", "no valid value at $.results[0].title.")]
    [InlineData("""[{"rank":2,"outcome":"URL_REFUSED"}]""", "no valid value at $.results[0].rank")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED"},{"rank":1,"outcome":"URL_REFUSED"}]""", "no valid value at $.results[1].rank")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED","url":" "}]""", "no valid value at $.results[0].url")]
    [InlineData("""[{"rank":1,"outcome":"URL_REFUSED","title":""}]""", "no valid value at $.results[0].title")]
    [InlineData("""[{"rank":1,"outcome":"LINK_UNRESOLVED","url":"https://news.example.test/a","unresolved":"UNREACHABLE"}]""", "no valid value at $.results[0].unresolved")]
    [InlineData("""[{"rank":1,"outcome":"LINK_UNRESOLVED","unresolved":"ROBOTS_DISALLOWED"}]""", "no valid value at $.results[0].unresolved")]
    [InlineData("""[{"rank":1,"outcome":"LINK_UNRESOLVED","unresolved":"HTTP_STATUS:40"}]""", "no valid value at $.results[0].unresolved")]
    [InlineData("""[{"rank":1,"outcome":"LINK_UNRESOLVED","unresolved":"HTTP_STATUS:4x4"}]""", "no valid value at $.results[0].unresolved")]
    [InlineData("""[{"rank":1,"outcome":"ALLOWED","url":"https://other.example.org/a","documentId":"{id}"}]""", "no valid value at $.results[0].outcome")]
    [InlineData("""[{"rank":1,"outcome":"NOT_ALLOWED","url":"https://news.example.test/a"}]""", "no valid value at $.results[0].outcome")]
    [InlineData("""[{"rank":1,"outcome":"ALLOWED","url":"https://news.example.test/b","documentId":"{id}"}]""", "no valid value at $.results[0].documentId")]
    [InlineData("""[{"rank":1,"outcome":"ALLOWED","url":"https://news.example.test/a"}]""", "no valid value at $.results[0].documentId")]
    [InlineData("""[{"rank":1,"outcome":"NOT_SUBMITTED","url":"https://other.example.org/a"}]""", "no valid value at $.results[0].outcome")]
    [InlineData("""[{"rank":1,"outcome":"NOT_SUBMITTED","url":"https://news.example.test/a","documentId":"{id}"}]""", "no valid value at $.results[0].documentId")]
    public Task Results_that_are_not_the_contract_s_refuse_the_answer_whole(string results, string message) => RefusedAsync(Answer(results), message);

    [Theory]
    [InlineData("url", 2049, true)]
    [InlineData("url", 2050, false)]
    [InlineData("title", 300, true)]
    [InlineData("title", 301, false)]
    [InlineData("searchSuggestions", 2 * 1024 * 1024, true)]
    [InlineData("searchSuggestions", 2 * 1024 * 1024 + 1, false)]
    public async Task A_value_over_its_cap_is_refused(string field, int length, bool taken)
    {
        var value = field == "url" ? "https://news.example.test/" + new string('a', length - "https://news.example.test/".Length) : new string('字', length);
        var answer = field == "searchSuggestions"
            ? $$"""{"schemaVersion":1,"results":[],"allowedHosts":[],"searchSuggestions":"{{value}}"}"""
            : Answer($$"""[{"rank":1,"outcome":"URL_REFUSED","{{field}}":"{{value}}"}]""");

        if (taken) Assert.NotNull(await Search(answer));
        else await RefusedAsync(answer, "no valid value at $." + (field == "searchSuggestions" ? field : $"results[0].{field}"));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task More_results_than_asked_for_are_refused(int count, bool taken)
    {
        if (taken) Assert.Equal(2, (await Search(Two, count)).Results.Count);
        else Assert.Contains("no valid value at $.results", (await Assert.ThrowsAsync<InvalidDataException>(() => Search(Two, count))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_search_s_answer_is_read_back_as_it_was_judged_with_each_url_and_title_cut()
    {
        var url = "https://news.example.test/" + new string('a', 3000);
        var title = new string('題', 299) + "\U00020000";
        string[] hosts = ["news.example.test"];
        var judged = new GroundingAnswer(SearchFilter.Judge([new(1, url, new string('題', 400)), new(2, null, title, DocumentProblems.TooManyRedirects), new(3, Url, null)], hosts), hosts, "<div></div>");

        var read = await Search(System.Text.Json.JsonSerializer.Serialize(SearchWebResponse.Of(judged), AmlJson.Options));

        Assert.Equal([new FoundResult(1, url[..2049], new string('題', 300), null, SearchResultOutcome.UrlRefused), new FoundResult(2, null, new string('題', 299), "TOO_MANY_REDIRECTS", SearchResultOutcome.LinkUnresolved),
            new FoundResult(3, Url, null, null, SearchResultOutcome.Allowed, DocumentId.Of(Url))], read.Results);
        Assert.Equal(hosts, read.AllowedHosts);
        Assert.Equal("<div></div>", read.SearchSuggestions);
        Assert.Equal("over 2048 characters", PageUrl.Read(read.Results[0].Url).Broken);
    }
}
