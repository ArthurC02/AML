using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentPages
{
    Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct);

    Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct);
}

public sealed record JudgmentRequest(JudgmentId Id, PageReceipt Page, NewJob Job);

public enum JudgmentState { Waiting, Settled, Unread }

public sealed record JudgmentStanding(JudgmentId Id, JudgmentState State, DateTimeOffset Since);
