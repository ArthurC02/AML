using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IJudgmentDocuments
{
    Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct);

    Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct);
}

public sealed record JudgmentRequest(JudgmentId Id, DocumentReceipt Document, NewJob Job);

public enum JudgmentState { Waiting, Settled, Unread }

public sealed record JudgmentStanding(JudgmentId Id, JudgmentState State, DateTimeOffset Since);
