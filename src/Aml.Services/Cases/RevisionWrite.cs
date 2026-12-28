using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Jobs;

namespace Aml.Services.Cases;

public enum RevisionTaken { Retry, YieldToFirstRevision, Superseded }

public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing, RevisionTaken IfTaken)
{
    public UnreadNews? IfNewsNotRead { get; init; }

    public static RevisionWrite Of(JobAttempt? attempt, RevisionTaken ifTaken)
    {
        var last = attempt?.LastAttempt ?? true;
        return new(attempt?.BeforeWrite, IfStageAnswerMissing: last, ifTaken) { IfNewsNotRead = last ? UnreadNews.Pending : null };
    }

    public bool YieldsTo(CaseRecord latest) => IfTaken == RevisionTaken.YieldToFirstRevision && latest.HasRevision();
}
