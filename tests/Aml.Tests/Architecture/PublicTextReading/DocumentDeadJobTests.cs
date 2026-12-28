using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class DocumentDeadJobTests : FetchedPagesTestBase
{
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

        await AssertDeadAsync(documents, queued, code);
    }

    [Theory]
    [InlineData("LEASE_EXPIRED")]
    [InlineData("RELEASE_LIMIT")]
    [InlineData("JOB_NOT_ON_THIS_HOST")]
    public async Task A_document_whose_job_the_store_dead_letters_is_failed_with_the_job_error_not_left_pending(string code)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var documents = new LocalDocuments(_documents, (_, token) =>
        {
            stopping.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new PageFetch(null, null, null, null, null));
        }, _clock);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);

        await DeadLetteredAsync(code, documents, stopping.Token);

        await AssertDeadAsync(documents, queued, code);
        var again = await documents.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal((DocumentStatus.Failed, 1), (again.Status, await PageJobsAsync(ct)));
    }

    private async Task DeadLetteredAsync(string code, LocalDocuments documents, CancellationToken stopping)
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BatchOptions { MaxAttempts = 1, MaxReleases = 0, RetryDelay = TimeSpan.Zero };
        switch (code)
        {
            case "LEASE_EXPIRED":
                Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, new(T0, T0.AddMinutes(1)), ct));
                _clock.Advance(TimeSpan.FromMinutes(2));
                Assert.Equal(0, await new JobDispatcher(_jobs, options, _clock, Analyses(), documents.Fetcher).RunOnceAsync(ct));
                break;
            case "RELEASE_LIMIT":
                var worker = new JobDispatcher(_jobs, options, _clock, Analyses(), documents.Fetcher);
                Assert.Equal(1, await worker.RunOnceAsync(stopping));
                await worker.DrainAsync(ct);
                break;
            default:
                Assert.Equal(1, await new JobDispatcher(_jobs, options, _clock, Analyses()).RunOnceAsync(ct));
                break;
        }
    }

    private async Task AssertDeadAsync(LocalDocuments documents, DocumentUnderJob queued, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((JobStatus.DeadLetter, code), (item.Status, item.ErrorCode));
        var stored = await documents.StoredAsync(queued.Record.DocumentId, ct);
        Assert.Equal((DocumentStatus.Failed, code, queued.JobId, _clock.GetUtcNow()), (stored.Record.Status, stored.Record.Problem, stored.JobId, stored.Record.FetchedAt));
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
}
