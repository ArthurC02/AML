using Aml.Core.Cases.State;
using Aml.Services.Jobs;

namespace Aml.Services.Cases;

public enum RevisionTaken { Retry, YieldToFirstRevision, Superseded }

public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing, RevisionTaken IfTaken)
{
    public static RevisionWrite Of(JobAttempt? attempt, RevisionTaken ifTaken) => new(attempt?.BeforeWrite, IfStageAnswerMissing: attempt?.LastAttempt ?? true, ifTaken);

    public bool YieldsTo(CaseRecord latest) => IfTaken == RevisionTaken.YieldToFirstRevision && latest.HasRevision();
}
