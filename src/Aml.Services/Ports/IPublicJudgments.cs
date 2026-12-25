using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

/// <summary>The source of court judgments. A failure is told by its problem, a page's or a judgment's; an exception is a defect.</summary>
public interface IPublicJudgments
{
    Task<JudgmentChanges> ChangedAsync(CancellationToken ct);

    /// <summary>The judgment's text as it now stands, or the problem: withdrawn, or the source's own, which is transient.</summary>
    Task<PageFetch> FetchAsync(JudgmentId id, CancellationToken ct);

    string AddressOf(JudgmentId id);
}

/// <param name="EndsAt">What is fetched from then on holds the day's changes.</param>
/// <param name="Ids">The judgments added, altered or withdrawn that day, as the source writes their ids.</param>
public sealed record ChangedDay(DateOnly Day, DateTimeOffset EndsAt, IReadOnlyList<string> Ids);

/// <param name="AskedFor">The day the source answers for now; not among the days, it had no change or is not built yet.</param>
public sealed record JudgmentChanges(IReadOnlyList<ChangedDay> Days, string? Problem = null, DateOnly? AskedFor = null);
