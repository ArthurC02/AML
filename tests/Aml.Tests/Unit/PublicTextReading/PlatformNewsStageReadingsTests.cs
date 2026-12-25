using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformNewsStageReadings))]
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

    private static NewsDigestReading[][] Digests(IReadOnlyList<NewsStageRequest> requests) => [.. requests.Select(r => r.Texts.Select(_ => Empty).ToArray())];

    private static string Answer(int schemaVersion, params NewsStageReading[] readings) =>
        JsonSerializer.Serialize(new { schemaVersion, readings, digests = Digests(Requests) }, AmlJson.Options);

    private static PlatformNewsStageReadings Client(PlatformStub platform, TimeProvider? clock = null, Action<int, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), Timeout, clock ?? new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    [Fact]
    public async Task One_post_carries_only_the_texts_names_dates_and_analysis_date_and_no_trace_context()
    {
        var ct = TestContext.Current.CancellationToken;
        NewsStageRequest[] requests =
        [
            Requests[0] with { PublishedOn = [new PartialDate(2026, 5, 20), null] },
            Requests[1] with { PublishedOn = [null], DigestOnly = true },
        ];
        var platform = PlatformStub.Replying(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { schemaVersion = 2, readings = new[] { Reading(LegalStage.Indicted), null }, digests = Digests(requests) }, AmlJson.Options));
        using var source = new ActivitySource("platform-client-test");
        using var listener = new StoppedActivities(source.Name);
        using var activity = source.StartActivity("analysis")!;
        activity.SetBaggage("aml.case_id", "c-1").SetTag("aml.case_id", "c-1");

        await Client(platform).ReadAsync(requests, AsOf, ct);

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/readings"), (request.Method, request.RequestUri!.AbsoluteUri));
        var date = JsonSerializer.Serialize(new PartialDate(2026, 5, 20), AmlJson.Options);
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
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Answer(2, Reading(LegalStage.Indicted), Reading(LegalStage.Convicted)));

        var readings = await Client(platform, observe: (items, status, _) => observed.Add((items, status))).ReadAsync(Requests, AsOf, ct);

        Assert.Equal((LegalStage.Indicted, LegalStage.Convicted), (readings["P-2"].Stage!.Stage, readings["P-1"].Stage!.Stage));
        Assert.Equal((2, 1), (readings["P-2"].Digests!.Count, readings["P-1"].Digests!.Count));
        Assert.Equal([(2, (int?)200)], observed);
    }

    [Fact]
    public async Task No_request_asks_nothing()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Answer(2));

        Assert.Empty(await Client(platform).ReadAsync([], AsOf, TestContext.Current.CancellationToken));
        Assert.Empty(platform.Sent);
    }

    [Theory]
    [InlineData(3, 2, "schemaVersion 3")]
    [InlineData(1, 2, "no valid schemaVersion")]
    [InlineData(2, 1, "1 readings and 2 digest lists for 2 items")]
    public async Task An_answer_of_another_schema_or_count_is_refused(int schemaVersion, int count, string message)
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Answer(schemaVersion, [.. Enumerable.Repeat(Reading(LegalStage.Indicted), count)]));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    private const string FullRow = """{"stage":"CONVICTED","basis":"STAGE_KEYWORD","reasonCodes":["STAGE_READERS_DISAGREE"],"stageReaders":[{"reader":"rules","stage":"CONVICTED"},{"reader":"llm"}],"relevance":{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":true,"namedInNonPredicateConduct":false}}""";

    private const string EmptyDigest = """{"people":[],"events":[]}""";

    private const string FullDigest = """{"people":[{"name":"Chang Wen-hua","match":"PROFILE_NAME","roles":[],"party":"SUSPECT","mentions":1,"identifiers":[{"kind":"GENDER","text":"男"}]}]"""
        + ""","events":[{"type":"CONVICTION","certainty":"STATED","source":"MEDIA","actor":"Chang Wen-hua","actorMatch":"PROFILE_NAME","dateValue":{"year":2026,"month":5},"offences":[],"offenceCategories":[],"final":false,"quote":"Chang Wen-hua was…"}]"""
        + ""","model":{"version":"ner:test ev:test","entities":[{"name":"Chang Wen-hua","otherForms":[],"organisation":false,"profileName":true,"mentions":1,"events":[{"type":"CONVICTION","certainty":"STATED","probability":0.91,"quote":"Chang Wen-hua was convicted."}],"identifiers":[]}]}}""";

    private static string Rows(string second, string digest = FullDigest) =>
        $$"""{"schemaVersion":2,"readings":[{{FullRow}},{{second}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[{{digest}}]]}""";

    [Fact]
    public async Task A_full_answer_on_the_wire_maps_every_field()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(FullRow));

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

    [Theory]
    [InlineData("stage", "\"PAROLED\"", "stage")]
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
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal($"Reading 1 of the platform's answer lacks a valid {field}.", e.Message);
    }

    [Theory]
    [InlineData("""{"reader":"rules","stage":"CONVICTED, INDICTED"}""", "$.readings[1].stageReaders[0].stage")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED","stage":"INDICTED"}""", "$.readings[1].stageReaders[0]")]
    public async Task A_reader_s_value_the_contract_does_not_allow_refuses_the_answer(string reader, string at)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row.Remove("stageReaders");
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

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
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"Chang  Wen-hua was convicted","quoteInText":true}""")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was acquitted","quoteInText":false}""")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","quote":"Chang Wen-hua…convicted","quoteInText":true,"pattern":"CLASSIFIER_LLM","outcome":"CONFIRMED"}""")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","quoteInText":true,"item":1}""")]
    public async Task A_stage_reader_the_reading_can_give_is_read(string reader)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row.Remove("stageReaders");
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()[..^1] + $$""","stageReaders":[{{reader}}]}"""));

        var read = await Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken);

        Assert.Single(read["P-1"].Stage!.StageReaders!);
    }

    [Theory]
    [InlineData("""["MADE_UP"]""", "$.readings[1].reasonCodes[0]")]
    [InlineData("""["STAGE_READERS_DISAGREE","DOCUMENT_STAGE_NOT_READ"]""", "$.readings[1].reasonCodes[1]")]
    public async Task A_reason_code_list_with_another_entry_refuses_the_answer(string codes, string at)
    {
        var row = JsonNode.Parse(FullRow)!.AsObject();
        row["reasonCodes"] = JsonNode.Parse(codes);
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(row.ToJsonString()));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_given_again_in_another_casing_refuses_the_answer()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(FullRow.Replace("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"CONVICTED\",\"Stage\":\"ACQUITTED\",\"basis\"", StringComparison.Ordinal)));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's answer lacks a valid $.readings[1].stage.", e.Message);
    }

    [Theory]
    [InlineData("\"people\":[{", "\"people\":[null,{", "$.digests[1][0].people[0]")]
    [InlineData("\"match\":\"PROFILE_NAME\",", "", "$.digests[1][0].people[0].match")]
    [InlineData("\"probability\":0.91,", "", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("\"month\":5", "\"month\":13", "a value out of its range")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted.\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua wasX\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"…\"", "$.digests[1][0].events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted…\"", "$.digests[1][0].events[0].quote")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"otherForms\":[]", "{\"name\":\"Wang Da-ming\",\"otherForms\":[\"Chang Wen-hua\"]", "$.digests[1][0].model.entities[0].name")]
    [InlineData("\"quote\":\"Chang Wen-hua was convicted.\"", "\"quote\":\"Chang Wen-hua was fined.\"", "$.digests[1][0].model.entities[0].events[0].quote")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":\"1\",\"identifiers\":[{", "$.digests[1][0].people[0].mentions")]
    [InlineData("\"model\":{", "\"Model\":{", "$.digests[1][0]")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":0,\"identifiers\":[{", "$.digests[1][0].people[0].mentions")]
    [InlineData("\"profileName\":true,\"mentions\":1", "\"profileName\":true,\"mentions\":0", "$.digests[1][0].model.entities[0].mentions")]
    [InlineData("\"probability\":0.91", "\"probability\":1.5", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("\"probability\":0.91", "\"probability\":-0.1", "$.digests[1][0].model.entities[0].events[0].probability")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"match\"", "{\"name\":\"Wang Da-ming\",\"match\"", "$.digests[1][0].people[0].name")]
    [InlineData("\"actor\":\"Chang Wen-hua\"", "\"actor\":\"Wang Da-ming\"", "$.digests[1][0].events[0].actor")]
    [InlineData("\"otherForms\":[]", "\"otherForms\":[\"Wang\"]", "$.digests[1][0].model.entities[0].otherForms[0]")]
    public async Task A_digest_the_contract_does_not_allow_refuses_the_answer(string part, string replacement, string at)
    {
        Assert.Contains(part, FullDigest, StringComparison.Ordinal);
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(FullRow, FullDigest.Replace(part, replacement, StringComparison.Ordinal)));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public async Task A_probability_at_either_bound_is_read(string probability)
    {
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Rows(FullRow, FullDigest.Replace("\"probability\":0.91", $"\"probability\":{probability}", StringComparison.Ordinal)));

        var read = await Client(platform).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken);

        Assert.Equal(double.Parse(probability, System.Globalization.CultureInfo.InvariantCulture),
            Assert.Single(Assert.Single(Assert.Single(read["P-1"].Digests!).Model!.Entities).Events).Probability);
    }

    [Fact]
    public void A_null_entry_of_a_map_is_named_by_its_key()
    {
        Assert.Equal("$[b]", PlatformAnswer.Invalid(new Dictionary<string, string?> { ["a"] = "x", ["b"] = null }));
        Assert.Equal("$.m[k][1]", PlatformAnswer.Invalid(new Dictionary<string, List<string?>> { ["k"] = ["x", null] }, "$.m"));
        Assert.Null(PlatformAnswer.Invalid(new Dictionary<string, string> { ["a"] = "x" }));
    }

    [Fact]
    public async Task A_name_in_another_case_and_a_merged_masked_entity_name_are_read()
    {
        NewsStageRequest[] requests = [new("P-9", ["被告王OO涉嫌詐欺，chang wen-hua為證人。"], ["Chang Wen-hua"])];
        const string Digest = """{"people":[{"name":"CHANG WEN-HUA","match":"PROFILE_NAME","roles":[],"mentions":1,"identifiers":[]}],"events":[]"""
            + ""","model":{"version":"v","entities":[{"name":"王○○","otherForms":["王OO"],"organisation":false,"profileName":false,"mentions":1,"events":[],"identifiers":[]}]}}""";
        var platform = PlatformStub.Replying(HttpStatusCode.OK, $$"""{"schemaVersion":2,"readings":[{{FullRow}}],"digests":[[{{Digest}}]]}""");

        var read = await Client(platform).ReadAsync(requests, AsOf, TestContext.Current.CancellationToken);

        var digest = Assert.Single(read["P-9"].Digests!);
        Assert.Equal(("CHANG WEN-HUA", "王○○"), (Assert.Single(digest.People).Name, Assert.Single(digest.Model!.Entities).Name));
    }

    [Theory]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[{{EmptyDigest}}],[{{EmptyDigest}}]]}""", "1 digests for the 2 texts of item 0")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],null]}""", "0 digests for the 1 texts of item 1")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}]}""", "lacks a valid $.digests")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{FullRow}},{{FullRow}}],"digests":[[null,{{EmptyDigest}}],[{{EmptyDigest}}]]}""", "no valid value at $.digests[0][0]")]
    [InlineData($$"""{"schemaVersion":2,"readings":[null,{{FullRow}}],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[{{EmptyDigest}}]]}""", "no valid value at $.readings[0]")]
    public async Task A_count_of_digests_or_a_reading_that_does_not_match_the_items_refuses_the_answer(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_item_read_for_its_digests_only_has_no_reading_and_one_with_a_reading_is_refused()
    {
        NewsStageRequest[] requests = [Requests[0], Requests[1] with { DigestOnly = true }];
        var none = $$"""{"schemaVersion":2,"readings":[{{FullRow}},null],"digests":[[{{EmptyDigest}},{{EmptyDigest}}],[{{FullDigest}}]]}""";

        var read = await Client(PlatformStub.Replying(HttpStatusCode.OK, none)).ReadAsync(requests, AsOf, TestContext.Current.CancellationToken);
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, Rows(FullRow))).ReadAsync(requests, AsOf, TestContext.Current.CancellationToken));

        Assert.Equal(((NewsStageReading?)null, 1), (read["P-1"].Stage, read["P-1"].Digests!.Count));
        Assert.Contains("no valid value at $.readings[1]", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_handler_propagates_no_header_and_follows_no_redirect()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(PlatformNewsStageReadings.Handler());

        Assert.IsType(DistributedContextPropagator.CreateNoOutputPropagator().GetType(), handler.ActivityHeadersPropagator);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

}
