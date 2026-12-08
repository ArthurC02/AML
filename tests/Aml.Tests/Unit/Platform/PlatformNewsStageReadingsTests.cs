using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.PublicText;
using Aml.Core.Subjects;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Infra.Platform;

namespace Aml.Tests.Unit.Platform;

/// <summary>
/// The bank side's client of readText (platform-contract.md): one POST /v1/readings with only the requests' texts, names,
/// publication dates and the analysis date, readings and digests mapped back by position, another schemaVersion or count
/// refused, every digest read strictly and its quotes checked against the texts sent, the platform's unavailability
/// (unreachable, past the timeout, 5xx, 408, 429) one exception, a refusal of the request (4xx) another, and the caller's
/// cancellation passed through.
/// </summary>
public class PlatformNewsStageReadingsTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    private static NewsStageReading Reading(LegalStage stage) => new(stage, null, [], null, new AmlRelevanceStated(false, false, false));

    private static readonly NewsStageRequest[] Requests =
    [
        new("P-2", ["Prosecutors indicted Chang Wen-hua.", "A court heard the case."], ["Chang Wen-hua"]),
        new("P-1", ["Chang Wen-hua was convicted."], ["Chang Wen-hua", "CHANG WEN HUA"]),
    ];

    private static readonly NewsDigestReading Empty = new([], []);

    // One empty digest per text sent.
    private static NewsDigestReading[][] Digests(IReadOnlyList<NewsStageRequest> requests) => [.. requests.Select(r => r.Texts.Select(_ => Empty).ToArray())];

    private static string Answer(int schemaVersion, params NewsStageReading[] readings) =>
        JsonSerializer.Serialize(new { schemaVersion, readings, digests = Digests(Requests) }, CaseJson.Options);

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
    public async Task One_post_carries_only_the_texts_names_dates_and_analysis_date_and_no_trace_context()
    {
        var ct = TestContext.Current.CancellationToken;
        NewsStageRequest[] requests =
        [
            Requests[0] with { PublishedOn = [new PartialDate(2026, 5, 20), null] },
            Requests[1] with { PublishedOn = [null], DigestOnly = true },
        ];
        var platform = Platform.Replying(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { schemaVersion = 2, readings = new[] { Reading(LegalStage.Indicted), null }, digests = Digests(requests) }, CaseJson.Options));
        using var source = new ActivitySource("platform-client-test");
        using var listener = new ActivityListener { ShouldListenTo = s => s == source, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("analysis")!;
        activity.SetBaggage("aml.case_id", "c-1").SetTag("aml.case_id", "c-1");

        await Client(platform).ReadAsync(requests, AsOf, ct);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/readings"), (request.Method, request.RequestUri!.AbsoluteUri));
        // A list of dates none of which is known is left out, as is digestOnly when false.
        var date = JsonSerializer.Serialize(new PartialDate(2026, 5, 20), CaseJson.Options); // the date as the Case writes it
        Assert.Equal($$"""{"items":[{"texts":["Prosecutors indicted Chang Wen-hua.","A court heard the case."],"names":["Chang Wen-hua"],"publishedOn":[{{date}},null]},"""
            + """{"texts":["Chang Wen-hua was convicted."],"names":["Chang Wen-hua","CHANG WEN HUA"],"digestOnly":true}],"asOf":"2026-12-05"}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.Equal(("application/json", "application/json"), (request.Headers.Accept.Single().MediaType, request.Content.Headers.ContentType!.MediaType));
    }

    [Fact]
    public async Task The_readings_and_digests_are_matched_to_the_requests_by_position_and_each_call_is_observed()
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(int, int?)>();
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(2, Reading(LegalStage.Indicted), Reading(LegalStage.Convicted)));

        var readings = await Client(platform, observe: (items, status, _) => observed.Add((items, status))).ReadAsync(Requests, AsOf, ct);

        Assert.Equal((LegalStage.Indicted, LegalStage.Convicted), (readings["P-2"].Stage!.Stage, readings["P-1"].Stage!.Stage));
        Assert.Equal((2, 1), (readings["P-2"].Digests!.Count, readings["P-1"].Digests!.Count));
        Assert.Equal([(2, (int?)200)], observed);
    }

    [Fact]
    public async Task No_request_asks_nothing()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(2));

        Assert.Empty(await Client(platform).ReadAsync([], AsOf, TestContext.Current.CancellationToken));
        Assert.Empty(platform.Sent);
    }

    [Theory]
    [InlineData(3, 2, "schemaVersion 3")]
    [InlineData(1, 2, "no valid schemaVersion")]
    [InlineData(0, 2, "no valid schemaVersion")]
    [InlineData(2, 1, "1 readings and 2 digest lists for 2 items")]
    [InlineData(2, 3, "3 readings and 2 digest lists for 2 items")]
    public async Task An_answer_of_another_schema_or_count_is_refused(int schemaVersion, int count, string message)
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Answer(schemaVersion, [.. Enumerable.Repeat(Reading(LegalStage.Indicted), count)]));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    private const string FullRow = """{"stage":"CONVICTED","basis":"STAGE_KEYWORD","reasonCodes":["STAGE_READERS_DISAGREE"],"stageReaders":[{"reader":"rules","stage":"CONVICTED"},{"reader":"llm"}],"relevance":{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":true,"namedInNonPredicateConduct":false}}""";

    private const string EmptyDigest = """{"people":[],"events":[]}""";

    // The digest of P-1's one text with every field: a person with an identifier, an event of the rules, and a model's
    // entity with an event; its quotes are the text itself (the event's cut at its limit with an ellipsis).
    private const string FullDigest = """{"people":[{"name":"Chang Wen-hua","match":"PROFILE_NAME","roles":[],"party":"SUSPECT","mentions":1,"identifiers":[{"kind":"GENDER","text":"男"}]}]"""
        + ""","events":[{"type":"CONVICTION","certainty":"STATED","source":"MEDIA","actor":"Chang Wen-hua","actorMatch":"PROFILE_NAME","dateValue":{"year":2026,"month":5},"offences":[],"offenceCategories":[],"final":false,"quote":"Chang Wen-hua was…"}]"""
        + ""","model":{"version":"ner:test ev:test","entities":[{"name":"Chang Wen-hua","otherForms":[],"organisation":false,"profileName":true,"mentions":1,"events":[{"type":"CONVICTION","certainty":"STATED","probability":0.91,"quote":"Chang Wen-hua was convicted."}],"identifiers":[]}]}}""";

    private static string Rows(string second, string digest = FullDigest) =>
        $$"""{"schemaVersion":2,"readings":[{{FullRow}},{{second}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[{{digest}}]]}""";

    [Fact]
    public async Task A_full_answer_on_the_wire_maps_every_field()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(FullRow));

        var read = (await Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken))["P-1"];

        var reading = read.Stage!;
        Assert.Equal((LegalStage.Convicted, "STAGE_KEYWORD", "STAGE_READERS_DISAGREE", new AmlRelevanceStated(true, true, false)),
            (reading.Stage, reading.Basis, Assert.Single(reading.ReasonCodes), reading.Relevance));
        Assert.Equal([("rules", (LegalStage?)LegalStage.Convicted), ("llm", null)], reading.StageReaders!.Select(r => (r.Reader, r.Stage)));
        var digest = Assert.Single(read.Digests!);
        var person = Assert.Single(digest.People);
        Assert.Equal(("Chang Wen-hua", NewsMatch.ProfileName, NewsParty.Suspect, 1, NewsIdentifierKind.Gender, "男"),
            (person.Name, person.Match, person.Party, person.Mentions, Assert.Single(person.Identifiers).Kind, person.Identifiers[0].Text));
        var e = Assert.Single(digest.Events);
        Assert.Equal((NewsEventType.Conviction, NewsCertainty.Stated, NewsSource.Media, "Chang Wen-hua", (PartialDate?)new PartialDate(2026, 5), false, "Chang Wen-hua was…"),
            (e.Type, e.Certainty, e.Source, e.Actor, e.DateValue, e.Final, e.Quote));
        var entity = Assert.Single(digest.Model!.Entities);
        Assert.Equal(("ner:test ev:test", "Chang Wen-hua", true, 0.91, "Chang Wen-hua was convicted."),
            (digest.Model.Version, entity.Name, entity.ProfileName, Assert.Single(entity.Events).Probability, entity.Events[0].Quote));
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
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row.Remove(property);
        if (value is not null) row[property] = JsonNode.Parse(value);
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal($"Reading 1 of the platform's answer lacks a valid {field}.", e.Message);
    }

    // What the outer shape allows but the contract does not, read with the documents' strict reading (PlatformCall.Wire): an
    // enum other than exactly one of its names, a null or other entry in a list of strings, a property given twice (also in
    // another casing, below).
    [Theory]
    [InlineData("""{"reader":"rules","stage":3}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"3"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"PAROLED"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED, INDICTED"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"convicted"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED","stage":"INDICTED"}""", "$.readings[1].stageReaders[0]")]
    public async Task A_reader_s_value_the_contract_does_not_allow_refuses_the_answer(string reader, string at)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row.Remove("stageReaders");
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // What a stage reading cannot have given for the texts sent (item 1: "Chang Wen-hua was convicted."): a quote marked as
    // in the text that is not, an item number outside the texts, a reader, basis, pattern, outcome or reason code outside
    // its known set. A quote marked as not in the text is the reader's own and passes as it is.
    [Theory]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was acquitted","quoteInText":true}""", "$.readings[1].stageReaders[0].quote")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quoteInText":true}""", "$.readings[1].stageReaders[0].quote")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","item":2}""", "$.readings[1].stageReaders[0].item")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","item":0}""", "$.readings[1].stageReaders[0].item")]
    [InlineData("""{"reader":"oracle","stage":"CONVICTED"}""", "$.readings[1].stageReaders[0].reader")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED","basis":"MADE_UP"}""", "$.readings[1].stageReaders[0].basis")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","pattern":"MADE_UP"}""", "$.readings[1].stageReaders[0].pattern")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","outcome":"STAGE_KEYWORD"}""", "$.readings[1].stageReaders[0].outcome")]
    public async Task A_stage_reader_the_reading_cannot_have_given_refuses_the_answer(string reader, string at)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row.Remove("stageReaders");
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"Chang  Wen-hua was convicted","quoteInText":true}""")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was acquitted","quoteInText":false}""")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","quote":"Chang Wen-hua…convicted","quoteInText":true,"pattern":"CLASSIFIER_LLM","outcome":"CONFIRMED"}""")]
    // The last item of the texts, its quote checked in that text.
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","quoteInText":true,"item":1}""")]
    public async Task A_stage_reader_the_reading_can_give_is_read(string reader)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row.Remove("stageReaders");
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var read = await Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken);

        Assert.Single(read["P-1"].Stage!.StageReaders!);
    }

    [Theory]
    [InlineData("""["MADE_UP"]""", "$.readings[1].reasonCodes[0]")]
    [InlineData("""["STAGE_READERS_DISAGREE","PAGE_STAGE_NOT_READ"]""", "$.readings[1].reasonCodes[1]")]
    [InlineData("""[null]""", "$.readings[1].reasonCodes[0]")]
    [InlineData("""["STAGE_READERS_DISAGREE",7]""", "$.readings[1].reasonCodes[1]")]
    public async Task A_reason_code_list_with_another_entry_refuses_the_answer(string codes, string at)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row["reasonCodes"] = JsonNode.Parse(codes);
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_given_again_in_another_casing_refuses_the_answer()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(FullRow.Replace("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"CONVICTED\",\"Stage\":\"ACQUITTED\",\"basis\"", StringComparison.Ordinal)));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's answer lacks a valid $.readings[1].stage.", e.Message);
    }

    /// <summary>
    /// One row per rule a digest is read by (platform-contract.md#operations): exact-name enums, no duplicate or case-variant key,
    /// no null list entry, every mandatory field of a digest, a person, an event, an identifier, a model's entity and its event,
    /// a date its type can hold, and every quote the text sent at that place (in its reading fold). Each refuses the whole answer.
    /// </summary>
    [Theory]
    [InlineData("\"type\":\"CONVICTION\"", "\"type\":\"conviction\"", "$.digests[1][0].events[0].type")]
    [InlineData("\"final\":false", "\"final\":false,\"final\":true", "$.digests[1][0].events[0]")]
    [InlineData("\"final\":false", "\"final\":false,\"Final\":true", "$.digests[1][0].events[0].final")]
    [InlineData("\"roles\":[]", "\"roles\":[null]", "$.digests[1][0].people[0].roles[0]")]
    [InlineData("\"people\":[{", "\"people\":[null,{", "$.digests[1][0].people[0]")]
    [InlineData("\"match\":\"PROFILE_NAME\",", "", "$.digests[1][0].people[0].match")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"identifiers\":[{", "$.digests[1][0].people[0].mentions")]
    [InlineData("{\"kind\":\"GENDER\",", "{", "$.digests[1][0].people[0].identifiers[0].kind")]
    [InlineData(",\"final\":false", "", "$.digests[1][0].events[0].final")]
    [InlineData("\"certainty\":\"STATED\",\"source\"", "\"source\"", "$.digests[1][0].events[0].certainty")]
    [InlineData(",\"quote\":\"Chang Wen-hua was…\"", "", "$.digests[1][0].events[0].quote")]
    [InlineData("\"offences\":[],", "", "$.digests[1][0].events[0].offences")]
    [InlineData("\"organisation\":false,", "", "$.digests[1][0].model.entities[0].organisation")]
    [InlineData("\"probability\":0.91,", "", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("\"version\":\"ner:test ev:test\",", "", "$.digests[1][0].model.version")]
    [InlineData("\"month\":5", "\"month\":13", "a value out of its range")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted.\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"\"", "$.digests[1][0].events[0].quote")]
    // A quote whose last character is off, an ellipsis alone, an ellipsis after a part the text does not hold.
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua wasX\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"…\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted…\"", "$.digests[1][0].events[0].quote")]
    // An entity name not written, beside a written form whose masked form is another name.
    [InlineData("{\"name\":\"Chang Wen-hua\",\"otherForms\":[]", "{\"name\":\"Wang Da-ming\",\"otherForms\":[\"Chang Wen-hua\"]", "$.digests[1][0].model.entities[0].name")]
    [InlineData("\"quote\":\"Chang Wen-hua was convicted.\"", "\"quote\":\"Chang Wen-hua was fined.\"", "$.digests[1][0].model.entities[0].events[0].quote")]
    // Numbers are JSON numbers, never quoted numerals.
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":\"1\",\"identifiers\":[{", "$.digests[1][0].people[0].mentions")]
    [InlineData("\"probability\":0.91", "\"probability\":\"0.91\"", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("\"month\":5", "\"month\":\"5\"", "$.digests[1][0].events[0].dateValue.month")]
    // A property the wire type does not have, a lone optional key in another casing included, is never read as absent.
    [InlineData("\"model\":{", "\"Model\":{", "$.digests[1][0]")]
    [InlineData(",\"final\":false", ",\"final\":false,\"weight\":2", "$.digests[1][0].events[0]")]
    // Ranges: every person and entity is read from at least one mention; a probability is within [0, 1]; a date's year within 1..9999.
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":0,\"identifiers\":[{", "$.digests[1][0].people[0].mentions")]
    [InlineData("\"profileName\":true,\"mentions\":1", "\"profileName\":true,\"mentions\":0", "$.digests[1][0].model.entities[0].mentions")]
    [InlineData("\"probability\":0.91", "\"probability\":1.5", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("\"probability\":0.91", "\"probability\":-0.1", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("\"year\":2026", "\"year\":0", "a value out of its range")]
    [InlineData("\"year\":2026", "\"year\":10000", "a value out of its range")]
    // Names against the text sent: a person's name, an event's actor, a model entity's name and its other forms.
    [InlineData("{\"name\":\"Chang Wen-hua\",\"match\"", "{\"name\":\"Wang Da-ming\",\"match\"", "$.digests[1][0].people[0].name")]
    [InlineData("\"actor\":\"Chang Wen-hua\"", "\"actor\":\"Wang Da-ming\"", "$.digests[1][0].events[0].actor")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"otherForms\"", "{\"name\":\"Wang Da-ming\",\"otherForms\"", "$.digests[1][0].model.entities[0].name")]
    [InlineData("\"otherForms\":[]", "\"otherForms\":[\"Wang\"]", "$.digests[1][0].model.entities[0].otherForms[0]")]
    public async Task A_digest_the_contract_does_not_allow_refuses_the_answer(string part, string replacement, string at)
    {
        Assert.Contains(part, FullDigest, StringComparison.Ordinal);
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(FullRow, FullDigest.Replace(part, replacement, StringComparison.Ordinal)));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // A probability at either bound of [0, 1] is read.
    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public async Task A_probability_at_either_bound_is_read(string probability)
    {
        var platform = Platform.Replying(HttpStatusCode.OK, Rows(FullRow, FullDigest.Replace("\"probability\":0.91", $"\"probability\":{probability}", StringComparison.Ordinal)));

        var read = await Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken);

        Assert.Equal(double.Parse(probability, System.Globalization.CultureInfo.InvariantCulture),
            Assert.Single(Assert.Single(Assert.Single(read["P-1"].Digests!).Model!.Entities).Events).Probability);
    }

    // A null entry of a map is named by its key, a nested one by its path. (No wire type holds a map today; the rule is the
    // list's, kept for one.)
    [Fact]
    public void A_null_entry_of_a_map_is_named_by_its_key()
    {
        Assert.Equal("$[b]", PlatformCall.Invalid(new Dictionary<string, string?> { ["a"] = "x", ["b"] = null }));
        Assert.Equal("$.m[k][1]", PlatformCall.Invalid(new Dictionary<string, List<string?>> { ["k"] = ["x", null] }, "$.m"));
        Assert.Null(PlatformCall.Invalid(new Dictionary<string, string> { ["a"] = "x" }));
    }

    // What the digest legitimately writes that is no exact span: a Profile name matched ignoring case (as the digest matches
    // it), and a model entity named by the merged masked form of its forms (王○○ for 王OO).
    [Fact]
    public async Task A_name_in_another_case_and_a_merged_masked_entity_name_are_read()
    {
        NewsStageRequest[] requests = [new("P-9", ["被告王OO涉嫌詐欺，chang wen-hua為證人。"], ["Chang Wen-hua"])];
        const string Digest = """{"people":[{"name":"CHANG WEN-HUA","match":"PROFILE_NAME","roles":[],"mentions":1,"identifiers":[]}],"events":[]"""
            + ""","model":{"version":"v","entities":[{"name":"王○○","otherForms":["王OO"],"organisation":false,"profileName":false,"mentions":1,"events":[],"identifiers":[]}]}}""";
        var platform = Platform.Replying(HttpStatusCode.OK, $$"""{"schemaVersion":2,"readings":[{{FullRow}}],"digests":[[{{Digest}}]]}""");

        var read = await Client(platform).ReadAsync(requests, AsOf, TestContext.Current.CancellationToken);

        var digest = Assert.Single(read["P-9"].Digests!);
        Assert.Equal(("CHANG WEN-HUA", "王○○"), (Assert.Single(digest.People).Name, Assert.Single(digest.Model!.Entities).Name));
    }

    private static PageRecord Pinned(char id, string text, params string[] names) =>
        new(new string(id, 64), $"https://news.example.test/a/{id}", PageStatus.Read, T0, "j", "b", null, $"https://news.example.test/a/{id}", "text/html", "詐欺案起訴",
            T0, "C0FFEE", text, [.. names.Select((name, i) => new PagePerson($"WEB:{new string(id, 64)}-{i + 1}", name, [name], [], null, [], [], null, [], null,
                LegalStage.Indicted, StageBasis.Keyword, null, [], [], PersonReadBy.RuleRead))], []);

    // The body readText receives for a Case whose subject is written as names, with these pinned pages and nothing else.
    private static async Task<string> PagesBody(IReadOnlyList<PageRecord> pages, params string[] names)
    {
        var input = new CaseInput(new ScreenedSubject(SubjectRole.Customer, null, names, null, null, ["TW"], null, null, null, null, [], []),
            [], new Dictionary<string, SourceProfile>(), new Dictionary<string, IReadOnlyList<NewsItem>>(), [], Pages: pages);
        var platform = Platform.Replying(HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(platform).ReadAsync(CaseAnalyzer.NewsReadingRequests(input), AsOf, TestContext.Current.CancellationToken));
        return Assert.Single(platform.Sent).Body;
    }

    // Pinned pages (system-overview.md#personal-data-boundary): whom the customer resembles, on which page, or whether anyone,
    // decides nothing that is sent. Every pinned page is asked, every person of it alike, with the page's text and their own
    // names, in the Case's page order and each page's person order.
    [Fact]
    public async Task A_pinned_page_s_request_is_the_same_whichever_of_its_persons_the_customer_resembles_or_none()
    {
        PageRecord[] page = [Pinned('a', "檢方今日起訴王大明與陳小華。", "王大明", "陳小華")];

        string[] bodies = [await PagesBody(page, "王大明"), await PagesBody(page, "陳小華"), await PagesBody(page, "王大明", "陳小華"), await PagesBody(page, "林美玲")];

        Assert.Equal([bodies[0], bodies[0], bodies[0]], bodies[1..]);
        Assert.Equal("""{"items":[{"texts":["檢方今日起訴王大明與陳小華。"],"names":["王大明"],"digestOnly":true},{"texts":["檢方今日起訴王大明與陳小華。"],"names":["陳小華"],"digestOnly":true}],"asOf":"2026-12-05"}""",
            bodies[0]);
    }

    [Fact]
    public async Task A_one_person_page_and_a_two_page_Case_are_asked_alike_whether_the_customer_matches_or_not()
    {
        PageRecord[] one = [Pinned('b', "張文華遭起訴。", "張文華")];
        PageRecord[] two = [Pinned('b', "張文華遭起訴。", "張文華"), Pinned('c', "李志明與陳小華遭起訴。", "李志明", "陳小華")];

        Assert.Equal(await PagesBody(one, "張文華"), await PagesBody(one, "林美玲"));
        string[] bodies = [await PagesBody(two, "張文華"), await PagesBody(two, "陳小華"), await PagesBody(two, "林美玲")];

        Assert.Equal([bodies[0], bodies[0]], bodies[1..]);
        Assert.Equal("""{"items":[{"texts":["張文華遭起訴。"],"names":["張文華"],"digestOnly":true},{"texts":["李志明與陳小華遭起訴。"],"names":["李志明"],"digestOnly":true},"""
            + """{"texts":["李志明與陳小華遭起訴。"],"names":["陳小華"],"digestOnly":true}],"asOf":"2026-12-05"}""", bodies[0]);
    }

    // The number of digests is the number of texts sent; a stage reading is given exactly for the items read for their stage.
    [Theory]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[{{EmptyDigest}}],[{{EmptyDigest}}]]}""", "1 digests for the 2 texts of item 0")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[]]}""", "0 digests for the 1 texts of item 1")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],null]}""", "0 digests for the 1 texts of item 1")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}]}""", "lacks a valid $.digests")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[null,{{EmptyDigest}}],[{{EmptyDigest}}]]}""", "no valid value at $.digests[0][0]")]
    [InlineData($$"""{"schemaVersion":2,"readings":[null,{{FullRow}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[{{EmptyDigest}}]]}""", "no valid value at $.readings[0]")]
    public async Task A_count_of_digests_or_a_reading_that_does_not_match_the_items_refuses_the_answer(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, answer)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_item_read_for_its_digests_only_has_no_reading_and_one_with_a_reading_is_refused()
    {
        NewsStageRequest[] requests = [Requests[0], Requests[1] with { DigestOnly = true }];
        var none = $$"""{"schemaVersion":2,"readings":[{{FullRow}},null],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[{{FullDigest}}]]}""";

        var read = await Client(Platform.Replying(HttpStatusCode.OK, none)).ReadAsync(requests, AsOf, TestContext.Current.CancellationToken);
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, Rows(FullRow))).ReadAsync(requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal(((NewsStageReading?)null, 1), (read["P-1"].Stage, read["P-1"].Digests!.Count));
        Assert.Contains("no valid value at $.readings[1]", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_server_error_is_the_platform_unavailable(HttpStatusCode status)
    {
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(Platform.Replying(status)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform answered {(int)status}.", e.Message);
    }

    // Something between the hosts answered 200 with a page of its own: not the platform's answer, so not a defect.
    [Theory]
    [InlineData("text/html", "<html><body>Proxy</body></html>", "the answer is not JSON")]
    [InlineData("text/plain", "{\"schemaVersion\":2,\"readings\":[]}", "the answer is not JSON")]
    [InlineData("application/json", "<html><body>Proxy</body></html>", "the answer does not parse as JSON")]
    [InlineData("application/json", "{\"schemaVersion\":2,", "the answer does not parse as JSON")]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable(string mediaType, string body, string message)
    {
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(Platform.Replying(HttpStatusCode.OK, body, mediaType)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.EndsWith(message + ".", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JSON_of_another_shape_is_a_defect_not_unavailability()
    {
        var platform = Platform.Replying(HttpStatusCode.OK, """{"schemaVersion":2,"readings":"none","digests":[]}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_handler_propagates_no_header_and_follows_no_redirect()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(PlatformNewsStageReadings.Handler());

        Assert.IsType(DistributedContextPropagator.CreateNoOutputPropagator().GetType(), handler.ActivityHeadersPropagator);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

    /// <summary>The bytes the composed handler writes to the wire, with a sampled activity and baggage current: a loopback
    /// listener reads the request head as sent; no traceparent, tracestate or baggage is in it.</summary>
    [Fact]
    public async Task On_the_wire_no_trace_context_leaves_with_an_activity_current()
    {
        var ct = TestContext.Current.CancellationToken;
        var server = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            var port = ((IPEndPoint)server.LocalEndpoint).Port;
            var head = Task.Run(async () =>
            {
                using var socket = await server.AcceptTcpClientAsync(ct);
                var stream = socket.GetStream();
                var read = new List<byte>();
                var buffer = new byte[4096];
                for (var n = -1; n != 0 && !Encoding.ASCII.GetString([.. read]).Contains("\r\n\r\n", StringComparison.Ordinal);)
                    read.AddRange(buffer.AsSpan(0, n = await stream.ReadAsync(buffer, ct)).ToArray());
                await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
                return Encoding.ASCII.GetString([.. read]);
            }, ct);
            using var source = new ActivitySource("platform-wire-test");
            using var listener = new ActivityListener { ShouldListenTo = _ => true, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded };
            ActivitySource.AddActivityListener(listener);
            using var activity = source.StartActivity("analysis")!;
            activity.SetBaggage("aml.case_id", "c-1");
            activity.TraceStateString = "aml=c-1";
            using var http = new HttpClient(PlatformNewsStageReadings.Handler()) { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

            Assert.Null(await new PlatformDocuments(http, Timeout, TimeProvider.System).GetAsync(new string('a', 64), ct));

            var sent = (await head).ToLowerInvariant();
            Assert.StartsWith($"get /v1/documents/{new string('a', 64)} http/1.1", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("traceparent", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("tracestate", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("baggage", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("c-1", sent, StringComparison.Ordinal);
        }
        finally
        {
            server.Stop();
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    public async Task A_refused_request_is_a_defect_of_the_client_not_unavailability(HttpStatusCode status)
    {
        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() =>
            Client(Platform.Replying(status)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }

    [Fact]
    public async Task A_platform_that_cannot_be_reached_is_unavailable()
    {
        var platform = new Platform((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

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

        var read = Client(platform, clock, (_, status, elapsed) => observed.Add((status, elapsed))).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken);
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

        var read = Client(platform).ReadAsync(Requests, AsOf, cts.Token);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }
}
