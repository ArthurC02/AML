using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver), typeof(PageFetcher))]
public sealed class PageAssessmentDeadlineTests : FetchedPagesTestBase
{
    private const string LongArticle = "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";

    [Fact]
    public async Task A_missing_assessment_answer_is_retried_and_the_last_attempt_stores_it_unanswered()
    {
        var ct = TestContext.Current.CancellationToken;
        var assessor = new RecordingPageAssessor(null);
        var documents = Assessed(assessor);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));
        var worker = Worker(documents, maxAttempts: 2);

        await worker.RunOnceAsync(ct);
        Assert.Equal("STAGE_NO_ANSWER", Assert.Single(await _db.JobsAsync(ct)).ErrorCode);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.DocumentId, ct))!.Status);

        await worker.RunOnceAsync(ct);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, PageAssessmentStatus.Unanswered, (PageCategory?)null, (PageTier?)null, 0),
            (document.Status, document.PageAssessment!.Status, document.PageAssessment.Category, document.PageAssessment.Tier, document.PageAssessment.Parties.Count));
        Assert.Equal("王大明", Assert.Single(document.Persons!).Name);
        Assert.Equal(2, assessor.Sent.Count);
        Assert.Equal([(queued.DocumentId, 1, PageAssessmentStatus.Unanswered), (queued.DocumentId, 1, PageAssessmentStatus.Unanswered)], _assessments);
    }

    [Theory]
    [InlineData(6, new int[0], PageAssessmentStatus.Unanswered)]
    [InlineData(20, new[] { 15 }, PageAssessmentStatus.Assessed)]
    public async Task A_call_is_given_the_time_to_the_deadline_less_the_margin_and_none_is_made_under_the_minimum(int secondsLeft, int[] limits, PageAssessmentStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        var assessor = new RecordingPageAssessor(new PageAssessorAnswer(PageCategory.Crime, false, []));
        var documents = Assessed(assessor);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct,
            deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(secondsLeft));

        Assert.Equal(limits.Select(s => TimeSpan.FromSeconds(s)), assessor.Limits);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, status, "王大明"), (document.Status, document.PageAssessment!.Status, Assert.Single(document.Persons!).Name));
    }

    [Fact]
    public async Task A_deadline_reached_between_pieces_leaves_the_document_unanswered_and_no_further_call_is_made()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        var assessor = new RecordingPageAssessor(new PageAssessorAnswer(PageCategory.Crime, false, []), onCall: _ => _clock.Advance(TimeSpan.FromSeconds(10)));
        var documents = Assessed(assessor);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct, deadline: _clock.GetUtcNow() + TimeSpan.FromSeconds(16));

        Assert.Equal([TimeSpan.FromSeconds(11)], assessor.Limits);
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, PageAssessmentStatus.Unanswered), (document.Status, document.PageAssessment!.Status));
        Assert.Equal([(queued.DocumentId, 1, PageAssessmentStatus.Unanswered)], _assessments);
    }

    [Fact]
    public async Task A_slow_assessor_on_the_last_attempt_leaves_the_page_read_and_unanswered_not_the_job_timed_out()
    {
        var ct = TestContext.Current.CancellationToken;
        var assessor = new RecordingPageAssessor(null, onCall: limit => _clock.Advance(limit));
        var documents = Assessed(assessor);
        var queued = (await documents.SubmittedDocumentAsync(Url, transient: false, ct));

        await Worker(documents, maxAttempts: 1).RunOnceAsync(ct);

        var item = Assert.Single(await _db.JobsAsync(ct));
        Assert.Equal((JobStatus.Succeeded, (string?)null), (item.Status, item.ErrorCode));
        var document = (await documents.GetAsync(queued.DocumentId, ct))!;
        Assert.Equal((DocumentStatus.Read, PageAssessmentStatus.Unanswered, "王大明"), (document.Status, document.PageAssessment!.Status, Assert.Single(document.Persons!).Name));
    }

    [Fact]
    public async Task A_cancelled_job_stops_the_assessment_calls_and_stores_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(Url, HttpStatusCode.OK, $"<html><body><article><p>{LongArticle}{new string('甲', 9000)}</p></article></body></html>");
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var assessor = new RecordingPageAssessor(new PageAssessorAnswer(PageCategory.Crime, false, []), onCall: _ => job.Cancel());
        var documents = Assessed(assessor);
        var queued = await documents.StoredAsync((await documents.SubmitOneAsync(Url, transient: false, ct)).DocumentId, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            documents.FetchAsync(new PageJob(queued.Record.DocumentId, Url), queued.JobId!, lastAttempt: true, () => Task.CompletedTask, job.Token));

        Assert.Single(assessor.Sent);
        Assert.Equal(DocumentStatus.Pending, (await documents.GetAsync(queued.Record.DocumentId, ct))!.Status);
        Assert.Empty(_assessments);
    }
}
