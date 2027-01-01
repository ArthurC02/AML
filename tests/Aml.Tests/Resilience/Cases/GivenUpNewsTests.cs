using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseReading), Rule = "screening-and-sources.md#news-not-read-yet")]
public sealed class GivenUpNewsTests : CaseDocumentsTestBase
{
    private sealed class Readings : INewsStageReadings
    {
        public bool Down { get; set; } = true;

        public List<string> Asked { get; } = [];

        public IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
        {
            Asked.AddRange(requests.Select(r => r.ReadingKey));
            return requests.Each(r => Down ? throw new PlatformUnavailableException("The platform is down.") : Read(r));
        }

        private static NewsReading Read(NewsStageRequest request) => new(request.DigestOnly ? null : NewsStageReading.Read(new(request.Texts, request.Names)),
            [.. request.Texts.Select((text, i) => NewsDigests.ReadDigest(new(text, request.PublishedOn?[i], null), request.Names) with { ArticleFacts = new("v", [], []) })]);
    }

    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(60);

    private static readonly Dictionary<string, string> WithNews = new(ListSearchFiles.Case(Name, tableRows: ["701"]))
    {
        [ListSearchFiles.FileName("701")] = ListSearchFiles.Profile("701", [Name], []),
        ["新聞資訊1_701.txt"] = $"範例報\n100 字\n範例標題\n2026年5月20日\n範例報\n檢方起訴{Name}。\n",
    };

    private readonly Readings _readings = new();
    private readonly CaseService _analyses;
    private readonly CaseDocumentsService _pins;
    private readonly CaseIntake _intake;
    private readonly LookupJobs _lookups;

    public GivenUpNewsTests()
    {
        _analyses = TestCases.Service(_cases, _clock, TestCases.Reading(new KeptReadings(_readings, _clock)));
        _pins = new(_cases, new(_cases, _analyses, new TxtCaseReader()), _documents, new CaseDocumentsOptions { DocumentWait = TimeSpan.Zero }, _clock);
        _intake = Intake();
        _lookups = new(_db, _cases, _analyses, _clock);
    }

    private JobDispatcher Jobs() => new(_jobs, new BatchOptions { MaxAttempts = 3, RetryDelay = TimeSpan.Zero }, _clock,
        new CaseAnalysisJob(_cases, Gathering(_pins), _analyses), _documents.Fetcher, _pins);

    private async Task<CaseId> CreateAsync(string id)
    {
        var asked = new NewCase(new(id), $"s-{id}", new($"e-{id}"));
        await _intake.CreateAsync(asked, Upload(WithNews), Ct);
        await Jobs().RunOnceAsync(Ct);
        return asked.CaseId;
    }

    private async Task<CaseId> GivenUpAsync(string id)
    {
        var caseId = await CreateAsync(id);
        _clock.Advance(Wait);
        await RunUntilDoneAsync(Jobs(), caseId);
        Assert.Equal((2, UnreadNews.WaitOver), await LatestAsync(caseId));
        _readings.Asked.Clear();
        return caseId;
    }

    private async Task<(int Revision, UnreadNews? News)> LatestAsync(CaseId caseId)
    {
        var revision = await CurrentRevisionAsync(caseId);
        return (revision, (await RevisionAsync(caseId, revision)).Explanation.NewsNotRead());
    }

    private static IEnumerable<string> Decided(AnalysisRecord revision) =>
        revision.Result.Alerts.Select(a => $"{a.Identity.Decision} {a.PairResult} {string.Join(',', a.Conditions.Select(c => $"{c.Type} {c.Status} {c.LegalStage}"))}");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_step_after_the_wait_asks_for_no_news_given_up_and_starts_no_second_wait(bool down)
    {
        var caseId = await GivenUpAsync("c-1");
        _readings.Down = down;

        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Platform.Found = _lookups.Platform.Found with { LeftOut = 1 };
        await _lookups.LookUpAsync(caseId, Ct);

        Assert.Empty(_readings.Asked);
        Assert.Equal((4, UnreadNews.WaitOver), await LatestAsync(caseId));
        Assert.Equal(JobStatus.Succeeded, (await JobAsync(caseId))!.Status);
        Assert.Equal(Decided(await RevisionAsync(caseId, 2)), Decided(await RevisionAsync(caseId, 4)));
        var digests = (await RevisionAsync(caseId, 4)).Explanation.Alerts.SelectMany(a => a.NewsDigests).Where(d => d.NotRead is not null).ToList();
        Assert.NotEmpty(digests);
        Assert.All(digests, d => Assert.Empty(d.People));
    }

    [Fact]
    public async Task New_news_beside_news_given_up_is_the_only_one_asked_for_and_waited_for()
    {
        var caseId = await GivenUpAsync("c-1");
        _lookups.Finds([.. LookupJobs.Judgments(1)]);
        await _lookups.LookUpAsync(caseId, Ct);
        var added = Assert.Single(_readings.Asked.Distinct());
        Assert.Equal((3, UnreadNews.Pending), await LatestAsync(caseId));

        _readings.Down = false;
        await RunUntilDoneAsync(Jobs(), caseId);

        Assert.Equal([added], _readings.Asked.Distinct());
        Assert.Equal((4, UnreadNews.WaitOver), await LatestAsync(caseId));
        Assert.Contains((await RevisionAsync(caseId, 4)).Explanation.Alerts.SelectMany(a => a.NewsDigests), d => d is { NotRead: null, Events.Count: > 0 });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_analysis_the_caller_asks_for_tries_news_given_up_again_with_a_wait_of_its_own(bool filesSentAgain)
    {
        var caseId = await GivenUpAsync("c-1");
        if (filesSentAgain) await _intake.ReanalyzeAsync(caseId, Upload(WithNews), Ct);
        else await _intake.ResumeAsync(caseId, Ct);

        await Jobs().RunOnceAsync(Ct);
        Assert.NotEmpty(_readings.Asked);
        Assert.Equal((3, UnreadNews.Pending), await LatestAsync(caseId));

        _clock.Advance(Wait / 2);
        await Jobs().RunOnceAsync(Ct);
        Assert.Equal((3, UnreadNews.Pending), await LatestAsync(caseId));
        _readings.Down = false;
        await RunUntilDoneAsync(Jobs(), caseId);
        Assert.Equal((4, null), await LatestAsync(caseId));
    }

    [Fact]
    public async Task News_given_up_in_one_Case_is_asked_for_in_another()
    {
        await GivenUpAsync("c-1");
        _readings.Down = false;

        Assert.Equal((1, null), await LatestAsync(await CreateAsync("c-2")));

        Assert.NotEmpty(_readings.Asked);
    }
}
