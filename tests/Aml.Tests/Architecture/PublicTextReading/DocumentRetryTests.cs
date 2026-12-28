using System.Net;
using System.Text.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Llm;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class DocumentRetryTests : FetchedPagesTestBase
{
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
        var documents = Documents(new FakeStageReader("classifier", LegalStage.Indicted), new FakeStageReader("llm", stage: null));
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var worker = Worker(documents, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single((await Batches(_clock).GetAsync((await documents.StoredAsync(queued.DocumentId, ct)).BatchId!, ct))!.Items).ErrorCode);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.DocumentId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var wang = Assert.Single((await documents.GetAsync(queued.DocumentId, ct))!.Persons!);
        Assert.Equal((LegalStage.Unknown, "STAGE_READER_NO_ANSWER"), (wang.Stage, Assert.Single(wang.StageReasonCodes)));
    }

    [Fact]
    public async Task A_cancellation_during_a_model_call_starts_no_further_call_and_stores_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var server = new HeldServer(cts);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var documents = Documents(new LlmStageReader(new LlmChat(http, "gemma4"), FakeStageReader.LlmLimits));
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            documents.FetchAsync(new PageJob(queued.Record.DocumentId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, cts.Token));

        Assert.Equal((1, DocumentStatus.Pending), (server.Calls, (await documents.GetAsync(queued.Record.DocumentId, ct))!.Status));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, DocumentStatus.Read, 1, 1, 2)]
    [InlineData(HttpStatusCode.Found, HttpStatusCode.OK, DocumentStatus.Refused, 1, 0, 2)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, DocumentStatus.Read, 2, 1, 3)]
    public async Task A_retry_after_a_failed_completion_write_keeps_the_document_the_job_stored(HttpStatusCode first, HttpStatusCode second,
        DocumentStatus status, int fetches, int judged, int attempts)
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new RecordingPageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []));
        var documents = Judged(judge);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);
        var worker = new JobDispatcher(new ScriptedQueue(_jobs, completeFailures: 1), new BatchOptions { RetryDelay = TimeSpan.Zero }, _clock, Analyses(), documents.Fetcher);
        AnswerWith(first);
        Assert.Equal(1, await worker.RunOnceAsync(ct));
        AnswerWith(second);

        while (await worker.RunOnceAsync(ct) > 0) { }
        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, await worker.RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(queued.BatchId!, ct));
        Assert.Equal((status, queued.JobId, fetches, judged, JobStatus.Succeeded, attempts),
            ((await documents.GetAsync(queued.Record.DocumentId, ct))!.Status, (await documents.StoredAsync(queued.Record.DocumentId, ct)).JobId,
            _stub.RequestedUrls.Count(u => u.AbsoluteUri == Url), judge.Sent.Count, item.Status, item.AttemptCount));
    }

    private void AnswerWith(HttpStatusCode code)
    {
        if (code == HttpStatusCode.Found) _web[Url] = (code, "location:http://169.254.169.254/latest/meta-data/", []);
        else Serve(Url, code, code == HttpStatusCode.OK ? Article : "");
    }

    [Fact]
    public async Task A_job_replayed_after_its_document_was_stored_stores_one_document_with_the_same_result()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var claimed = Assert.Single(await _jobs.ClaimAsync("crashed-worker", 1, new(T0, T0.AddMinutes(5)), ct));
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
