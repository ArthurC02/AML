using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

/// <summary>A natural person's court judgments by name (platform-contract.md#operations).</summary>
public interface IJudgmentLookup
{
    /// <param name="birthYear">Only of a customer whose full date of birth is known.</param>
    /// <param name="most">No answer is asked for once this many judgments not held are found; which are held is not sent.</param>
    Task<JudgmentsFound> FindAsync(IReadOnlyList<string> nameForms, int? birthYear, IReadOnlySet<JudgmentId> held, int most, CancellationToken ct);
}

/// <param name="Incomplete">MORE_PAGES only when there may be judgments neither held nor given.</param>
public sealed record JudgmentsFound(IReadOnlyList<JudgmentId> Judgments, int LeftOut, IReadOnlyList<LookupIncompleteness> Incomplete, LookupCoverage Coverage);
