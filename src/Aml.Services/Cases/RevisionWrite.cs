using Aml.Services.Jobs;

namespace Aml.Services.Cases;

public enum RevisionTaken { Retry, YieldToFirstRevision, Superseded }

public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing, RevisionTaken IfTaken = RevisionTaken.Retry)
{
    public static readonly RevisionWrite Unguarded = new(null, true);

    public static RevisionWrite Of(JobAttempt attempt) => new(attempt.BeforeWrite, IfStageAnswerMissing: attempt.LastAttempt);
}
