using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Pages;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Infra.Platform;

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

    private static string Answer(string document, int schemaVersion = 1) => $$"""{"schemaVersion":{{schemaVersion}},"document":{{document}}}""";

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
    public async Task ReadUrl_posts_only_the_url_and_a_traceparent_and_a_202_is_the_page_queued_without_the_job()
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
        Assert.Equal(["Accept", "traceparent"], request.Headers.Select(h => h.Key).Order(StringComparer.Ordinal));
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
    [InlineData("person", "readBy", "\"RULE_READ, MODEL_READ\"", "$.document.persons[0].readBy")]
    [InlineData("person", "stage", "4", "persons[].stage")]
    [InlineData("", "status", "1", "status")]
    [InlineData("", "publishedOnSource", "0", "$.document.publishedOnSource")]
    [InlineData("", "publishedOnSource", "\"TODAY\"", "$.document.publishedOnSource")]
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

    // The value checked is the value used: a property repeated refuses the answer, a key in another casing is not read.
    [Theory]
    [InlineData("\"readBy\":\"RULE_READ\",\"readBy\":\"MODEL_READ\"", true)]
    [InlineData("\"readBy\":\"RULE_READ\",\"ReadBy\":\"MODEL_READ\"", false)]
    [InlineData("\"ReadBy\":\"MODEL_READ\",\"readBy\":\"RULE_READ\"", false)]
    public async Task A_property_repeated_refuses_the_answer_and_a_key_in_another_casing_is_not_read(string pair, bool refused)
    {
        var json = Answer(ReadPage()).Replace("\"readBy\":\"RULE_READ\"", pair, StringComparison.Ordinal);
        var client = Client(Platform.Replying(HttpStatusCode.OK, json));
        var ct = TestContext.Current.CancellationToken;

        if (refused)
            Assert.Contains("is not the document JSON", (await Assert.ThrowsAsync<InvalidDataException>(() => client.GetAsync(PageId, ct))).Message, StringComparison.Ordinal);
        else
            Assert.Equal(PersonReadBy.RuleRead, Assert.Single((await client.GetAsync(PageId, ct))!.Persons!).ReadBy);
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
    [InlineData("""{"schemaVersion":2,"document":{}}""", "schemaVersion 2")]
    [InlineData("""{"document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":1}""", "lacks a valid document")]
    [InlineData("""{"schemaVersion":1,"document":{"url":"x"}}""", "lacks a valid pageId")]
    [InlineData("""{"schemaVersion":1,"document":{"pageId":"0000000000000000000000000000000000000000000000000000000000000000","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "another page than the one asked for")]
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
    [InlineData(HttpStatusCode.TooManyRequests, false, "The platform answered 429.")]
    [InlineData(HttpStatusCode.RequestTimeout, true, "The platform answered 408.")]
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
    [InlineData(HttpStatusCode.Found, false)]
    public async Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrl_is_one(HttpStatusCode status, bool get)
    {
        var client = Client(Platform.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitAsync(Url, ct));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }
}
