using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IPublicJudgments
{
    Task<JudgmentChanges> ChangedAsync(CancellationToken ct);

    Task<PageFetch> FetchAsync(JudgmentId id, CancellationToken ct);

    string AddressOf(JudgmentId id);
}

public sealed record ChangedDay(DateOnly Day, DateTimeOffset EndsAt, IReadOnlyList<string> Ids);

public sealed record JudgmentChanges(IReadOnlyList<ChangedDay> Days, string? Problem = null, DateOnly? AskedFor = null);
