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
        CaseStep.ReadNews => CaseDocumentsJob.Of(revision),
        CaseStep.LookUpJudgments or CaseStep.SearchWeb => Of(revision),
        _ => null,
    };

    private static NewJob Of(AnalysisRecord revision) =>
        new(new JobId(Guid.CreateVersion7().ToString()), JobTypes.AdvanceCase, new BatchId(Guid.CreateVersion7().ToString()),
            IdempotencyKey(revision.CaseId, revision.Revision),
            JsonSerializer.Serialize(new CaseWorkflowJob(revision.CaseId, revision.Revision), AmlJson.Options), revision.CaseId);

    public static IdempotencyKey IdempotencyKey(CaseId caseId, int revision) => new($"{JobTypes.AdvanceCase}:{caseId}:{revision}");
}
