using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseDocumentsService))]
public sealed class PlatformOutageTests : CaseDocumentsTestBase
{
    private sealed class Platform(IPublicDocuments inner) : IPublicDocuments, INewsStageReadings
    {
        public bool Down { get; set; } = true;

        public bool PagesAnswer { get; set; }

        public bool ReadsDigests => true;

        private static T Answered<T>(bool down, Func<T> answer) => down ? throw new PlatformUnavailableException("The platform is down.") : answer();

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
            Answered(Down && !PagesAnswer, () => inner.SubmitAsync(canonicalUrls, ct));

        public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
            Answered(Down && !PagesAnswer, () => inner.GetAllAsync(documentIds, wait, ct));

        public IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct) =>
            requests.Each(r => Answered(Down && Given.Count >= ItemsBeforeTheCut, () => Read(r)));

        public int ItemsBeforeTheCut { get; set; }

        public List<string> Given { get; } = [];

        private NewsReading Read(NewsStageRequest request)
        {
            Given.Add(request.ReadingKey);
            return new(request.DigestOnly ? null : NewsStageReading.Read(new(request.Texts, request.Names)),
                [.. request.Texts.Select((text, i) => NewsDigests.ReadDigest(new(text, request.PublishedOn?[i], null), request.Names) with { ArticleFacts = new("v", [], []) })]);
        }
    }

    private readonly Platform _platform;
    private readonly CaseDocumentsService _onPlatform;
    private readonly CaseIntake _intake;
    private readonly CaseService _analyses;

    public PlatformOutageTests()
    {
        _platform = new(_documents);
        _analyses = TestCases.Service(_cases, _clock, TestCases.Reading(new KeptReadings(_platform, _clock)));
        _onPlatform = new(_cases, new(_cases, _analyses, new TxtCaseReader()), _platform, new CaseDocumentsOptions { DocumentWait = TimeSpan.Zero }, _clock);
        _intake = Intake();
    }

    private static CaseUpload Upload(IReadOnlyDictionary<string, string> files, params string[] urls) =>
        new(files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetBytes(f.Value)), PageUrls: urls);

    private async Task<CaseId> CreateAsync(CaseUpload upload)
    {
        var asked = new NewCase(new("c-1"), "s-1", new("e-1"));
        Assert.Equal(ProgressState.Running, (await _intake.CreateAsync(asked, upload, Ct)).Progress!.State);
        await RunAsync();
        return asked.CaseId;
    }

    private JobDispatcher Dispatcher(int maxAttempts = 3) => new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock,
        new CaseAnalysisJob(_cases, Gathering(_onPlatform), _analyses), _documents.Fetcher, _onPlatform);

    private Task<int> RunAsync() => Dispatcher().RunOnceAsync(Ct);

    [Fact]
    public async Task Urls_never_submitted_are_submitted_by_the_job_and_pinned_once_the_platform_is_back()
    {
        Serve(1);
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), Url(1)));
        var first = Assert.Single((await RevisionAsync(caseId, 1)).Result.RequestedDocuments!);
        Assert.Equal((DocumentStatus.Pending, null, Url(1), T0), (first.Status, first.Use, first.Url, first.AskedAt));
        Assert.DoesNotContain(Host, await StoredPayloadAsync(), StringComparison.Ordinal);

        for (var round = 0; round < 5; round++) await RunAsync();
        var waiting = (await JobAsync(caseId))!;
        Assert.Equal((JobStatus.Pending, "PLATFORM_UNAVAILABLE", 0, 1), (waiting.Status, waiting.ErrorCode, waiting.AttemptCount, await CurrentRevisionAsync(caseId)));

        _platform.Down = false;
        var done = await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        Assert.Equal([new RequestedDocument(Id(1), DocumentStatus.Read, DocumentOutcome.Pinned)], (await RevisionAsync(caseId, 2)).Result.RequestedDocuments!);
        Assert.Equal([Id(1)], Read(await RevisionAsync(caseId, 2)));
    }

    [Fact]
    public async Task An_outage_past_the_wait_settles_the_pages_as_not_settled_and_a_resume_asks_them_again()
    {
        Serve(1);
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), Url(1)));
        _clock.Advance(TimeSpan.FromMinutes(60));

        var done = await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        Assert.Equal([new RequestedDocument(Id(1), DocumentStatus.Pending, DocumentOutcome.DocumentNotSettled, Url: Url(1))], (await RevisionAsync(caseId, 2)).Result.RequestedDocuments!);

        _platform.Down = false;
        Assert.True((await _intake.ResumeAsync(caseId, Ct))!.Value.Queued);
        for (var round = 0; round < 4; round++) await RunAsync();
        var resumed = await RevisionAsync(caseId, await CurrentRevisionAsync(caseId));
        Assert.Equal([(Id(1), Pinned)], Requested(resumed));
        Assert.False((await _intake.ResumeAsync(caseId, Ct))!.Value.Queued);
    }

    private static IEnumerable<string> Decided(AnalysisRecord revision) =>
        revision.Result.Alerts.Select(a => $"{a.Identity.Decision} {a.PairResult} {string.Join(',', a.Conditions.Select(c => $"{c.Type} {c.Status}"))}");

    [Fact]
    public async Task Attached_news_not_read_changes_no_decision_and_is_read_into_one_newer_revision()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files));
        var unread = await RevisionAsync(caseId, 1);
        Assert.Equal(UnreadNews.Pending, unread.Explanation.NewsNotRead());
        await RunAsync();
        Assert.Equal((JobStatus.Pending, "PLATFORM_UNAVAILABLE"), ((await JobAsync(caseId))!.Status, (await JobAsync(caseId))!.ErrorCode));

        _platform.Down = false;
        var done = await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        var read = await RevisionAsync(caseId, 2);
        Assert.Equal((JobStatus.Succeeded, 2, null), (done.Status, done.AnalysisRevision, read.Explanation.NewsNotRead()));
        Assert.Equal(Decided(read), Decided(unread));
        Assert.Null(await _onPlatform.RunAsync(await PayloadAsync(), NoWrite, lastAttempt: false, Ct));
        Assert.Equal(2, await CurrentRevisionAsync(caseId));
    }

    [Fact]
    public async Task A_read_cut_after_one_item_uses_that_item_and_asks_only_for_the_rest()
    {
        var files = Synthetic.SyntheticCaseGenerator.Generate().First(c => !c.Html && CaseAnalyzer.NewsReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 1).Files;
        _platform.ItemsBeforeTheCut = 1;
        var caseId = await CreateAsync(Upload(files));
        var digests = (await RevisionAsync(caseId, 1)).Explanation.Alerts.SelectMany(a => a.NewsDigests);
        Assert.Equal([null, UnreadNews.Pending], digests.Select(d => d.NotRead).Distinct().Order());

        _platform.Down = false;
        await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        Assert.Null((await RevisionAsync(caseId, 2)).Explanation.NewsNotRead());
        Assert.Equal(CaseAnalyzer.NewsReadingRequests(TxtCaseReader.ReadFiles(files)).Select(r => r.ReadingKey), _platform.Given);
    }

    private async Task AssertEndedAsync(CaseId caseId, UnreadNews? news)
    {
        var done = await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        Assert.Equal((JobStatus.Succeeded, 2, news), (done.Status, done.AnalysisRevision, (await RevisionAsync(caseId, 2)).Explanation.NewsNotRead()));
        Assert.Equal((0, 2), (await RunAsync(), await CurrentRevisionAsync(caseId)));
    }

    [Theory]
    [InlineData(true, UnreadNews.WaitOver)]
    [InlineData(false, null)]
    public async Task News_not_read_within_the_wait_is_tried_once_more_and_the_last_revision_says_whether_it_was_read(bool down, UnreadNews? news)
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files));
        _platform.Down = down;
        _clock.Advance(TimeSpan.FromMinutes(60));

        await AssertEndedAsync(caseId, news);
    }

    [Fact]
    public async Task Pages_and_news_given_up_together_start_no_second_wait()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files, Url(1)));
        _clock.Advance(TimeSpan.FromMinutes(60));

        await AssertEndedAsync(caseId, UnreadNews.WaitOver);

        Assert.Equal([(Id(1), "PENDING DOCUMENT_NOT_SETTLED")], Requested(await RevisionAsync(caseId, 2)));
    }

    [Fact]
    public async Task The_last_attempt_of_an_in_time_job_still_waits_for_the_news_instead_of_writing_it_unread_again()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files));

        await Assert.ThrowsAsync<PlatformUnavailableException>(async () => await _onPlatform.RunAsync(await PayloadAsync(), NoWrite, lastAttempt: true, Ct));

        Assert.Equal(1, await CurrentRevisionAsync(caseId));
    }

    [Fact]
    public async Task The_first_analysis_needs_one_attempt_in_an_outage_and_the_Cases_next_job_reads_its_news()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files));
        var analysed = await _db.AnalysisJobAsync(caseId, Ct);
        Assert.Equal((JobStatus.Succeeded, 1, UnreadNews.Pending), (analysed.Status, analysed.AttemptCount, (await RevisionAsync(caseId, 1)).Explanation.NewsNotRead()));

        _platform.Down = false;
        await AssertEndedAsync(caseId, null);
    }

    private async Task ReadPagesAsync(params int[] pages)
    {
        Serve(pages);
        await _documents.SubmitAsync([.. pages.Select(Url)], Ct);
        await RunAsync();
    }

    [Fact]
    public async Task Pages_answered_while_the_readings_fail_are_pinned_with_their_news_not_read()
    {
        await ReadPagesAsync(1);
        _platform.PagesAnswer = true;

        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), Url(1)));

        var first = await RevisionAsync(caseId, 1);
        Assert.Equal(UnreadNews.Pending, first.Explanation.NewsNotRead());
        Assert.Equal([(Id(1), Pinned)], Requested(first));
        _platform.Down = false;
        await AssertEndedAsync(caseId, null);
    }

    [Fact]
    public async Task A_reanalysis_in_an_outage_takes_the_pages_it_names_again_from_the_Cases_last_input()
    {
        await ReadPagesAsync(1, 2, 3);
        _platform.Down = false;
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), Url(1), Url(2), Url(3)));
        _platform.Down = true;

        await _intake.ReanalyzeAsync(caseId, Upload(ListSearchFiles.Case(Name), Url(2), Url(4), Url(1)), Ct);
        await RunAsync();

        var again = await RevisionAsync(caseId, 2);
        Assert.Equal([(Id(2), Pinned), (Id(4), Pending), (Id(1), Pinned)], Requested(again));
        Assert.Equal(new HashSet<DocumentId> { Id(1), Id(2) }, Read(again).ToHashSet());
    }
}
