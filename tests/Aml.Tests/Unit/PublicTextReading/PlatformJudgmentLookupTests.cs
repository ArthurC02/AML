using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The bank side's client of lookupPersons (platform-contract.md#operations): the name forms and the birth year in the body of
/// POST /v1/lookups alone, every answer read until none follows, the whole judged from all of them, and an answer that is not
/// the contract's refusing the lookup. Invented names.
/// </summary>
[Unit(typeof(PlatformJudgmentLookup))]
public class PlatformJudgmentLookupTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
    private static readonly JudgmentCoverage Days = new(new(2026, 1, 1), new(2026, 12, 3), 0, ["M"], []), Later = new(new(2026, 1, 1), new(2026, 12, 23), 0, ["M"], []);
    private static readonly PageRecord Court = LookupPages.Judgment("被告張文華涉嫌詐欺，遭起訴。");

    private static JudgmentId Id(int number) => JudgmentId.Parse($"TPDM,115,金訴,{number},20260615,1");

    private static LookedUpPerson Found(int number)
    {
        var court = Id(number);
        return new(Court with { PageId = DocumentKeys.PageOf(court), JudgmentId = court, Text = null, Persons = null, OtherEvents = null, Model = null }, Court.Persons![0]);
    }

    private static string Answer(IReadOnlyList<LookedUpPerson> persons, int leftOut = 0, string? next = null, JudgmentCoverage? days = null, int minute = 0, params LookupIncompleteness[] causes)
    {
        LookupIncompleteness[] incomplete = next is null ? causes : [LookupIncompleteness.MorePages, .. causes];
        return JsonSerializer.Serialize(new LookupPersonsResponse(1, incomplete.Length == 0, incomplete, new LookupCoverage(T0.AddMinutes(minute), days ?? Days), persons, leftOut, next), AmlJson.Options);
    }

    private static PlatformStub Replying(params string[] answers)
    {
        var at = 0;
        return new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answers[at++], System.Text.Encoding.UTF8, "application/json") });
    }

    private static Task<JudgmentsFound> LookUp(PlatformStub platform, int? birthYear = 1980, Action<int?, TimeSpan>? observe = null, int most = 100, params int[] held) =>
        new PlatformJudgmentLookup(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), observe)
            .FindAsync(["張文華", "Chang Wen-hua"], birthYear, held.Select(Id).ToHashSet(), most, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(1980, ""","birthYear":1980""")]
    [InlineData(null, "")]
    public async Task Only_the_names_and_a_known_birth_year_leave_and_in_the_body_alone(int? birthYear, string year)
    {
        var observed = new List<int?>();
        var platform = Replying(Answer([Found(1)]));

        var found = await LookUp(platform, birthYear, (status, _) => observed.Add(status));

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/lookups"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal($$"""{"nameForms":["張文華","Chang Wen-hua"],"subjectKind":"NATURAL_PERSON"{{year}},"sources":["JUDGMENT"],"pageSize":100}""", body);
        Assert.Equivalent(new JudgmentsFound([Id(1)], 0, [], new LookupCoverage(T0, Days)), found, strict: true);
        Assert.Equal([(int?)200], observed);
    }

    // A cause in an earlier answer still counts when the last is complete; the coverage is that of the index read first, wherever
    // it comes; an answer can hold no person and still a token; a judgment read again between two answers comes once.
    [Fact]
    public async Task Every_answer_is_read_and_the_whole_is_judged_from_all_of_them()
    {
        var platform = Replying(
            Answer([Found(1), Found(2)], leftOut: 2, next: "t1", days: Later, minute: 5, causes: LookupIncompleteness.PageNotRead),
            Answer([], leftOut: 1, next: "t2"),
            Answer([Found(2), Found(3)], leftOut: 3, days: Later, minute: 5));

        var found = await LookUp(platform);

        Assert.Equal([null, "t1", "t2"], platform.Sent.Select(s => (string?)JsonNode.Parse(s.Body)!["pageToken"]));
        Assert.Equal(new[] { Id(1), Id(2), Id(3) }.OrderBy(j => DocumentKeys.PageOf(j).ToString(), StringComparer.Ordinal), found.Judgments);
        Assert.Equal([LookupIncompleteness.PageNotRead], found.Incomplete);
        Assert.Equal((6, T0, Days.Through), (found.LeftOut, found.Coverage.IndexReadAt, found.Coverage.Judgments!.Through));
    }

    // Two answers hold judgments 1 and 2, then 2 and 3: three in all, and nothing follows. At the most asked for, or past it, the next
    // answer is not asked for; what the answers read could not check stays said.
    [Theory]
    [InlineData(1, 1, 1, true)]
    [InlineData(2, 1, 2, true)]
    [InlineData(3, 2, 3, false)]
    [InlineData(4, 2, 3, false)]
    public async Task The_platform_is_asked_no_further_once_the_most_is_found(int most, int asked, int kept, bool more)
    {
        var platform = Replying(Answer([Found(1), Found(2)], next: "t1", causes: LookupIncompleteness.PageNotRead), Answer([Found(2), Found(3)]));

        var found = await LookUp(platform, most: most);

        Assert.Equal((asked, kept), (platform.Sent.Count, found.Judgments.Count));
        Assert.Equal(more ? [LookupIncompleteness.MorePages, LookupIncompleteness.PageNotRead] : [LookupIncompleteness.PageNotRead], found.Incomplete);
    }

    // The same two answers with the most at one: a held judgment is given and does not count, so the asking goes on past it.
    [Theory]
    [InlineData(new[] { 1, 2 }, 2, new[] { 1, 2, 3 }, false)]
    [InlineData(new[] { 1, 2, 3 }, 2, new[] { 1, 2, 3 }, false)]
    [InlineData(new[] { 1, 3 }, 1, new[] { 1, 2 }, true)]
    public async Task A_judgment_held_is_given_and_does_not_count(int[] held, int asked, int[] given, bool more)
    {
        var platform = Replying(Answer([Found(1), Found(2)], next: "t1"), Answer([Found(2), Found(3)]));

        var found = await LookUp(platform, most: 1, held: held);

        Assert.Equal(asked, platform.Sent.Count);
        Assert.Equal(given.Select(Id).ToHashSet(), found.Judgments.ToHashSet());
        Assert.Equal(more ? [LookupIncompleteness.MorePages] : [], found.Incomplete);
    }

    // The last answer passes the most, with no other to follow: what is left out is said all the same.
    [Fact]
    public async Task Judgments_past_the_most_in_the_last_answer_are_left_out_and_said()
    {
        var found = await LookUp(Replying(Answer([Found(1), Found(2)])), most: 1);

        Assert.Equal((1, LookupIncompleteness.MorePages), (found.Judgments.Count, Assert.Single(found.Incomplete)));
    }

    [Fact]
    public async Task A_position_answered_twice_refuses_the_lookup()
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => LookUp(Replying(Answer([], next: "t1"), Answer([], next: "t1"))));

        Assert.Equal("The platform's lookup answer holds no valid value at $.nextPageToken.", e.Message);
    }

    [Theory]
    [InlineData("\"NO_SUCH_CAUSE\"")]
    [InlineData("2")]
    public async Task A_cause_that_is_no_name_the_contract_has_refuses_the_lookup(string cause)
    {
        var answer = JsonNode.Parse(Answer([]))!;
        answer["complete"] = false;
        answer["incomplete"] = JsonNode.Parse($"[{cause}]");

        await Assert.ThrowsAsync<InvalidDataException>(() => LookUp(Replying(answer.ToJsonString())));
    }

    // Each a value the operation cannot have given for judgments: taken as it is, somebody missing would read as nobody there.
    [Theory]
    [InlineData("complete", "false", "$.complete")]
    [InlineData("incomplete", """["PAGE_NOT_READ"]""", "$.complete")]
    [InlineData("incomplete", """["MORE_PAGES"]""", "$.nextPageToken", "false")]
    [InlineData("incomplete", """["PAGE_NOT_READ","PAGE_NOT_READ"]""", "$.incomplete", "false")]
    [InlineData("nextPageToken", "\"t1\"", "$.nextPageToken")]
    [InlineData("leftOut", "-1", "$.leftOut")]
    [InlineData("coverage", """{"indexReadAt":"2026-12-24T00:00:00+00:00"}""", "$.coverage.judgments")]
    [InlineData("coverage", """{"indexReadAt":"2026-12-24T00:00:00+00:00","judgments":{"from":"2026-02-01","through":"2026-01-01","notRead":0,"kinds":["M"],"courts":[]}}""", "$.coverage.judgments")]
    [InlineData("coverage", """{"indexReadAt":"2026-12-24T00:00:00+00:00","judgments":{"from":"2026-01-01","through":"2026-01-01","notRead":-1,"kinds":["M"],"courts":[]}}""", "$.coverage.judgments")]
    [InlineData("coverage", """{"indexReadAt":"2026-12-24T00:00:00+00:00","judgments":{"from":"2026-01-01","through":"2026-01-01","notRead":0,"kinds":[],"courts":[]}}""", "$.coverage.judgments")]
    [InlineData("coverage", """{"indexReadAt":"2026-12-24T00:00:00+00:00","judgments":{"from":"2026-01-01","through":"2026-01-01","notRead":1,"kinds":["M"],"courts":[]}}""", "$.coverage.judgments.notRead")]
    [InlineData("incomplete", """["JUDGMENTS_NOT_READ"]""", "$.coverage.judgments.notRead", "false")]
    public async Task A_value_the_contract_rules_out_refuses_the_lookup_naming_its_place_alone(string property, string value, string at, string complete = "true")
    {
        var answer = JsonNode.Parse(Answer([]))!.AsObject();
        answer["complete"] = JsonNode.Parse(complete);
        answer[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => LookUp(Replying(answer.ToJsonString())));

        Assert.Equal($"The platform's lookup answer holds no valid value at {at}.", e.Message);
    }

    // A web page, a judgment under another's id, one still pending, one with its text.
    [Theory]
    [InlineData("judgmentId", null)]
    [InlineData("judgmentId", "\"TPDM,115,金訴,9,20260615,1\"")]
    [InlineData("status", "\"PENDING\"")]
    [InlineData("text", "\"全文\"")]
    public async Task A_document_that_is_not_the_judgment_named_refuses_the_lookup(string property, string? value)
    {
        var answer = JsonNode.Parse(Answer([Found(1)]))!;
        var document = answer["persons"]![0]!["document"]!.AsObject();
        if (value is null) document.Remove(property);
        else document[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => LookUp(Replying(answer.ToJsonString())));

        Assert.Equal("The platform's lookup answer holds no valid value at $.persons[0].document.", e.Message);
    }

    [Fact]
    public async Task Every_value_a_lookup_must_carry_is_required()
    {
        foreach (var property in new[] { "schemaVersion", "complete", "incomplete", "coverage", "persons", "leftOut" })
        {
            var answer = JsonNode.Parse(Answer([]))!.AsObject();
            answer.Remove(property);
            await Assert.ThrowsAsync<InvalidDataException>(() => LookUp(Replying(answer.ToJsonString())));
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.UnprocessableEntity, false)]
    public async Task An_index_not_ready_is_retried_and_a_refusal_is_not_and_neither_names_the_customer(HttpStatusCode status, bool retried)
    {
        var e = await Record.ExceptionAsync(() => LookUp(PlatformStub.Replying(status, """{"title":"x"}""", "application/problem+json")));

        Assert.Equal(retried ? typeof(PlatformUnavailableException) : typeof(PlatformRequestRejectedException), e?.GetType());
        Assert.DoesNotContain("張文華", e!.ToString(), StringComparison.Ordinal);
    }
}
