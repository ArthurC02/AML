using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;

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
