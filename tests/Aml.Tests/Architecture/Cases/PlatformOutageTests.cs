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

        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct) =>
            Answered(Down, () => Task.FromResult<IReadOnlyDictionary<string, NewsReading>>(requests.ToDictionary(r => r.ReadingKey, Read)));

        private static NewsReading Read(NewsStageRequest request) => new(request.DigestOnly ? null : NewsStageReading.Read(new(request.Texts, request.Names)),
            [.. request.Texts.Select((text, i) => NewsDigests.ReadDigest(new(text, request.PublishedOn?[i], null), request.Names))]);
    }

    private readonly Platform _platform;
    private readonly CaseDocumentsService _onPlatform;
    private readonly CaseIntake _intake;
    private readonly CaseService _analyses;

    public PlatformOutageTests()
    {
        _platform = new(_documents);
        _analyses = TestCases.Service(_cases, _clock, TestCases.Reading(_platform));
        _onPlatform = new(_jobs, _cases, new(_cases, _analyses, new TxtCaseReader()), _platform, new CaseDocumentsOptions { DocumentWait = TimeSpan.Zero }, _clock);
        _intake = new(new CaseInputGathering(_platform, _listService, new TxtCaseReader()), _platform, _onPlatform, _analyses, _storedCases, new BatchService(_jobs, _clock));
    }

    private static CaseUpload Upload(IReadOnlyDictionary<string, string> files, IReadOnlyCollection<string> documentIds, params string[] urls) =>
        new(files.ToDictionary(f => f.Key, f => SentFile.Of(f.Value)), documentIds, SearchList: false, PageUrls.Read(urls));

    private async Task<CaseId> CreateAsync(CaseUpload upload) => (await _intake.CreateAsync("s-1", new TriggerEventId("e-1"), upload, Ct)).Taken!.Summary.CaseId;

    private Task<int> RunAsync() => Worker(_onPlatform).RunOnceAsync(Ct);

    [Fact]
    public async Task Urls_never_submitted_are_submitted_by_the_job_and_pinned_once_the_platform_is_back()
    {
        Serve(1);
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), [], Url(1)));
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
    public async Task Documents_named_by_id_wait_like_the_urls_and_one_the_platform_does_not_hold_is_not_read()
    {
        Serve(1);
        await _documents.SubmitAsync([Url(1)], Ct);
        await RunAsync();
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), [Id(1).ToString(), Id(2).ToString()]));
        Assert.Equal([(Id(1), Pending), (Id(2), Pending)], Requested(await RevisionAsync(caseId, 1)));

        _platform.Down = false;
        await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        Assert.Equal([(Id(1), Pinned), (Id(2), " DOCUMENT_NOT_READ")], Requested(await RevisionAsync(caseId, 2)));
    }

    [Fact]
    public async Task An_outage_past_the_wait_settles_the_pages_as_not_settled_and_ends_the_job()
    {
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), [], Url(1)));
        _clock.Advance(TimeSpan.FromMinutes(60));

        var done = await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        Assert.Equal([new RequestedDocument(Id(1), DocumentStatus.Pending, DocumentOutcome.DocumentNotSettled)], (await RevisionAsync(caseId, 2)).Result.RequestedDocuments!);
    }

    private static IEnumerable<string> Decided(AnalysisRecord revision) =>
        revision.Result.Alerts.Select(a => $"{a.Identity.Decision} {a.PairResult} {string.Join(',', a.Conditions.Select(c => $"{c.Type} {c.Status}"))}");

    [Fact]
    public async Task Attached_news_not_read_changes_no_decision_and_is_read_into_one_newer_revision()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files, []));
        var unread = await RevisionAsync(caseId, 1);
        Assert.Equal(UnreadNews.Pending, unread.Explanation.NewsNotRead());
        await RunAsync();
        Assert.Equal((JobStatus.Pending, "PLATFORM_UNAVAILABLE"), ((await JobAsync(caseId))!.Status, (await JobAsync(caseId))!.ErrorCode));

        _platform.Down = false;
        var done = await RunUntilDoneAsync(Worker(_onPlatform), caseId);

        var read = await RevisionAsync(caseId, 2);
        Assert.Equal((JobStatus.Succeeded, 2, null), (done.Status, done.AnalysisRevision, read.Explanation.NewsNotRead()));
        Assert.Equal(Decided(read), Decided(unread));
        Assert.Equal(2, await _onPlatform.RunAsync(await PayloadAsync(), NoWrite, lastAttempt: false, Ct));
        Assert.Equal(2, await CurrentRevisionAsync(caseId));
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
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files, []));
        _platform.Down = down;
        _clock.Advance(TimeSpan.FromMinutes(60));

        await AssertEndedAsync(caseId, news);
    }

    [Fact]
    public async Task Pages_and_news_given_up_together_start_no_second_wait()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files, [], Url(1)));
        _clock.Advance(TimeSpan.FromMinutes(60));

        await AssertEndedAsync(caseId, UnreadNews.WaitOver);

        Assert.Equal([(Id(1), "PENDING DOCUMENT_NOT_SETTLED")], Requested(await RevisionAsync(caseId, 2)));
    }

    [Fact]
    public async Task The_last_attempt_of_an_in_time_job_still_waits_for_the_news_instead_of_writing_it_unread_again()
    {
        var caseId = await CreateAsync(Upload(SplitCases.WithNews.Files, []));

        await Assert.ThrowsAsync<PlatformUnavailableException>(async () => await _onPlatform.RunAsync(await PayloadAsync(), NoWrite, lastAttempt: true, Ct));

        Assert.Equal(1, await CurrentRevisionAsync(caseId));
    }

    [Fact]
    public async Task The_last_attempt_of_a_batch_item_writes_its_news_unread_and_the_Cases_job_reads_it()
    {
        BatchItemRequest item = new("s-2", "e-2", SplitCases.WithNews.Files, []);
        await _intake.SubmitAsync([item], [PageUrls.None], Ct);
        var worker = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 1, RetryDelay = TimeSpan.Zero }, _clock, new CaseAnalysisJob(_analyses, new TxtCaseReader()), _onPlatform);

        await worker.RunOnceAsync(Ct);
        var analysed = (await _jobs.GetByKeyAsync(CaseAnalysisJob.IdempotencyKey(item), Ct))!.Value.Item;
        Assert.Equal((JobStatus.Succeeded, UnreadNews.Pending), (analysed.Status, (await RevisionAsync(analysed.CaseId!, 1)).Explanation.NewsNotRead()));

        _platform.Down = false;
        await AssertEndedAsync(analysed.CaseId!, null);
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

        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), [], Url(1)));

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
        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name), [Id(1).ToString()], Url(2), Url(3)));
        _platform.Down = true;

        await _intake.ReanalyzeAsync(caseId, Upload(ListSearchFiles.Case(Name), [Id(1).ToString()], Url(2), Url(4)), Ct);

        var again = await RevisionAsync(caseId, 2);
        Assert.Equal([(Id(2), Pinned), (Id(4), Pending), (Id(1), Pinned)], Requested(again));
        Assert.Equal(new HashSet<DocumentId> { Id(1), Id(2) }, Read(again).ToHashSet());
    }

    [Fact]
    public async Task A_batch_submitted_in_an_outage_is_queued_with_its_pages_still_to_be_read()
    {
        BatchItemRequest item = new("s-2", "e-2", ListSearchFiles.Case(Name), [Id(2).ToString()]);

        var (submitted, refused) = await _intake.SubmitAsync([item], [PageUrls.Read([Url(1)])], Ct);
        await RunAsync();

        Assert.Equal((true, null), (submitted is not null, refused));
        var analysed = (await _jobs.GetByKeyAsync(CaseAnalysisJob.IdempotencyKey(item), Ct))!.Value.Item;
        Assert.Equal([(Id(1), Pending), (Id(2), Pending)], Requested(await RevisionAsync(analysed.CaseId!, 1)));
    }
}
