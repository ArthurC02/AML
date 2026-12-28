using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Services.Cases.CaseJobs;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the Case, the workflow and the two steps it may start")]
public sealed class CaseAdvanceJob(ICaseStore cases, CaseWorkflow workflow, CaseLookupJob? lookups = null, SearchService? searches = null) : IJobHandler
{
    public string JobType => JobTypes.AdvanceCase;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CaseWorkflowJob>(attempt.Payload) is not { CaseId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var current = await cases.GetAsync(job.CaseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {job.CaseId} is not stored");
        if (current.CurrentRevision != job.Revision) return new JobOutcome.Done(job.CaseId);
        var revision = await cases.GetAnalysisAsync(job.CaseId, job.Revision, ct).ConfigureAwait(false);
        await (workflow.StepAfter(revision!) switch
        {
            CaseStep.LookUpJudgments => lookups!.QueueAsync(new(attempt.JobId.ToString()), current, ct),
            CaseStep.SearchWeb => searches!.QueueAsync(new(attempt.JobId.ToString()), job.CaseId, ct),
            _ => Task.CompletedTask,
        }).ConfigureAwait(false);
        return new JobOutcome.Done(job.CaseId);
    }
}
