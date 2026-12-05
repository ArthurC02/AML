using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Infra.Platform;

namespace Aml.Tests.Unit.Platform;

/// <summary>
/// The bank side's client of readText (platform-contract.md): one POST /v1/readings with only the requests' texts and names,
/// readings mapped back by position, a newer schemaVersion or another count refused, the platform's unavailability
/// (unreachable, past the timeout, 5xx, 408, 429) one exception, a refusal of the request (4xx) another, and the caller's
/// cancellation passed through.
/// </summary>
public class PlatformNewsStageReadingsTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static NewsStageReading Reading(LegalStage stage) => new(stage, null, [], null, new AmlRelevanceStated(false, false, false));

    private static readonly NewsStageRequest[] Requests =
    [
        new("P-2", ["Prosecutors indicted Chang Wen-hua.", "A court heard the case."], ["Chang Wen-hua"]),
        new("P-1", ["Chang Wen-hua was convicted."], ["Chang Wen-hua", "CHANG WEN HUA"]),
    ];

    private static string Answer(int schemaVersion, params NewsStageReading[] readings) =>
        JsonSerializer.Serialize(new { schemaVersion, readings }, CaseJson.Options);

    /// <summary>Answers each request with the reply given, and keeps the request as sent.</summary>
    private sealed class Platform(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];

        public static Platform Replying(HttpStatusCode status, string body = "", string mediaType = "application/json") =>
            new((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) }));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return await reply(request, cancellationToken);
        }
    }

    private static PlatformNewsStageReadings Client(Platform platform, TimeProvider? clock = null, Action<int, int?, TimeSpan>? observe = null) =>
        new(new HttpClient(platform) { BaseAddress = new Uri("http://platform.test/") }, Timeout, clock ?? new ManualTimeProvider(T0), observe);

    [Fact]
    public async Task One_post_carries_only_the_texts_and_names_and_a_traceparent_without_baggage()
    {
        var ct = TestContext.Current.CancellationToken;
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(1, Reading(LegalStage.Indicted), Reading(LegalStage.Convicted)));
        using var source = new ActivitySource("platform-client-test");
        using var listener = new ActivityListener { ShouldListenTo = s => s == source, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("analysis")!;
        activity.SetBaggage("aml.case_id", "c-1").SetTag("aml.case_id", "c-1");

        await Client(platform).ReadAsync(Requests, ct);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/readings"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal("""{"items":[{"texts":["Prosecutors indicted Chang Wen-hua.","A court heard the case."],"names":["Chang Wen-hua"]},{"texts":["Chang Wen-hua was convicted."],"names":["Chang Wen-hua","CHANG WEN HUA"]}]}""", body);
        Assert.Equal(["Accept", "traceparent"], request.Headers.Select(h => h.Key).Order(StringComparer.Ordinal));
        Assert.Equal(activity.Id, request.Headers.GetValues("traceparent").Single());
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.Equal(("application/json", "application/json"), (request.Headers.Accept.Single().MediaType, request.Content.Headers.ContentType!.MediaType));
    }

    [Fact]
    public async Task The_readings_are_matched_to_the_requests_by_position_and_each_call_is_observed()
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(int, int?)>();
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(1, Reading(LegalStage.Indicted), Reading(LegalStage.Convicted)));

        var readings = await Client(platform, observe: (items, status, _) => observed.Add((items, status))).ReadAsync(Requests, ct);

        Assert.Equal((LegalStage.Indicted, LegalStage.Convicted), (readings["P-2"].Stage, readings["P-1"].Stage));
        Assert.Equal([(2, (int?)200)], observed);
    }

    [Fact]
    public async Task No_request_asks_nothing()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(1));

        Assert.Empty(await Client(platform).ReadAsync([], TestContext.Current.CancellationToken));
        Assert.Empty(platform.Sent);
    }

    [Theory]
    [InlineData(2, 2, "schemaVersion 2")]
    [InlineData(0, 2, "no valid schemaVersion")]
    [InlineData(1, 1, "1 readings for 2 items")]
    [InlineData(1, 3, "3 readings for 2 items")]
    public async Task An_answer_of_another_schema_or_count_is_refused(int schemaVersion, int count, string message)
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(schemaVersion, [.. Enumerable.Repeat(Reading(LegalStage.Indicted), count)]));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    private const string FullRow = """{"stage":"CONVICTED","basis":"STAGE_KEYWORD","reasonCodes":["STAGE_READERS_DISAGREE"],"stageReaders":[{"reader":"rules","stage":"CONVICTED"},{"reader":"llm"}],"relevance":{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":true,"namedInNonPredicateConduct":false}}""";

    private static string Rows(string second) => $$"""{"schemaVersion":1,"readings":[{{FullRow}},{{second}}]}""";

    [Fact]
    public async Task A_full_answer_on_the_wire_maps_every_field()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(FullRow));

        var reading = (await Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken))["P-1"];

        Assert.Equal((LegalStage.Convicted, "STAGE_KEYWORD", "STAGE_READERS_DISAGREE", new AmlRelevanceStated(true, true, false)),
            (reading.Stage, reading.Basis, Assert.Single(reading.ReasonCodes), reading.Relevance));
        Assert.Equal([("rules", (LegalStage?)LegalStage.Convicted), ("llm", null)], reading.StageReaders!.Select(r => (r.Reader, r.Stage)));
    }

    // A reading that omits a mandatory field would read as a default (stage UNKNOWN, relevance false): the whole answer is refused.
    [Theory]
    [InlineData("stage", null, "stage")]
    [InlineData("stage", "\"PAROLED\"", "stage")]
    [InlineData("stage", "2", "stage")]
    [InlineData("reasonCodes", null, "reasonCodes")]
    [InlineData("relevance", null, "relevance")]
    [InlineData("relevance", """{"datelineStatesJurisdiction":true,"namedInNonPredicateConduct":false}""", "relevance.mentionsPredicateOffence")]
    [InlineData("relevance", """{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":"yes","namedInNonPredicateConduct":false}""", "relevance.mentionsPredicateOffence")]
    [InlineData("stageReaders", """[{"reader":"rules","stage":"CONVICTED"},{"stage":"CONVICTED"}]""", "stageReaders[].reader")]
    public async Task A_reading_without_a_mandatory_field_refuses_the_answer(string property, string? value, string field)
    {
        var row = System.Text.Json.Nodes.JsonNode.Parse(FullRow)!.AsObject();
        row.Remove(property);
        if (value is not null) row[property] = System.Text.Json.Nodes.JsonNode.Parse(value);
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Equal($"Reading 1 of the platform's answer lacks a valid {field}.", e.Message);
    }

    // What the outer shape allows but the contract does not, read with the documents' strict reading (PlatformCall.Wire): an
    // enum other than exactly one of its names, a null or other entry in a list of strings, a property given twice. A key in
    // another casing is not read: the value checked is the value used.
    [Theory]
    [InlineData("""{"reader":"rules","stage":3}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"3"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"PAROLED"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED, INDICTED"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"convicted"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED","stage":"INDICTED"}""", "$.readings[1].stageReaders[0]")]
    public async Task A_reader_s_value_the_contract_does_not_allow_refuses_the_answer(string reader, string at)
    {
        var row = System.Text.Json.Nodes.JsonNode.Parse(FullRow)!.AsObject();
        row.Remove("stageReaders");
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""[null]""", "$.readings[1].reasonCodes[0]")]
    [InlineData("""["STAGE_READERS_DISAGREE",7]""", "$.readings[1].reasonCodes[1]")]
    public async Task A_reason_code_list_with_another_entry_refuses_the_answer(string codes, string at)
    {
        var row = System.Text.Json.Nodes.JsonNode.Parse(FullRow)!.AsObject();
        row["reasonCodes"] = System.Text.Json.Nodes.JsonNode.Parse(codes);
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_in_another_casing_is_not_read_as_the_value_checked()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(FullRow.Replace("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"CONVICTED\",\"Stage\":\"ACQUITTED\",\"basis\"", StringComparison.Ordinal)));

        var reading = (await Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken))["P-1"];

        Assert.Equal(LegalStage.Convicted, reading.Stage);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_server_error_is_the_platform_unavailable(HttpStatusCode status)
    {
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(Platform.Replying(status)).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform answered {(int)status}.", e.Message);
    }

    // Something between the hosts answered 200 with a page of its own: not the platform's answer, so not a defect.
    [Theory]
    [InlineData("text/html", "<html><body>Proxy</body></html>", "the answer is not JSON")]
    [InlineData("text/plain", "{\"schemaVersion\":1,\"readings\":[]}", "the answer is not JSON")]
    [InlineData("application/json", "<html><body>Proxy</body></html>", "the answer does not parse as JSON")]
    [InlineData("application/json", "{\"schemaVersion\":1,", "the answer does not parse as JSON")]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable(string mediaType, string body, string message)
    {
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, body, mediaType)).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.EndsWith(message + ".", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JSON_of_another_shape_is_a_defect_not_unavailability()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, """{"schemaVersion":1,"readings":"none"}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_handler_propagates_no_header_and_follows_no_redirect()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(PlatformNewsStageReadings.Handler());

        Assert.IsType(DistributedContextPropagator.CreateNoOutputPropagator().GetType(), handler.ActivityHeadersPropagator);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    [InlineData(HttpStatusCode.Found)]
    public async Task A_refused_request_is_a_defect_of_the_client_not_unavailability(HttpStatusCode status)
    {
        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() =>
            Client(Platform.Replying(status)).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }

    [Fact]
    public async Task A_platform_that_cannot_be_reached_is_unavailable()
    {
        var platform = new Platform((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).ReadAsync(Requests, TestContext.Current.CancellationToken));

        Assert.Equal("The platform could not be reached (ConnectionError).", e.Message);
    }

    [Fact]
    public async Task A_platform_silent_past_the_timeout_is_unavailable()
    {
        var clock = new ManualTimeProvider(T0);
        var observed = new List<(int?, TimeSpan)>();
        var platform = new Platform(async (_, ct) =>
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var read = Client(platform, clock, (_, status, elapsed) => observed.Add((status, elapsed))).ReadAsync(Requests, TestContext.Current.CancellationToken);
        clock.Advance(Timeout - TimeSpan.FromSeconds(1));
        Assert.False(read.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => read);
        Assert.Equal("The platform did not answer within the timeout.", e.Message);
        Assert.Equal([((int?)null, Timeout)], observed);
    }

    [Fact]
    public async Task The_caller_s_cancellation_cancels_the_request_and_throws_as_a_cancellation()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var platform = new Platform(async (_, ct) =>
        {
            sent.TrySetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var read = Client(platform).ReadAsync(Requests, cts.Token);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }
}
