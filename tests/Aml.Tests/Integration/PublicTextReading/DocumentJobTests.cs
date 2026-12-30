using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class DocumentJobTests : FetchedPagesTestBase
{
    private static readonly string[] TwoIds = ["a", "b"];

    [Fact]
    public async Task A_job_type_the_host_has_no_service_for_is_dead_lettered_as_JOB_NOT_ON_THIS_HOST()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { RetryDelay = TimeSpan.Zero };
        var documents = Documents();
        var queued = await documents.SubmittedDocumentAsync(Url, transient: false, ct);
        var bankInPlatformMode = new JobDispatcher(_jobs, options, _clock, Analyses());
        Assert.Equal(1, await bankInPlatformMode.RunOnceAsync(ct));

        var platform = new JobDispatcher(_jobs, options, _clock, Documents().Fetcher);
        var caseId = await _cases.QueueCaseAsync("s-1", "e-1", CaseFiles(), ct, T0);
        Assert.Equal(1, await platform.RunOnceAsync(ct));

        JobItem[] dead = [await _db.JobAsync((await documents.StoredAsync(queued.DocumentId, ct)).JobId!, ct), await _db.AnalysisJobAsync(caseId, ct)];
        Assert.All(dead, item => Assert.Equal((JobStatus.DeadLetter, "JOB_NOT_ON_THIS_HOST", 1), (item.Status, item.ErrorCode, item.AttemptCount)));
        Assert.Empty(_stub.Requested);
        Assert.Equal(0, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    [Fact]
    public async Task A_kept_submit_of_a_transient_document_read_is_reused_and_keeps_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        await ReadNowAsync(documents, Url, transient: true, ct);
        _clock.Advance(TimeSpan.FromHours(1));
        var read = new DocumentReceipt(DocumentId.Of(Url), Url, DocumentStatus.Read, T0, FetchedAt: T0);

        Assert.Equal(read, await documents.SubmitOneAsync(Url, transient: false, ct));
        _clock.Advance(TimeSpan.FromDays(30));

        Assert.Equal((read, 1), (await documents.SubmitOneAsync(Url, transient: false, ct), await PageJobsAsync(ct)));
    }

    [Fact]
    public async Task Many_urls_in_one_request_are_answered_in_order_and_only_the_new_ones_are_queued()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Second = "https://news.example.test/a/2", Third = "https://news.example.test/a/3";
        Serve(Second, HttpStatusCode.OK, Article);
        Serve(Third, HttpStatusCode.OK, Article);
        var documents = Documents();
        await ReadNowAsync(documents, Url, transient: false, ct);
        string?[] urls = [Second, Url, "ftp://news.example.test/x", Third, Second + "#top", null];

        var first = await documents.ReceiveAsync(urls, ct);

        Assert.Equal(new (DocumentStatus?, string?)[] { (DocumentStatus.Pending, null), (DocumentStatus.Read, null), (null, "not http or https"), (DocumentStatus.Pending, null), (DocumentStatus.Pending, null), (null, "no URL") },
            first.Select(r => (r.Receipt?.Status, r.Rule)));
        Assert.Equal((first[0].Receipt, DocumentId.Of(Second), 3), (first[4].Receipt, first[4].Receipt!.DocumentId, await PageJobsAsync(ct)));
        var again = await documents.ReceiveAsync(urls, ct);
        Assert.Equal(first, again);
        Assert.Equal(3, await PageJobsAsync(ct));

        while (await Worker(documents).RunOnceAsync(ct) > 0) { }
        var settled = await documents.ReceiveAsync(urls, ct);
        Assert.Equal(new DocumentStatus?[] { DocumentStatus.Read, DocumentStatus.Read, null, DocumentStatus.Read, DocumentStatus.Read, null }, settled.Select(r => r.Receipt?.Status));
    }

    [Fact]
    public async Task A_fetch_page_job_whose_payload_cannot_be_read_is_dead_lettered()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", JobTypes.FetchPage, "k1", "{\"documentId\":null}", T0, ct);
        await Worker(Documents()).RunOnceAsync(ct);
        var item = Assert.Single(await _db.JobsAsync(ct));
        Assert.Equal((JobStatus.DeadLetter, "INVALID_PAYLOAD"), (item.Status, item.ErrorCode));
    }

    private static async Task<DocumentId> ReadNowAsync(LocalDocuments documents, string url, bool transient, CancellationToken ct)
    {
        var queued = await documents.SubmittedDocumentAsync(url, transient, ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        return queued.DocumentId;
    }

    [Fact]
    public async Task The_job_worker_s_round_removes_a_document_past_its_bound_with_its_jobs_of_every_day_and_no_other_document_s_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var documentId = await ReadNowAsync(documents, Url, transient: true, ct);
        var otherId = DocumentId.Of("https://news.example.test/a/2");
        await _jobs.EnqueueAsync("j-earlier", JobTypes.FetchPage, $"{JobTypes.FetchPage}:{documentId}:2026-11-03", "{}", T0, ct);
        await _jobs.EnqueueAsync("j-other", JobTypes.FetchPage, $"{JobTypes.FetchPage}:{otherId}:2026-11-04", "{}", T0, ct);
        await using (var c = await _db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE job SET status = 'DEAD_LETTER' WHERE job_id = 'j-earlier'");
        Assert.Equal(3, await PageJobsAsync(ct));

        _clock.Advance(DocumentReceiver.TransientFor);
        await Worker(documents).RunOnceAsync(ct);

        Assert.Null(await documents.GetAsync(documentId, ct));
        await using var db = await _db.OpenAsync(ct);
        Assert.Equal(["j-other"], await db.QueryAsync<string>("SELECT job_id FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    [Fact]
    public async Task One_round_removes_at_most_500_documents_past_their_bound_and_the_next_one_the_rest()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        await using var db = await _db.OpenAsync(ct);
        await db.ExecuteAsync("""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 501)
            INSERT INTO document (document_id, canonical_url, status, requested_at, transient, last_requested_at)
            SELECT printf('%064x', i), 'https://news.example.test/' || i, 'FAILED', '2000-01-01', 1, '2000-01-01' FROM n
            """);

        await Worker(documents).RunOnceAsync(ct);
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM document"));

        await Worker(documents).RunOnceAsync(ct);
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM document"));
    }

    [Theory]
    [InlineData("Document.RequestAgain", "SEARCH document USING INDEX sqlite_autoindex_document_1 (document_id=?)")]
    [InlineData("Document.RemoveExpiredDocuments", "SEARCH document USING INDEX sqlite_autoindex_document_1 (document_id=?)")]
    [InlineData("Document.ExpiredTransientDocuments", "SEARCH document USING INDEX ix_document_last_request (last_requested_at<?)")]
    [InlineData("Document.StrandedDocuments", "SEARCH p USING COVERING INDEX ix_document_pending (requested_at<?)|CORRELATED SCALAR SUBQUERY 1|SEARCH j USING COVERING INDEX sqlite_autoindex_job_1 (job_id=?)")]
    public async Task Each_removal_and_the_upkeep_read_the_document_table_through_an_index(string statement, string plan)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = await _db.OpenAsync(ct);

        var rows = await c.QueryAsync("EXPLAIN QUERY PLAN " + _db.Sql[statement], new { documentIds = TwoIds, before = "x", now = "x", limit = 2 });

        Assert.Equal(plan, string.Join('|', rows.Select(r => (string)((IDictionary<string, object>)r)["detail"])));
    }
}
