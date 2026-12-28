using System.Text.Json;
using Aml.Contracts.Json;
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
        new(new JobId(Guid.CreateVersion7().ToString()), jobType, new IdempotencyKey($"{jobType}:{revision.CaseId}:{revision.Revision}"),
            JsonSerializer.Serialize(new CaseWorkflowJob(revision.CaseId, revision.Revision), AmlJson.Options), revision.CaseId);
}
