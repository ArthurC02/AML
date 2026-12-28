using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseDocumentsService))]
public sealed class CaseDocumentsTests : CaseDocumentsTestBase
{
    private static readonly DocumentId[] Both = [Id(2), Id(1)];

    private async Task ReadAheadAsync(params int[] n)
    {
        await _documents.SubmitAsync([.. n.Select(Url)], transient: false, Ct);
        await Worker().RunOnceAsync(Ct);
    }

    [Fact]
    public async Task Urls_whose_documents_are_all_read_are_pinned_in_the_first_revision_and_queue_no_job()
    {
        Serve(1, 2);
        await ReadAheadAsync(1, 2);

        var caseId = await CreateAsync([1, 2]);

        Assert.Equal(1, await CurrentRevisionAsync(caseId));
        var first = await RevisionAsync(caseId, 1);
        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(first));
        Assert.Equal(Both, Read(first));
        Assert.All(first.Result.Documents!, p => Assert.Equal((Name, RetrievalMode.SourcePage, true), (p.Persons[0].Name, p.Persons[0].Mode, p.Persons[0].Candidate)));
        Assert.Null(await JobAsync(caseId));
    }

    [Fact]
    public async Task A_document_still_being_read_comes_in_a_second_revision_once_its_fetch_ends()
    {
        Serve(1, 2);
        await ReadAheadAsync(1);

        var caseId = await CreateAsync([1, 2]);

        var first = await RevisionAsync(caseId, 1);
        Assert.Equal([(Id(1), Pinned), (Id(2), Pending)], Requested(first));
        Assert.Equal([Id(1)], Read(first));
        var queued = (await JobAsync(caseId))!;
        Assert.Equal((JobStatus.Pending, (CaseId?)caseId, (int?)null), (queued.Status, queued.CaseId, queued.AnalysisRevision));
        var payload = await PayloadAsync();
        Assert.Equal(new(caseId, 1), payload);
        Assert.Equal([null, T0], first.Result.RequestedDocuments!.Select(p => p.AskedAt));

        var done = await RunUntilDoneAsync(Worker(), caseId);

        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, 2, (string?)null), (done.Status, done.CaseId, done.AnalysisRevision, done.ErrorCode));
        var second = await RevisionAsync(caseId, 2);
        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(second));
        Assert.Equal(Both, Read(second));
        Assert.Equal(Both, second.Lineage!.Documents!.Select(p => p.DocumentId));
        Assert.Contains(second.Result.Alerts, alert => alert.Profile.ProfileKey.ToString() == $"WEB:{Id(2)}-1");

        Assert.Null(await _service.RunAsync(payload, NoWrite, lastAttempt: true, Ct));
        Assert.Equal(2, await CurrentRevisionAsync(caseId));
    }

    private sealed class Refused(IPublicDocuments inner) : IPublicDocuments
    {
        public bool Refusing { get; set; }

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => inner.SubmitAsync(canonicalUrls, ct);

        public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
            Refusing ? throw new PlatformRequestRejectedException("HTTP 400") : inner.GetAllAsync(documentIds, wait, ct);
    }

    [Fact]
    public async Task A_dead_lettered_job_ends_the_case_with_its_reason_and_a_resume_pins_its_documents()
    {
        Serve(1);
        var refused = new Refused(_documents);
        var service = Service(refused);
        var caseId = await CreateAsync([1], service);
        refused.Refusing = true;

        var dead = await RunUntilDoneAsync(Worker(service), caseId);

        Assert.Equal((JobStatus.DeadLetter, 1), (dead.Status, dead.AttemptCount));
        var ended = (await _storedCases.GetDetailAsync(caseId, Ct))!.Progress;
        Assert.Equal((ProgressState.Finished, CaseStep.ReadNews, "EXCEPTION:PlatformRequestRejectedException"), (ended.State, ended.Step, ended.Problem));
        refused.Refusing = false;

        Assert.True((await Intake().ResumeAsync(caseId, Ct))!.Value.Queued);
        for (var round = 0; round < 4; round++) await Worker(service).RunOnceAsync(Ct);

        var resumed = await RevisionAsync(caseId, await CurrentRevisionAsync(caseId));
        Assert.Equal([(Id(1), Pinned)], Requested(resumed));
        Assert.Equal([Id(1)], Read(resumed));
        Assert.Equal(ProgressState.Finished, (await _storedCases.GetDetailAsync(caseId, Ct))!.Progress.State);
    }

    [Fact]
    public async Task A_refused_a_failed_and_a_never_settled_document_are_named_by_code_and_not_pinned()
    {
        Serve(1);
        _web[Url(3)] = new PageFetch(Url(3), null, null, null, null, DocumentProblems.Unreachable, Retryable: true);
        var worker = Worker(maxAttempts: 1);
        var caseId = await CreateAsync([1, 2, 3, 4]);
        Assert.All(Requested(await RevisionAsync(caseId, 1)), p => Assert.Equal(Pending, p.Outcome));
        await HoldAsync(JobTypes.FetchPage, "/a/4");

        await worker.RunOnceAsync(Ct);
        await worker.RunOnceAsync(Ct);
        var waiting = (await JobAsync(caseId))!;
        Assert.Equal((JobStatus.Pending, CaseDocumentsService.DocumentsPending, 1), (waiting.Status, waiting.ErrorCode, await CurrentRevisionAsync(caseId)));

        _clock.Advance(TimeSpan.FromMinutes(60));
        var done = await RunUntilDoneAsync(worker, caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        var second = await RevisionAsync(caseId, 2);
        Assert.Equal([(Id(1), Pinned), (Id(2), "REFUSED DOCUMENT_NOT_READ"), (Id(3), "FAILED DOCUMENT_NOT_READ"), (Id(4), "PENDING DOCUMENT_NOT_SETTLED")], Requested(second));
        Assert.Equal([Id(1)], Read(second));
        Assert.Equal([Id(1)], second.Lineage!.Documents!.Select(p => p.DocumentId));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"caseId\":null,\"revision\":1}")]
    public async Task A_job_without_its_case_is_dead_lettered_as_an_invalid_payload(string payload)
    {
        await _jobs.EnqueueAsync("j1", JobTypes.PinCaseDocuments, "k1", payload, T0, Ct);

        Assert.Equal(1, await Worker().RunOnceAsync(Ct));

        var item = Assert.Single(await _db.JobsAsync(Ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }
}
