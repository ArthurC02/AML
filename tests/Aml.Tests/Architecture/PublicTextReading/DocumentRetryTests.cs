using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class DocumentRetryTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/1";
    private const string Article = "<html><body><article><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    private readonly DocumentStore _documents;
    private readonly ManualTimeProvider _clock = new(T0);
    private readonly Dictionary<string, (HttpStatusCode Status, string Type, byte[] Body)> _web = new(StringComparer.Ordinal);
    private readonly WebStub _stub;
    private readonly PoliteFetcher _fetcher;

    public DocumentRetryTests()
    {
        _documents = new DocumentStore(_db);
        _stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : _web.TryGetValue(u.AbsoluteUri, out var reply) ? reply : (HttpStatusCode.NotFound, "text/html", []));
        _fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), _stub, _clock);
        Serve(Url, HttpStatusCode.OK, Article);
    }

    private void Serve(string url, HttpStatusCode status, string html) => _web[url] = (status, "text/html", Encoding.UTF8.GetBytes(html));

    private LocalDocuments Documents(params IStageReader[] stageReaders) =>
        new(_documents, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, stageReaders: stageReaders);

    private readonly List<(DocumentId DocumentId, int Pieces, PageJudgmentStatus Status)> _judgments = [];

    private LocalDocuments Judged(IPageJudge judge) =>
        new(_documents, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, pageJudge: judge,
            observeJudgment: (documentId, pieces, judgment, _) => _judgments.Add((documentId, pieces, judgment.Status)));

    private CaseAnalysisJob Analyses() => new(_caseService, new Aml.Infra.Cases.Txt.TxtCaseReader());

    private JobDispatcher Worker(LocalDocuments documents, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, Analyses(), documents.Fetcher);

    [Fact]
    public async Task Two_submits_of_one_url_at_once_queue_one_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();

        var both = await Task.WhenAll(Task.Run(() => documents.SubmitOneAsync(Url, transient: false, ct), ct), Task.Run(() => documents.SubmitOneAsync(Url, transient: false, ct), ct));

        Assert.Equal([DocumentStatus.Pending, DocumentStatus.Pending], both.Select(s => s.Status));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private sealed class CountingStore(IDocumentStore inner) : IDocumentStore
    {
        public List<string> Calls { get; } = [];

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) { Calls.Add(nameof(GetAsync)); return inner.GetAsync(documentId, ct); }
        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) { Calls.Add(nameof(GetAllAsync)); return inner.GetAllAsync(documentIds, ct); }
        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) { Calls.Add(nameof(GetReceiptsAsync)); return inner.GetReceiptsAsync(documentIds, ct); }
        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
        {
            Calls.Add(nameof(SubmittedAsync));
            return inner.SubmittedAsync(documentIds, transient, now, before, ct);
        }
        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
        {
            Calls.Add(nameof(QueueAsync));
            return inner.QueueAsync(documents, transient, ct);
        }
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) { Calls.Add(nameof(SaveAsync)); return inner.SaveAsync(stored, ct); }
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) { Calls.Add(nameof(QueueStrandedAsync)); return inner.QueueStrandedAsync(before, job, ct); }
    }

    [Fact]
    public async Task One_request_of_500_stored_kept_documents_costs_one_store_call()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] urls = [.. Enumerable.Range(1, 500).Select(i => $"https://news.example.test/many/{i}")];
        Assert.Equal(500, (await Documents().SubmitAsync(urls, transient: false, ct)).Count(p => p.Status == DocumentStatus.Pending));
        await using (var c = await _db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE document SET status = 'READ', fetched_at = requested_at, main_text = 'x', content_hash = 'h', published_on_source = 'MISSING'");
        _clock.Advance(TimeSpan.FromDays(30));
        var store = new CountingStore(_documents);
        var documents = new LocalDocuments(store, (_, _) => throw new NotSupportedException(), _clock);

        var answered = await documents.SubmitAsync(urls, transient: false, ct);

        Assert.Equal(["SubmittedAsync"], store.Calls);
        Assert.Equal((500, 500), (answered.Count(p => p.Status == DocumentStatus.Read), await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task A_retryable_problem_is_retried_and_the_last_attempt_stores_the_document_failed()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.ServiceUnavailable, "");
        var documents = Documents();
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var worker = Worker(documents, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        var item = Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Pending, 1, "HTTP_STATUS:503"), (item.Status, item.AttemptCount, item.ErrorCode));
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.DocumentId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Failed, "HTTP_STATUS:503", (IReadOnlyList<DocumentPerson>?)null), (document.Status, document.Problem, document.Persons));
        Assert.Equal(JobStatus.Succeeded, Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items).Status);
    }

    [Fact]
    public async Task A_permanent_problem_refuses_the_document_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var queued = await documents.SubmittedDocumentAsync("https://news.example.test/redirect", transient: false, ct);
        _web["https://news.example.test/redirect"] = (HttpStatusCode.Found, "location:http://169.254.169.254/latest/meta-data/", []);

        await Worker(documents).RunOnceAsync(ct);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Refused, "URL_NOT_ALLOWED", (string?)null), (document.Status, document.Problem, document.Text));
        Assert.DoesNotContain(_stub.RequestedUrls, u => u.Host == "169.254.169.254");
        var item = Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 1), (item.Status, item.AttemptCount));
    }

    [Fact]
    public async Task A_missing_stage_answer_is_retried_and_the_last_attempt_stores_the_reading_with_the_indicator()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents(new Answer("classifier", LegalStage.Indicted), new Answer("llm", null));
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var worker = Worker(documents, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items).ErrorCode);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.DocumentId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var wang = Assert.Single((await documents.GetAsync(queued.DocumentId, ct))!.Persons!);
        Assert.Equal((LegalStage.Unknown, "STAGE_READER_NO_ANSWER"), (wang.Stage, Assert.Single(wang.StageReasonCodes)));
    }

    [Theory]
    [InlineData(true, "TIMEOUT")]
    [InlineData(false, "EXCEPTION:InvalidOperationException")]
    public async Task A_document_whose_job_dies_on_its_last_attempt_is_stored_failed_with_the_job_error(bool timesOut, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { MaxAttempts = 1, RetryDelay = TimeSpan.Zero };
        var documents = new LocalDocuments(_documents, (_, token) =>
        {
            if (!timesOut) throw new InvalidOperationException("reader broke");
            _clock.Advance(options.Timeout);
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);

        await new JobDispatcher(_jobs, options, _clock, Analyses(), documents.Fetcher).RunOnceAsync(ct);
        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var stored = await documents.StoredAsync(queued.Record.DocumentId, ct);
        Assert.Equal((DocumentStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (stored.Record.Status, stored.Record.Problem, stored.JobId, stored.Record.FetchedAt));
    }

    [Theory]
    [InlineData("LEASE_EXPIRED")]
    [InlineData("RELEASE_LIMIT")]
    [InlineData("JOB_NOT_ON_THIS_HOST")]
    public async Task A_document_whose_job_the_store_dead_letters_is_failed_with_the_job_error_not_left_pending(string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { MaxAttempts = 1, MaxReleases = 0, RetryDelay = TimeSpan.Zero };
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var documents = new LocalDocuments(_documents, (_, token) =>
        {
            stopping.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);
        switch (code)
        {
            case "LEASE_EXPIRED":
                Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct));
                _clock.Advance(TimeSpan.FromMinutes(2));
                Assert.Equal(0, await new JobDispatcher(_jobs, options, _clock, Analyses(), documents.Fetcher).RunOnceAsync(ct));
                break;
            case "RELEASE_LIMIT":
                var worker = new JobDispatcher(_jobs, options, _clock, Analyses(), documents.Fetcher);
                Assert.Equal(1, await worker.RunOnceAsync(stopping.Token));
                await worker.DrainAsync(ct);
                break;
            default:
                Assert.Equal(1, await new JobDispatcher(_jobs, options, _clock, Analyses()).RunOnceAsync(ct));
                break;
        }

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var stored = await documents.StoredAsync(queued.Record.DocumentId, ct);
        Assert.Equal((DocumentStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (stored.Record.Status, stored.Record.Problem, stored.JobId, stored.Record.FetchedAt));
        var again = await documents.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal((DocumentStatus.Failed, 1), (again.Status, await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task A_failed_document_queued_again_whose_job_dies_keeps_nothing_of_the_earlier_fetch()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.ServiceUnavailable, "<html><head><title>稍後再試</title></head></html>");
        var documents = Documents();
        var first = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        await Worker(documents, maxAttempts: 1).RunOnceAsync(ct);
        Assert.Equal(DocumentStatus.Failed, (await documents.GetAsync(first.DocumentId, ct))!.Status);

        _clock.Advance(DocumentReceiver.MaxAge);
        var requeued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, Analyses()).RunOnceAsync(ct);

        Assert.Equal(new DocumentUnderJob(new DocumentRecord(first.DocumentId, Url, DocumentStatus.Failed, _clock.GetUtcNow(), "JOB_NOT_ON_THIS_HOST", FetchedAt: _clock.GetUtcNow()),
            requeued.JobId, requeued.BatchId), await documents.StoredAsync(first.DocumentId, ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, DocumentStatus.Read, 1, 1, 2)]
    [InlineData(HttpStatusCode.Found, HttpStatusCode.OK, DocumentStatus.Refused, 1, 0, 2)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, DocumentStatus.Read, 2, 1, 3)]
    public async Task A_retry_after_a_failed_completion_write_keeps_the_document_the_job_stored(HttpStatusCode first, HttpStatusCode second,
        DocumentStatus status, int fetches, int judged, int attempts)
    {
        var ct = TestContext.Current.CancellationToken;
        void Answer(HttpStatusCode code)
        {
            if (code == HttpStatusCode.Found) _web[Url] = (code, "location:http://169.254.169.254/latest/meta-data/", []);
            else Serve(Url, code, code == HttpStatusCode.OK ? Article : "");
        }
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []));
        var documents = Judged(judge);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);
        var worker = new JobDispatcher(new ScriptedQueue(_jobs, completeFailures: 1), new BatchOptions { RetryDelay = TimeSpan.Zero }, _clock, Analyses(), documents.Fetcher);
        Answer(first);
        Assert.Equal(1, await worker.RunOnceAsync(ct));
        Answer(second);

        while (await worker.RunOnceAsync(ct) > 0) { }

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((status, queued.JobId, fetches, judged, JobStatus.Succeeded, attempts),
            ((await documents.GetAsync(queued.Record.DocumentId, ct))!.Status, (await documents.StoredAsync(queued.Record.DocumentId, ct)).JobId,
            _stub.RequestedUrls.Count(u => u.AbsoluteUri == Url), judge.Sent.Count, item.Status, item.AttemptCount));
    }

    [Fact]
    public async Task A_missing_judgment_answer_is_retried_and_the_last_attempt_stores_it_unanswered()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(null);
        var documents = Judged(judge);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var worker = Worker(documents, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items).ErrorCode);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.DocumentId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, PageJudgmentStatus.Unanswered, (PageCategory?)null, (PageTier?)null, 0),
            (document.Status, document.PageJudgment!.Status, document.PageJudgment.Category, document.PageJudgment.Tier, document.PageJudgment.Parties.Count));
        Assert.Equal("王大明", Assert.Single(document.Persons!).Name);
        Assert.Equal(2, judge.Sent.Count);
        Assert.Equal([(queued.DocumentId, 1, PageJudgmentStatus.Unanswered), (queued.DocumentId, 1, PageJudgmentStatus.Unanswered)], _judgments);
    }

    private const string LongArticle = "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";

    [Theory]
    [InlineData(6, new int[0], PageJudgmentStatus.Unanswered)]
    [InlineData(20, new[] { 15 }, PageJudgmentStatus.Judged)]
    public async Task A_call_is_given_the_time_to_the_deadline_less_the_margin_and_none_is_made_under_the_minimum(int secondsLeft, int[] limits, PageJudgmentStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []));
        var documents = Judged(judge);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct,
            deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(secondsLeft));

        Assert.Equal(limits.Select(s => TimeSpan.FromSeconds(s)), judge.Limits);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, status, "王大明"), (document.Status, document.PageJudgment!.Status, Assert.Single(document.Persons!).Name));
    }

    [Fact]
    public async Task A_deadline_reached_between_pieces_leaves_the_document_unanswered_and_no_further_call_is_made()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => _clock.Advance(TimeSpan.FromSeconds(10)));
        var documents = Judged(judge);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct, deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(16));

        Assert.Equal([TimeSpan.FromSeconds(11)], judge.Limits);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, PageJudgmentStatus.Unanswered), (document.Status, document.PageJudgment!.Status));
        Assert.Equal([(queued.DocumentId, 1, PageJudgmentStatus.Unanswered)], _judgments);
    }

    [Fact]
    public async Task A_slow_judge_on_the_last_attempt_leaves_the_page_read_and_unanswered_not_the_job_timed_out()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new PageJudge(null, onCall: limit => _clock.Advance(limit));
        var documents = Judged(judge);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        await Worker(documents, maxAttempts: 1).RunOnceAsync(ct);

        var item = Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, (string?)null), (item.Status, item.ErrorCode));
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, PageJudgmentStatus.Unanswered, "王大明"), (document.Status, document.PageJudgment!.Status, Assert.Single(document.Persons!).Name));
    }

    [Fact]
    public async Task A_cancelled_job_stops_the_judgment_calls_and_stores_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var judge = new PageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => job.Cancel());
        var documents = Judged(judge);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            documents.FetchAsync(new PageJob(queued.Record.DocumentId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, job.Token));

        Assert.Single(judge.Sent);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.Record.DocumentId, ct))!.Status);
        Assert.Empty(_judgments);
    }

    [Fact]
    public async Task The_store_reads_any_number_of_ids_in_lists_of_500()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] urls = [.. Enumerable.Range(1, 1000).Select(i => $"https://news.example.test/many/{i}")];
        await Documents().SubmitAsync(urls, transient: false, ct);
        DocumentId[] ids = [.. urls.Select(DocumentId.Of), .. Enumerable.Range(1, 200).Select(i => DocumentId.Parse(i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture)))];

        var found = await _documents.GetAllAsync(ids, ct);
        var receipts = await _documents.GetReceiptsAsync(ids, ct);

        var stored = urls.Select(u => DocumentId.Of(u).ToString()).Order(StringComparer.Ordinal);
        Assert.Equal(stored, found.Select(p => p.Record.DocumentId.ToString()).Order(StringComparer.Ordinal));
        Assert.Equal(stored, receipts.Select(p => p.DocumentId.ToString()).Order(StringComparer.Ordinal));
    }

    private async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
    }

    private sealed class PageJudge(PageJudgeAnswer? answer, Action<TimeSpan>? onCall = null) : IPageJudge
    {
        public List<string> Sent { get; } = [];
        public List<TimeSpan> Limits { get; } = [];

        public string Version => "fake:0123456789ab";

        public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct)
        {
            Sent.Add(text);
            Limits.Add(timeout);
            onCall?.Invoke(timeout);
            return Task.FromResult(answer);
        }
    }

    private sealed class Answer(string name, LegalStage? stage) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) => stage is { } s ? new StageAnswer(s) : null;
    }

    [Fact]
    public async Task A_job_replayed_after_its_document_was_stored_stores_one_document_with_the_same_result()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var claimed = Assert.Single(await _jobs.ClaimAsync("crashed-worker", 1, T0, T0.AddMinutes(5), ct));
        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), claimed.JobId, lastAttempt: false, () => Task.CompletedTask, ct);
        var stored = await documents.StoredAsync(queued.DocumentId, ct);
        Assert.Equal((DocumentStatus.Read, claimed.JobId), (stored.Record.Status, stored.JobId));

        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, await Worker(documents).RunOnceAsync(ct));

        var replayed = await documents.StoredAsync(queued.DocumentId, ct);
        Assert.Equal(claimed.JobId, replayed.JobId);
        Assert.Equal(JsonSerializer.Serialize(stored.Record with { FetchedAt = null }, AmlJson.Options), JsonSerializer.Serialize(replayed.Record with { FetchedAt = null }, AmlJson.Options));
        var item = Assert.Single(await _jobs.ListItemsAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct));
        Assert.Equal((JobStatus.Succeeded, 2), (item.Status, item.AttemptCount));
        await using var c = await _db.OpenAsync(ct);
        Assert.Equal((1, 1), (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM document"), await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'")));
    }
}
