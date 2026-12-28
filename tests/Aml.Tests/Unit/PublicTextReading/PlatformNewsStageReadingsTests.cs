using System.Diagnostics;
using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.StageReadingWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageReadingsTests
{
    [Fact]
    public async Task One_post_carries_only_the_texts_names_dates_and_analysis_date_and_no_trace_context()
    {
        var observed = new List<(int, int?)>();
        var platform = Answering(Answer("null"));
        using var source = new ActivitySource("platform-client-test");
        using var listener = new StoppedActivities(source.Name);
        using var activity = source.StartActivity("analysis")!;
        activity.SetBaggage("aml.case_id", "c-1").SetTag("aml.case_id", "c-1");

        await Client(platform, observe: (items, status, _) => observed.Add((items, status)))
            .AskAsync(Requests[0] with { PublishedOn = [new PartialDate(2026, 5, 20), null] }, Requests[1] with { PublishedOn = [null], DigestOnly = true });

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/readings"), (request.Method, request.RequestUri!.AbsoluteUri));
        var date = JsonSerializer.Serialize(new PartialDate(2026, 5, 20), AmlJson.Options);
        Assert.Equal($$"""{"items":[{"texts":[{"text":"Prosecutors indicted Chang Wen-hua."},{"text":"A court heard the case."}],"names":["Chang Wen-hua"],"publishedOn":[{{date}},null]},"""
            + """{"texts":[{"text":"Chang Wen-hua was convicted."}],"names":["Chang Wen-hua","CHANG WEN HUA"],"digestOnly":true}],"asOf":"2026-12-05"}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.Equal(("application/json", "application/json"), (request.Headers.Accept.Single().MediaType, request.Content.Headers.ContentType!.MediaType));
        Assert.Equal([(2, (int?)200)], observed);
    }

    [Fact]
    public async Task No_request_asks_nothing()
    {
        var platform = Answering();

        Assert.Empty(await Client(platform).ReadAsync([], AsOf, TestContext.Current.CancellationToken).AllAsync());
        Assert.Empty(platform.Sent);
    }

    private static readonly DocumentId Page = DocumentId.Of("https://news.example.test/case/7");

    private static readonly NewsStageRequest ByPage = Requests[0] with { Pages = [null, Page] };

    private static readonly string Named = $$"""{"text":"Prosecutors indicted Chang Wen-hua."},{"documentId":"{{Page}}","textHash":"FC402743B23AFD5E0045D7DA26C50076425EDE707DCAC03CD1212B77DF66A2E9"}""";

    [Fact]
    public async Task A_page_is_named_not_sent_and_its_reading_is_checked_against_the_pinned_text()
    {
        var platform = Answering(Lines(First, End), Lines(Line(0, Row, NoDigest, Digest), End));
        var client = Client(platform);

        Assert.Equal(2, (await client.AskAsync(ByPage))["P-2"].Digests!.Count);
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => client.AskAsync(ByPage));

        Assert.Equal("""{"items":[{"texts":[""" + Named + """],"names":["Chang Wen-hua"]}],"asOf":"2026-12-05"}""", platform.Sent[0].Body);
        Assert.Contains("no valid value at $.digests[1].", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_item_whose_page_is_not_held_is_asked_again_with_its_text_and_no_other_is()
    {
        var platform = Answering(Lines(Problem(0, "PAGE_NOT_HELD"), Line(1, Row, NoDigest), End), Lines(First, End));

        var read = await Client(platform).AskAsync(ByPage, Requests[1]);

        Assert.Equal(["P-1", "P-2"], read.Keys);
        Assert.Contains(Named, platform.Sent[0].Body, StringComparison.Ordinal);
        Assert.Equal("""{"items":[{"texts":[{"text":"Prosecutors indicted Chang Wen-hua."},{"text":"A court heard the case."}],"names":["Chang Wen-hua"]}],"asOf":"2026-12-05"}""", platform.Sent[1].Body);
    }

    private static NewsStageRequest[] Many(int count, string text) => [.. Enumerable.Range(0, count).Select(i => new NewsStageRequest($"P-{i}", [text], ["Chang Wen-hua"], DigestOnly: true))];

    private static PlatformStub AnsweringAll() => new(request =>
    {
        var items = System.Text.Json.Nodes.JsonNode.Parse(request.Content!.ReadAsStream())!["items"]!.AsArray();
        return Streamed(Lines([.. items.Select((_, i) => Line(i, "null", NoDigest)), End]));
    });

    [Theory]
    [InlineData(100, 1, "100")]
    [InlineData(201, 1, "100 100 1")]
    [InlineData(3, 4 * 1024 * 1024, "2 1")]
    public async Task At_most_100_items_or_10_MB_are_one_request(int count, int length, string items)
    {
        var asked = new List<int>();

        var read = await Client(AnsweringAll(), observe: (n, _, _) => asked.Add(n)).AskAsync(Many(count, new string('a', length)));

        Assert.Equal((count, items), (read.Count, string.Join(' ', asked)));
    }

    [Fact]
    public async Task An_answer_that_ends_with_an_item_pending_is_the_platform_unavailable_after_what_came_was_given()
    {
        var given = new List<string>();

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () =>
        {
            await foreach (var (key, _) in Client(Answering(Lines(First, """{"end":true,"complete":false,"pending":["1"]}"""))).ReadAsync(Requests, AsOf, TestContext.Current.CancellationToken)) given.Add(key);
        });

        Assert.Equal("The platform left items unanswered.", e.Message);
        Assert.Equal(["P-2"], given);
    }

    [Fact]
    public async Task An_item_not_read_or_not_readable_fails_the_read_after_every_other_item_was_given()
    {
        var unfaithful = Line(1, Row, Digest.Replace("was…", "was acquitted.", StringComparison.Ordinal));
        var platform = Answering(Lines(Problem(0, "ITEM_NOT_READ"), unfaithful, Line(2, Row, NoDigest), End));
        var given = new List<string>();

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () =>
        {
            await foreach (var (key, _) in Client(platform).ReadAsync([.. Requests, Requests[1] with { ReadingKey = "P-3" }], AsOf, TestContext.Current.CancellationToken)) given.Add(key);
        });

        Assert.Equal("The platform did not read an item: ITEM_NOT_READ.", e.Message);
        Assert.Equal(["P-3"], given);
    }

    [Fact]
    public async Task A_field_this_client_does_not_know_is_taken_at_any_depth() =>
        Assert.Equal(JsonSerializer.Serialize(await AskAsync(Answer()), AmlJson.Options),
            JsonSerializer.Serialize(await AskAsync(Answer().Replace("{\"", "{\"added\":{\"later\":[1]},\"", StringComparison.Ordinal)), AmlJson.Options));

    [Fact]
    public async Task A_full_answer_on_the_wire_maps_every_field_to_the_request_of_its_item()
    {
        var readings = await AskAsync(Answer(Row.Replace("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"ACQUITTED\",\"basis\"", StringComparison.Ordinal)));

        Assert.Equal((LegalStage.Convicted, 2, LegalStage.Acquitted, 1),
            (readings["P-2"].Stage!.Stage, readings["P-2"].Digests!.Count, readings["P-1"].Stage!.Stage, readings["P-1"].Digests!.Count));
        var reading = readings["P-2"].Stage!;
        Assert.Equal(("STAGE_KEYWORD", "STAGE_READERS_DISAGREE", new AmlRelevanceStated(true, true, false)), (reading.Basis, Assert.Single(reading.ReasonCodes), reading.Relevance));
        Assert.Equal([("rules", (LegalStage?)LegalStage.Convicted), ("llm", null)], reading.StageReaders!.Select(r => (r.Reader, r.Stage)));
    }

    [Fact]
    public async Task A_full_digest_on_the_wire_maps_every_field()
    {
        var digest = Assert.Single((await AskAsync(Answer()))["P-1"].Digests!);

        var person = Assert.Single(digest.People);
        Assert.Equal(("Chang Wen-hua", NewsMatch.ProfileName, NewsPartyRole.Suspect, 1, NewsIdentifierKind.Gender, "男"),
            (person.Name, person.Match, person.Party, person.Mentions, Assert.Single(person.Identifiers).Kind, person.Identifiers[0].Text));
        var e = Assert.Single(digest.Events);
        Assert.Equal((NewsEventType.Conviction, NewsCertainty.Stated, NewsSource.Media, "Chang Wen-hua", (PartialDate?)new PartialDate(2026, 5), false, "Chang Wen-hua was…"),
            (e.Type, e.Certainty, e.Source, e.Actor, e.DateValue, e.Final, e.Quote));
        var entity = Assert.Single(digest.Model!.Entities);
        Assert.Equal(("ner:test ev:test", "Chang Wen-hua", true, 0.91, "Chang Wen-hua was convicted."),
            (digest.Model.Version, entity.Name, entity.ProfileName, Assert.Single(entity.Events).Probability, entity.Events[0].Quote));
    }

    [Theory]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"Chang  Wen-hua was convicted","quoteInText":true}""")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was acquitted","quoteInText":false}""")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","quote":"Chang Wen-hua…convicted","quoteInText":true,"pattern":"CLASSIFIER_LLM","outcome":"CONFIRMED"}""")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","quoteInText":true,"item":1}""")]
    public async Task A_stage_reader_the_reading_can_give_is_read(string reader) =>
        Assert.Single((await AskAsync(Answer(Row.Replace(Readers, $"[{reader}]", StringComparison.Ordinal))))["P-1"].Stage!.StageReaders!);

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    public async Task A_probability_at_either_bound_is_read(string written, double probability)
    {
        var read = await AskAsync(Answer(digest: Digest.Replace("\"probability\":0.91", $"\"probability\":{written}", StringComparison.Ordinal)));

        Assert.Equal(probability, Assert.Single(Assert.Single(Assert.Single(read["P-1"].Digests!).Model!.Entities).Events).Probability);
    }

    [Fact]
    public async Task A_name_in_another_case_and_a_merged_masked_entity_name_are_read()
    {
        const string digest = """{"people":[{"name":"CHANG WEN-HUA","match":"PROFILE_NAME","roles":[],"mentions":1,"identifiers":[]}],"events":[]"""
            + ""","model":{"version":"v","entities":[{"name":"王○○","otherForms":["王OO"],"organisation":false,"profileName":false,"mentions":1,"events":[],"identifiers":[]}]}}""";

        var read = await AskAsync(Lines(Line(0, Row, digest), End), new NewsStageRequest("P-9", ["被告王OO涉嫌詐欺，chang wen-hua為證人。"], ["Chang Wen-hua"]));

        var only = Assert.Single(read["P-9"].Digests!);
        Assert.Equal(("CHANG WEN-HUA", "王○○"), (Assert.Single(only.People).Name, Assert.Single(only.Model!.Entities).Name));
    }

    [Fact]
    public async Task An_item_read_for_its_digests_only_has_no_reading_and_one_with_a_reading_is_refused()
    {
        NewsStageRequest[] requests = [Requests[0], Requests[1] with { DigestOnly = true }];

        var read = await AskAsync(Answer("null"), requests);
        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => AskAsync(Answer(), requests));

        Assert.Equal(((NewsStageReading?)null, 1), (read["P-1"].Stage, read["P-1"].Digests!.Count));
        Assert.Contains("no valid value at $.reading", e.Message, StringComparison.Ordinal);
    }
}
