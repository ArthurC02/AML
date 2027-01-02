using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Digest;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class UnresolvedQuoteCaseTests : ServiceTestBase
{
    private const string News = "檢方調查張文華。他遭逮捕並以１０萬元交保。";

    [Fact]
    public async Task A_stored_Case_gives_the_same_groups_and_quotes_each_of_two_files_as_written()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Case("張文華", tableRows: ["701"]);
        files[FileName("701")] = Profile("701", ["張文華"], []);
        files["新聞資訊_701.txt"] = files["新聞資訊1_701.txt"] = News;
        var service = TestCases.Service(_cases, new ManualTimeProvider(T0));

        var created = await service.CreateAsync("s-quote", new TriggerEventId("e-quote"), TxtCaseReader.ReadFiles(files), ct, files);

        var digests = Assert.Single((await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Explanation.Alerts).NewsDigests;
        Assert.Equal(2, digests.Select(d => d.SourceRef).Distinct().Count());
        Assert.All(digests, digest =>
        {
            var quote = Assert.Single(UnresolvedQuote.In(digest.Events, News));
            Assert.Equal([1, 2], quote.Rows);
            Assert.Equal(new SourcePlace("他遭逮捕並以１０萬元交保", 8, 20), quote.Place);
            Assert.EndsWith($"「他遭逮捕並以１０萬元交保」[{digest.SourceRef}]。", digest.Summary[^1], StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_revision_keeps_the_passages_of_its_own_articles_and_decides_as_before()
    {
        var ct = TestContext.Current.CancellationToken;
        const string other = "張文華出席。她遭聲請羈押。", changed = "張文華離席。後來他遭起訴。";
        var files = Case("張文華", tableRows: ["701"]);
        files[FileName("701")] = Profile("701", ["張文華"], []);
        (files["新聞資訊_701.txt"], files["新聞資訊1_701.txt"]) = (News, other);
        var service = TestCases.Service(_cases, new ManualTimeProvider(T0));
        var created = await service.CreateAsync("s-passage", new TriggerEventId("e-passage"), TxtCaseReader.ReadFiles(files), ct, files);
        files["新聞資訊_701.txt"] = changed;
        await service.ReanalyzeAsync(created.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        Assert.Equal([$"0-21 {News} 1,2@8-20", $"0-13 {other} 0@6-12"], await PassagesAsync(created.CaseId, 1, ct));
        Assert.Equal([$"0-13 {changed} 0@6-12", $"0-13 {other} 0@6-12"], await PassagesAsync(created.CaseId, 2, ct));
        var alert = Assert.Single((await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Explanation.Alerts);
        Assert.Equal((IdentityDecision.ProbableMatch, ScreeningAssessment.Review), (alert.IdentityDecision, alert.PairResult));
        Assert.Equal(["CONSISTENT_AT_AVAILABLE_PRECISION", "COMMON_NAME_NO_DIRECT_MATCH"], alert.ReasonCodes);
        Assert.Empty(alert.PairReasonCodes);
        Assert.Equal(["張文華 Investigation Stated ", " Arrest Stated Unresolved", " Bail Stated Unresolved", " Detention Requested Unresolved"],
            alert.NewsDigests.SelectMany(d => d.Events).Select(e => $"{e.Actor} {e.Type} {e.Certainty} {e.ActorBlank}"));
    }

    [Theory]
    [InlineData("張文華於3月1日被刑事拘留，4月5日被執行逮捕。")]
    [InlineData("张文华于3月1日被刑事拘留，4月5日被执行逮捕。")]
    public async Task A_stored_Case_keeps_each_arrest_step_with_its_date_and_quote(string news)
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Case("張文華", tableRows: ["701"]);
        files[FileName("701")] = Profile("701", ["張文華"], []);
        files["新聞資訊_701.txt"] = news;
        var created = await TestCases.Service(_cases, new ManualTimeProvider(T0)).CreateAsync("s-arrest", new TriggerEventId("e-arrest"), TxtCaseReader.ReadFiles(files), ct, files);

        var events = Assert.Single(Assert.Single((await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Explanation.Alerts).NewsDigests).Events;

        Assert.Equal([("3月1日", ProcedureState.Unstated, news.TrimEnd('。')), ("4月5日", ProcedureState.Executed, news.TrimEnd('。'))],
            events.Select(e => (e.Date, Assert.Single(e.ProcedureStates!), e.Quote)));
    }

    private async Task<IEnumerable<string>> PassagesAsync(CaseId caseId, int revision, CancellationToken ct) =>
        from digest in Assert.Single((await _cases.GetAnalysisAsync(caseId, revision, ct))!.Explanation.Alerts).NewsDigests
        from passage in digest.UnresolvedPassages!
        select $"{passage.Start}-{passage.End} {passage.Text} {string.Join(" ", passage.Quotes.Select(q => $"{string.Join(",", q.Events)}@{q.Start}-{q.End}"))}";
}
