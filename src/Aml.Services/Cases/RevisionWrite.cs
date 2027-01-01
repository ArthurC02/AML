using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing)
{
    public UnreadNews? IfNewsNotRead { get; init; }

    public bool AsksGivenUpNewsAgain { get; init; }

    public JobLease? Ends { get; init; }

    public static RevisionWrite Of(JobAttempt attempt) =>
        new(attempt.BeforeWrite, IfStageAnswerMissing: attempt.LastAttempt) { IfNewsNotRead = attempt.LastAttempt ? UnreadNews.Pending : null };
}
