using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Pages;
using Aml.Core.PublicText;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Infra.Platform;
using Aml.Services;

namespace Aml.Tests.Unit.Platform;

/// <summary>
/// The bank side's client of readUrl and getDocument (platform-contract.md): only the URL in the body of POST /v1/documents and
/// only the page id in the path of GET /v1/documents/{pageId}; 200, 202 and 404 mapped; every answer checked before use, a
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

    private static readonly string PendingPage =
        $$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00","jobId":"j-1","batchId":"b-1"}""";

    private static string Answer(string document, int schemaVersion = 2) => $$"""{"schemaVersion":{{schemaVersion}},"document":{{document}}}""";

    /// <summary>Answers each request with the reply given, and keeps the request as sent.</summary>
    private sealed class Platform(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string? Body)> Sent { get; } = [];

        public static Platform Replying(HttpStatusCode status, string body = "", string mediaType = "application/json") =>
            new(_ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent.Add((request, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return reply(request);
        }
    }

    private static PlatformDocuments Client(Platform platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(new HttpClient(platform) { BaseAddress = new Uri("http://platform.test/") }, TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), observe);

    [Fact]
    public async Task ReadUrl_posts_only_the_url_without_trace_context_and_a_202_is_the_page_queued_without_the_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var platform = Platform.Replying(HttpStatusCode.Accepted, Answer(PendingPage));
        using var source = new ActivitySource("platform-documents-test");
        using var listener = new ActivityListener { ShouldListenTo = s => s == source, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("submit")!;
        activity.SetBaggage("aml.case_id", "c-1");

        var (page, queued) = await Client(platform).SubmitAsync(Url, ct);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal($$"""{"url":"{{Url}}"}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.True(queued);
        Assert.Equal((PageId, Url, PageStatus.Pending, T0, (string?)null, (string?)null), (page.PageId, page.Url, page.Status, page.RequestedAt, page.JobId, page.BatchId));
    }

    [Fact]
    public async Task ReadUrl_answered_200_is_the_page_as_stored_not_queued()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(ReadPage()));

        var (page, queued) = await Client(platform).SubmitAsync(Url, TestContext.Current.CancellationToken);

        Assert.False(queued);
        Assert.Equal((PageStatus.Read, Hash, (string?)null, (string?)null), (page.Status, page.ContentHash, page.JobId, page.BatchId));
        Assert.Equal(((PartialDate?)new PartialDate(2026, 12, 4), (PublicationSource?)PublicationSource.Metadata), (page.PublishedOn, page.PublishedOnSource));
        var person = Assert.Single(page.Persons!);
        Assert.Equal(($"WEB:{PageId}-1", "張文華", LegalStage.Indicted, PersonReadBy.RuleRead), (person.ProfileKey, person.Name, person.Stage, person.ReadBy));
    }

    [Fact]
    public async Task GetDocument_sends_only_the_page_id_in_the_path_and_is_observed()
    {
        var observed = new List<(string, int?)>();
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(ReadPage()));

        var page = await Client(platform, (operation, status, _) => observed.Add((operation, status))).GetAsync(PageId, TestContext.Current.CancellationToken);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Get, $"http://platform.test/v1/documents/{PageId}", (string?)null), (request.Method, request.RequestUri!.AbsoluteUri, body));
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal((PageStatus.Read, (string?)null), (page!.Status, page.JobId));
        Assert.Equal([("getDocument", (int?)200)], observed);
    }

    [Fact]
    public async Task GetDocument_answered_404_is_no_such_page()
    {
        var platform = Platform.Replying(HttpStatusCode.NotFound, """{"type":"/api/codes/NOT_FOUND"}""", "application/problem+json");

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
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(ReadPage()));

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
            Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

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
            Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // The value checked is the value used: a property repeated refuses the answer, and so does a key in another casing (a
    // property the wire type does not have), so neither can be read silently.
    [Theory]
    [InlineData("\"readBy\":\"RULE_READ\",\"readBy\":\"MODEL_READ\"", "$.document.persons[0].readBy")]
    public async Task A_property_repeated_or_in_another_casing_refuses_the_answer(string pair, string at)
    {
        var json = Answer(ReadPage()).Replace("\"readBy\":\"RULE_READ\"", pair, StringComparison.Ordinal);
        var client = Client(Platform.Replying(HttpStatusCode.OK, json));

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
            Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's document lacks a valid publishedOn.", e.Message);
    }

    [Fact]
    public async Task A_read_page_without_a_publication_date_maps_with_its_source_MISSING()
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document.Remove("publishedOn");
        document["publishedOnSource"] = "MISSING";

        var page = await Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken);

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
        return JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(page, Aml.Core.Cases.CaseJson.Options))!.AsObject();
    }

    private static Task<PageRecord?> GetRich(JsonObject document) =>
        Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken);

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

    /// <summary>Holds every answer until the clock has passed it by <paramref name="delay"/>.</summary>
    private sealed class Slow(ManualTimeProvider clock, TimeSpan delay, string body) : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var held = Task.Delay(delay, clock, cancellationToken); // its timer set before the call is counted
            Interlocked.Increment(ref Calls);
            await held;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    // One overall bound for the pages of one Case or batch: three pages at 50 s each pass the 120 s timeout on the third.
    [Fact]
    public async Task The_pages_of_one_request_are_read_one_after_another_under_one_overall_timeout()
    {
        var clock = new ManualTimeProvider(T0);
        var platform = new Slow(clock, TimeSpan.FromSeconds(50), Answer(ReadPage()));
        var client = new PlatformDocuments(new HttpClient(platform) { BaseAddress = new Uri("http://platform.test/") }, TimeSpan.FromSeconds(120), clock);

        var reading = client.GetAllAsync([PageId, PageId, PageId], TestContext.Current.CancellationToken);
        for (var call = 1; call <= 3; call++)
        {
            while (Volatile.Read(ref platform.Calls) < call && !reading.IsCompleted) await Task.Yield();
            Assert.False(reading.IsCompleted);
            Assert.Equal(call, Volatile.Read(ref platform.Calls)); // one at a time
            clock.Advance(TimeSpan.FromSeconds(call < 3 ? 50 : 20));
        }

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => reading);
        Assert.Equal("The platform did not answer for the named pages within the timeout.", e.Message);
        Assert.Equal(3, platform.Calls);
    }

    [Fact]
    public async Task The_pages_of_one_request_within_the_timeout_come_back_in_order_with_null_for_none()
    {
        var platform = new Platform(r => r.RequestUri!.AbsolutePath.EndsWith(PageId, StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer(ReadPage()), Encoding.UTF8, "application/json") }
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        // An unknown page (the platform's 404), the page's id in the earlier 16-digit form (no page id: nothing sent), the page.
        var pages = await Client(platform).GetAllAsync([new string('0', 64), PageId[..16], PageId], TestContext.Current.CancellationToken);

        Assert.Equal([null, null, PageId], pages.Select(p => p?.PageId));
        Assert.Equal(2, platform.Sent.Count);
    }

    // A Case naming two pages, the platform failing on the second: the pinning fails as a whole (PLATFORM_UNAVAILABLE), and
    // the first page, already read, is not pinned on its own.
    [Fact]
    public async Task A_platform_failing_in_the_middle_of_pinning_pins_nothing()
    {
        var other = new string('f', 64);
        var platform = new Platform(r => r.RequestUri!.AbsolutePath.EndsWith(PageId, StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer(ReadPage()), Encoding.UTF8, "application/json") }
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).PinAsync([PageId, other], TestContext.Current.CancellationToken));

        Assert.Equal([$"/v1/documents/{PageId}", $"/v1/documents/{other}"], platform.Sent.Select(s => s.Request.RequestUri!.AbsolutePath));
    }

    [Theory]
    [InlineData("REFUSED", "problem", "problem")]
    [InlineData("FAILED", "problem", "problem")]
    [InlineData("FAILED", "fetchedAt", "fetchedAt")]
    public async Task A_page_not_read_without_its_problem_or_fetch_time_refuses_the_answer(string status, string property, string field)
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        var whole = (await Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken))!;
        Assert.Equal((Enum.Parse<PageStatus>(status, ignoreCase: true), "ROBOTS_DISALLOWED"), (whole.Status, whole.Problem));
        document.Remove(property);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {field}.", e.Message);
    }

    [Theory]
    [InlineData("""{"schemaVersion":3,"document":{}}""", "schemaVersion 3")]
    [InlineData("""{"schemaVersion":1,"document":{}}""", "no valid schemaVersion")] // the shape before the page judgment
    [InlineData("""{"document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":2}""", "lacks a valid document")]
    [InlineData("""{"schemaVersion":2,"document":{"url":"x"}}""", "lacks a valid pageId")]
    [InlineData("""{"schemaVersion":2,"document":{"pageId":"0000000000000000000000000000000000000000000000000000000000000000","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "another page than the one asked for")]
    public async Task An_answer_of_another_schema_or_page_is_refused(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, answer)).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, false, "The platform answered 200 with a page still PENDING.")]
    [InlineData(HttpStatusCode.Accepted, true, "The platform answered 202 with a page that is not PENDING.")]
    [InlineData(HttpStatusCode.Created, false, "The platform answered readUrl with 201; the contract answers 200 or 202.")]
    public async Task ReadUrl_whose_status_and_page_disagree_is_refused(HttpStatusCode status, bool read, string message)
    {
        var platform = Platform.Replying(status, Answer(read ? ReadPage() : PendingPage));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).SubmitAsync(Url, TestContext.Current.CancellationToken));

        Assert.Equal(message, e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, false, "The platform answered 500.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, true, "The platform answered 503.")]
    public async Task A_server_error_is_the_platform_unavailable_on_both_operations(HttpStatusCode status, bool get, string message)
    {
        var client = Client(Platform.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitAsync(Url, ct));

        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable_and_an_unreachable_platform_too()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = Client(Platform.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html"));
        var down = Client(new Platform(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        Assert.EndsWith("the answer is not JSON.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => proxy.GetAsync(PageId, ct))).Message, StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => down.SubmitAsync(Url, ct))).Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.TemporaryRedirect, true)]
    public async Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrl_is_one(HttpStatusCode status, bool get)
    {
        var client = Client(Platform.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitAsync(Url, ct));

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

        var page = await Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken);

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
            Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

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
        var client = Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString())));

        if (message is null) Assert.Equal(2, (await client.GetAsync(PageId, TestContext.Current.CancellationToken))!.Judgment!.Parties.Count);
        else Assert.Equal(message, (await Assert.ThrowsAsync<InvalidDataException>(() => client.GetAsync(PageId, TestContext.Current.CancellationToken))).Message);
    }

    [Fact]
    public async Task A_page_judgment_on_a_page_not_read_refuses_the_answer()
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"REFUSED","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        document["judgment"] = WithVersion("""{"status":"UNANSWERED","organised":false,"parties":[]}""");

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, Answer(document.ToJsonString()))).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's document holds no valid value at $.document.judgment.", e.Message);
    }
}
