using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentPages
{
    /// <summary>Each judgment PENDING and its fetch queued once, but for one read or refused at or after
    /// <paramref name="changedBefore"/>, which holds the change already. Returns how many are PENDING now.</summary>
    Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct);

    Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct);
}

public sealed record JudgmentRequest(JudgmentId Id, PageReceipt Page, NewJob Job);

/// <summary>Waiting: work is left, its facts' included. Settled: read, or withdrawn and gone.</summary>
public enum JudgmentState { Waiting, Settled, Unread }

/// <param name="Since">When the work left began, or ended unread.</param>
public sealed record JudgmentStanding(JudgmentId Id, JudgmentState State, DateTimeOffset Since);
