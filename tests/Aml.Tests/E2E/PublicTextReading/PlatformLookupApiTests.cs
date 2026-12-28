using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Lookups;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(PersonLookup))]
public sealed class PlatformLookupApiTests
{
    private const string Year = "1987";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task The_persons_are_answered_with_their_document_and_nothing_of_the_request_is_sent_logged_or_traced()
    {
        using var log = new EveryLog();
        using var spans = new StoppedActivities(source: null);
        var near = DocumentLookups.Of("被告張文華（39歲）遭起訴。證人林雅婷到庭。", DocumentLookups.Day, url: "https://news.example.test/1");
        var far = DocumentLookups.Of("被告張文華（76歲）遭起訴。", DocumentLookups.Day, url: "https://news.example.test/2");
        await using var host = await LookupHost.StartAsync([near, far], log: log);
        using var client = host.Client();
        var trace = ActivityTraceId.CreateRandom();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");

        await AssertAnsweredAsync(client);
        var problem = await MalformedAsync(client);

        string[] request = ["张文华", "張文華", "Chang Wen-hua", "CHANGWENHUA", "ZHANGWENHUA", Year, "\\u5F20", "\\u5f20", "☃"];
        Assert.DoesNotContain(request, r => problem.Contains(r, StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
        Assert.Contains(log.Entries, e => e.Contains("Request lookupPersons: status 200", StringComparison.Ordinal));
        Assert.Equal(4, host.Sent.Count);
        Assert.DoesNotContain(host.Sent, s => request.Any(r => s.Contains(r, StringComparison.Ordinal)));
        var own = await Wait.UntilAsync(() => Task.FromResult(spans.Seen.Where(a => a.TraceId == trace).ToList()), s => s.Count > 0, "the request's span", Ct);
        Assert.DoesNotContain(own, a => request.Any(r => $"{a.DisplayName} {string.Join(' ', a.TagObjects)} {string.Join(' ', a.Baggage)}".Contains(r, StringComparison.Ordinal)));
    }

    private static async Task AssertAnsweredAsync(HttpClient client)
    {
        using var answer = await client.PostAsync("/v1/lookups", Json($$"""{"nameForms":["张文华","Chang Wen-hua"],"subjectKind":"NATURAL_PERSON","birthYear":{{Year}}}"""), Ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal((1, true, "[]", 1), ((int)body["schemaVersion"]!, (bool)body["complete"]!, body["incomplete"]!.ToJsonString(), (int)body["leftOut"]!));
        var found = Assert.Single(body["persons"]!.AsArray())!;
        Assert.Equal(["documentId", "url", "status", "requestedAt", "title", "fetchedAt", "contentHash", "publishedOn", "publishedOnSource", "source", "documentKey"], found["document"]!.AsObject().Select(p => p.Key));
        Assert.Equal(("https://news.example.test/1", "張文華", 39, "INDICTED"),
            ((string)found["document"]!["url"]!, (string)found["person"]!["name"]!, (int)found["person"]!["statedAge"]!, (string)found["person"]!["stage"]!));
    }

    private static async Task<string> MalformedAsync(HttpClient client)
    {
        using var malformed = await client.PostAsync("/v1/lookups", Json("""{"nameForms":["张文华\☃"],"birthYear":1987}"""), Ct);
        var problem = await malformed.Content.ReadAsStringAsync(Ct);
        Assert.Equal((HttpStatusCode.BadRequest, "MALFORMED"), (malformed.StatusCode, (string?)JsonNode.Parse(problem)!["errors"]![0]!["problem"]));
        return problem;
    }

    [Fact]
    public async Task An_answer_that_may_miss_somebody_is_not_complete_and_names_the_causes()
    {
        await using var host = await LookupHost.StartAsync([], notRead: 2);
        host.Tables.Hold(DocumentLookups.Of("被告張文華遭起訴。", DocumentLookups.Day));
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json("""{"nameForms":["張文華"],"subjectKind":"NATURAL_PERSON"}"""), Ct);

        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!.AsObject();
        Assert.True(body["coverage"]!.AsObject().Remove("indexReadAt"));
        Assert.Equal("""{"schemaVersion":1,"complete":false,"incomplete":["DOCUMENT_NOT_READ","JUDGMENTS_NOT_READ"],"""
            + "\"coverage\":" + """{"judgments":{"from":"2026-01-01","through":"2026-12-03","notRead":2,"kinds":["M"],"courts":[]}},"persons":[],"leftOut":0}""", body.ToJsonString());
    }

    [Fact]
    public async Task The_next_answer_goes_on_from_the_token_and_the_last_has_none()
    {
        DocumentRecord[] documents = [DocumentLookups.Of("被告張文華遭起訴。", DocumentLookups.Day), DocumentLookups.Judgment("被告張文華遭起訴。")];
        await using var host = await LookupHost.StartAsync(documents);
        using var client = host.Client();

        var first = await PageAsync(client, "");
        var token = (string)first["nextPageToken"]!;
        var last = await PageAsync(client, $",\"pageToken\":\"{token}\"");
        var judgments = await PageAsync(client, ",\"sources\":[\"JUDGMENT\"]");

        var ordered = documents.OrderBy(p => p.DocumentId.ToString(), StringComparer.Ordinal).ToList();
        Assert.Equal(("[\"MORE_PAGES\"]", $"{ordered[1].DocumentId}-0-0"), (first["incomplete"]!.ToJsonString(), token));
        Assert.Equal((false, true, null), ((bool)first["complete"]!, (bool)last["complete"]!, last["nextPageToken"]));
        Assert.Equal(ordered.Select(p => p.DocumentId.ToString()), new[] { first, last }.Select(a => (string)a["persons"]!.AsArray().Single()!["document"]!["documentId"]!));
        var document = judgments["persons"]!.AsArray().Single()!["document"]!;
        Assert.Equal((true, "TPDM,115,金訴,1,20260615,1", "JUDGMENT", "JY:TPDM,115,金訴,1,20260615,1"),
            ((bool)judgments["complete"]!, (string?)document["judgmentId"], (string?)document["source"], (string?)document["documentKey"]));
    }

    private static async Task<JsonNode> PageAsync(HttpClient client, string rest)
    {
        using var answer = await client.PostAsync("/v1/lookups", Json($$"""{"nameForms":["张文华"],"subjectKind":"NATURAL_PERSON","pageSize":1{{rest}}}"""), Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    [Theory]
    [InlineData("", """["JUDGMENTS_NOT_COLLECTED"]""")]
    [InlineData(""","sources":["JUDGMENT"]""", """["JUDGMENTS_NOT_COLLECTED"]""")]
    [InlineData(""","sources":["WEB_PAGE"]""", "[]")]
    public async Task Without_a_completed_collection_the_answer_says_so(string sources, string incomplete)
    {
        await using var host = await LookupHost.StartAsync([], collected: false);
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json($$"""{"nameForms":["張文華"],"subjectKind":"NATURAL_PERSON"{{sources}}}"""), Ct);

        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal((incomplete, incomplete == "[]", "indexReadAt"), (body["incomplete"]!.ToJsonString(), (bool)body["complete"]!, Assert.Single(body["coverage"]!.AsObject()).Key));
    }
}
