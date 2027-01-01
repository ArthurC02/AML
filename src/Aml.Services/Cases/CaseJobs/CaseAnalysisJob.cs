using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Services.Cases.CaseJobs;

public sealed record CaseUpload(IReadOnlyDictionary<string, byte[]> Files, bool SearchList = false, IReadOnlyList<string>? PageUrls = null);

public sealed record CaseAnalysisRequest(CaseId CaseId, CaseUpload? Sent)
{
    public NewJob Job() => NewJob.Of(JobTypes.AnalyzeCase, this) with { CaseId = CaseId };
}

public sealed class CaseAnalysisJob(ICaseStore store, CaseInputGathering gathering, CaseService cases) : IJobHandler
{
    public const string InvalidInput = "INVALID_INPUT";

    public string JobType => JobTypes.AnalyzeCase;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CaseAnalysisRequest>(attempt.Payload) is not { CaseId: not null, Sent: null or { Files: not null } } request)
            return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var basis = await store.StoredAsync(request.CaseId, ct).ConfigureAwait(false);
        var gathered = await (request.Sent is { } sent ? gathering.SentAsync(request.CaseId, sent, ct) : gathering.AskedAgainAsync(request.CaseId, ct)).ConfigureAwait(false);
        var write = new RevisionWrite(attempt.BeforeWrite, IfStageAnswerMissing: attempt.LastAttempt)
        {
            IfNewsNotRead = UnreadNews.Pending,
            AsksGivenUpNewsAgain = true,
            Ends = new(attempt.JobId, attempt.LeaseOwner),
        };
        await cases.AnalyzeAsync(basis, gathered, write, ct).ConfigureAwait(false);
        return new JobOutcome.DoneWithItsRevision();
    }

    public JobOutcome? Outcome(Exception e) => e switch
    {
        CaseInputException => new JobOutcome.DeadLetter(InvalidInput),
        ListChangingException => new JobOutcome.Defer(ProblemCodes.ListChanging),
        _ => CaseDocumentReanalysis.Outcome(e),
    };
}
