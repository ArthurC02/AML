using System.Net;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.JudicialYuan;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>What each answer of the judgment API's specification is read as (external-sources.md#court-judgments-source-1).</summary>
[Unit(typeof(JudgmentApi), typeof(JudgmentApiSettings))]
public sealed class JudgmentApiTests : IDisposable
{
    private readonly JudgmentServer _server = new();
    private readonly ManualTimeProvider _clock = new(JudgmentWorld.T0);

    public void Dispose() => _server.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<PageFetch> FetchAsync() => _server.Api(_clock).FetchAsync(JudgmentId.Parse(JudgmentWorld.First), Ct);

    private void Answer(string operation, string body, HttpStatusCode status = HttpStatusCode.OK) =>
        _server.Instead = asked => asked == operation ? new HttpResponseMessage(status) { Content = new StringContent(body) } : null;

    // The day ends at midnight in Taipei. The ids are as the source writes them: which of them is an id is the collector's to say.
    [Fact]
    public async Task The_changed_ids_come_by_day_as_listed_with_the_day_asked_for()
    {
        _server.Changed["2026-12-09"] = [" " + JudgmentWorld.First, "not an id"];
        var changes = await _server.Api(_clock).ChangedAsync(Ct);

        Assert.Null(changes.Problem);
        var day = Assert.Single(changes.Days);
        Assert.Equal((new DateOnly(2026, 12, 9), new DateTimeOffset(2026, 12, 9, 16, 0, 0, TimeSpan.Zero)), (day.Day, day.EndsAt.ToUniversalTime()));
        Assert.Equal([" " + JudgmentWorld.First, "not an id"], day.Ids);
        Assert.Equal(["Auth", "JList"], _server.Asked.Select(a => a.Operation));

        Assert.Equal(new DateOnly(2026, 12, 9), changes.AskedFor);

        // The 9th not listed is not made a day of its own.
        _server.Changed.Clear();
        _server.Changed["2026-12-08"] = [JudgmentWorld.First];
        changes = await _server.Api(_clock).ChangedAsync(Ct);
        Assert.Equal((new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 9)), (Assert.Single(changes.Days).Day, changes.AskedFor));
    }

    // Only of a judgment does "no data" say that it is withdrawn: of the account it would delete what is held.
    [Fact]
    public async Task No_data_is_an_empty_list_and_of_the_account_an_answer_that_cannot_be_read()
    {
        Answer("JList", JudgmentServer.Withdrawn);
        var changes = await _server.Api(_clock).ChangedAsync(Ct);
        Assert.Equal((0, null, new DateOnly(2026, 12, 9)), (changes.Days.Count, changes.Problem, changes.AskedFor));

        Answer("Auth", JudgmentServer.Withdrawn);
        changes = await _server.Api(_clock).ChangedAsync(Ct);
        Assert.Equal(("JUDGMENT_ANSWER_UNREADABLE", null), (changes.Problem, changes.AskedFor));
        var fetched = await FetchAsync();
        Assert.Equal(("JUDGMENT_ANSWER_UNREADABLE", true), (fetched.Problem, fetched.Transient));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("""[{"date":"9 December","list":[]}]""")]
    [InlineData("""[{"date":"2026-12-09"}]""")]
    [InlineData("""[{"date":"2026-12-09","list":[1]}]""")]
    [InlineData("<html>")]
    [InlineData("""{"error":"張文華"}""")]
    public async Task A_list_of_another_shape_is_no_day_without_changes(string body)
    {
        Answer("JList", body);
        var changes = await _server.Api(_clock).ChangedAsync(Ct);
        Assert.Equal((0, "JUDGMENT_ANSWER_UNREADABLE"), (changes.Days.Count, changes.Problem));
    }

    [Fact]
    public async Task A_judgment_s_text_title_and_date_are_the_document_s()
    {
        _server.Texts[JudgmentWorld.First] = JudgmentWorld.Text;
        var body = Encoding.UTF8.GetBytes(JudgmentServer.Document(JudgmentWorld.First, JudgmentWorld.Text));

        Assert.Equal(new PageFetch("https://judgment.judicial.gov.tw/FJUD/data.aspx?ty=JD&id=TPDM%2C115%2C%E9%87%91%E8%A8%B4%2C7%2C20261201%2C1", "application/json",
            Convert.ToHexStringLower(SHA256.HashData(body)), "詐欺等", JudgmentWorld.Text.Replace("\r\n", "\n", StringComparison.Ordinal),
            PublishedOn: new PartialDate(2026, 12, 1), PublishedOnSource: PublicationSource.Metadata), await FetchAsync());
        Assert.Equal((JudgmentWorld.First, "t1"), ((string?)_server.Asked[^1].Body["j"], (string?)_server.Asked[^1].Body["token"]));
    }

    [Theory]
    [InlineData(JudgmentServer.Withdrawn, HttpStatusCode.OK, "JUDGMENT_WITHDRAWN", false)]
    [InlineData(JudgmentServer.Withdrawn, HttpStatusCode.NotFound, "JUDGMENT_WITHDRAWN", false)]
    [InlineData(JudgmentServer.Refused, HttpStatusCode.OK, "JUDGMENT_ACCOUNT_REFUSED", true)]
    [InlineData("""{"error":"張文華"}""", HttpStatusCode.OK, "JUDGMENT_ANSWER_UNREADABLE", true)]
    [InlineData("張文華", HttpStatusCode.OK, "JUDGMENT_ANSWER_UNREADABLE", true)]
    [InlineData("""{"JID":"TPDM,115,金訴,7,20261201,1"}""", HttpStatusCode.OK, "JUDGMENT_ANSWER_UNREADABLE", true)]
    [InlineData("busy", HttpStatusCode.ServiceUnavailable, "HTTP_STATUS:503", true)]
    [InlineData("", HttpStatusCode.Found, "HTTP_STATUS:302", true)]
    public async Task An_answer_without_the_judgment_says_why_and_quotes_nothing(string body, HttpStatusCode status, string problem, bool transient)
    {
        Answer("JDoc", body, status);
        Assert.Equal(new PageFetch(null, null, null, null, null, problem, transient), await FetchAsync());
    }

    // Another judgment's text under this one's key would be found by its persons' names.
    [Fact]
    public async Task Another_judgment_s_answer_is_not_this_one_s()
    {
        Answer("JDoc", JudgmentServer.Document(JudgmentWorld.Second, JudgmentWorld.Text));
        Assert.Equal(("JUDGMENT_ANSWER_UNREADABLE", null), ((await FetchAsync()).Problem, (await FetchAsync()).Text));
    }

    [Theory]
    [InlineData(0, "NO_MAIN_TEXT")]
    [InlineData((5 * 1024 * 1024) + 1, "TEXT_TOO_LONG")]
    public async Task A_judgment_without_a_text_that_can_be_read_is_refused(int length, string problem)
    {
        Answer("JDoc", JudgmentServer.Document(JudgmentWorld.First, new string('a', length)));
        var fetched = await FetchAsync();
        Assert.Equal((problem, null, false), (fetched.Problem, fetched.Text, fetched.Transient));
    }

    [Fact]
    public async Task No_connection_is_unreachable_and_tried_again()
    {
        _server.Instead = _ => throw new HttpRequestException("down");
        Assert.Equal(("UNREACHABLE", true), ((await FetchAsync()).Problem, (await FetchAsync()).Transient));
    }
}
