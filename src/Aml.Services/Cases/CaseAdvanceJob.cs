using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Services.Cases;

public sealed record CaseWorkflowJob(CaseId CaseId, int Revision)
{
    public static NewJob? After(AnalysisRecord revision, CaseWorkflow workflow) => workflow.StepAfter(revision) switch
    {
        CaseStep.ReadNews => Of(revision, JobTypes.PinCaseDocuments),
        CaseStep.LookUpJudgments or CaseStep.SearchWeb => Of(revision, JobTypes.AdvanceCase),
        _ => null,
    };

    private static NewJob Of(AnalysisRecord revision, string jobType) =>
        NewJob.Of(jobType, new CaseWorkflowJob(revision.CaseId, revision.Revision), $"{revision.CaseId}:{revision.Revision}") with { CaseId = revision.CaseId };
}

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the Case, the workflow and the two steps it may start")]
public sealed class CaseAdvanceJob(ICaseStore cases, CaseWorkflow workflow, CaseLookupJob? lookups = null, SearchService? searches = null) : IJobHandler
{
    public string JobType => JobTypes.AdvanceCase;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CaseWorkflowJob>(attempt.Payload) is not { CaseId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var current = await cases.StoredAsync(job.CaseId, ct).ConfigureAwait(false);
        if (current.CurrentRevision != job.Revision) return new JobOutcome.Done();
        var revision = await cases.GetAnalysisAsync(job.CaseId, job.Revision, ct).ConfigureAwait(false);
        await (workflow.StepAfter(revision!) switch
        {
            CaseStep.LookUpJudgments => lookups!.QueueAsync(new(attempt.JobId.ToString()), current, ct),
            CaseStep.SearchWeb => searches!.QueueAsync(new(attempt.JobId.ToString()), job.CaseId, ct),
            _ => Task.CompletedTask,
        }).ConfigureAwait(false);
        return new JobOutcome.Done();
    }
}
