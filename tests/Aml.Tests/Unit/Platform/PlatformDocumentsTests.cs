using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Contracts;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.PublicText;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Infra.Platform;
using Aml.Services;

namespace Aml.Tests.Unit.Platform;

/// <summary>
/// The bank side's client of readUrls, getDocument and getDocuments (platform-contract.md): only the URLs in the body of POST
/// /v1/documents, only page ids in the body of POST /v1/documents/lookup or the path of GET /v1/documents/{pageId}; 200 and
/// 404 mapped; every answer checked before use, a
/// missing or unknown value refusing the whole answer; the job's ids never taken; the errors mapped as readText's.
/// </summary>
public class PlatformDocumentsTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly string PageId = PageUrl.PageId(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private const string Person = """{"profileKey":"WEB:{id}-1","name":"張文華","forms":["張文華"],"roles":["被告"],"mentions":[{"at":2,"length":3}],"identifiers":[],"statedBirthDates":[],"stage":"INDICTED","stageReasonCodes":[],"events":[],"readBy":"RULE_READ"}""";

    private static string ReadPage(string? id = null) =>
        """{"pageId":"{id}","url":"https://news.example.test/case/7","status":"READ","requestedAt":"2026-12-05T00:00:00+00:00","jobId":"j-1","batchId":"b-1","fetchedAt":"2026-12-05T00:00:00+00:00","contentHash":"{hash}","text":"被告張文華涉嫌詐欺，遭起訴。","persons":[{person}],"otherEvents":[],"publishedOn":{"year":2026,"month":12,"day":4},"publishedOnSource":"METADATA"}"""
            .Replace("{person}", Person, StringComparison.Ordinal).Replace("{id}", id ?? PageId, StringComparison.Ordinal).Replace("{hash}", Hash, StringComparison.Ordinal);

    private static readonly string Hash = new('a', 64);

    private static readonly string PendingReceipt =
        $$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}""";

    private static string Answer(string document, int schemaVersion = 2) => $$"""{"schemaVersion":{{schemaVersion}},"document":{{document}}}""";

    /// <summary>A getDocuments page line: the page id and its document's JSON, or null.</summary>
    private static string Line(string pageId, string? document) => $$"""{"schemaVersion":2,"pageId":"{{pageId}}","document":{{document ?? "null"}}}""";

    /// <summary>The last line of a getDocuments answer, naming the ids still pending.</summary>
    private static string End(params string[] pending) =>
        $$"""{"schemaVersion":2,"complete":true,"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    /// <summary>A getDocuments answer: the lines given, each ended by a line feed.</summary>
    private static HttpResponseMessage Streamed(params string[] lines) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Concat(lines.Select(l => l + "\n")), Encoding.UTF8, GetDocumentsRequest.MediaType) };

    /// <summary>A readUrls answer: each entry a receipt's JSON wrapped as {receipt}.</summary>
    private static string Receipts(params string[] receipts) =>
        $$"""{"schemaVersion":2,"pages":[{{string.Join(',', receipts.Select(r => $$"""{"receipt":{{r}}}"""))}}]}""";

    private static PlatformDocuments Client(PlatformStub platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    // Received URLs send the URLs alone; pages the grounding search kept add transient: true.
    [Theory]
    [InlineData(false, """{"urls":["https://news.example.test/case/7"]}""")]
    [InlineData(true, """{"urls":["https://news.example.test/case/7"],"transient":true}""")]
    public async Task ReadUrls_posts_only_the_urls_without_trace_context_and_a_pending_page_s_receipt_comes_back(bool transient, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Receipts(PendingReceipt));
        using var source = new ActivitySource("platform-documents-test");
        using var listener = new StoppedActivities(source.Name);
        using var activity = source.StartActivity("submit")!;
        activity.SetBaggage("aml.case_id", "c-1");

        var page = Assert.Single(await Client(platform, (operation, status, _) => observed.Add((operation, status))).SubmitAsync([Url], transient, ct));

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal(expected, body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.Equal(new PageReceipt(PageId, Url, PageStatus.Pending, T0), page);
        Assert.Equal([("readUrls", (int?)200)], observed);
    }

    // Many URLs are one request each 500 (ReadUrlsRequest.MaxUrls), the pages in the URLs' order; none is no request.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task ReadUrls_sends_one_request_each_500_urls(int count, int requests)
    {
        string[] urls = [.. Enumerable.Range(1, count).Select(i => $"https://news.example.test/case/{i}")];
        var platform = new PlatformStub(r =>
        {
            var sent = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("urls").EnumerateArray().Select(u => u.GetString()!);
            var body = Receipts([.. sent.Select(u => $$"""{"pageId":"{{PageUrl.PageId(u)}}","url":"{{u}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}""")]);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        });

        var pages = await Client(platform).SubmitAsync(urls, transient: false, TestContext.Current.CancellationToken);

        Assert.Equal(urls, pages.Select(p => p.Url));
        Assert.Equal(requests, platform.Sent.Count);
    }

    // A receipt of a page fetched is taken as stored: its status, problem and times.
    [Theory]
    [InlineData("READ", null)]
    [InlineData("REFUSED", "ROBOTS_DISALLOWED")]
    public async Task ReadUrls_answered_with_a_settled_page_s_receipt_is_the_receipt_as_stored(string status, string? problem)
    {
        var receipt = $$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-04T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00"{{(problem is null ? "" : $",\"problem\":\"{problem}\"")}}}""";

        var page = await Client(PlatformStub.Replying(HttpStatusCode.OK, Receipts(receipt))).SubmitOneAsync(Url, transient: false, TestContext.Current.CancellationToken);

        Assert.Equal(new PageReceipt(PageId, Url, Enum.Parse<PageStatus>(status, ignoreCase: true), T0.AddDays(-1), problem, T0), page);
    }

    [Fact]
    public async Task GetDocument_sends_only_the_page_id_in_the_path_and_is_observed()
    {
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Answer(ReadPage()));

        var page = await Client(platform, (operation, status, _) => observed.Add((operation, status))).GetAsync(PageId, TestContext.Current.CancellationToken);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Get, $"http://platform.test/v1/documents/{PageId}", ""), (request.Method, request.RequestUri!.AbsoluteUri, body));
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal((PageStatus.Read, (string?)null), (page!.Status, page.JobId));
        Assert.Equal([("getDocument", (int?)200)], observed);
    }

    // releaseDocument: one DELETE a page id, the id in the path, no body; an id of another shape is not sent.
    [Fact]
    public async Task ReleaseDocument_deletes_each_page_by_its_id_alone_and_is_observed()
    {
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Replying(HttpStatusCode.NoContent);
        var other = new string('b', 64);

        await Client(platform, (operation, status, _) => observed.Add((operation, status))).ReleaseAsync([PageId, "../readings/ab12", other], TestContext.Current.CancellationToken);

        Assert.Equal([(HttpMethod.Delete, $"http://platform.test/v1/documents/{PageId}", ""), (HttpMethod.Delete, $"http://platform.test/v1/documents/{other}", "")],
            platform.Sent.Select(s => (s.Request.Method, s.Request.RequestUri!.AbsoluteUri, s.Body)));
        Assert.All(platform.Sent, s => Assert.Equal(["Accept"], s.Request.Headers.Select(h => h.Key)));
        Assert.Equal([("releaseDocument", (int?)204), ("releaseDocument", (int?)204)], observed);
    }

    // The contract answers 204 alone: another success is a defect of the platform, the errors are mapped as the other calls'.
    [Theory]
    [InlineData(HttpStatusCode.OK, "InvalidDataException")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "PlatformUnavailableException")]
    [InlineData(HttpStatusCode.BadRequest, "PlatformRequestRejectedException")]
    public async Task ReleaseDocument_answered_other_than_204_throws_by_kind(HttpStatusCode status, string thrown)
    {
        var platform = PlatformStub.Replying(status, "{}");

        var e = await Assert.ThrowsAnyAsync<Exception>(() => Client(platform).ReleaseAsync([PageId], TestContext.Current.CancellationToken));

        Assert.Equal(thrown, e.GetType().Name);
    }

    // One page failing leaves none of the others unreleased: every page is tried, then the first failure is thrown.
    [Fact]
    public async Task ReleaseDocument_tries_every_page_and_throws_the_first_failure_after()
    {
        var other = new string('b', 64);
        var platform = new PlatformStub(r => new HttpResponseMessage(r.RequestUri!.AbsolutePath.EndsWith(PageId, StringComparison.Ordinal) ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.NoContent));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).ReleaseAsync([PageId, other], TestContext.Current.CancellationToken));

        Assert.Equal(("The platform answered 503.", 2), (e.Message, platform.Sent.Count));
        Assert.Equal($"http://platform.test/v1/documents/{other}", platform.Sent[1].Request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task GetDocument_answered_404_is_no_such_page()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.NotFound, """{"type":"/api/codes/NOT_FOUND"}""", "application/problem+json");

        Assert.Null(await Client(platform).GetAsync(PageId, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("0000")]
    [InlineData("ABCDEF0123456789")]
    [InlineData("0123456789abcdef0")]
    [InlineData("../readings/ab12")]
    [InlineData("0123456789abcdeg")]
    public async Task A_page_id_of_another_shape_names_no_page_and_nothing_is_sent(string pageId)
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Answer(ReadPage()));

        Assert.Null(await Client(platform).GetAsync(pageId, TestContext.Current.CancellationToken));
        Assert.Empty(platform.Sent);
    }

    // A missing or unknown value would read as a default (an empty text, stage UNKNOWN): the whole answer is refused.
    [Theory]
    [InlineData("", "url", null, "url")]
    [InlineData("", "status", null, "status")]
    [InlineData("", "status", "\"DONE\"", "status")]
    [InlineData("", "requestedAt", null, "requestedAt")]
    [InlineData("", "fetchedAt", null, "fetchedAt")]
    [InlineData("", "text", null, "text")]
    [InlineData("", "contentHash", null, "contentHash")]
    [InlineData("", "persons", null, "persons")]
    [InlineData("", "persons", "{}", "persons")]
    [InlineData("person", "profileKey", null, "persons[].profileKey")]
    [InlineData("person", "name", null, "persons[].name")]
    [InlineData("person", "stage", null, "persons[].stage")]
    [InlineData("person", "stage", "\"PAROLED\"", "persons[].stage")]
    [InlineData("person", "readBy", null, "persons[].readBy")]
    [InlineData("person", "forms", null, "persons[].forms")]
    [InlineData("person", "mentions", "3", "persons[].mentions")]
    public async Task A_read_page_without_a_mandatory_field_refuses_the_answer(string on, string property, string? value, string field)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        var target = on == "person" ? document["persons"]![0]!.AsObject() : document;
        target.Remove(property);
        if (value is not null) target[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {field}.", e.Message);
    }

    // What the outer shape allows but the contract does not: every enum by its name only, no null or other entry in a list,
    // the URL canonical and the page id's, the hash a SHA-256, the publication pair as a reading gives it.
    [Theory]
    [InlineData("person", "readBy", "1", "persons[].readBy")]
    [InlineData("person", "readBy", "\"1\"", "$.document.persons[0].readBy")]
    [InlineData("person", "readBy", "\"SOMEONE\"", "$.document.persons[0].readBy")]
    [InlineData("person", "readBy", "\"rule_read\"", "$.document.persons[0].readBy")]
    [InlineData("person", "stage", "4", "persons[].stage")]
    [InlineData("", "status", "1", "status")]
    [InlineData("", "publishedOnSource", "0", "$.document.publishedOnSource")]
    [InlineData("person", "forms", "[null]", "$.document.persons[0].forms[0]")]
    [InlineData("person", "forms", "[7]", "$.document.persons[0].forms[0]")]
    [InlineData("person", "roles", "[\"被告\",null]", "$.document.persons[0].roles[1]")]
    [InlineData("person", "stageReasonCodes", "[{}]", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("person", "mentions", "[null]", "$.document.persons[0].mentions[0]")]
    [InlineData("", "url", "\"HTTPS://news.example.test/case/7\"", "url")]
    [InlineData("", "url", "\"https://news.example.test/case/8\"", "url")]
    [InlineData("", "url", "\"not a url\"", "url")]
    [InlineData("", "contentHash", "\"ab12\"", "contentHash")]
    [InlineData("", "contentHash", "\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"", "contentHash")]
    [InlineData("", "publishedOnSource", null, "publishedOn")]
    [InlineData("", "publishedOnSource", "\"MISSING\"", "publishedOn")]
    [InlineData("", "publishedOn", null, "publishedOn")]
    public async Task A_value_the_contract_does_not_allow_refuses_the_answer(string on, string property, string? value, string at)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        var target = on == "person" ? document["persons"]![0]!.AsObject() : document;
        target.Remove(property);
        if (value is not null) target[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // The value checked is the value used: a property repeated refuses the answer, and so does a key in another casing (a
    // property the wire type does not have), so neither can be read silently.
    [Theory]
    [InlineData("\"readBy\":\"RULE_READ\",\"readBy\":\"MODEL_READ\"", "$.document.persons[0].readBy")]
    public async Task A_property_repeated_or_in_another_casing_refuses_the_answer(string pair, string at)
    {
        var json = Answer(ReadPage()).Replace("\"readBy\":\"RULE_READ\"", pair, StringComparison.Ordinal);
        var client = Client(PlatformStub.Replying(HttpStatusCode.OK, json));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => client.GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {at}.", e.Message);
    }

    [Theory]
    [InlineData("REFUSED", "publishedOn", "{\"year\":2026}")]
    [InlineData("FAILED", "publishedOnSource", "\"MISSING\"")]
    public async Task A_page_not_read_with_a_publication_refuses_the_answer(string status, string property, string value)
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        document[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's document lacks a valid publishedOn.", e.Message);
    }

    [Fact]
    public async Task A_read_page_without_a_publication_date_maps_with_its_source_MISSING()
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document.Remove("publishedOn");
        document["publishedOnSource"] = "MISSING";

        var page = await Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken);

        Assert.Equal(((PartialDate?)null, (PublicationSource?)PublicationSource.Missing), (page!.PublishedOn, page.PublishedOnSource));
    }

    private const string RichText = "被告張文華（男，45歲）涉嫌詐欺，遭起訴。";

    /// <summary>A READ page with every nested member a reading gives: a person with an identifier, stage readers with a quote,
    /// an event, and the news models' readout; as the platform stores it (CaseJson).</summary>
    private static JsonObject RichPage()
    {
        var indictment = new NewsEvent(NewsEventType.Indictment, NewsCertainty.Stated, NewsSource.Media, "張文華", NewsMatch.OtherPerson, null, null, null, ["詐欺"], [],
            null, null, null, false, "遭起訴。");
        var person = new PagePerson($"WEB:{PageId}-1", "張文華", ["張文華"], ["被告"], NewsParty.Suspect, [new PageMention(2, 3)],
            [new PageIdentifier(NewsIdentifierKind.Gender, "男", null, 6)], 45, [], Gender.Male, LegalStage.Indicted, "STAGE_KEYWORD",
            [new StageReaderResult(StageReaderNames.Rules, LegalStage.Indicted, "STAGE_KEYWORD"), new StageReaderResult(StageReaderNames.LanguageModel, LegalStage.Indicted, Quote: "遭起訴", QuoteInText: true)],
            [], [new PageEvent(indictment, 17)], PersonReadBy.RuleRead);
        var model = new NewsModelReadout("v1", [new NewsModelEntity("張文華", [], false, NewsParty.Suspect, true, 1, [new NewsModelEvent(NewsEventType.Indictment, NewsCertainty.Stated, 0.9, "遭起訴。")], [])]);
        var page = new PageRecord(PageId, Url, PageStatus.Read, T0, "j-1", "b-1", null, Url, "text/html", "詐欺案", T0, Hash, RichText, [person], [], model,
            new PartialDate(2026, 12, 4), PublicationSource.Metadata);
        return JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(page, CaseJson.Options))!.AsObject();
    }

    private static Task<PageRecord?> GetRich(JsonObject document) =>
        Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_rich_read_page_maps_and_each_person_s_key_is_the_bank_s_own()
    {
        var document = RichPage();
        document["persons"]![0]!["profileKey"] = "DJ:99999";

        var page = await GetRich(document);

        var person = Assert.Single(page!.Persons!);
        Assert.Equal(($"WEB:{PageId}-1", "遭起訴", 2, "v1"), (person.ProfileKey, person.StageReaders![1].Quote, person.Mentions[0].At, page.Model!.Version));
    }

    // Two persons the platform gives one key, or keys out of order: the bank numbers them itself, in the page's order.
    [Fact]
    public async Task Two_persons_under_one_wire_key_take_their_own_keys_in_page_order()
    {
        var document = RichPage();
        var second = document["persons"]![0]!.DeepClone();
        document["persons"]!.AsArray().Add(second);

        var page = await GetRich(document);

        Assert.Equal([$"WEB:{PageId}-1", $"WEB:{PageId}-2"], page!.Persons!.Select(p => p.ProfileKey));
    }

    /// <param name="member">A path into the document, '/' between steps.</param>
    /// <param name="value">The member's new JSON value; null: the member left out; "{over}": a text one character over what readText reads.</param>
    /// <param name="at">The path the refusal names.</param>
    [Theory]
    // A nested member the contract makes mandatory, which would read as a default.
    [InlineData("persons/0/stageReaders/0/reader", null, "$.document.persons[0].stageReaders[0].reader")]
    [InlineData("persons/0/identifiers/0/kind", null, "$.document.persons[0].identifiers[0].kind")]
    [InlineData("persons/0/mentions/0/at", null, "$.document.persons[0].mentions[0].at")]
    [InlineData("persons/0/mentions/0/length", null, "$.document.persons[0].mentions[0].length")]
    [InlineData("persons/0/events/0/event", null, "$.document.persons[0].events[0].event")]
    [InlineData("persons/0/events/0/event/type", null, "$.document.persons[0].events[0].event.type")]
    [InlineData("persons/0/events/0/event/final", null, "$.document.persons[0].events[0].event.final")]
    [InlineData("persons/0/events/0/event/quote", null, "$.document.persons[0].events[0].event.quote")]
    [InlineData("model/version", null, "$.document.model.version")]
    [InlineData("model/entities/0/organisation", null, "$.document.model.entities[0].organisation")]
    [InlineData("model/entities/0/events/0/probability", null, "$.document.model.entities[0].events[0].probability")]
    // A publication date readText would refuse, or one after the fetch.
    [InlineData("publishedOn", """{"year":1985}""", "publishedOn")]
    [InlineData("publishedOn", """{"year":1900,"month":1,"day":1}""", "publishedOn")]
    [InlineData("publishedOn", """{"year":2026,"month":12,"day":7}""", "publishedOn")]
    // A text readText would refuse.
    [InlineData("text", "{over}", "$.document.text")]
    // Names, forms and mentions not written in the text.
    [InlineData("persons/0/forms", """[" "]""", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/forms", """["王大明"]""", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/name", "\"王大明\"", "$.document.persons[0].name")]
    [InlineData("persons/0/name", "\" \"", "$.document.persons[0].name")]
    [InlineData("persons/0/mentions/0/at", "-1", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/at", "30", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/at", "3", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/length", "0", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/identifiers/0/at", "99", "$.document.persons[0].identifiers[0].at")]
    [InlineData("persons/0/identifiers/0/at", "7", "$.document.persons[0].identifiers[0].at")]
    [InlineData("persons/0/events/0/at", "999", "$.document.persons[0].events[0].at")]
    // Quotes not in the text.
    [InlineData("persons/0/stageReaders/1/quote", "\"遭判刑\"", "$.document.persons[0].stageReaders[1].quote")]
    [InlineData("persons/0/events/0/event/quote", "\"遭判刑。\"", "$.document.persons[0].events[0].quote")]
    [InlineData("persons/0/events/0/event/actor", "\"王大明\"", "$.document.persons[0].events[0].actor")]
    [InlineData("model/entities/0/name", "\"王大明\"", "$.document.model.entities[0].name")]
    [InlineData("model/entities/0/events/0/quote", "\"遭判刑。\"", "$.document.model.entities[0].events[0].quote")]
    // Values outside their known sets.
    [InlineData("persons/0/stageReaders/0/reader", "\"oracle\"", "$.document.persons[0].stageReaders[0].reader")]
    [InlineData("persons/0/stageReaders/1/item", "2", "$.document.persons[0].stageReaders[1].item")]
    [InlineData("persons/0/stageReaders/0/basis", "\"MADE_UP\"", "$.document.persons[0].stageReaders[0].basis")]
    [InlineData("persons/0/stageReaders/1/pattern", "\"STAGE_KEYWORD\"", "$.document.persons[0].stageReaders[1].pattern")]
    [InlineData("persons/0/stageReaders/1/outcome", "\"MADE_UP\"", "$.document.persons[0].stageReaders[1].outcome")]
    [InlineData("persons/0/stageBasis", "\"MADE_UP\"", "$.document.persons[0].stageBasis")]
    [InlineData("persons/0/stageReasonCodes", """[""]""", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("persons/0/stageReasonCodes", """["PAGE_STAGE_NOT_READ"]""", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("persons/0/party", "\"BYSTANDER\"", "$.document.persons[0].party")]
    public async Task A_read_page_its_reading_cannot_have_given_refuses_the_answer(string member, string? value, string at)
    {
        var document = RichPage();
        var steps = member.Split('/');
        var parent = steps[..^1].Aggregate((JsonNode)document, (node, step) => int.TryParse(step, out var i) ? node[i]! : node[step]!).AsObject();
        parent.Remove(steps[^1]);
        if (value is not null) parent[steps[^1]] = value == "{over}" ? new string('字', ReadTextItem.MaxTextLength + 1) : JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => GetRich(document));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    private static string Id(int n) => n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture);

    // The pages of one Case or batch in one getDocuments request, the distinct page ids alone in its body (waitSeconds only
    // when there is a wait): the page's id in the earlier 16-digit form (no page id) yielded null at once and not sent, then
    // each line as the platform gives it, an unknown page null.
    [Theory]
    [InlineData(0, "")]
    [InlineData(30, ",\"waitSeconds\":30")]
    public async Task The_pages_of_one_request_are_one_getDocuments_request_read_a_line_at_a_time(int waitSeconds, string waitField)
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(string, int?)>();
        var unknown = new string('0', 64);
        var platform = new PlatformStub(_ => Streamed(Line(unknown, null), Line(PageId, ReadPage()), End()));

        var pages = await Client(platform, (operation, status, _) => observed.Add((operation, status)))
            .GetAllAsync([unknown, PageId[..16], PageId, PageId], TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct);

        Assert.Equal([(PageId[..16], (string?)null), (unknown, null), (PageId, PageId)], pages.Select(p => (p.PageId, p.Page?.PageId)));
        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents/lookup", $$"""{"pageIds":["{{unknown}}","{{PageId}}"]{{waitField}}}"""), (request.Method, request.RequestUri!.AbsoluteUri, body));
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal([("getDocuments", (int?)200)], observed);
    }

    // Many pages are one request each 500 (GetDocumentsRequest.MaxPageIds), one after another; no page id is no request.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task GetDocuments_sends_one_request_each_500_page_ids(int count, int requests)
    {
        var ct = TestContext.Current.CancellationToken;
        string[] ids = [.. Enumerable.Range(1, count).Select(Id)];
        var platform = new PlatformStub(r =>
        {
            var sent = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("pageIds").EnumerateArray().Select(e => e.GetString()!);
            return Streamed([.. sent.Select(id => Line(id, null)), End()]);
        });

        var pages = await Client(platform).GetAllAsync(ids, TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal((count, requests), (pages.Count(p => p.Page is null), platform.Sent.Count));
    }

    /// <summary>A getDocuments answer whose lines the test writes one at a time; or, given a body, that body. Its reads are
    /// counted, so a test knows the client is waiting on its next line.</summary>
    private sealed class Lines : HttpMessageHandler
    {
        private readonly System.IO.Pipelines.Pipe _pipe = new();
        private readonly ReadCounting _body;

        public Lines(Stream? body = null) => _body = new ReadCounting(body ?? _pipe.Reader.AsStream());

        public int Reads => _body.Reads;
        public bool Disposed => _body.Disposed;

        public async Task WriteAsync(string line) => await _pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));

        /// <summary>Returns once the client has asked for more than <paramref name="reads"/> reads: it waits on its next line.</summary>
        public Task<int> ReadingAsync(int reads, CancellationToken ct) => Wait.UntilAsync(() => Task.FromResult(Reads), n => n > reads, "the client to read its next line", ct);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StreamContent(_body);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(GetDocumentsRequest.MediaType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>A body counting its reads and telling whether it was disposed.</summary>
    private sealed class ReadCounting(Stream inner) : Stream
    {
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);
        public bool Disposed { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            return inner.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>A body that never gives a byte, and fails with <paramref name="failure"/> once its read is cancelled: the
    /// transport failing as a bound passes.</summary>
    private sealed class FailsWhenCancelled(Func<Exception> failure) : Stream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            throw failure();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static PlatformDocuments Client(HttpMessageHandler handler, ManualTimeProvider clock) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://platform.test/") }, TimeSpan.FromSeconds(120), clock, PlatformStub.KnownCode);

    // Each page is yielded as its line arrives, before the next is written; the last line ends the read.
    [Fact]
    public async Task Pages_are_yielded_as_their_lines_arrive()
    {
        var ct = TestContext.Current.CancellationToken;
        var lines = new Lines();
        await using var read = Client(lines, new ManualTimeProvider(T0)).GetAllAsync([PageId, Id(1)], TimeSpan.Zero, ct).GetAsyncEnumerator(ct);

        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, ReadPage()));
        Assert.True(await first);
        Assert.Equal(PageStatus.Read, read.Current.Page!.Status);
        var reads = lines.Reads;
        var second = read.MoveNextAsync().AsTask();
        await lines.ReadingAsync(reads, ct);
        Assert.False(second.IsCompleted); // reading, and nothing to read yet
        await lines.WriteAsync(Line(Id(1), null));
        Assert.True(await second);
        Assert.Equal((Id(1), (PageRecord?)null), (read.Current.PageId, read.Current.Page));
        var end = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(End());
        Assert.False(await end);
    }

    // The idle bound: no line for PlatformDocuments.IdleBound (30 s) from when the read of the next line starts ends the read
    // PLATFORM_UNAVAILABLE; a second short of it, the read waits on. With a wait asked (60 s) as without: the platform sends a
    // heartbeat while it waits, so a platform silent for 30 s during the wait is unavailable too.
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public async Task No_line_for_the_idle_bound_is_unavailability(int waitSeconds)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([PageId, Id(1)], TimeSpan.FromSeconds(waitSeconds), ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, null));
        Assert.True(await first);

        var reads = lines.Reads;
        var next = read.MoveNextAsync().AsTask();
        await lines.ReadingAsync(reads, ct);
        clock.Advance(PlatformDocuments.IdleBound - TimeSpan.FromSeconds(1));
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
        Assert.Equal("The platform's answer was cut off or did not go on within its bounds.", e.Message);
    }

    // The time the caller spends on a page yielded is not counted: 60 s between taking one page and asking for the next,
    // twice the idle bound, and the next line is still read.
    [Fact]
    public async Task The_caller_s_time_on_a_page_does_not_count_against_the_idle_bound()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([PageId, Id(1)], TimeSpan.Zero, ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, null));
        Assert.True(await first);

        clock.Advance(TimeSpan.FromSeconds(60));
        await lines.WriteAsync(Line(Id(1), null));
        await lines.WriteAsync(End());

        Assert.True(await read.MoveNextAsync());
        Assert.Equal(Id(1), read.Current.PageId);
        Assert.False(await read.MoveNextAsync());
    }

    // Heartbeat lines are accepted, yield nothing, and re-arm the idle bound: a page, heartbeats at 25 s and 50 s, the next
    // page at 75 s (75 s after the first, never 30 s without a line) is yielded next.
    [Fact]
    public async Task Heartbeats_yield_nothing_and_keep_the_read_alive()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([PageId, Id(1)], TimeSpan.FromSeconds(120), ct).GetAsyncEnumerator(ct);
        var first = read.MoveNextAsync().AsTask();
        await lines.WriteAsync(Line(PageId, null));
        Assert.True(await first);

        var reads = lines.Reads;
        var next = read.MoveNextAsync().AsTask();
        for (var beat = 0; beat < 2; beat++)
        {
            await lines.ReadingAsync(reads, ct);
            clock.Advance(TimeSpan.FromSeconds(25));
            reads = lines.Reads;
            await lines.WriteAsync($$"""{"schemaVersion":2,"waiting":["{{Id(1)}}"]}""");
        }
        await lines.ReadingAsync(reads, ct);
        clock.Advance(TimeSpan.FromSeconds(25));
        Assert.False(next.IsCompleted);
        await lines.WriteAsync(Line(Id(1), null));

        Assert.True(await next);
        Assert.Equal(Id(1), read.Current.PageId);
    }

    // The overall bound: the wait asked (10 s) plus Platform:TimeoutSeconds (120 s). Lines every 25 s keep the idle bound
    // from passing; at 130 s the read ends PLATFORM_UNAVAILABLE, a second before it it waits on.
    [Fact]
    public async Task The_whole_read_ends_at_the_wait_plus_the_timeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var lines = new Lines();
        await using var read = Client(lines, clock).GetAllAsync([.. Enumerable.Range(1, 7).Select(Id)], TimeSpan.FromSeconds(10), ct).GetAsyncEnumerator(ct);
        for (var n = 1; n <= 6; n++)
        {
            if (n > 1) clock.Advance(TimeSpan.FromSeconds(25));
            var line = read.MoveNextAsync().AsTask();
            await lines.WriteAsync(Line(Id(n), null));
            Assert.True(await line);
        }

        var reads = lines.Reads;
        var next = read.MoveNextAsync().AsTask();
        await lines.ReadingAsync(reads, ct);
        clock.Advance(TimeSpan.FromSeconds(4)); // 129 s
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
    }

    // A caller that stops early disposes the answer: the body is closed.
    [Fact]
    public async Task A_caller_that_stops_early_closes_the_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        var lines = new Lines();
        await lines.WriteAsync(Line(PageId, null));

        await foreach (var page in Client(lines, new ManualTimeProvider(T0)).GetAllAsync([PageId, Id(1)], TimeSpan.Zero, ct))
            break;

        Assert.True(lines.Disposed);
    }

    // A wait is asked for one request: more page ids than the port takes with a wait (IReceivedPages.MaxWaitedPageIds) is the
    // caller's error, refused before anything is sent; with no wait they are sent in requests of 500. A wait that is not whole
    // seconds is refused too, never dropped to the whole seconds below it.
    [Theory]
    [InlineData(500, 30, 1)]
    [InlineData(501, 30, -1)]
    [InlineData(501, 0, 2)]
    [InlineData(1, 1.5, -1)]
    [InlineData(1, 0.5, -1)]
    public async Task A_wait_is_asked_for_at_most_500_page_ids_in_whole_seconds(int count, double waitSeconds, int requests)
    {
        var ct = TestContext.Current.CancellationToken;
        var platform = new PlatformStub(r =>
        {
            var sent = System.Text.Json.JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("pageIds").EnumerateArray().Select(e => e.GetString()!);
            return Streamed([.. sent.Select(id => Line(id, null)), End()]);
        });
        var reading = Client(platform).GetAllAsync([.. Enumerable.Range(1, count).Select(Id)], TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct).AsTask();

        if (requests < 0) await Assert.ThrowsAsync<ArgumentException>(() => reading);
        else Assert.Equal(count, (await reading).Count);
        Assert.Equal(Math.Max(requests, 0), platform.Sent.Count);
    }

    // A page-waiting job's longest page wait is the longest getDocuments takes, so the setting means the same in both modes;
    // a Case's URLs are as many as one readUrls and one waited read take.
    [Fact]
    public void The_longest_page_wait_of_a_job_is_the_longest_getDocuments_takes() =>
        Assert.Equal((TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds), GetDocumentsRequest.MaxPageIds, ReadUrlsRequest.MaxUrls),
            (CasePageReanalysis.MaxPageWait, IReceivedPages.MaxWaitedPageIds, PageUrls.Max));

    // A transport failure arriving as a bound passes (the body's read failing rather than cancelled) is unavailability too.
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(HttpRequestException))]
    public async Task A_transport_failure_as_a_bound_passes_is_unavailability(Type failure)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var body = new FailsWhenCancelled(() => (Exception)Activator.CreateInstance(failure, "the connection was reset")!);
        await using var read = Client(new Lines(body), clock).GetAllAsync([PageId], TimeSpan.Zero, ct).GetAsyncEnumerator(ct);

        var next = read.MoveNextAsync().AsTask();
        await body.Reading.Task.WaitAsync(ct);
        clock.Advance(PlatformDocuments.IdleBound);

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
        Assert.IsType(failure, e.InnerException);
    }

    // The caller's own cancellation passes as itself, not as the platform unavailable.
    [Fact]
    public async Task The_caller_s_cancellation_passes_as_itself()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var lines = new Lines();
        await using var read = Client(lines, new ManualTimeProvider(T0)).GetAllAsync([PageId], TimeSpan.Zero, cancel.Token).GetAsyncEnumerator(cancel.Token);

        var next = read.MoveNextAsync().AsTask();
        await cancel.CancelAsync();

        var e = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        Assert.IsNotType<PlatformUnavailableException>(e);
    }

    // A success that is not a stream of lines did not come from the platform: unavailable.
    [Fact]
    public async Task A_getDocuments_answer_that_is_not_ndjson_is_unavailability()
    {
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () =>
            await Client(PlatformStub.Replying(HttpStatusCode.OK, End(), "application/json")).GetAllAsync([PageId], TimeSpan.Zero, ct).ToListAsync(ct));

        Assert.Equal("Something other than the platform answered: the answer is not application/x-ndjson.", e.Message);
    }

    // A Case naming two pages, the platform failing: the pinning fails as a whole (PLATFORM_UNAVAILABLE), after one request.
    [Fact]
    public async Task A_platform_failing_while_pinning_pins_nothing()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).PinAsync([PageId, new string('f', 64)], TestContext.Current.CancellationToken));

        Assert.Equal(["/v1/documents/lookup"], platform.Sent.Select(s => s.Request.RequestUri!.AbsolutePath));
    }

    // A bad line after a valid one: a stream cut before its last line, or a line that is not JSON, is unavailability; a line
    // that is JSON but not the contract's (each page line checked as getDocument's answer is) is refused as any answer is. The
    // page yielded before it stays yielded; the read does not end as if whole.
    [Theory]
    [InlineData("cut", nameof(PlatformUnavailableException), "The platform's answer ended before its last line.")]
    [InlineData("html", nameof(PlatformUnavailableException), "Something other than the platform answered: a line of the answer does not parse as JSON.")]
    [InlineData("another", nameof(InvalidDataException), "The platform answered with another page than the one asked for.")]
    [InlineData("twice", nameof(InvalidDataException), "The platform answered a page twice.")]
    [InlineData("pending", nameof(InvalidDataException), "The platform answered a page still PENDING as settled.")]
    [InlineData("unfaithful", nameof(InvalidDataException), "The platform's document holds no valid value at $.document.persons[0].name.")]
    [InlineData("end", nameof(InvalidDataException), "The platform's last line does not name every page asked for and not answered.")]
    [InlineData("version", nameof(InvalidDataException), "The platform's answer has no valid schemaVersion.")]
    [InlineData("heartbeat", nameof(InvalidDataException), "The platform's heartbeat names a page not asked for or already answered.")]
    [InlineData("heartbeat-unasked", nameof(InvalidDataException), "The platform's heartbeat names a page not asked for or already answered.")]
    [InlineData("heartbeat-version", nameof(InvalidDataException), "The platform answered schemaVersion 3; this client reads 2 and refuses a newer one.")]
    public async Task A_bad_line_after_a_valid_one_fails_the_read_and_the_valid_page_stays_yielded(string bad, string exception, string message)
    {
        var ct = TestContext.Current.CancellationToken;
        var other = new string('f', 64);
        string[] lines = bad switch
        {
            "cut" => [Line(other, null)],
            "html" => [Line(other, null), "<html>busy</html>"],
            "another" => [Line(other, null), Line(new string('e', 64), null)],
            "twice" => [Line(other, null), Line(other, null)],
            "pending" => [Line(other, null), Line(PageId, PendingReceipt)],
            "unfaithful" => [Line(other, null), Line(PageId, ReadPage().Replace("\"name\":\"張文華\"", "\"name\":\"李四\"", StringComparison.Ordinal))],
            "end" => [Line(other, null), End()],
            "heartbeat" => [Line(other, null), $$"""{"schemaVersion":2,"waiting":["{{other}}"]}"""],
            "heartbeat-unasked" => [Line(other, null), $$"""{"schemaVersion":2,"waiting":["{{new string('e', 64)}}"]}"""],
            "heartbeat-version" => [Line(other, null), $$"""{"schemaVersion":3,"waiting":["{{PageId}}"]}"""],
            _ => [Line(other, null), $$"""{"pageId":"{{PageId}}","document":null}"""],
        };
        var yielded = new List<string>();

        var e = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var page in Client(new PlatformStub(_ => Streamed(lines))).GetAllAsync([other, PageId], TimeSpan.Zero, ct)) yielded.Add(page.PageId);
        });

        Assert.Equal((exception, message), (e.GetType().Name, e.Message));
        Assert.Equal([other], yielded);
    }

    [Theory]
    [InlineData("REFUSED", "problem", "problem")]
    [InlineData("FAILED", "problem", "problem")]
    [InlineData("FAILED", "fetchedAt", "fetchedAt")]
    public async Task A_page_not_read_without_its_problem_or_fetch_time_refuses_the_answer(string status, string property, string field)
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        var whole = (await Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken))!;
        Assert.Equal((Enum.Parse<PageStatus>(status, ignoreCase: true), "ROBOTS_DISALLOWED"), (whole.Status, whole.Problem));
        document.Remove(property);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {field}.", e.Message);
    }

    [Theory]
    [InlineData("""{"schemaVersion":3,"document":{}}""", "schemaVersion 3")]
    [InlineData("""{"schemaVersion":1,"document":{}}""", "no valid schemaVersion")] // the shape before the page judgment
    [InlineData("""{"document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":"2","document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":2}""", "lacks a valid document")]
    [InlineData("""{"schemaVersion":2,"document":{"url":"x"}}""", "lacks a valid pageId")]
    [InlineData("""{"schemaVersion":2,"document":{"pageId":"0000000000000000000000000000000000000000000000000000000000000000","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "another page than the one asked for")]
    public async Task An_answer_of_another_schema_or_page_is_refused(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    // readUrls answers 200 with the receipt of every URL sent: another success, another number of entries, a rule for a URL
    // the bank sent canonical, a null entry, a receipt of another page or URL, a receipt lacking a field it must have, or one
    // holding more (the page's text: a receipt is never the page) is refused.
    [Theory]
    [InlineData(HttpStatusCode.Accepted, "page", "The platform answered readUrls with 202; the contract answers 200.")]
    [InlineData(HttpStatusCode.OK, "two", "The platform answered readUrls for another number of pages than asked.")]
    [InlineData(HttpStatusCode.OK, "rule", "The platform answered a rule for a URL sent canonical.")]
    [InlineData(HttpStatusCode.OK, "null", "The platform's document lacks a valid receipt.")]
    [InlineData(HttpStatusCode.OK, "other", "The platform answered with another page than the one asked for.")]
    [InlineData(HttpStatusCode.OK, "url", "The platform's document lacks a valid url.")]
    [InlineData(HttpStatusCode.OK, "fetched", "The platform's document lacks a valid fetchedAt.")]
    [InlineData(HttpStatusCode.OK, "problem", "The platform's document lacks a valid problem.")]
    [InlineData(HttpStatusCode.OK, "text", "The platform's answer is not the readUrls JSON (at $.pages[0].receipt.text).")]
    public async Task A_readUrls_answer_not_the_contract_s_is_refused(HttpStatusCode status, string entries, string message)
    {
        var body = entries switch
        {
            "page" => Receipts(PendingReceipt),
            "two" => Receipts(PendingReceipt, PendingReceipt),
            "rule" => """{"schemaVersion":2,"pages":[{"rule":"not http or https"}]}""",
            "null" => """{"schemaVersion":2,"pages":[null]}""",
            "other" => Receipts(PendingReceipt.Replace(PageId, new string('f', 64), StringComparison.Ordinal)),
            "url" => Receipts(PendingReceipt.Replace("case/7", "case/8", StringComparison.Ordinal)),
            "fetched" => Receipts(PendingReceipt.Replace("PENDING", "READ", StringComparison.Ordinal)),
            "problem" => Receipts(PendingReceipt.Replace("\"PENDING\"", "\"FAILED\",\"fetchedAt\":\"2026-12-05T00:00:00+00:00\"", StringComparison.Ordinal)),
            _ => Receipts(PendingReceipt.Replace("}", ",\"text\":\"被告張文華\"}", StringComparison.Ordinal)),
        };
        var platform = PlatformStub.Replying(status, body);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).SubmitOneAsync(Url, transient: false, TestContext.Current.CancellationToken));

        Assert.Equal(message, e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, false, "The platform answered 500.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, true, "The platform answered 503.")]
    public async Task A_server_error_is_the_platform_unavailable_on_both_operations(HttpStatusCode status, bool get, string message)
    {
        var client = Client(PlatformStub.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitOneAsync(Url, transient: false, ct));

        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable_and_an_unreachable_platform_too()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = Client(PlatformStub.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html"));
        var down = Client(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        Assert.EndsWith("the answer is not JSON.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => proxy.GetAsync(PageId, ct))).Message, StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => down.SubmitOneAsync(Url, transient: false, ct))).Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.TemporaryRedirect, true)]
    public async Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrls_is_one(HttpStatusCode status, bool get)
    {
        var client = Client(PlatformStub.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitOneAsync(Url, transient: false, ct));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }

    private const string Wang = """{"name":"張文華","kind":"PERSON"}""";

    // A page judgment as PageJudgments.JudgeAsync gives it is taken as it is (external-sources.md#page-judgment).
    [Theory]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang}],"version":"m:0123456789ab"}""", PageJudgmentStatus.Judged, PageCategory.Crime, PageTier.Key, 1)]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":true,"tier":"KEY","parties":[]}""", PageJudgmentStatus.Judged, PageCategory.ScamClaim, PageTier.Key, 0)]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":false,"tier":"REFERENCE","parties":[{wang}]}""", PageJudgmentStatus.Judged, PageCategory.ScamClaim, PageTier.Reference, 1)]
    [InlineData("""{"status":"JUDGED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[]}""", PageJudgmentStatus.Judged, PageCategory.None, PageTier.NotNegative, 0)]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":"m:0123456789ab"}""", PageJudgmentStatus.Unanswered, null, null, 0)]
    public async Task A_page_judgment_the_judgment_can_give_is_taken(string judgment, PageJudgmentStatus status, PageCategory? category, PageTier? tier, int parties)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document["judgment"] = WithVersion(judgment.Replace("{wang}", Wang, StringComparison.Ordinal));

        var page = await Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken);

        Assert.Equal((status, category, tier, parties), (page!.Judgment!.Status, page.Judgment.Category, page.Judgment.Tier, page.Judgment.Parties.Count));
    }

    // A judgment always comes from a judge with a version: a row that names none gets one, so it shows the rule it is for.
    private static JsonObject WithVersion(string judgment)
    {
        var node = JsonNode.Parse(judgment)!.AsObject();
        if (!node.ContainsKey("version")) node["version"] = "m:0123456789ab";
        return node;
    }

    // One row a rule: a judgment the judgment cannot have given refuses the whole answer, named by its path.
    [Theory]
    [InlineData("""{"status":"MAYBE","organised":false,"parties":[]}""", "judgment.status")]
    [InlineData("""{"organised":false,"parties":[]}""", "judgment.status")]
    [InlineData("""{"status":"JUDGED","organised":false,"tier":"KEY","parties":[]}""", "judgment.category")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"parties":[]}""", "judgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"REFERENCE","parties":[]}""", "judgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":true,"tier":"REFERENCE","parties":[]}""", "judgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":true,"tier":"KEY","parties":[]}""", "judgment.organised")]
    [InlineData("""{"status":"JUDGED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[{wang}]}""", "judgment.parties")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang31}]}""", "judgment.parties")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":" ","kind":"PERSON"}]}""", "judgment.parties[0].name")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{"name":"李四","kind":"PERSON"}]}""", "judgment.parties[1].name")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"張文華","kind":"COMPANY"}]}""", "judgment.parties[0].kind")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"張文華"}]}""", "judgment.parties[0].kind")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[null]}""", "judgment.parties[0]")]
    [InlineData("""{"status":"UNANSWERED","category":"CRIME","organised":false,"parties":[]}""", "$.document.judgment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"tier":"KEY","parties":[]}""", "$.document.judgment")]
    [InlineData("""{"status":"UNANSWERED","organised":true,"parties":[]}""", "$.document.judgment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[{wang}]}""", "$.document.judgment")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[],"version":null}""", "judgment.version")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[],"version":" "}""", "judgment.version")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":""}""", "judgment.version")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":"{long}"}""", "judgment.version")]
    public async Task A_page_judgment_the_judgment_cannot_give_refuses_the_answer(string judgment, string at)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document["judgment"] = WithVersion(judgment.Replace("{wang31}", string.Join(",", Enumerable.Repeat(Wang, 31)), StringComparison.Ordinal)
            .Replace("{wang}", Wang, StringComparison.Ordinal).Replace("{long}", new string('v', 201), StringComparison.Ordinal));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // A party given twice (same name and kind) is refused; the same name of another kind is two parties.
    [Theory]
    [InlineData("PERSON", "The platform's document holds no valid value at $.document.judgment.parties[1].")]
    [InlineData("FIRM", null)]
    public async Task A_party_given_twice_refuses_the_answer(string secondKind, string? message)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document["judgment"] = WithVersion($$"""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{{Wang}},{"name":"張文華","kind":"{{secondKind}}"}]}""");
        var client = Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString())));

        if (message is null) Assert.Equal(2, (await client.GetAsync(PageId, TestContext.Current.CancellationToken))!.Judgment!.Parties.Count);
        else Assert.Equal(message, (await Assert.ThrowsAsync<InvalidDataException>(() => client.GetAsync(PageId, TestContext.Current.CancellationToken))).Message);
    }

    [Fact]
    public async Task A_page_judgment_on_a_page_not_read_refuses_the_answer()
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"REFUSED","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        document["judgment"] = WithVersion("""{"status":"UNANSWERED","organised":false,"parties":[]}""");

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's document holds no valid value at $.document.judgment.", e.Message);
    }
}
