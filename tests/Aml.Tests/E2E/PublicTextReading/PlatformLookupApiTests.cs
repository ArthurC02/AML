using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.E2E.PublicTextReading;

/// <summary>lookupPersons over HTTP (platform-contract.md#operations): its answer, its refusals, and nothing of a request anywhere.</summary>
[EndToEnd(typeof(PersonLookup))]
public sealed class PlatformLookupApiTests
{
    private const string Year = "1987";

    private static StringContent Json(string body, string mediaType = "application/json") => new(body, Encoding.UTF8, mediaType);

    [Fact]
    public async Task The_persons_are_answered_with_their_document_and_nothing_of_the_request_is_sent_logged_or_traced()
    {
        var ct = TestContext.Current.CancellationToken;
        using var log = new EveryLog();
        using var spans = new StoppedActivities(source: null);
        var near = LookupPages.Of("被告張文華（39歲）遭起訴。證人林雅婷到庭。", LookupPages.Day, url: "https://news.example.test/1");
        var far = LookupPages.Of("被告張文華（76歲）遭起訴。", LookupPages.Day, url: "https://news.example.test/2");
        await using var host = await LookupHost.StartAsync([near, far], log: log);
        using var client = host.Client();
        var trace = ActivityTraceId.CreateRandom();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");

        // The customer's name in simplified characters, the pages in Traditional ones: what was asked is told from what is kept.
        using var answer = await client.PostAsync("/v1/lookups", Json($$"""{"nameForms":["张文华","Chang Wen-hua"],"subjectKind":"NATURAL_PERSON","birthYear":{{Year}}}"""), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((1, true, "[]", 1), ((int)body["schemaVersion"]!, (bool)body["complete"]!, body["incomplete"]!.ToJsonString(), (int)body["leftOut"]!));
        var found = Assert.Single(body["persons"]!.AsArray())!;
        Assert.Equal(["pageId", "url", "status", "requestedAt", "title", "fetchedAt", "contentHash", "publishedOn", "publishedOnSource", "source", "documentKey"], found["document"]!.AsObject().Select(p => p.Key));
        Assert.Equal(("https://news.example.test/1", "張文華", 39, "INDICTED"),
            ((string)found["document"]!["url"]!, (string)found["person"]!["name"]!, (int)found["person"]!["statedAge"]!, (string)found["person"]!["stage"]!));

        // A body a parser stops on inside a name: a fixed answer that quotes nothing of it.
        using var malformed = await client.PostAsync("/v1/lookups", Json("""{"nameForms":["张文华\☃"],"birthYear":1987}"""), ct);
        var problem = await malformed.Content.ReadAsStringAsync(ct);
        Assert.Equal((HttpStatusCode.BadRequest, "MALFORMED"), (malformed.StatusCode, (string?)JsonNode.Parse(problem)!["errors"]![0]!["problem"]));

        string[] request = ["张文华", "張文華", "Chang Wen-hua", "CHANGWENHUA", "ZHANGWENHUA", Year, "\\u5F20", "\\u5f20", "☃"];
        Assert.DoesNotContain(request, r => problem.Contains(r, StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
        Assert.Contains(log.Entries, e => e.Contains("Request lookupPersons: status 200", StringComparison.Ordinal));
        // Asked of the cloud: the two tables' rows and the two pages.
        Assert.Equal(4, host.Sent.Count);
        Assert.DoesNotContain(host.Sent, s => request.Any(r => s.Contains(r, StringComparison.Ordinal)));
        var own = await Wait.UntilAsync(() => Task.FromResult(spans.Seen.Where(a => a.TraceId == trace).ToList()), s => s.Count > 0, "the request's span", ct);
        Assert.DoesNotContain(own, a => request.Any(r => $"{a.DisplayName} {string.Join(' ', a.TagObjects)} {string.Join(' ', a.Baggage)}".Contains(r, StringComparison.Ordinal)));
    }

    // A page of the name that is gone from the store, and judgments not read: the answer says why somebody may be missing from it.
    [Fact]
    public async Task An_answer_that_may_miss_somebody_is_not_complete_and_names_the_causes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([], notRead: 2);
        host.Tables.Hold(LookupPages.Of("被告張文華遭起訴。", LookupPages.Day));
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json("""{"nameForms":["張文華"],"subjectKind":"NATURAL_PERSON"}"""), ct);

        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!.AsObject();
        Assert.True(body["coverage"]!.AsObject().Remove("indexReadAt"));
        Assert.Equal("""{"schemaVersion":1,"complete":false,"incomplete":["PAGE_NOT_READ","JUDGMENTS_NOT_READ"],"""
            + "\"coverage\":" + """{"judgments":{"from":"2026-01-01","through":"2026-12-03","notRead":2,"kinds":["M"],"courts":[]}},"persons":[],"leftOut":0}""", body.ToJsonString());
    }

    // A judgment and a page of the name, one person an answer; the names asked for are in no token, nor what they are kept as.
    [Fact]
    public async Task The_next_answer_goes_on_from_the_token_and_the_last_has_none()
    {
        var ct = TestContext.Current.CancellationToken;
        PageRecord[] pages = [LookupPages.Of("被告張文華遭起訴。", LookupPages.Day), LookupPages.Judgment("被告張文華遭起訴。")];
        await using var host = await LookupHost.StartAsync(pages);
        using var client = host.Client();
        async Task<JsonNode> AskAsync(string rest)
        {
            using var answer = await client.PostAsync("/v1/lookups", Json($$"""{"nameForms":["张文华"],"subjectKind":"NATURAL_PERSON","pageSize":1{{rest}}}"""), ct);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        }

        var first = await AskAsync("");
        var token = (string)first["nextPageToken"]!;
        var last = await AskAsync($",\"pageToken\":\"{token}\"");
        var judgments = await AskAsync(",\"sources\":[\"JUDGMENT\"]");

        var ordered = pages.OrderBy(p => p.PageId.ToString(), StringComparer.Ordinal).ToList();
        Assert.Equal(("[\"MORE_PAGES\"]", $"{ordered[1].PageId}-0-0"), (first["incomplete"]!.ToJsonString(), token));
        Assert.Equal((false, true, null), ((bool)first["complete"]!, (bool)last["complete"]!, last["nextPageToken"]));
        Assert.Equal(ordered.Select(p => p.PageId.ToString()), new[] { first, last }.Select(a => (string)a["persons"]!.AsArray().Single()!["document"]!["pageId"]!));
        var document = judgments["persons"]!.AsArray().Single()!["document"]!;
        Assert.Equal((true, "TPDM,115,金訴,1,20260615,1", "JUDGMENT", "JY:TPDM,115,金訴,1,20260615,1"),
            ((bool)judgments["complete"]!, (string?)document["judgmentId"], (string?)document["source"], (string?)document["documentKey"]));
    }

    // Judgments nobody has collected are never "no judgment"; a lookup of web pages alone does not speak of them.
    [Theory]
    [InlineData("", """["JUDGMENTS_NOT_COLLECTED"]""")]
    [InlineData(""","sources":["JUDGMENT"]""", """["JUDGMENTS_NOT_COLLECTED"]""")]
    [InlineData(""","sources":["WEB_PAGE"]""", "[]")]
    public async Task Without_a_completed_collection_the_answer_says_so(string sources, string incomplete)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([], collected: false);
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json($$"""{"nameForms":["張文華"],"subjectKind":"NATURAL_PERSON"{{sources}}}"""), ct);

        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((incomplete, incomplete == "[]", "indexReadAt"), (body["incomplete"]!.ToJsonString(), (bool)body["complete"]!, Assert.Single(body["coverage"]!.AsObject()).Key));
    }

    // Refused once the index is ready and the body valid, before the index or a page is searched; nothing of the name comes back.
    [Theory]
    [InlineData("""{"nameForms":["張文華有限公司"],"subjectKind":"LEGAL_PERSON"}""", true, HttpStatusCode.UnprocessableEntity, "LOOKUP_KIND_NOT_SUPPORTED")]
    [InlineData("""{"nameForms":[],"subjectKind":"LEGAL_PERSON"}""", true, HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("""{"nameForms":["張文華有限公司"],"subjectKind":"LEGAL_PERSON"}""", false, HttpStatusCode.ServiceUnavailable, "LOOKUP_NOT_READY")]
    public async Task A_legal_person_is_refused_and_not_answered_as_not_found(string body, bool loaded, HttpStatusCode status, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([LookupPages.Of("被告張文華遭起訴。", LookupPages.Day)], loaded);
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json(body), ct);

        var text = await answer.Content.ReadAsStringAsync(ct);
        var problem = JsonNode.Parse(text)!;
        Assert.Equal((status, "/api/v1/codes/" + code), (answer.StatusCode, (string?)problem["type"]));
        Assert.DoesNotContain("張", text, StringComparison.Ordinal);
        Assert.All(host.Sent, s => Assert.StartsWith("GET https://bigquery.googleapis.com/", s, StringComparison.Ordinal));
        if (status != HttpStatusCode.UnprocessableEntity) return;
        Assert.Equal((PersonLookupCodes.KindNotSupportedEntry.Name, "subjectKind", code), ((string?)problem["title"], (string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["problem"]));
        Assert.Equal("Do not send a legal person: they are not looked up yet, and this is not an answer that nothing was found.", (string?)problem["fix"]);
    }

    /// <param name="body">{a}: a valid name form and kind, where the row is about something else.</param>
    [Theory]
    [InlineData("null", """[{"parameter":"nameForms","problem":"MISSING"},{"parameter":"subjectKind","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":[],"subjectKind":"NATURAL_PERSON"}""", """[{"parameter":"nameForms","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":["a",null," ","{201}"],"subjectKind":"NATURAL_PERSON"}""", """[{"parameter":"nameForms[1]","problem":"MISSING"},{"parameter":"nameForms[2]","problem":"MISSING"},{"parameter":"nameForms[3]","problem":"SIZE"}]""")]
    [InlineData("""{"nameForms":["{200}"],"subjectKind":"NATURAL_PERSON"}""", null)]
    [InlineData("{51}", """[{"parameter":"nameForms","problem":"COUNT"}]""")]
    [InlineData("""{"nameForms":["a"]}""", """[{"parameter":"subjectKind","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":null}""", """[{"parameter":"subjectKind","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":" "}""", """[{"parameter":"subjectKind","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":"張文華"}""", """[{"parameter":"subjectKind","problem":"MALFORMED"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":"natural_person"}""", """[{"parameter":"subjectKind","problem":"MALFORMED"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":0}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"birthYear":1799}""", """[{"parameter":"birthYear","problem":"RANGE"}]""")]
    [InlineData("""{{a},"birthYear":9998}""", """[{"parameter":"birthYear","problem":"RANGE"}]""")]
    [InlineData("""{{a},"birthYear":1800}""", null)]
    [InlineData("""{{a},"birthYear":"張文華"}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"張文華":1980}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData("""{{a},"birthyear":1980}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData("""{"nameForms":"張文華"}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"sources":["WEB_PAGE","JUDGMENT"],"pageSize":1}""", null)]
    [InlineData("""{{a},"sources":[]}""", """[{"parameter":"sources","problem":"MISSING"}]""")]
    [InlineData("""{{a},"sources":["JUDGMENT","JUDGMENT","JUDGMENT"]}""", """[{"parameter":"sources","problem":"COUNT"}]""")]
    [InlineData("""{{a},"sources":[null,"張文華"]}""", """[{"parameter":"sources[0]","problem":"MISSING"},{"parameter":"sources[1]","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"sources":["judgment"]}""", """[{"parameter":"sources[0]","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"pageSize":0}""", """[{"parameter":"pageSize","problem":"RANGE"}]""")]
    [InlineData("""{{a},"pageSize":101}""", """[{"parameter":"pageSize","problem":"RANGE"}]""")]
    [InlineData("""{{a},"pageToken":"張文華"}""", """[{"parameter":"pageToken","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"pageToken":""}""", """[{"parameter":"pageToken","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"includeText":true}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    public async Task A_request_that_cannot_be_looked_up_names_the_parameter_only(string body, string? errors)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([]);
        using var client = host.Client();
        body = body.Replace("{201}", new string('字', 201), StringComparison.Ordinal).Replace("{200}", new string('字', 200), StringComparison.Ordinal)
            .Replace("{a}", "\"nameForms\":[\"a\"],\"subjectKind\":\"NATURAL_PERSON\"", StringComparison.Ordinal)
            .Replace("{51}", JsonSerializer.Serialize(new { nameForms = Enumerable.Repeat("a", 51), subjectKind = "NATURAL_PERSON" }), StringComparison.Ordinal);

        using var answer = await client.PostAsync("/v1/lookups", Json(body), ct);

        var text = await answer.Content.ReadAsStringAsync(ct);
        Assert.Equal(errors is null ? HttpStatusCode.OK : HttpStatusCode.BadRequest, answer.StatusCode);
        if (errors is null) return;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), JsonNode.Parse(text)!["errors"]), text);
        Assert.DoesNotContain("張", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "application/json", HttpStatusCode.ServiceUnavailable, "LOOKUP_NOT_READY")]
    [InlineData(true, "text/plain", HttpStatusCode.UnsupportedMediaType, "HTTP_ERROR")]
    public async Task When_the_index_cannot_be_read_and_for_another_type_the_body_is_not_read(bool loaded, string mediaType, HttpStatusCode status, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([], loaded);
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json("not read", mediaType), ct);

        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((status, "/api/v1/codes/" + code), (answer.StatusCode, (string?)problem["type"]));
        if (!loaded) Assert.Equal(PersonLookupCodes.NotReadyEntry.Name, (string?)problem["title"]);
    }

    // 50 forms of 200 characters, each written as an escape of 6 bytes, are within the endpoint's own limit; a body over it is not
    // read. The limit is the real server's.
    [Fact]
    public async Task The_largest_request_is_read_and_a_body_over_the_limit_is_not()
    {
        var ct = TestContext.Current.CancellationToken;
        using var log = new EveryLog();
        await using var host = await LookupHost.StartAsync([], log: log, onPort: true);
        using var client = host.Client();
        var largest = $"{{\"nameForms\":[{string.Join(',', Enumerable.Repeat($"\"{string.Concat(Enumerable.Repeat("\\u5F35", 200))}\"", 50))}],\"subjectKind\":\"NATURAL_PERSON\",\"birthYear\":1987}}";

        using var read = await client.PostAsync("/v1/lookups", Json(largest), ct);
        using var refused = await client.PostAsync("/v1/lookups", Json(largest + new string(' ', 65_537 - largest.Length)), ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.RequestEntityTooLarge), (read.StatusCode, refused.StatusCode));
        var problem = JsonNode.Parse(await refused.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("body", "SIZE"), ((string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["problem"]));
        Assert.DoesNotContain(log.Entries, e => e.Contains("5F35", StringComparison.Ordinal) || e.Contains('張', StringComparison.Ordinal));
    }
}
