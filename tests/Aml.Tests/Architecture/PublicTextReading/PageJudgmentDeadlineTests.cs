using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class PageJudgmentDeadlineTests : FetchedPagesTestBase
{
    private const string LongArticle = "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";

    [Fact]
    public async Task A_missing_judgment_answer_is_retried_and_the_last_attempt_stores_it_unanswered()
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new RecordingPageJudge(null);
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

    [Theory]
    [InlineData(6, new int[0], PageJudgmentStatus.Unanswered)]
    [InlineData(20, new[] { 15 }, PageJudgmentStatus.Judged)]
    public async Task A_call_is_given_the_time_to_the_deadline_less_the_margin_and_none_is_made_under_the_minimum(int secondsLeft, int[] limits, PageJudgmentStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        var judge = new RecordingPageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []));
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
        var judge = new RecordingPageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => _clock.Advance(TimeSpan.FromSeconds(10)));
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
        var judge = new RecordingPageJudge(null, onCall: limit => _clock.Advance(limit));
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
        var judge = new RecordingPageJudge(new PageJudgeAnswer(PageCategory.Crime, false, []), onCall: _ => job.Cancel());
        var documents = Judged(judge);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            documents.FetchAsync(new PageJob(queued.Record.DocumentId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, job.Token));

        Assert.Single(judge.Sent);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.Record.DocumentId, ct))!.Status);
        Assert.Empty(_judgments);
    }
}
